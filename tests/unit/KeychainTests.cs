using Sinew.Packages;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 33: secrets in the OS keychain.</summary>
public sealed class KeychainTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-keychain-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeKeychain : IKeychain
    {
        public Dictionary<(string, string), string> Entries { get; } = [];

        public int Reads { get; private set; }

        public string Name => "test keychain";

        public string? Get(string service, string account)
        {
            Reads++;
            return Entries.TryGetValue((service, account), out string? value) ? value : null;
        }

        public void Set(string service, string account, string value) => Entries[(service, account)] = value;

        public bool Remove(string service, string account) => Entries.Remove((service, account));
    }

    [Fact]
    public void The_keychain_comes_after_the_environment_and_env_files()
    {
        File.WriteAllText(Path.Combine(_dir, ".env"), "FROM_FILE=file\n");
        var keychain = new FakeKeychain();
        string service = Keychain.ServiceFor(_dir);
        keychain.Set(service, "FROM_FILE", "keychain");
        keychain.Set(service, "API_KEY", "any");
        keychain.Set(service, "API_KEY@prod", "prod key");
        keychain.Set(service, "REAL", "keychain");

        var secrets = Secrets.Load([_dir], "prod", name => name == "REAL" ? "environment value" : null, keychain, service);

        Assert.Equal("file", secrets.Get("FROM_FILE"));
        Assert.Equal("prod key", secrets.Get("API_KEY"));
        Assert.Equal("environment value", secrets.Get("REAL"));
        Assert.Equal(Secrets.KeychainSource, secrets.SourceOf("API_KEY"));
        Assert.Null(secrets.Get("NOWHERE"));
        Assert.Null(secrets.SourceOf("NOWHERE"));

        var test = Secrets.Load([_dir], "test", _ => null, keychain, service);
        Assert.Equal("any", test.Get("API_KEY"));
    }

    [Fact]
    public void Each_name_is_read_from_the_keychain_once()
    {
        var keychain = new FakeKeychain();
        var secrets = Secrets.Load([_dir], null, _ => null, keychain, Keychain.ServiceFor(_dir));
        secrets.Get("A");
        secrets.Get("A");
        secrets.SourceOf("A");
        Assert.Equal(1, keychain.Reads);
    }

    [Fact]
    public void Entries_are_named_by_folder_name_and_environment()
    {
        Assert.Equal("sinew:" + Path.GetFullPath(_dir), Keychain.ServiceFor(_dir + Path.DirectorySeparatorChar));
        Assert.Equal("DB_URL", Keychain.AccountFor("DB_URL", null));
        Assert.Equal("DB_URL@prod", Keychain.AccountFor("DB_URL", "prod"));
    }

    [Fact]
    public void The_system_keychain_stores_reads_and_removes()
    {
        // The real store, where CI has one without prompts: the Windows Credential Manager.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        IKeychain keychain = new WindowsCredentials();
        string service = "sinew:test-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Null(keychain.Get(service, "TOKEN"));
            keychain.Set(service, "TOKEN", "zażółć ✓");
            Assert.Equal("zażółć ✓", keychain.Get(service, "TOKEN"));
            keychain.Set(service, "TOKEN", "second");
            Assert.Equal("second", keychain.Get(service, "TOKEN"));
        }
        finally
        {
            Assert.True(keychain.Remove(service, "TOKEN"));
            Assert.False(keychain.Remove(service, "TOKEN"));
            Assert.Null(keychain.Get(service, "TOKEN"));
        }
    }
}
