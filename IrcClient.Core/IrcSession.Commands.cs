namespace IrcClient.Core;

public sealed partial class IrcSession
{
    public static string Help => T("""
        /join #channel [Schlüssel] · /part [#channel] [Grund] · /list · /names · /topic [Text] (/topic : löscht es) · /invite nick
        /msg nick Text · /query nick [Text] · /me Text · /notice nick Text · /slap nick · /close · /clear
        /nick name · /whois nick · /away [Grund] · /ignore [nick] · /unignore nick · /notify [nick] (Freundesliste) · /ctcp nick BEFEHL · /dcc send nick Datei · /dcc chat nick · /ping nick
        /op /deop /voice /devoice nick … · /kick nick [Grund] · /ban nick · /unban maske · /bans · /mode …
        /who [maske] · /whowas nick · /userhost nick · /motd · /lusers · /version [Server] · /time [Server] · /admin [Server] · /info [Server] · /links · /stats [Buchstabe] · /trace [Ziel] · /servlist · /squery Dienst Text · /users · /summon Benutzer
        Für Netzbetreiber: /oper Name Passwort · /kill nick Grund · /wallops Text · /squit Server Grund · /connect Server Port · /rehash · /die · /restart
        /ns Text (NickServ) · /cs Text (ChanServ) · /raw Zeile · /quit [Grund]
        """);

    /// <summary>Verarbeitet eine Eingabezeile. Fehler erscheinen im Fenster, die Eingabe gilt dann als nicht gesendet.</summary>
    /// <param name="fromScript">Ob ein Skript die Zeile ausführt. Dateien verschickt es nur nach Rückfrage.</param>
    public async Task<bool> ExecuteAsync(Conversation conversation, string input, bool fromScript = false)
    {
        try
        {
            var lines = input.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            // Beginnt ein mehrzeiliger Text ohne Befehl, ist auch eine Zeile wie "/etc/hosts" darin nur Text.
            var isText = lines.Length > 1 && !lines[0].StartsWith('/');
            foreach (var line in lines)
            {
                if (isText && conversation.Kind != ConversationKind.Status) await SayAsync(conversation, line);
                else if (line.StartsWith('/') && !line.StartsWith("//")) await RunCommandAsync(conversation, line[1..], fromScript);
                else if (conversation.Kind == ConversationKind.Status) throw new ArgumentException(T("Hier sind nur Befehle möglich, z. B. /join #channel."));
                else await SayAsync(conversation, line.StartsWith("//") ? line[1..] : line);
            }
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or OperationCanceledException)
        {
            conversation.Add(new(LineKind.Error, "", ex.Message));
            return false;
        }
    }

    private async Task RunCommandAsync(Conversation here, string line, bool fromScript, IReadOnlyList<string>? aliases = null)
    {
        var (command, rest) = Cut(line);
        var (first, afterFirst) = Cut(rest);

        // Wie in mIRC meint /!name immer den eingebauten Befehl und nie einen Alias.
        if (command.StartsWith('!')) command = command[1..];
        else if (await TryRunAliasAsync(here, command, rest, aliases ?? [])) return;

        switch (command.ToLowerInvariant())
        {
            case "say":
                Require(rest, T("/say Text"));
                await SayAsync(here, rest);
                break;
            case "echo": Info(here, rest); break;
            case "help": foreach (var row in Help.Split('\n')) Info(here, row.Trim()); break;

            case "join" or "j":
                Require(first, T("/join #channel [Schlüssel]"));
                if (first == "0")
                {
                    await SendAsync("JOIN 0"); // Verlässt nach RFC 2812 alle Channels.
                    break;
                }
                var keys = afterFirst.Split(',');
                foreach (var (index, name) in first.Split(',', StringSplitOptions.RemoveEmptyEntries).Index())
                {
                    var key = index < keys.Length ? keys[index] : "";
                    var channel = Features.IsChannel(name) ? name : "#" + name;
                    if (Find(channel) is { IsJoined: true } open)
                    {
                        ActivationRequested?.Invoke(open);
                        continue;
                    }
                    if (key.Length > 0) _pendingKeys[Features.Fold(channel)] = key;
                    await SendAsync($"JOIN {channel} {key}".TrimEnd());
                }
                break;
            case "part" or "leave":
                if (Features.IsChannel(first)) await SendAsync($"PART {first} :{afterFirst}");
                else await SendAsync($"PART {ChannelOf(here)} :{rest}");
                break;
            case "close": await CloseAsync(here); break;
            case "clear": here.Clear(); break;
            case "list":
                if (ChannelListRequested is { } show) show(rest);
                else await RequestChannelListAsync(rest);
                break;
            case "names":
                var listed = first.Length > 0 ? first : ChannelOf(here);
                foreach (var name in listed.Split(',')) _shownNames.Add(Features.Fold(name));
                await SendAsync($"NAMES {listed}");
                break;

            case "topic":
                var (topicChannel, topic) = Features.IsChannel(first) ? (first, afterFirst) : (ChannelOf(here), rest);
                // Ein einzelner Doppelpunkt steht wie im Protokoll für ein leeres Topic.
                await SendAsync(topic.Length == 0 ? $"TOPIC {topicChannel}" : $"TOPIC {topicChannel} :{(topic == ":" ? "" : topic)}");
                break;
            case "invite":
                Require(first, T("/invite nick [#channel]"));
                await SendAsync($"INVITE {first} {(afterFirst.Length > 0 ? afterFirst : ChannelOf(here))}");
                break;

            case "me":
                Require(rest, T("/me Text"));
                await SayAsync(here, rest, isAction: true);
                break;
            case "slap":
                Require(first, "/slap nick");
                await SayAsync(here, T("slaps {0} around a bit with a large trout", first), isAction: true);
                break;
            case "msg" or "m":
                Require(afterFirst, T("/msg nick Text"));
                if (Find(first) is { } target) await SayAsync(target, afterFirst);
                else
                {
                    await SendTextAsync("PRIVMSG", first, afterFirst);
                    // Passwörter an Dienste sollen nicht im Verlauf stehen.
                    Info(here, IsService(first) ? T("Nachricht an {0} gesendet", first) : $"→ {first}: {afterFirst}");
                }
                break;
            case "query" or "q":
                Require(first, T("/query nick [Text]"));
                var query = OpenQuery(first);
                if (afterFirst.Length > 0) await SayAsync(query, afterFirst);
                break;
            case "notice":
                Require(afterFirst, T("/notice nick Text"));
                if (Find(first) is { IsGuarded: true }) throw new InvalidOperationException(T("Nicht gesendet: /notice geht nur unverschlüsselt, der Chat ist aber verschlüsselt."));
                await SendTextAsync("NOTICE", first, afterFirst);
                Info(here, IsService(first) ? T("Nachricht an {0} gesendet", first) : $"→ -{first}-: {afterFirst}");
                break;
            case "ns" or "nickserv" or "cs" or "chanserv":
                Require(rest, T("/{0} Text", command));
                var service = command.StartsWith('n') || command.StartsWith('N') ? "NickServ" : "ChanServ";
                await SendTextAsync("PRIVMSG", service, rest);
                Info(here, T("Nachricht an {0} gesendet", service));
                break;

            case "nick":
                Require(first, "/nick name");
                await SendAsync($"NICK {first}");
                break;
            case "whois" or "w":
                Require(first, "/whois nick");
                // Mit zwei Angaben ist die erste der Server, der antworten soll.
                await SendAsync($"WHOIS {first} {(afterFirst.Length > 0 ? afterFirst : first)}"); // Zweimal, damit der Server auch die Leerlaufzeit nennt.
                break;
            case "away":
                _askedIn["away"] = here;
                await SendAsync(rest.Length > 0 ? $"AWAY :{rest}" : "AWAY");
                break;

            case "ctcp":
                Require(afterFirst, T("/ctcp nick BEFEHL"));
                await SendAsync($"PRIVMSG {first} :\x01{afterFirst}\x01");
                break;
            case "dcc":
                var (dccNick, file) = Cut(afterFirst);
                if (first.Equals("chat", StringComparison.OrdinalIgnoreCase) && dccNick.Length > 0) await OfferChatAsync(dccNick);
                else if (first.Equals("send", StringComparison.OrdinalIgnoreCase) && file.Length > 0)
                {
                    file = file.Trim('"');
                    if (fromScript && (ConfirmScriptFile is null || !await ConfirmScriptFile(dccNick, file))) throw new InvalidOperationException(T("Nicht gesendet: Ein Skript wollte {0} an {1} schicken.", file, dccNick));
                    await SendFileAsync(dccNick, file);
                }
                else throw new ArgumentException(T("So geht es: /dcc send nick Datei oder /dcc chat nick"));
                break;
            case "ping":
                Require(first, "/ping nick");
                await SendAsync($"PRIVMSG {first} :\x01PING {Environment.TickCount64}\x01");
                break;

            case "ignore":
                if (first.Length == 0) Info(here, _ignored.Count == 0 ? T("Niemand wird ignoriert.") : T("Ignoriert: {0}", string.Join(", ", _ignored)));
                else
                {
                    if (!_ignored.Any(i => Features.Same(i, first))) _ignored.Add(first);
                    Info(here, T("{0} wird ignoriert. Aufheben mit /unignore {1}", first, first));
                }
                break;
            case "unignore":
                Require(first, T("/unignore nick"));
                Info(here, _ignored.RemoveAll(i => Features.Same(i, first)) > 0 ? T("{0} wird nicht mehr ignoriert.", first) : T("{0} wurde nicht ignoriert.", first));
                break;

            case "notify":
                if (first.Length == 0) Info(here, _friends.Count == 0
                    ? T("Deine Freundesliste ist leer. Hinzufügen mit /notify nick")
                    : T("Freunde: {0}", string.Join(", ", _friends.Select(f => _online.Contains(f) ? T("{0} (online)", f) : f))));
                else if (IsFriend(first))
                {
                    RemoveFriend(first);
                    Info(here, T("{0} ist nicht mehr auf deiner Freundesliste.", first));
                }
                else
                {
                    AddFriend(first);
                    Info(here, T("{0} ist jetzt auf deiner Freundesliste.", first));
                }
                break;

            case "op": await SetUserModeAsync(here, "+o", rest); break;
            case "deop": await SetUserModeAsync(here, "-o", rest); break;
            case "voice": await SetUserModeAsync(here, "+v", rest); break;
            case "devoice": await SetUserModeAsync(here, "-v", rest); break;
            case "kick" or "k":
                Require(first, T("/kick nick [Grund]"));
                var (kickChannel, (kicked, kickReason)) = Features.IsChannel(first) ? (first, Cut(afterFirst)) : (ChannelOf(here), (first, afterFirst));
                Require(kicked, T("/kick [#channel] nick [Grund]"));
                await SendAsync($"KICK {kickChannel} {kicked} :{(kickReason.Length > 0 ? kickReason : Nick)}");
                break;
            case "ban":
                Require(first, "/ban nick");
                await SendAsync($"MODE {ChannelOf(here)} +b {(first.Contains('!') || first.Contains('@') ? first : first + "!*@*")}");
                break;
            case "unban":
                Require(first, T("/unban maske"));
                await SendAsync($"MODE {ChannelOf(here)} -b {(first.Contains('!') || first.Contains('@') ? first : first + "!*@*")}");
                break;
            case "bans": await SendAsync($"MODE {ChannelOf(here)} b"); break;
            case "mode":
                _askedIn["mode"] = here;
                // Channelnamen dürfen auch mit + beginnen.
                var target2 = first.Length == 0 || (first[0] is '+' or '-' && Find(first) is null) ? $"{ChannelOf(here)} {rest}" : rest;
                if (target2.TrimEnd() is var asked && !asked.Contains(' ')) _shownModes.Add(Features.Fold(asked));
                await SendAsync($"MODE {target2}".TrimEnd());
                break;

            case "raw" or "quote":
                Require(rest, T("/raw Zeile"));
                await SendAsync(rest);
                break;
            case "quit" or "disconnect": await QuitAsync(rest); break;
            default:
                if (await TryServerCommandAsync(here, command.ToLowerInvariant(), rest)) break;
                throw new ArgumentException(T("Unbekannter Befehl /{0}. /help zeigt alle Befehle.", command));
        }
    }

    private async Task SayAsync(Conversation conversation, string text, bool isAction = false)
    {
        if (conversation.Kind == ConversationKind.Status) throw new ArgumentException(T("Das geht nur in einem Channel oder privaten Chat."));
        if (conversation is { Kind: ConversationKind.Channel, IsJoined: false }) throw new InvalidOperationException(T("Du bist nicht in diesem Channel."));

        if (conversation.Kind == ConversationKind.DccChat)
        {
            if (conversation.Chat is not { } chat) throw new InvalidOperationException(T("Der DCC-Chat ist beendet."));
            await chat.SendAsync(isAction ? $"\u0001ACTION {text}\u0001" : text);
            conversation.Add(new(isAction ? LineKind.Action : LineKind.OwnMessage, Nick, text));
            return;
        }

        if (conversation.IsGuarded)
        {
            await SaySecurelyAsync(conversation, text, isAction);
            return;
        }

        var budget = TextBudget("PRIVMSG", conversation.Name) - (isAction ? 9 : 0);
        var isService = conversation.Kind == ConversationKind.Query && IsService(conversation.Name);
        _typingSent = default; // Die Nachricht selbst beendet die Tipp-Anzeige.
        var reply = isAction ? "" : ReplyPrefix(conversation, text);
        foreach (var part in IrcText.Split(text, budget))
        {
            var prefix = reply;
            reply = "";
            await SendAsync($"{prefix}PRIVMSG {conversation.Name} :{(isAction ? $"\x01" + $"ACTION {part}\x01" : part)}");
            if (!isService) conversation.Add(new(isAction ? LineKind.Action : LineKind.OwnMessage, Nick, part));
        }
        // Dahinter steht oft ein Passwort, das weder auf dem Bildschirm noch im Log stehen soll.
        if (isService) conversation.Add(new(LineKind.OwnMessage, Nick, Redact(text)));
    }

    /// <summary>Von Nachrichten an Dienste nur das erste Wort, dahinter steht oft ein Passwort.</summary>
    private static string Redact(string text) => Cut(text) is (var first, { Length: > 0 }) ? $"{first} …" : text;

    private async Task SendTextAsync(string command, string target, string text)
    {
        foreach (var part in IrcText.Split(text, TextBudget(command, target))) await SendAsync($"{command} {target} :{part}");
    }

    private async Task SetUserModeAsync(Conversation here, string mode, string nicks)
    {
        Require(nicks, T("einen oder mehrere Nicks"));
        // Drei Modi pro Zeile sind nach RFC 2812 immer erlaubt.
        foreach (var chunk in nicks.Split(' ', StringSplitOptions.RemoveEmptyEntries).Chunk(3))
            await SendAsync($"MODE {ChannelOf(here)} {mode[0]}{new string(mode[1], chunk.Length)} {string.Join(' ', chunk)}");
    }

    private static string ChannelOf(Conversation conversation) => conversation.Kind == ConversationKind.Channel
        ? conversation.Name
        : throw new ArgumentException(T("Das geht nur in einem Channel."));

    private static void Require(string value, string usage)
    {
        if (value.Length == 0) throw new ArgumentException(T("So geht es: {0}", usage));
    }

    private static (string First, string Remainder) Cut(string text)
    {
        text = text.Trim(' ');
        var space = text.IndexOf(' ');
        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..].TrimStart(' '));
    }
}
