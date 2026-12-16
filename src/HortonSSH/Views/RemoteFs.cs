using System.IO;
using HortonSSH.Terminal;
using Renci.SshNet;

namespace HortonSSH.Views;

/// <summary>
/// The remote side of the file panel: SFTP (terminal tabs, VNC tabs with an SSH connection) or the
/// VNC server's own file transfer (TightVNC 2.x). Paths use "/" and start with "/". All calls block:
/// call them from a background thread.
/// </summary>
public interface IRemoteFs : IDisposable
{
    bool IsConnected { get; }
    /// <summary>False for a VNC server's own file transfer: files go over the network as they are.</summary>
    bool IsEncrypted { get; }
    /// <summary>Where the panel opens.</summary>
    string Home { get; }
    /// <summary>The connection was lost (message for the user). May come on any thread.</summary>
    event Action<string>? Error;

    List<RemoteItem> List(string path);
    bool Exists(string path);
    void CreateDirectory(string path);
    void DeleteFile(string path);
    /// <summary>An empty folder.</summary>
    void DeleteDirectory(string path);
    void Rename(string from, string to);
    /// <summary>Writes the whole stream to the remote file (replacing it). Throws if the stream throws (cancel).</summary>
    void Upload(Stream source, string remote, Action<ulong> progress);
    void Download(string remote, Stream target, Action<ulong> progress);
    /// <summary>The desktop folder(s) files dropped on a VNC picture go to (none, one or one per user).</summary>
    List<string> DesktopFolders();
    /// <summary>Unix permissions can be changed (SFTP; not over a VNC server's own file transfer).</summary>
    bool CanChmod { get; }
    /// <summary>
    /// Read / write / execute for owner, group and others: the 9 low bits of <paramref name="mode"/> (0755 = 493).
    /// The special bits (setuid, setgid, sticky) of the file stay as they are.
    /// </summary>
    void Chmod(string path, int mode);
}

/// <summary>SFTP over an SSH route (jump hosts included).</summary>
public sealed class SftpFs : IRemoteFs
{
    readonly SftpClient _sftp;
    readonly SshRoute _route;

    public SftpFs(SftpClient sftp, SshRoute route)
    {
        _sftp = sftp;
        _route = route;
        Home = sftp.WorkingDirectory;
        route.Error += msg => Error?.Invoke(msg ?? "");
    }

    public bool IsConnected => _sftp.IsConnected;
    public bool IsEncrypted => true;
    public string Home { get; }
    public event Action<string>? Error;

    public List<RemoteItem> List(string path) =>
        _sftp.ListDirectory(path).Where(f => f.Name != "." && f.Name != "..").Select(RemoteItem.From).ToList();

    public bool Exists(string path) => _sftp.Exists(path);
    public void CreateDirectory(string path) => _sftp.CreateDirectory(path);
    public void DeleteFile(string path) => _sftp.DeleteFile(path);
    public void DeleteDirectory(string path) => _sftp.DeleteDirectory(path);
    public void Rename(string from, string to) => _sftp.RenameFile(from, to);
    public void Upload(Stream source, string remote, Action<ulong> progress) => _sftp.UploadFile(source, remote, true, progress);
    public void Download(string remote, Stream target, Action<ulong> progress) => _sftp.DownloadFile(remote, target, progress);

    public bool CanChmod => true;

    public void Chmod(string path, int mode)
    {
        var a = _sftp.GetAttributes(path);
        int special = (a.IsUIDBitSet ? 4 : 0) | (a.IsGroupIDBitSet ? 2 : 0) | (a.IsStickyBitSet ? 1 : 0);
        // SSH.NET takes the mode as decimal digits of the octal value (e.g. 2755)
        int digits = special * 1000 + ((mode >> 6) & 7) * 100 + ((mode >> 3) & 7) * 10 + (mode & 7);
        a.SetPermissions((short)digits);
        _sftp.SetAttributes(path, a);
    }

    public List<string> DesktopFolders()
    {
        // ~/Desktop, or its Hungarian name on a Hungarian desktop; otherwise the home folder itself
        foreach (var name in new[] { "Desktop", "Asztal" })
        {
            var p = Home.TrimEnd('/') + "/" + name;
            if (_sftp.Exists(p)) return new() { p };
        }
        return new() { Home };
    }

    public void Dispose()
    {
        try { _sftp.Dispose(); } catch { }
        try { _route.Dispose(); } catch { }
    }
}
