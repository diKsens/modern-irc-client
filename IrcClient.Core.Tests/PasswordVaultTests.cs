namespace IrcClient.Core.Tests;

public class PasswordVaultTests
{
    /// <summary>Unter Linux nur, wenn ein Schlüsselbund läuft, siehe README.</summary>
    private static bool HasVault => OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("IRC_TEST_KEYRING") == "1";

    [Fact]
    public void Passwords_are_saved_replaced_and_deleted()
    {
        if (!HasVault) return;
        var (id, other) = ($"test-{Guid.NewGuid():N}", $"test-{Guid.NewGuid():N}");
        var saved = new SavedPasswords("irc.test", false, "gehe\"im äö€😀", "");
        try
        {
            Assert.Null(PasswordVault.Load(id));
            Assert.Throws<IOException>(() => SavedPasswords.Load(id));
            saved.Save(id);
            (saved with { Account = "anders" }).Save(other);
            Assert.Equal(saved, SavedPasswords.Load(id));
            saved = saved with { Server = "neu" };
            saved.Save(id);
            Assert.Equal(saved, SavedPasswords.Load(id));
            PasswordVault.Delete(id);
            Assert.Null(PasswordVault.Load(id));
            PasswordVault.Delete(id); // Schon weg ist kein Fehler.
            Assert.Equal("anders", SavedPasswords.Load(other).Account);
        }
        finally
        {
            PasswordVault.Delete(id);
            PasswordVault.Delete(other);
        }
    }

    [Theory]
    [InlineData("irc.test", true, false, true)]
    [InlineData("IRC.test", true, false, true)]
    [InlineData("irc.fremd", true, false, false)]
    [InlineData("irc.test", false, false, false)]
    [InlineData("irc.test", false, true, true)]
    public void Saved_passwords_stay_with_their_server(string host, bool useTls, bool allowsPlain, bool works) =>
        Assert.Equal(works, new SavedPasswords("irc.test", allowsPlain, "geheim", "").Refuse(host, useTls) is null);
}
