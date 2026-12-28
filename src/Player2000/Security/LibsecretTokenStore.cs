using System.Runtime.InteropServices;
using Player2000.Music;

namespace Player2000.Security;

/// <summary>Stores the login in the desktop keyring (GNOME Keyring, KWallet) through libsecret.</summary>
public sealed partial class LibsecretTokenStore(string account = "spotify") : ITokenStore
{
    private const string Secret = "libsecret-1.so.0";
    private const string GLib = "libglib-2.0.so.0";

    public string? Load() => WithAttributes(attributes =>
    {
        var value = secret_password_lookupv_sync(0, attributes, 0, out var error);
        ThrowIfFailed(error);
        if (value == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(value);
        }
        finally
        {
            secret_password_free(value);
        }
    });

    public void Save(string token) => WithAttributes(attributes =>
    {
        secret_password_storev_sync(0, attributes, "default", "Player 2000: Spotify login", token, 0, out var error);
        ThrowIfFailed(error);
        return true;
    });

    public void Clear() => WithAttributes(attributes =>
    {
        secret_password_clearv_sync(0, attributes, 0, out var error);
        ThrowIfFailed(error);
        return true;
    });

    private T WithAttributes<T>(Func<nint, T> action)
    {
        var strings = new List<nint>();
        nint table = 0;
        try
        {
            var glib = NativeLibrary.Load(GLib);
            table = g_hash_table_new(
                NativeLibrary.GetExport(glib, "g_str_hash"),
                NativeLibrary.GetExport(glib, "g_str_equal"));
            Insert("application", "player-2000");
            Insert("account", account);
            return action(table);
        }
        catch (DllNotFoundException e)
        {
            throw new PlayerException("The system keyring is not available", e);
        }
        finally
        {
            if (table != 0)
            {
                g_hash_table_unref(table);
            }

            strings.ForEach(Marshal.FreeCoTaskMem);
        }

        void Insert(string key, string value)
        {
            var keyPointer = Marshal.StringToCoTaskMemUTF8(key);
            var valuePointer = Marshal.StringToCoTaskMemUTF8(value);
            strings.AddRange([keyPointer, valuePointer]);
            g_hash_table_insert(table, keyPointer, valuePointer);
        }
    }

    private static void ThrowIfFailed(nint error)
    {
        if (error == 0)
        {
            return;
        }

        // GError is { guint32 domain; gint code; gchar* message; }
        var message = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8));
        g_error_free(error);
        throw new PlayerException($"The system keyring refused: {message}");
    }

    [LibraryImport(Secret, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int secret_password_storev_sync(
        nint schema, nint attributes, string collection, string label, string password, nint cancellable, out nint error);

    [LibraryImport(Secret)]
    private static partial nint secret_password_lookupv_sync(nint schema, nint attributes, nint cancellable, out nint error);

    [LibraryImport(Secret)]
    private static partial int secret_password_clearv_sync(nint schema, nint attributes, nint cancellable, out nint error);

    [LibraryImport(Secret)]
    private static partial void secret_password_free(nint password);

    [LibraryImport(GLib)]
    private static partial nint g_hash_table_new(nint hash, nint equal);

    [LibraryImport(GLib)]
    private static partial int g_hash_table_insert(nint table, nint key, nint value);

    [LibraryImport(GLib)]
    private static partial void g_hash_table_unref(nint table);

    [LibraryImport(GLib)]
    private static partial void g_error_free(nint error);
}
