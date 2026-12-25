namespace IrcClient.Core.Tests;

public class AttentionTests
{
    private readonly IrcSession _session = new(new IrcSessionOptions("irc.test", 6697, true, "erik")) { Outgoing = _ => Task.CompletedTask };
    private readonly List<string> _raised = [];

    public AttentionTests() => _session.LineAdded += (_, line) => _raised.Add(line.Text);

    private async Task Receive(params string[] lines)
    {
        foreach (var line in lines) await _session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private async Task<Conversation> Joined()
    {
        await Receive(":irc.test 001 erik :Willkommen", ":erik!d@host JOIN #c", ":irc.test 353 erik = #c :erik anna bob", ":irc.test 366 erik #c :Ende");
        _raised.Clear();
        return _session.Conversations.Single(c => c.Kind == ConversationKind.Channel);
    }

    [Fact]
    public async Task Coming_and_going_shares_one_line()
    {
        var channel = await Joined();
        var before = channel.Lines.Count;
        await Receive(":zoe!z@h JOIN #c", ":anna!a@h PART #c", ":bob!b@h QUIT :weg", ":bob!b@h JOIN #c", ":kurz!k@h JOIN #c", ":kurz!k@h QUIT");
        var line = Assert.Single(channel.Lines.Skip(before));
        Assert.Equal("zoe beigetreten · anna gegangen · bob neu verbunden · kurz kurz da", line.Text);
        Assert.Equal(6, _raised.Count); // Das Log bekommt weiter jede Meldung einzeln.
        Assert.Contains("zoe (z@h) ist beigetreten", _raised);

        await Receive(":n1!z@h JOIN #c", ":n2!z@h JOIN #c", ":n3!z@h JOIN #c");
        Assert.StartsWith("4 beigetreten · anna gegangen", line.Text);
        line.ToggleDetails();
        Assert.Equal(9, line.Text.Split('\n').Length);
        await Receive(":n4!z@h JOIN #c");
        Assert.Equal(10, line.Text.Split('\n').Length);
        line.ToggleDetails();
        Assert.StartsWith("5 beigetreten", line.Text);

        await Receive(":zoe!z@h PRIVMSG #c :Hallo", ":n4!z@h PART #c");
        Assert.Equal("n4 gegangen", channel.Lines[^1].Text);
        Assert.Equal(before + 3, channel.Lines.Count);
    }

    [Fact]
    public async Task Single_lines_can_be_kept()
    {
        var channel = await Joined();
        _session.JoinParts = JoinPartMode.All;
        var before = channel.Lines.Count;
        await Receive(":zoe!z@h JOIN #c", ":anna!a@h PART #c");
        Assert.Equal(before + 2, channel.Lines.Count);
    }

    [Fact]
    public async Task Keywords_count_as_mentions()
    {
        var channel = await Joined();
        _session.Keywords = Attention.ParseKeywords(" Uno, .NET 10 ;uno,");
        Assert.Equal(["Uno", ".NET 10"], _session.Keywords);
        await Receive(":anna!a@h PRIVMSG #c :Kennt jemand uno?", ":anna!a@h PRIVMSG #c :Unordnung", ":anna!a@h PRIVMSG #c :das neue .net 10 ist da", ":anna!a@h PRIVMSG #c :erik: hi");
        Assert.Equal([true, false, true, true], channel.Lines.TakeLast(4).Select(l => l.IsMention));
    }

    [Fact]
    public async Task Levels_decide_about_notifications()
    {
        var channel = await Joined();
        await Receive(":anna!a@h PRIVMSG #c :Hallo", ":anna!a@h PRIVMSG #c :erik?", ":anna!a@h PRIVMSG erik :Hi");
        var (plain, mention) = (channel.Lines[^2], channel.Lines[^1]);
        var query = _session.Conversations[^1];
        Assert.False(Attention.ShouldNotify(channel, plain));
        Assert.True(Attention.ShouldNotify(channel, mention));
        Assert.True(Attention.ShouldNotify(query, query.Lines[^1]));
        channel.Attention = AttentionLevel.All;
        Assert.True(Attention.ShouldNotify(channel, plain));

        Assert.True(channel.HasMention);
        channel.Attention = query.Attention = AttentionLevel.Muted;
        Assert.False(channel.HasMention);
        await Receive(":anna!a@h PRIVMSG #c :erik?");
        Assert.False(channel.HasMention);
        Assert.False(Attention.ShouldNotify(channel, mention));
        Assert.False(Attention.ShouldNotify(query, query.Lines[^1]));
    }

    [Theory]
    [InlineData("23:00", "22:00", "7:00", true)]
    [InlineData("06:59", "22:00", "7:00", true)]
    [InlineData("07:00", "22:00", "7:00", false)]
    [InlineData("12:30", "12:00", "13:00", true)]
    [InlineData("13:30", "12:00", "13:00", false)]
    [InlineData("13:30", "0:00", "0:00", true)]
    public void Quiet_hours_may_cross_midnight(string now, string from, string to, bool expected)
    {
        Assert.True(Attention.TryParseTime(from, out var start) & Attention.TryParseTime(to, out var end));
        Assert.Equal(expected, Attention.IsQuiet(TimeOnly.Parse(now), start, end));
        Assert.False(Attention.TryParseTime("25:00", out _));
    }

    [Fact]
    public async Task Saved_lines_survive_a_restart_and_are_found_in_the_log()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var channel = await Joined();
            await Receive(":anna!a@h PRIVMSG #c :Eins", ":anna!a@h PRIVMSG #c :Zwei", ":anna!a@h PRIVMSG #c :Drei");
            await using (var log = new ChatLog(folder))
                foreach (var line in channel.Lines) log.Write(_session.Status.Name, channel.Name, line);

            var path = Path.Combine(folder, "liste.json");
            var saved = new SavedLines(path, 2);
            foreach (var line in channel.Lines.TakeLast(3)) Assert.Null(saved.Add(SavedLine.From(channel, line)));
            Assert.Null(saved.Add(saved.Items[0]));
            saved = new SavedLines(path, 2);
            Assert.Equal(["<anna> Drei", "<anna> Zwei"], saved.Items.Select(i => i.Text));

            var hit = await HistorySearch.LocateAsync(folder, saved.Items[1]);
            Assert.Contains("<anna> Eins", (await HistorySearch.ContextAsync(hit)).Select(c => c.Text));
            Assert.Null((await HistorySearch.LocateAsync(folder, saved.Items[1] with { Window = "../x" })).Path);

            saved.Remove(saved.Items[0]);
            Assert.Single(new SavedLines(path, 2).Items);
            File.WriteAllText(path, "kaputt");
            Assert.Empty(new SavedLines(path, 2).Items);
            Assert.True(File.Exists(path + ".defekt"));
        }
        finally { Directory.Delete(folder, true); }
    }
}
