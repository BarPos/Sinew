using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Sinew.Packages;

/// <summary>
/// The operating system's store for passwords: the macOS Keychain, the Windows Credential Manager, or the Secret
/// Service on Linux (GNOME Keyring, KWallet) through <c>secret-tool</c>. Sinew keeps secrets there under the service
/// <c>sinew:&lt;project folder&gt;</c>, one entry per name (and per <c>--env</c>), so they never sit in a file.
/// </summary>
public interface IKeychain
{
    /// <summary>A short name for messages, such as "macOS Keychain".</summary>
    string Name { get; }

    /// <summary>The stored value, or null when there is none.</summary>
    string? Get(string service, string account);

    /// <summary>Stores <paramref name="value"/>, replacing an earlier one.</summary>
    void Set(string service, string account, string value);

    /// <summary>Removes the entry; returns false when there was none.</summary>
    bool Remove(string service, string account);
}

/// <summary>Picks the keychain of the system Sinew runs on.</summary>
public static class Keychain
{
    /// <summary>
    /// The system's keychain, or null where there is none, or when <c>SINEW_KEYCHAIN=off</c> turns it off (as tests
    /// and CI do, so a run never waits on a keychain prompt).
    /// </summary>
    public static IKeychain? Default { get; } = Create();

    /// <summary>The service name for the secrets of the project or solution in <paramref name="rootDirectory"/>.</summary>
    public static string ServiceFor(string rootDirectory)
        => "sinew:" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));

    /// <summary>The entry name of a secret: NAME, or NAME@env for one environment (<c>--env prod</c>).</summary>
    public static string AccountFor(string name, string? environment) => string.IsNullOrEmpty(environment) ? name : $"{name}@{environment}";

    private static IKeychain? Create()
    {
        if (string.Equals(System.Environment.GetEnvironmentVariable("SINEW_KEYCHAIN"), "off", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacKeychain();
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsCredentials();
        }

        return OperatingSystem.IsLinux() ? new SecretTool() : null;
    }
}

/// <summary>The macOS Keychain, through Security.framework.</summary>
internal sealed class MacKeychain : IKeychain
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int NotFound = -25300; // errSecItemNotFound

    public string Name => "macOS Keychain";

    public string? Get(string service, string account)
    {
        byte[] s = Encoding.UTF8.GetBytes(service), a = Encoding.UTF8.GetBytes(account);
        int status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out uint length, out IntPtr data, out IntPtr item);
        if (status == NotFound)
        {
            return null;
        }

        Check(status, "read");
        try
        {
            byte[] value = new byte[length];
            Marshal.Copy(data, value, 0, (int)length);
            return Encoding.UTF8.GetString(value);
        }
        finally
        {
            SecKeychainItemFreeContent(IntPtr.Zero, data);
            Release(item);
        }
    }

    public void Set(string service, string account, string value)
    {
        byte[] s = Encoding.UTF8.GetBytes(service), a = Encoding.UTF8.GetBytes(account), v = Encoding.UTF8.GetBytes(value);
        int status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out _, IntPtr.Zero, out IntPtr item);
        if (status == 0)
        {
            try
            {
                Check(SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)v.Length, v), "change");
            }
            finally
            {
                Release(item);
            }

            return;
        }

        if (status != NotFound)
        {
            Check(status, "read");
        }

        Check(SecKeychainAddGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, (uint)v.Length, v, out IntPtr added), "add");
        Release(added);
    }

    public bool Remove(string service, string account)
    {
        byte[] s = Encoding.UTF8.GetBytes(service), a = Encoding.UTF8.GetBytes(account);
        int status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out _, IntPtr.Zero, out IntPtr item);
        if (status == NotFound)
        {
            return false;
        }

        Check(status, "read");
        try
        {
            Check(SecKeychainItemDelete(item), "remove");
            return true;
        }
        finally
        {
            Release(item);
        }
    }

    private static void Check(int status, string what)
    {
        if (status != 0)
        {
            throw new IOException($"the macOS Keychain could not {what} the secret (OSStatus {status})");
        }
    }

    private static void Release(IntPtr item)
    {
        if (item != IntPtr.Zero)
        {
            CFRelease(item);
        }
    }

    [DllImport(Security)]
    private static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account, out uint passwordLength, out IntPtr passwordData, out IntPtr item);

    // The same call without asking for the password, to find the item only.
    [DllImport(Security, EntryPoint = "SecKeychainFindGenericPassword")]
    private static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account, out uint passwordLength, IntPtr passwordData, out IntPtr item);

    [DllImport(Security)]
    private static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account, uint passwordLength, byte[] password, out IntPtr item);

    [DllImport(Security)]
    private static extern int SecKeychainItemModifyAttributesAndData(IntPtr item, IntPtr attributes, uint length, byte[] data);

    [DllImport(Security)]
    private static extern int SecKeychainItemDelete(IntPtr item);

    [DllImport(Security)]
    private static extern int SecKeychainItemFreeContent(IntPtr attributes, IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr item);
}

/// <summary>The Windows Credential Manager (generic credentials named <c>service/account</c>).</summary>
internal sealed class WindowsCredentials : IKeychain
{
    private const int Generic = 1;
    private const int PersistLocalMachine = 2;
    private const int NotFound = 1168; // ERROR_NOT_FOUND

    // CREDENTIALW on 64-bit Windows: offsets of the fields Sinew reads and writes.
    private const int Size = 80, TypeOffset = 4, TargetOffset = 8, BlobSizeOffset = 32, BlobOffset = 40, PersistOffset = 48, UserOffset = 72;

    public string Name => "Windows Credential Manager";

    public string? Get(string service, string account)
    {
        if (!CredReadW(Target(service, account), Generic, 0, out IntPtr credential))
        {
            int error = Marshal.GetLastPInvokeError();
            return error == NotFound ? null : throw new IOException($"the Windows Credential Manager could not read the secret (error {error})");
        }

        try
        {
            int size = Marshal.ReadInt32(credential, BlobSizeOffset);
            IntPtr blob = Marshal.ReadIntPtr(credential, BlobOffset);
            byte[] value = new byte[size];
            if (size > 0)
            {
                Marshal.Copy(blob, value, 0, size);
            }

            return Encoding.UTF8.GetString(value);
        }
        finally
        {
            CredFree(credential);
        }
    }

    public void Set(string service, string account, string value)
    {
        byte[] blob = Encoding.UTF8.GetBytes(value);
        IntPtr credential = Marshal.AllocHGlobal(Size);
        IntPtr target = Marshal.StringToHGlobalUni(Target(service, account));
        IntPtr user = Marshal.StringToHGlobalUni(account);
        IntPtr data = Marshal.AllocHGlobal(Math.Max(blob.Length, 1));
        try
        {
            for (int i = 0; i < Size; i += 4)
            {
                Marshal.WriteInt32(credential, i, 0);
            }

            Marshal.Copy(blob, 0, data, blob.Length);
            Marshal.WriteInt32(credential, TypeOffset, Generic);
            Marshal.WriteIntPtr(credential, TargetOffset, target);
            Marshal.WriteInt32(credential, BlobSizeOffset, blob.Length);
            Marshal.WriteIntPtr(credential, BlobOffset, data);
            Marshal.WriteInt32(credential, PersistOffset, PersistLocalMachine);
            Marshal.WriteIntPtr(credential, UserOffset, user);
            if (!CredWriteW(credential, 0))
            {
                throw new IOException($"the Windows Credential Manager could not store the secret (error {Marshal.GetLastPInvokeError()})");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(user);
            Marshal.FreeHGlobal(target);
            Marshal.FreeHGlobal(credential);
        }
    }

    public bool Remove(string service, string account)
    {
        if (CredDeleteW(Target(service, account), Generic, 0))
        {
            return true;
        }

        int error = Marshal.GetLastPInvokeError();
        return error == NotFound ? false : throw new IOException($"the Windows Credential Manager could not remove the secret (error {error})");
    }

    private static string Target(string service, string account) => $"{service}/{account}";

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CredWriteW(IntPtr credential, int flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}

/// <summary>The Secret Service on Linux (GNOME Keyring, KWallet), through the <c>secret-tool</c> command of libsecret.</summary>
internal sealed class SecretTool : IKeychain
{
    public string Name => "Secret Service (secret-tool)";

    public string? Get(string service, string account)
    {
        var (code, output, error) = Run(null, "lookup", "service", service, "account", account);
        if (code == 0)
        {
            return output;
        }

        // secret-tool exits with 1 and says nothing when there is no such entry.
        return code == 1 && error.Trim().Length == 0 ? null : throw Failure("read", error);
    }

    public void Set(string service, string account, string value)
    {
        var (code, _, error) = Run(value, "store", "--label", $"Sinew {account} ({service[6..]})", "service", service, "account", account);
        if (code != 0)
        {
            throw Failure("store", error);
        }
    }

    public bool Remove(string service, string account)
    {
        if (Get(service, account) is null)
        {
            return false;
        }

        var (code, _, error) = Run(null, "clear", "service", service, "account", account);
        return code == 0 ? true : throw Failure("remove", error);
    }

    private static IOException Failure(string what, string error)
        => new($"secret-tool could not {what} the secret{(error.Trim().Length > 0 ? ": " + error.Trim() : "")}");

    private static (int Code, string Output, string Error) Run(string? input, params string[] arguments)
    {
        var start = new ProcessStartInfo("secret-tool")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new IOException("could not start secret-tool");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new IOException("secrets in the keychain need secret-tool on Linux: install libsecret-tools (Debian, Ubuntu) or libsecret (Fedora, Arch)");
        }

        using (process)
        {
            // The value goes through standard input, never the command line, where other users could see it.
            if (input is not null)
            {
                process.StandardInput.Write(input);
            }

            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
            {
                process.Kill();
                throw new IOException("secret-tool did not answer within 30 seconds (is the keyring locked?)");
            }

            return (process.ExitCode, output.Result, error.Result);
        }
    }
}
