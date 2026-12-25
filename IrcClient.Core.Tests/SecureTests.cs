using System.Security.Cryptography;

namespace IrcClient.Core.Tests;

public class SecureTests
{
    /// <summary>Zwei Sitzungen, die über einen gedachten Server verbunden sind.</summary>
    private sealed class Peer
    {
        public readonly IrcSession Session;
        public readonly List<string> Sent = [];
        public Peer? Other;
        public bool IsCut;

        public Peer(string nick, SecureIdentity? identity = null)
        {
            Session = new(new IrcSessionOptions("irc.test", 6697, true, nick)) { LookupWait = TimeSpan.FromMilliseconds(300), Identity = identity ?? SecureIdentity.Load(null) };
            Session.Outgoing = async line =>
            {
                Sent.Add(line);
                if (Other is { } other && !IsCut && line.Split(' ') is [_, var target, ..] && target == other.Session.Nick) await other.Receive($":{Session.Nick}!u@h {line}");
            };
        }

        public Conversation Query => Session.Conversations.Single(c => c.Kind == ConversationKind.Query);

        public Task Receive(string line) => Session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private static async Task<(Peer Anna, Peer Bob)> Connected(SecureIdentity? annaKey = null, SecureIdentity? bobKey = null)
    {
        var (anna, bob) = (new Peer("anna", annaKey), new Peer("bob", bobKey));
        (anna.Other, bob.Other) = (bob, anna);
        await anna.Receive(":irc.test 001 anna :Willkommen");
        await bob.Receive(":irc.test 001 bob :Willkommen");
        anna.Session.OpenQuery("bob");
        return (anna, bob);
    }

    private static async Task<(Peer Anna, Peer Bob)> Secured(SecureIdentity? annaKey = null, SecureIdentity? bobKey = null)
    {
        var (anna, bob) = await Connected(annaKey, bobKey);
        await anna.Session.StartEncryptionAsync(anna.Query);
        await bob.Session.AcceptEncryptionAsync(bob.Query);
        Assert.Equal((EncryptionState.On, EncryptionState.On), (anna.Query.Encryption, bob.Query.Encryption));
        anna.Sent.Clear();
        bob.Sent.Clear();
        return (anna, bob);
    }

    [Fact]
    public async Task Both_sides_have_to_agree_before_anything_is_encrypted()
    {
        var (anna, bob) = await Connected();
        var offers = 0;
        bob.Session.SecureOffered += _ => offers++;
        await anna.Session.StartEncryptionAsync(anna.Query);

        Assert.StartsWith("PRIVMSG bob :\x01VERSION", anna.Sent[0]); // Erst fragen, dann anbieten.
        Assert.Equal((EncryptionState.Offered, EncryptionState.Incoming, 1), (anna.Query.Encryption, bob.Query.Encryption, offers));
        Assert.False(await anna.Session.ExecuteAsync(anna.Query, "zu früh"));
        Assert.DoesNotContain(anna.Sent, l => l.Contains("zu früh"));
        Assert.True(await bob.Session.ExecuteAsync(bob.Query, "Moment")); // Bob hat noch nichts eingeschaltet.

        await bob.Session.AcceptEncryptionAsync(bob.Query);
        Assert.Equal((EncryptionState.On, EncryptionState.On), (anna.Query.Encryption, bob.Query.Encryption));
    }

    [Fact]
    public async Task Messages_arrive_readable_but_travel_encrypted()
    {
        var (anna, bob) = await Secured();
        var text = string.Join(' ', Enumerable.Repeat("Grüße aus Köln 👍", 40));
        Assert.True(await anna.Session.ExecuteAsync(anna.Query, text));
        Assert.True(await bob.Session.ExecuteAsync(bob.Query, "/me winkt"));

        Assert.Equal(text, string.Join(' ', bob.Query.Lines.Where(l => l.Kind == LineKind.Message).Select(l => l.Text.Trim())));
        Assert.Equal(("winkt", true, LineKind.Action), (anna.Query.Lines[^1].Text, anna.Query.Lines[^1].IsEncrypted, anna.Query.Lines[^1].Kind));
        Assert.True(anna.Sent.Count > 1);
        Assert.All(anna.Sent.Concat(bob.Sent), l => Assert.Matches("^PRIVMSG (anna|bob) :\u0001E2E DATA [A-Za-z0-9+/=]+\x01$", l));
        Assert.All(anna.Sent, l => Assert.True(l.Length + ":anna!u@h ".Length <= 510));
    }

    [Fact]
    public async Task Classic_clients_only_get_the_version_request()
    {
        var anna = new Peer("anna");
        await anna.Receive(":irc.test 001 anna :Willkommen");
        var query = anna.Session.OpenQuery("max");
        anna.Sent.Clear();
        var start = anna.Session.StartEncryptionAsync(query);
        await anna.Receive(":max!m@h NOTICE anna :\x01VERSION mIRC v7.81\x01");
        await start;
        Assert.Equal(["PRIVMSG max :\x01VERSION\x01"], anna.Sent);
        Assert.Equal(EncryptionState.Off, query.Encryption);
        Assert.True(await anna.Session.ExecuteAsync(query, "Dann eben so"));
    }

    [Fact]
    public async Task Nothing_leaks_after_the_encryption_ended()
    {
        var (anna, bob) = await Secured();
        await anna.Session.ExecuteAsync(anna.Query, "geheim");
        await bob.Session.StopEncryptionAsync(bob.Query);
        Assert.Equal((EncryptionState.Ended, EncryptionState.Off), (anna.Query.Encryption, bob.Query.Encryption));

        anna.Sent.Clear();
        var secret = anna.Query.Lines.Single(l => l.Text == "geheim");
        Assert.False(await anna.Session.ExecuteAsync(anna.Query, "noch geheim"));
        Assert.False(await anna.Session.ExecuteAsync(anna.Session.Status, "/msg bob noch geheim") && anna.Sent.Count > 0);
        Assert.False(await anna.Session.ExecuteAsync(anna.Query, "/notice bob noch geheim"));
        await anna.Session.ReactAsync(anna.Query, secret, "👍");
        Assert.Empty(anna.Sent);

        // Auch nach der ausdrücklichen Rückkehr darf kein Zitat das Verschlüsselte verraten.
        await anna.Session.StopEncryptionAsync(anna.Query);
        await anna.Session.ReactAsync(anna.Query, secret, "👍");
        Assert.False(anna.Query.MayQuote(secret));
        Assert.Empty(anna.Sent);
        Assert.True(await anna.Session.ExecuteAsync(anna.Query, "offen"));
        Assert.Equal(["PRIVMSG bob :offen"], anna.Sent);
    }

    [Fact]
    public async Task Reactions_stay_encrypted()
    {
        var (anna, bob) = await Secured();
        await anna.Session.ExecuteAsync(anna.Query, "geheim");
        await bob.Session.ReactAsync(bob.Query, bob.Query.Lines[^1], "👍");
        Assert.Equal("👍", Assert.Single(anna.Query.Lines[^1].Reactions).Emoji);
        Assert.StartsWith("PRIVMSG anna :\u0001E2E DATA ", Assert.Single(bob.Sent));
    }

    [Fact]
    public async Task Refusing_a_new_offer_never_opens_a_protected_chat()
    {
        var (anna, bob) = await Secured();
        await bob.Session.StopEncryptionAsync(bob.Query);
        await bob.Session.StartEncryptionAsync(bob.Query);
        Assert.Equal(EncryptionState.Incoming, anna.Query.Encryption);
        await anna.Session.StopEncryptionAsync(anna.Query);
        Assert.Equal(EncryptionState.Ended, anna.Query.Encryption);
        anna.Sent.Clear();
        Assert.False(await anna.Session.ExecuteAsync(anna.Query, "geheim"));
        Assert.Empty(anna.Sent);
        await anna.Session.StopEncryptionAsync(anna.Query); // Jetzt ausdrücklich unverschlüsselt.
        Assert.True(await anna.Session.ExecuteAsync(anna.Query, "offen"));
    }

    [Fact]
    public async Task Offers_can_not_be_passed_on_under_another_name()
    {
        // mallory reicht alles zwischen anna und bob weiter, beide sehen nur mallory.
        var (anna, bob) = (new Peer("anna"), new Peer("bob"));
        Func<string, Task> Through(Peer to) => line => to.Receive($":mallory!m@h {line.Replace(" mallory ", $" {to.Session.Nick} ")}");
        anna.Session.Outgoing = line => line.Contains("VERSION") ? anna.Receive(":mallory!m@h NOTICE anna :\x01VERSION Modern IRC Client\x01") : Through(bob)(line);
        bob.Session.Outgoing = Through(anna);
        await anna.Receive(":irc.test 001 anna :Willkommen");
        await bob.Receive(":irc.test 001 bob :Willkommen");
        await anna.Session.StartEncryptionAsync(anna.Session.OpenQuery("mallory"));
        await bob.Session.AcceptEncryptionAsync(bob.Query);
        Assert.Equal((EncryptionState.Ended, EncryptionState.Ended), (anna.Query.Encryption, bob.Query.Encryption));
    }

    [Fact]
    public async Task Plain_notices_and_reactions_do_not_pass_as_encrypted()
    {
        var (anna, _) = await Secured();
        await anna.Receive(":bob!u@h NOTICE anna :bin ich das?");
        Assert.Contains("unverschlüsselt", anna.Query.Lines[^2].Text);
        await anna.Session.ExecuteAsync(anna.Query, "geheim");
        await anna.Receive(":bob!u@h NOTICE anna :\x01REACTION * +👍 anna \"geheim\"\x01");
        Assert.Empty(anna.Query.Lines.Single(l => l.Text == "geheim").Reactions);
    }

    [Fact]
    public async Task Changed_replayed_or_lost_messages_end_the_encryption()
    {
        foreach (var attack in new Func<string, string?>[] { l => l, l => l.Replace("DATA ", "DATA AAAA"), l => null })
        {
            var (anna, bob) = await Secured();
            await anna.Session.ExecuteAsync(anna.Query, "eins");
            if (attack(anna.Sent[^1]) is { } line) await bob.Receive($":anna!u@h {line}");
            else
            {
                anna.IsCut = true;
                await anna.Session.ExecuteAsync(anna.Query, "verloren");
                anna.IsCut = false;
                await anna.Session.ExecuteAsync(anna.Query, "danach");
            }
            Assert.Equal((EncryptionState.Ended, EncryptionState.Ended), (anna.Query.Encryption, bob.Query.Encryption));
            Assert.Equal(["eins"], bob.Query.Lines.Where(l => l.Kind == LineKind.Message).Select(l => l.Text));
        }
    }

    [Fact]
    public async Task Plain_messages_in_an_encrypted_chat_are_marked()
    {
        var (anna, _) = await Secured();
        await anna.Receive(":bob!u@h PRIVMSG anna :bin ich das?");
        Assert.Contains("unverschlüsselt", anna.Query.Lines[^2].Text);
        Assert.False(anna.Query.Lines[^1].IsEncrypted);
    }

    [Fact]
    public async Task Safety_numbers_match_and_trust_is_remembered()
    {
        var (annaKey, bobKey) = (SecureIdentity.Load(null), SecureIdentity.Load(null));
        var (anna, bob) = await Secured(annaKey, bobKey);
        Assert.Matches("^([0-9]{5} ){11}[0-9]{5}$", anna.Session.SafetyNumber(anna.Query));
        Assert.Equal(anna.Session.SafetyNumber(anna.Query), bob.Session.SafetyNumber(bob.Query));
        Assert.Equal(KeyTrust.Unverified, anna.Query.Trust);
        anna.Session.TrustKey(anna.Query, isVerified: true);

        (anna, bob) = await Secured(annaKey, bobKey);
        Assert.Equal((KeyTrust.Verified, KeyTrust.Unverified), (anna.Query.Trust, bob.Query.Trust));

        // Jemand anders unter demselben Nick.
        (anna, _) = await Secured(annaKey);
        Assert.Equal(KeyTrust.Changed, anna.Query.Trust);
        Assert.False(await anna.Session.ExecuteAsync(anna.Query, "geheim"));
        Assert.Empty(anna.Sent);
        anna.Session.TrustKey(anna.Query, isVerified: false);
        Assert.True(await anna.Session.ExecuteAsync(anna.Query, "geheim"));
    }

    [Fact]
    public async Task A_verified_key_does_not_vouch_for_another_nick()
    {
        var annaKey = SecureIdentity.Load(null);
        await Secured(annaKey); // Ein anderer Schlüssel ist als bob bekannt.
        var (anna, bob) = (new Peer("anna", annaKey), new Peer("eve"));
        (anna.Other, bob.Other) = (bob, anna);
        await anna.Receive(":irc.test 001 anna :Willkommen");
        await bob.Receive(":irc.test 001 eve :Willkommen");
        await anna.Session.StartEncryptionAsync(anna.Session.OpenQuery("eve"));
        await bob.Session.AcceptEncryptionAsync(bob.Query);
        anna.Session.TrustKey(anna.Query, isVerified: true);
        Assert.Equal(KeyTrust.Verified, anna.Query.Trust);

        await anna.Receive(":eve!u@h NICK bob");
        Assert.Equal((EncryptionState.On, KeyTrust.Changed), (anna.Query.Encryption, anna.Query.Trust));
    }

    [Fact]
    public async Task Offers_at_the_same_time_lead_to_one_connection()
    {
        var (anna, bob) = await Connected();
        await anna.Receive(":bob!u@h NOTICE anna :\x01VERSION Modern IRC Client\x01");
        await bob.Receive(":anna!u@h NOTICE bob :\x01VERSION Modern IRC Client\x01");
        bob.Session.OpenQuery("anna");
        (anna.IsCut, bob.IsCut) = (true, true);
        await anna.Session.StartEncryptionAsync(anna.Query);
        await bob.Session.StartEncryptionAsync(bob.Query);
        (anna.IsCut, bob.IsCut) = (false, false);
        await anna.Receive($":bob!u@h {bob.Sent[^1]}");
        await bob.Receive($":anna!u@h {anna.Sent[^1]}");
        Assert.Equal((EncryptionState.On, EncryptionState.On), (anna.Query.Encryption, bob.Query.Encryption));
        await bob.Session.ExecuteAsync(bob.Query, "klappt");
        Assert.Equal("klappt", anna.Query.Lines[^1].Text);
    }

    [Fact]
    public async Task Offers_can_be_refused_or_switched_off()
    {
        var (anna, bob) = await Connected();
        await anna.Session.StartEncryptionAsync(anna.Query);
        await bob.Session.StopEncryptionAsync(bob.Query);
        Assert.Contains("abgelehnt", anna.Query.Lines[^1].Text);
        Assert.Equal((EncryptionState.Ended, EncryptionState.Off), (anna.Query.Encryption, bob.Query.Encryption));

        (anna, bob) = await Connected();
        bob.Session.AcceptSecureOffers = false;
        await anna.Receive(":bob!u@h NOTICE anna :\x01VERSION Modern IRC Client\x01");
        await anna.Session.StartEncryptionAsync(anna.Query);
        Assert.Equal(EncryptionState.Ended, anna.Query.Encryption);
        Assert.DoesNotContain(bob.Session.Conversations, c => c.Kind == ConversationKind.Query);
    }

    [Fact]
    public async Task Leaving_ends_the_encryption()
    {
        var (anna, _) = await Secured();
        await anna.Receive(":bob!u@h QUIT :weg");
        Assert.Equal(EncryptionState.Ended, anna.Query.Encryption);

        (anna, var bob) = await Secured();
        await bob.Session.CloseAsync(bob.Query);
        Assert.Equal(EncryptionState.Ended, anna.Query.Encryption);
        (anna, _) = await Secured();
        await anna.Receive(":irc.test 401 anna bob :No such nick/channel");
        Assert.Equal(EncryptionState.Ended, anna.Query.Encryption);
    }

    [Fact]
    public async Task Garbage_is_ignored()
    {
        var (anna, _) = await Connected();
        foreach (var junk in new[] { "OFFER", "OFFER AAAA", "OFFER ***", "ACCEPT AAAA", "CONFIRM AAAA", "END", "", "OFFER " + new string('A', 900) })
            await anna.Receive($":bob!u@h {(junk is "END" or "CONFIRM AAAA" ? "NOTICE" : "PRIVMSG")} anna :\u0001E2E {junk}\x01");
        Assert.Equal(EncryptionState.Off, anna.Query.Encryption);
        await anna.Session.StartEncryptionAsync(anna.Query);
        await anna.Receive(":bob!u@h PRIVMSG anna :\u0001E2E ACCEPT AAAA\x01");
        Assert.Equal(EncryptionState.Ended, anna.Query.Encryption);
    }

    [Fact]
    public async Task Notices_are_never_answered()
    {
        var (anna, _) = await Secured();
        foreach (var type in new[] { "DATA AAAA", "OFFER AAAA", "CONFIRM AAAA", "ACCEPT AAAA" }) await anna.Receive($":eve!u@h NOTICE anna :\u0001E2E {type}\x01");
        await anna.Receive(":bob!u@h NOTICE anna :\u0001E2E DATA AAAA\x01");
        Assert.Equal(EncryptionState.On, anna.Query.Encryption);
        await anna.Receive(":bob!u@h NOTICE anna :\u0001E2E END\x01");
        Assert.Equal(EncryptionState.Ended, anna.Query.Encryption);
        Assert.Empty(anna.Sent);
    }

    [Fact]
    public void Identity_survives_a_restart_and_is_private()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(folder, "schluessel.json");
            var first = SecureIdentity.Load(path);
            var key = RandomNumberGenerator.GetBytes(32);
            first.Trust("irc.test bob", key, true);
            var second = SecureIdentity.Load(path);
            Assert.Equal(first.PublicKey, second.PublicKey);
            Assert.Equal(KeyTrust.Verified, second.Check("irc.test bob", key));
            if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

            File.WriteAllText(path, "kaputt");
            Assert.Throws<IOException>(() => SecureIdentity.Load(path));
            Assert.Equal("kaputt", File.ReadAllText(path));
        }
        finally { Directory.Delete(folder, true); }
    }
}
