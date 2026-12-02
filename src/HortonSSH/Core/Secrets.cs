using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace HortonSSH.Services;

/// <summary>
/// Saved passwords, kept by the operating system:
/// Windows: DPAPI (only the same Windows user can decrypt; the blob is stored in sessions.json).
/// Linux: the Secret Service (GNOME Keyring / KWallet) through libsecret.
/// macOS: the login Keychain.
/// On Linux and macOS sessions.json only holds a reference ("keyring:&lt;id&gt;"), the password is in the store.
/// No store available: nothing is saved and the password is asked at every login.
/// </summary>
public static class Secrets
{
    // Extra entropy so other programs using DPAPI for the same user can't trivially reuse our blobs.
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SshDeck.v1"); // must never change, or saved passwords cannot be read

    const string RefPrefix = "keyring:";
    const string Service = "Horton SSH";

    static bool? _canSave;

    /// <summary>Passwords can be saved on this computer (checked once).</summary>
    /// <summary>Name of the password store, as the user knows it (shown next to "Remember").</summary>
    public static string StoreName =>
        Loc.T(OperatingSystem.IsWindows() ? "Store_Windows" : OperatingSystem.IsMacOS() ? "Store_Mac" : "Store_Linux");

    public static bool CanSave => _canSave ??=
        OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && LinuxKeyring.Available()) || (OperatingSystem.IsMacOS() && MacKeychain.Available());

    public static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(data);
            }
            if (!CanSave) return null;
            var id = Guid.NewGuid().ToString("N");
            bool ok = OperatingSystem.IsLinux() ? LinuxKeyring.Store(id, plain)
                    : OperatingSystem.IsMacOS() && MacKeychain.Store(id, plain);
            return ok ? RefPrefix + id : null;
        }
        catch { return null; }
    }

    public static string? Unprotect(string? blob)
    {
        if (string.IsNullOrEmpty(blob)) return null;
        try
        {
            if (blob.StartsWith(RefPrefix))
            {
                var id = blob[RefPrefix.Length..];
                return OperatingSystem.IsLinux() ? LinuxKeyring.Lookup(id)
                     : OperatingSystem.IsMacOS() ? MacKeychain.Lookup(id)
                     : null;
            }
            if (!OperatingSystem.IsWindows()) return null; // a Windows (DPAPI) blob from an imported file
            var data = ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch
        {
            return null; // e.g. file copied from another user/PC
        }
    }

    /// <summary>The value is a reference to an entry in the system store (Linux / macOS), not the secret itself.</summary>
    public static bool IsStoreRef(string? blob) => blob != null && blob.StartsWith(RefPrefix);

    /// <summary>Removes a password from the store (Linux / macOS). DPAPI blobs need nothing.</summary>
    public static void Forget(string? blob)
    {
        if (string.IsNullOrEmpty(blob) || !blob.StartsWith(RefPrefix)) return;
        var id = blob[RefPrefix.Length..];
        try
        {
            if (OperatingSystem.IsLinux()) LinuxKeyring.Clear(id);
            else if (OperatingSystem.IsMacOS()) MacKeychain.Delete(id);
        }
        catch { }
    }

    // ================= Linux: libsecret (Secret Service: GNOME Keyring, KWallet) =================

    static class LinuxKeyring
    {
        const string LibSecret = "libsecret-1.so.0";
        const string LibGlib = "libglib-2.0.so.0";

        [DllImport(LibSecret)] static extern int secret_password_storev_sync(IntPtr schema, IntPtr attributes, IntPtr collection, string label, string password, IntPtr cancellable, out IntPtr error);
        [DllImport(LibSecret)] static extern IntPtr secret_password_lookupv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);
        [DllImport(LibSecret)] static extern int secret_password_clearv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);
        [DllImport(LibSecret)] static extern void secret_password_free(IntPtr password);
        [DllImport(LibGlib)] static extern IntPtr g_hash_table_new(IntPtr hashFunc, IntPtr equalFunc);
        [DllImport(LibGlib)] static extern int g_hash_table_insert(IntPtr table, IntPtr key, IntPtr value);
        [DllImport(LibGlib)] static extern void g_hash_table_unref(IntPtr table);
        [DllImport(LibGlib)] static extern void g_error_free(IntPtr error);

        static IntPtr _schema, _strHash, _strEqual;

        /// <summary>
        /// SecretSchema (64-bit layout): name, flags, 32 × {name, type}, reserved int, 7 reserved pointers.
        /// One string attribute: "id". Kept for the whole run.
        /// </summary>
        static IntPtr Schema()
        {
            if (_schema != IntPtr.Zero) return _schema;
            const int size = 8 + 8 + 32 * 16 + 8 + 7 * 8;
            var p = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteIntPtr(p, 0, Marshal.StringToCoTaskMemUTF8("hu.horton100.HortonSSH"));
            Marshal.WriteInt32(p, 8, 0);                                          // SECRET_SCHEMA_NONE
            Marshal.WriteIntPtr(p, 16, Marshal.StringToCoTaskMemUTF8("id"));      // attributes[0].name
            Marshal.WriteInt32(p, 24, 0);                                         // SECRET_SCHEMA_ATTRIBUTE_STRING
            _schema = p;
            return p;
        }

        static IntPtr Attributes(string id, List<IntPtr> keep)
        {
            if (_strHash == IntPtr.Zero)
            {
                var glib = NativeLibrary.Load(LibGlib);
                _strHash = NativeLibrary.GetExport(glib, "g_str_hash");
                _strEqual = NativeLibrary.GetExport(glib, "g_str_equal");
            }
            var t = g_hash_table_new(_strHash, _strEqual);
            var k = Marshal.StringToCoTaskMemUTF8("id");
            var v = Marshal.StringToCoTaskMemUTF8(id);
            keep.Add(k);
            keep.Add(v);
            g_hash_table_insert(t, k, v);
            return t;
        }

        static T With<T>(string id, Func<IntPtr, IntPtr, T> call)
        {
            var keep = new List<IntPtr>();
            var attrs = Attributes(id, keep);
            try { return call(Schema(), attrs); }
            finally
            {
                g_hash_table_unref(attrs);
                foreach (var p in keep) Marshal.FreeCoTaskMem(p);
            }
        }

        /// <summary>libsecret is installed and a Secret Service answers (a lookup without error).</summary>
        public static bool Available()
        {
            try
            {
                if (!NativeLibrary.TryLoad(LibSecret, out _) || !NativeLibrary.TryLoad(LibGlib, out _)) return false;
                return With("probe", (schema, attrs) =>
                {
                    var r = secret_password_lookupv_sync(schema, attrs, IntPtr.Zero, out var err);
                    if (r != IntPtr.Zero) secret_password_free(r);
                    if (err != IntPtr.Zero) { g_error_free(err); return false; }
                    return true;
                });
            }
            catch { return false; }
        }

        public static bool Store(string id, string password) => With(id, (schema, attrs) =>
        {
            var ok = secret_password_storev_sync(schema, attrs, IntPtr.Zero, $"{Service} ({id[..8]})", password, IntPtr.Zero, out var err);
            if (err != IntPtr.Zero) { g_error_free(err); return false; }
            return ok != 0;
        });

        public static string? Lookup(string id) => With(id, (schema, attrs) =>
        {
            var r = secret_password_lookupv_sync(schema, attrs, IntPtr.Zero, out var err);
            if (err != IntPtr.Zero) g_error_free(err);
            if (r == IntPtr.Zero) return null;
            var s = Marshal.PtrToStringUTF8(r);
            secret_password_free(r);
            return s;
        });

        public static void Clear(string id) => With(id, (schema, attrs) =>
        {
            secret_password_clearv_sync(schema, attrs, IntPtr.Zero, out var err);
            if (err != IntPtr.Zero) g_error_free(err);
            return 0;
        });
    }

    // ================= macOS: login Keychain =================

    static class MacKeychain
    {
        const string Security = "/System/Library/Frameworks/Security.framework/Security";
        const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        const int ErrSecSuccess = 0;

        [DllImport(Security)]
        static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
            uint passwordLength, byte[] password, IntPtr itemRef);

        [DllImport(Security)]
        static extern int SecKeychainFindGenericPassword(IntPtr keychainOrArray, uint serviceLength, byte[] service, uint accountLength, byte[] account,
            out uint passwordLength, out IntPtr passwordData, out IntPtr itemRef);

        [DllImport(Security)] static extern int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);
        [DllImport(Security)] static extern int SecKeychainItemDelete(IntPtr itemRef);
        [DllImport(CoreFoundation)] static extern void CFRelease(IntPtr cf);

        static readonly byte[] ServiceBytes = Encoding.UTF8.GetBytes(Service);

        public static bool Available() => File.Exists(Security);

        public static bool Store(string id, string password)
        {
            var acc = Encoding.UTF8.GetBytes(id);
            var pw = Encoding.UTF8.GetBytes(password);
            return SecKeychainAddGenericPassword(IntPtr.Zero, (uint)ServiceBytes.Length, ServiceBytes, (uint)acc.Length, acc, (uint)pw.Length, pw, IntPtr.Zero) == ErrSecSuccess;
        }

        public static string? Lookup(string id)
        {
            var acc = Encoding.UTF8.GetBytes(id);
            if (SecKeychainFindGenericPassword(IntPtr.Zero, (uint)ServiceBytes.Length, ServiceBytes, (uint)acc.Length, acc,
                    out var len, out var data, out var item) != ErrSecSuccess) return null;
            try
            {
                var bytes = new byte[len];
                Marshal.Copy(data, bytes, 0, (int)len);
                return Encoding.UTF8.GetString(bytes);
            }
            finally
            {
                SecKeychainItemFreeContent(IntPtr.Zero, data);
                if (item != IntPtr.Zero) CFRelease(item);
            }
        }

        public static void Delete(string id)
        {
            var acc = Encoding.UTF8.GetBytes(id);
            if (SecKeychainFindGenericPassword(IntPtr.Zero, (uint)ServiceBytes.Length, ServiceBytes, (uint)acc.Length, acc,
                    out _, out var data, out var item) != ErrSecSuccess) return;
            SecKeychainItemFreeContent(IntPtr.Zero, data);
            if (item != IntPtr.Zero)
            {
                SecKeychainItemDelete(item);
                CFRelease(item);
            }
        }
    }
}
