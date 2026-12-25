using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace IrcClient.Core;

/// <summary>
/// Der Passwortspeicher des Systems: Anmeldeinformationsverwaltung unter Windows, Schlüsselbund (Secret Service) unter Linux.
/// Fehlt er, gibt es keinen Ersatz in einer Datei. Unter Linux kann das System nach dem Schlüsselbund-Passwort fragen, deshalb nie auf dem UI-Thread aufrufen.
/// </summary>
public static class PasswordVault
{
    private const string Prefix = "ModernIrcClient/";

    /// <exception cref="IOException">Der Speicher fehlt oder lehnt ab.</exception>
    public static void Save(string id, string label, string secret) => Guard(() =>
    {
        if (OperatingSystem.IsWindows()) Windows.Save(Prefix + id, secret);
        else Linux.Save(id, label, secret);
        return true;
    });

    /// <returns>null, wenn dazu nichts gespeichert ist.</returns>
    /// <exception cref="IOException">Der Speicher fehlt oder lehnt ab.</exception>
    public static string? Load(string id) => Guard(() => OperatingSystem.IsWindows() ? Windows.Load(Prefix + id) : Linux.Load(id));

    /// <exception cref="IOException">Der Speicher fehlt oder lehnt ab.</exception>
    public static void Delete(string id) => Guard(() =>
    {
        if (OperatingSystem.IsWindows()) Windows.Delete(Prefix + id);
        else Linux.Delete(id);
        return true;
    });

    private static T Guard<T>(Func<T> action)
    {
        try { return action(); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new IOException(Texts.T("Auf diesem System fehlt der Passwortspeicher. Unter Linux brauchst du libsecret und einen Schlüsselbund wie GNOME Keyring oder KWallet."), ex);
        }
        catch (Win32Exception ex) { throw new IOException(Texts.T("Der Passwortspeicher meldet: {0}", ex.Message), ex); }
    }

    private static class Windows
    {
        private const int Generic = 1, LocalMachine = 2, NotFound = 1168;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Credential
        {
            public int Flags;
            public int Type;
            public string TargetName;
            public string? Comment;
            public long LastWritten;
            public int BlobSize;
            public IntPtr Blob;
            public int Persist;
            public int AttributeCount;
            public IntPtr Attributes;
            public string? TargetAlias;
            public string? UserName;
        }

        public static void Save(string target, string secret)
        {
            var bytes = Encoding.UTF8.GetBytes(secret);
            var blob = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var credential = new Credential { Type = Generic, TargetName = target, BlobSize = bytes.Length, Blob = blob, Persist = LocalMachine, UserName = "Modern IRC Client" };
                if (!CredWriteW(ref credential, 0)) throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
            finally { Marshal.FreeHGlobal(blob); }
        }

        public static string? Load(string target)
        {
            if (!CredReadW(target, Generic, 0, out var pointer)) return Marshal.GetLastPInvokeError() is var code and not NotFound ? throw new Win32Exception(code) : null;
            try
            {
                var credential = Marshal.PtrToStructure<Credential>(pointer);
                var bytes = new byte[credential.BlobSize];
                if (bytes.Length > 0) Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
                return Encoding.UTF8.GetString(bytes);
            }
            finally { CredFree(pointer); }
        }

        public static void Delete(string target)
        {
            if (!CredDeleteW(target, Generic, 0) && Marshal.GetLastPInvokeError() is var code and not NotFound) throw new Win32Exception(code);
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredWriteW(ref Credential credential, int flags);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredReadW(string target, int type, int flags, out IntPtr credential);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredDeleteW(string target, int type, int flags);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);
    }

    private static class Linux
    {
        private const string Secret = "libsecret-1.so.0", Glib = "libglib-2.0.so.0";
        private static readonly Lazy<IntPtr> Schema = new(MakeSchema);

        public static void Save(string id, string label, string secret) => WithAttributes(id, attributes =>
        {
            secret_password_storev_sync(Schema.Value, attributes, "default", label, secret, IntPtr.Zero, out var error);
            Check(error);
            return true;
        });

        public static string? Load(string id) => WithAttributes(id, attributes =>
        {
            var pointer = secret_password_lookupv_sync(Schema.Value, attributes, IntPtr.Zero, out var error);
            Check(error);
            if (pointer == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUTF8(pointer); }
            finally { secret_password_free(pointer); }
        });

        public static void Delete(string id) => WithAttributes(id, attributes =>
        {
            secret_password_clearv_sync(Schema.Value, attributes, IntPtr.Zero, out var error); // Ohne Fehler false heißt nur, dass nichts da war.
            Check(error);
            return true;
        });

        // Die üblichen Aufrufe haben beliebig viele Argumente, das kann .NET nicht. Deshalb die Fassungen mit GHashTable.
        private static IntPtr MakeSchema()
        {
            var types = NewTable();
            g_hash_table_insert(types, Marshal.StringToCoTaskMemUTF8("id"), IntPtr.Zero); // 0 steht für Text. Das Schema lebt bis zum Programmende.
            return secret_schema_newv("de.modernircclient.Password", 0, types);
        }

        private static T WithAttributes<T>(string id, Func<IntPtr, T> action)
        {
            var (table, name, value) = (NewTable(), Marshal.StringToCoTaskMemUTF8("id"), Marshal.StringToCoTaskMemUTF8(id));
            try
            {
                g_hash_table_insert(table, name, value);
                return action(table);
            }
            finally
            {
                g_hash_table_unref(table);
                Marshal.FreeCoTaskMem(name);
                Marshal.FreeCoTaskMem(value);
            }
        }

        private static IntPtr NewTable()
        {
            var glib = NativeLibrary.Load(Glib);
            return g_hash_table_new(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
        }

        private static void Check(IntPtr error)
        {
            if (error == IntPtr.Zero) return;
            // GError: Bereich und Code (je 4 Bytes), dann der Text.
            var message = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8));
            g_error_free(error);
            throw new IOException(T("Der Schlüsselbund ist nicht erreichbar: {0}", message));
        }

        [DllImport(Secret)]
        private static extern IntPtr secret_schema_newv([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, IntPtr types);

        [DllImport(Secret)]
        private static extern int secret_password_storev_sync(IntPtr schema, IntPtr attributes, [MarshalAs(UnmanagedType.LPUTF8Str)] string collection,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string label, [MarshalAs(UnmanagedType.LPUTF8Str)] string password, IntPtr cancellable, out IntPtr error);

        [DllImport(Secret)]
        private static extern IntPtr secret_password_lookupv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);

        [DllImport(Secret)]
        private static extern int secret_password_clearv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);

        [DllImport(Secret)]
        private static extern void secret_password_free(IntPtr password);

        [DllImport(Glib)]
        private static extern IntPtr g_hash_table_new(IntPtr hash, IntPtr equal);

        [DllImport(Glib)]
        private static extern int g_hash_table_insert(IntPtr table, IntPtr key, IntPtr value);

        [DllImport(Glib)]
        private static extern void g_hash_table_unref(IntPtr table);

        [DllImport(Glib)]
        private static extern void g_error_free(IntPtr error);
    }
}
