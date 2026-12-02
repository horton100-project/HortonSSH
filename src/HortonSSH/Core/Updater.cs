using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace HortonSSH.Services;

/// <summary>
/// Looks for a newer release on GitHub and replaces the running exe with it.
/// The exe can be renamed while it runs, so: download → check SHA256 and the release signature →
/// rename the old one to .old → put the new one in its place → restart. The .old file is removed at the next start.
/// The signature (HortonSSH.exe.sig, made on the maintainer's computer, see tools/ReleaseSign) is checked
/// with the built-in public key: someone who gets at the GitHub account or the CI alone cannot ship an update.
/// </summary>
public static class Updater
{
    public const string Repo = "horton100-project/HortonSSH";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";
    const string ApiLatest = "https://api.github.com/repos/" + Repo + "/releases/latest";
    const string ExeAsset = "HortonSSH.exe";

    public sealed record Release(Version Version, string Tag, string PageUrl, string? ExeUrl, string? ShaUrl, string? SigUrl);

    /// <summary>The release cannot be installed by the program (no or bad signature): offer the page instead.</summary>
    public sealed class NotSignedException(string message) : Exception(message);

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("HortonSSH", Current.ToString()));
        return h;
    }

    public static Version Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

    /// <summary>True when the automatic check is on and the last one was more than a day ago.</summary>
    public static bool AutoCheckDue =>
        AppData.Settings.UpdateCheckAsked && AppData.Settings.UpdateCheck &&
        (AppData.Settings.LastUpdateCheck is not { } last || DateTime.Now - last >= TimeSpan.FromDays(1));

    /// <summary>The newest release, or null when there is none yet. Throws on network errors.</summary>
    public static async Task<Release?> GetLatestAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(HttpMethod.Get, ApiLatest);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await Http.SendAsync(req, cts.Token);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no release yet
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var ver)) return null;
        string? exe = null, sha = null, sig = null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString();
            var url = a.GetProperty("browser_download_url").GetString();
            if (string.Equals(name, ExeAsset, StringComparison.OrdinalIgnoreCase)) exe = url;
            else if (string.Equals(name, ExeAsset + ".sha256", StringComparison.OrdinalIgnoreCase)) sha = url;
            else if (string.Equals(name, ExeAsset + ReleaseSignature.Extension, StringComparison.OrdinalIgnoreCase)) sig = url;
        }
        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage;
        return new Release(new Version(ver.Major, ver.Minor, Math.Max(ver.Build, 0)), tag, page, exe, sha, sig);
    }

    public static bool IsNewer(Release r) => r.Version > Current;

    /// <summary>
    /// Downloads and checks the new exe, then swaps it with the running one.
    /// Returns normally when the new exe is in place (restart to use it).
    /// </summary>
    public static async Task InstallAsync(Release r, IProgress<int> progress)
    {
        if (r.ExeUrl == null || r.ShaUrl == null)
            throw new InvalidOperationException("the release has no HortonSSH.exe or checksum file");
        if (ReleaseKey.PublicKey.Length == 0) throw new NotSignedException(Loc.T("Upd_NoKey"));
        if (r.SigUrl == null) throw new NotSignedException(Loc.T("Upd_NotSigned"));
        var sigText = await Http.GetStringAsync(r.SigUrl);
        var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("program path unknown");
        var dir = Path.GetDirectoryName(exePath)!;

        // expected checksum: "<hex>  HortonSSH.exe"
        var shaText = await Http.GetStringAsync(r.ShaUrl);
        var expected = shaText.Trim().Split(' ', '\t')[0].Trim().ToLowerInvariant();
        if (expected.Length != 64) throw new InvalidDataException("bad checksum file");

        // download next to the exe (same drive, so the swap is a rename; also tests write access early)
        var tmp = Path.Combine(dir, "HortonSSH.exe.download");
        using (var resp = await Http.GetAsync(r.ExeUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(tmp);
            var buf = new byte[81920];
            long done = 0;
            int n, last = -1;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n));
                done += n;
                if (total > 0 && (int)(done * 100 / total) is var pct && pct != last) progress.Report(last = pct);
            }
        }

        string actual;
        await using (var fs = File.OpenRead(tmp))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
        if (actual != expected)
        {
            try { File.Delete(tmp); } catch { }
            throw new InvalidDataException("the downloaded file is damaged (checksum mismatch)");
        }

        // Signed: this file, under this name, as this version (an older signed file cannot pose as new).
        var version = $"{r.Version.Major}.{r.Version.Minor}.{r.Version.Build}";
        if (!ReleaseSignature.Verify(ReleaseKey.PublicKey, sigText, ExeAsset, version, actual))
        {
            try { File.Delete(tmp); } catch { }
            throw new NotSignedException(Loc.T("Upd_BadSignature"));
        }

        var old = exePath + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(exePath, old);              // allowed while the exe runs
        try { File.Move(tmp, exePath); }
        catch { File.Move(old, exePath); throw; }
    }

    /// <summary>At start: removes the previous exe left by an update.</summary>
    public static void CleanupOld()
    {
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            foreach (var f in new[] { exe + ".old", Path.Combine(Path.GetDirectoryName(exe)!, "HortonSSH.exe.download") })
                if (File.Exists(f)) File.Delete(f);
        }
        catch { }
    }

    /// <summary>
    /// Opens a page of this project in the browser. The address comes from the GitHub answer: only our
    /// own github.com pages are opened, anything else falls back to the releases page.
    /// </summary>
    public static void OpenPage(string url)
    {
        if (!url.StartsWith("https://github.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase)) url = ReleasesPage;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
