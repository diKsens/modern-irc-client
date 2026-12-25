namespace IrcClient.Core.Tests;

public class QueryTests
{
    private readonly IrcSession _session = new(new IrcSessionOptions("irc.test", 6697, true, "erik"));
    private readonly List<string> _sent = [];

    public QueryTests() => _session.Outgoing = line => { _sent.Add(line); return Task.CompletedTask; };

    private async Task Receive(params string[] lines)
    {
        foreach (var line in lines) await _session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private async Task<Conversation> Joined()
    {
        await Receive(":x 001 erik :Hi", ":erik!d@h JOIN #c", ":x 353 erik = #c :@erik anna", ":x 366 erik #c :Ende");
        _sent.Clear();
        return _session.ActiveConversation = _session.Conversations.Single(c => c.Kind == ConversationKind.Channel);
    }

    [Theory]
    [InlineData("/join 0", "JOIN 0")]
    [InlineData("/join #a,b,#d k1,,k3", "JOIN #a k1|JOIN #b|JOIN #d k3")]
    [InlineData("/topic", "TOPIC #c")]
    [InlineData("/topic :", "TOPIC #c :")]
    [InlineData("/topic #d :", "TOPIC #d :")]
    [InlineData("/topic #d Neues Thema", "TOPIC #d :Neues Thema")]
    [InlineData("/kick anna,bob", "KICK #c anna,bob :erik")]
    [InlineData("/kick #d anna zu laut", "KICK #d anna :zu laut")]
    [InlineData("/list #a*", "LIST #a*")]
    [InlineData("/whois anna", "WHOIS anna anna")]
    [InlineData("/whois irc.x anna", "WHOIS irc.x anna")]
    [InlineData("/who", "WHO #c")]
    [InlineData("/who *.de o", "WHO *.de o")]
    [InlineData("/motd", "MOTD")]
    [InlineData("/stats u irc.x", "STATS u irc.x")]
    [InlineData("/squery dict Hallo Welt", "SQUERY dict :Hallo Welt")]
    [InlineData("/kill eve Spam im Netz", "KILL eve :Spam im Netz")]
    [InlineData("/wallops Wartung um acht", "WALLOPS :Wartung um acht")]
    [InlineData("/die wirklich", "DIE")]
    public async Task Commands_follow_the_rfc(string input, string expected)
    {
        var channel = await Joined();
        Assert.True(await _session.ExecuteAsync(channel, input));
        Assert.Equal(expected, string.Join('|', _sent));
    }

    [Theory]
    [InlineData("/die")]
    [InlineData("/restart")]
    [InlineData("/oper erik")]
    [InlineData("/kill eve")]
    [InlineData("/whowas")]
    [InlineData("/kick #d")]
    public async Task Incomplete_commands_send_nothing(string input)
    {
        var channel = await Joined();
        Assert.False(await _session.ExecuteAsync(channel, input));
        Assert.Empty(_sent);
    }

    [Theory]
    [InlineData("352 erik #c user host irc.x anna G*@ :0 Anna Beispiel", "anna: user@host, Anna Beispiel, abwesend, Netzbetreiber, in @#c")]
    [InlineData("302 erik :anna=+u@h bob*=-b@host", "anna ist u@h, anwesend; bob ist b@host, abwesend, Netzbetreiber")]
    [InlineData("302 erik :", "Keinen dieser Nicks gibt es gerade.")]
    [InlineData("251 erik :There are 5 users and 7 invisible on 3 servers", "Im Netz: 5 sichtbare und 7 unsichtbare Nutzer auf 3 Servern")]
    [InlineData("251 erik :There are 5 users and 0 services on 1 servers", "Im Netz: 5 Nutzer und 0 Dienste auf 1 Servern")]
    [InlineData("251 erik :Etwas ganz anderes", "Etwas ganz anderes")]
    [InlineData("314 erik anna u h * :Anna", "anna war u@h (Anna)")]
    [InlineData("372 erik :- Willkommen", "Willkommen")]
    [InlineData("482 erik #c :You're not channel operator", "Dafür musst du in #c Operator sein.")]
    [InlineData("404 erik #c :Cannot send to nick/channel", "Die Nachricht an #c kam nicht an (Cannot send to nick/channel).")]
    [InlineData("499 erik #c :Something new", "#c Something new")]
    public async Task Replies_are_readable(string reply, string expected)
    {
        await Joined();
        await Receive($":x {reply}");
        Assert.Contains(_session.Conversations.SelectMany(c => c.Lines), l => l.Text == expected);
    }

    [Fact]
    public async Task Every_reply_of_the_rfc_is_shown_somewhere()
    {
        // Die ausgelassenen stehen in der Freundesliste, der Channelliste oder der Nutzerliste.
        string[] codes = [.. "002 003 004 200 201 202 203 204 205 206 207 208 209 211 212 219 221 234 235 242 243 251 252 253 254 255 256 257 258 259 261 262 263 301 302 305 306 311 312 313 314 315 317 318 319 324 325 331 332 341 342 346 347 348 349 351 352 353 364 365 366 367 368 369 371 372 374 375 376 381 382 391 392 393 394 395".Split(' '),
            .. "401 402 403 404 405 406 407 408 409 411 412 413 414 415 421 422 423 424 431 432 433 436 437 441 442 443 444 445 446 451 461 462 463 464 465 466 467 471 472 473 474 475 476 477 478 481 482 483 484 485 491 501 502".Split(' ')];
        await Joined();
        foreach (var code in codes)
        {
            var before = _session.Conversations.Sum(c => c.Lines.Count);
            await Receive($":x {code} erik #fremd a b c :Text");
            Assert.True(_session.Conversations.Sum(c => c.Lines.Count) > before, code);
            await Receive($":x {code}"); // Unvollständiges darf nichts zum Absturz bringen.
        }
    }

    [Fact]
    public async Task Answers_appear_where_they_were_asked()
    {
        var channel = await Joined();
        await Receive(":x 372 erik :- ungefragt");
        Assert.Equal("ungefragt", _session.Status.Lines[^1].Text);
        await _session.ExecuteAsync(channel, "/motd");
        await Receive(":x 372 erik :- gefragt");
        Assert.Equal("gefragt", channel.Lines[^1].Text);
    }

    [Fact]
    public async Task Names_are_shown_only_on_request()
    {
        var channel = await Joined();
        Assert.DoesNotContain(channel.Lines, l => l.Text.Contains("anna"));
        await _session.ExecuteAsync(channel, "/names");
        await Receive(":x 353 erik = #c :@erik anna", ":x 366 erik #c :Ende");
        Assert.Equal("In #c: @erik anna", channel.Lines[^1].Text);
        await _session.ExecuteAsync(channel, "/names #fremd");
        await Receive(":x 353 erik = #fremd :eve", ":x 366 erik #fremd :Ende");
        Assert.Equal("In #fremd: eve", channel.Lines[^2].Text);
        Assert.Equal(2, channel.Users.Count);
    }

    [Fact]
    public async Task Modes_are_shown_only_on_request()
    {
        var channel = await Joined();
        await Receive(":x 324 erik #c +nt");
        Assert.DoesNotContain(channel.Lines, l => l.Text.Contains("+nt"));
        await _session.ExecuteAsync(channel, "/mode");
        await Receive(":x 324 erik #c +nt");
        Assert.Equal("Modi von #c: +nt", channel.Lines[^1].Text);
    }

    [Fact]
    public async Task Typed_list_opens_the_channel_list()
    {
        var channel = await Joined();
        string? filter = null;
        _session.ChannelListRequested += f => filter = f;
        await _session.ExecuteAsync(channel, "/list >50");
        Assert.Equal(">50", filter);
        Assert.Empty(_sent);
    }

    [Theory]
    [InlineData("431")]
    [InlineData("432")]
    [InlineData("433")]
    [InlineData("436")]
    [InlineData("437")]
    public async Task A_refused_nick_does_not_block_the_login(string code)
    {
        for (var i = 0; i < 20; i++) await Receive($":x {code} * {_session.Nick} :Nein");
        Assert.Equal(6, _sent.Count); // Danach entscheidet der Nutzer.
        Assert.All(_sent, l => Assert.StartsWith("NICK ", l));
        Assert.Contains("/nick name", _session.Status.Lines[^1].Text);
    }

    [Theory]
    [InlineData("maria_langername", true, 1, "^maria_lan$")]
    [InlineData("1größe", true, 1, "^gre$")]
    [InlineData("erik", true, 1, "^erik[0-9]{4}$")]
    [InlineData("***", true, 1, "^gast[0-9]{4}$")]
    [InlineData("erik", false, 1, "^erik_$")]
    [InlineData("maria_langername", false, 3, "^maria[0-9]{4}$")]
    public void Next_nick_is_valid(string nick, bool isInvalid, int attempt, string expected) => Assert.Matches(expected, IrcSession.NextNick(nick, isInvalid, attempt));

    [Fact]
    public async Task Operators_are_named_in_broadcasts_and_kills()
    {
        await Joined();
        await Receive(":op!o@h WALLOPS :Wartung");
        Assert.Equal("Rundruf von op: Wartung", _session.Status.Lines[^1].Text);
        await Receive(":op!o@h KILL erik :Spam");
        Assert.Equal("op hat dich vom Netz getrennt (Spam)", _session.Status.Lines[^1].Text);
    }
}
