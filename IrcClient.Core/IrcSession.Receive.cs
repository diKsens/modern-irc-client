using System.Globalization;

namespace IrcClient.Core;

public sealed partial class IrcSession
{
    internal async Task HandleAsync(IrcMessage m)
    {
        _collecting = m.Tag("batch") is { } reference ? _batches.GetValueOrDefault(reference) : null;
        try { await DispatchAsync(m); }
        finally { _collecting = null; }
    }

    private async Task DispatchAsync(IrcMessage m)
    {
        RememberHost(m);
        switch (m.Command)
        {
            case "PING": await SendAsync($"PONG :{m.Last}", true); break;
            case "PONG": break;
            case "CAP": await OnCapabilityAsync(m); break;
            case "AUTHENTICATE": await OnAuthenticateAsync(m); break;
            case "PRIVMSG" or "NOTICE":
                if (_collecting is null && TakeEcho(m)) break;
                if (m.Nick is { } sender && !IsMe(sender))
                {
                    StopTyping(sender);
                    if (m.Tag("account") is { } account) OnAccount(sender, account);
                }
                OnMessage(m, isNotice: m.Command == "NOTICE");
                if (!IsReplayed(m)) GuardAgainstFlood(m); // Auch wer ignoriert wird, stört die anderen.
                break;
            case "JOIN": OnJoin(m); break;
            case "PART": OnPart(m); break;
            case "QUIT": OnQuit(m); break;
            case "NICK": OnNick(m); break;
            case "KICK": OnKick(m); break;
            case "MODE": OnMode(m); break;
            case "TOPIC" when Find(m[0]) is { } channel:
                channel.Topic = m[1];
                // Ein Bouncer liefert auch Wechsel nach, die während der Abwesenheit geschahen.
                var change = new ChatLine(LineKind.Event, "", m[1].Length > 0 ? T("{0} setzt das Topic: {1}", m.Nick, m[1]) : T("{0} löscht das Topic", m.Nick))
                {
                    Time = IsReplayed(m) ? m.Time!.Value.LocalDateTime : DateTime.Now, IsReplayed = IsReplayed(m), IsTopic = true,
                };
                if (!change.IsReplayed || !IsShown(channel, change)) channel.Add(change);
                break;
            case "INVITE": OnInvite(m); break;
            case "TAGMSG": OnTagMessage(m); break;
            case "REDACT": OnRedact(m); break;
            case "ACCOUNT": OnAccount(m.Nick ?? "", m[0]); break;
            case "AWAY": OnAway(m); break;
            case "CHGHOST": OnChangedHost(m); break;
            case "SETNAME": break; // Den Realnamen zeigt erst /whois.
            case "BATCH": OnBatch(m); break;
            case "ACK": break;
            case "CHATHISTORY": OnHistoryTarget(m); break;
            case "MARKREAD": OnMarkRead(m); break;
            case "FAIL" or "WARN" or "NOTE": OnStandardReply(m); break;
            case "WALLOPS": Info(Status, T("Rundruf von {0}: {1}", m.Nick, m.Last)); break;
            case "KILL" when IsMe(m[0]): Status.AddError(T("{0} hat dich vom Netz getrennt{1}", m.Nick, Reason(m[1]))); break;
            case "ERROR": Status.Add(new(LineKind.Error, "", m.Last)); break;
            default: await OnNumericAsync(m); break;
        }
    }

    /// <summary>Zitate zählen nicht: Eine Antwort betrifft die zitierte Person, nicht alle im Zitat genannten.</summary>
    private bool IsMentioned(string text)
    {
        if (!ShowReplies) return Names(text);
        if (Embedded.ParseReply(text) is { } reply) return Features.Same(reply.Nick, Nick) || Names(reply.Body);
        return Names(text);

        bool Names(string part) => IrcText.Mentions(part, Nick) || Keywords.Any(k => IrcText.Mentions(part, k));
    }

    private async Task OnNumericAsync(IrcMessage m)
    {
        NoteNumeric(m);
        if (await OnSaslReplyAsync(m) || OnOwnWho(m) || OnMonitorReply(m)) return;
        switch (m.Command)
        {
            case "001": OnWelcome(m); break;
            case "004": NoteServerSoftware(m[2]); goto default;
            case "005":
                Features.Apply(m.Parameters.Skip(1).SkipLast(1));
                if (Features.Network is { } network) Status.Name = network;
                // Erst hier ist bekannt, ob der Server MONITOR kann.
                if (_registered && UsesMonitor) QueryFriends();
                if (_registered) AskTargets();
                break;

            case "303": OnIson(m.Last); break;

            case "321": _channelList.Clear(); break;
            case "322":
                _ = int.TryParse(m[2], NumberStyles.None, CultureInfo.InvariantCulture, out var users);
                _channelList.Add(new(m[1], users, IrcText.Strip(m[3])));
                if (_channelList.Count % 500 == 0) ChannelListChanged?.Invoke(false);
                break;
            case "323": ChannelListChanged?.Invoke(true); break;

            case "324" when Find(m[1]) is { } channel:
                channel.Modes = string.Join(' ', m.Parameters.Skip(2));
                if (_shownModes.Remove(Features.Fold(m[1]))) Info(AskedIn("mode"), T("Modi von {0}: {1}", m[1], channel.Modes));
                break;
            case "324": Info(AskedIn("mode"), T("Modi von {0}: {1}", m[1], string.Join(' ', m.Parameters.Skip(2)))); break;
            case "329": break; // Erstellungszeit des Channels
            case "331" when Find(m[1]) is { } channel:
                channel.Topic = "";
                Event(channel, T("Es ist kein Topic gesetzt."));
                break;
            case "331": Info(Active, T("In {0} ist kein Topic gesetzt.", m[1])); break;
            case "332" when Find(m[1]) is { } channel:
                channel.Topic = m[2];
                Event(channel, T("Topic: {0}", m[2]));
                break;
            case "332": Info(Active, T("Topic von {0}: {1}", m[1], m[2])); break;
            case "333" when Find(m[1]) is { } channel:
                Event(channel, T("Gesetzt von {0} am {1}", m[2].Split('!')[0], UnixTime(m[3])));
                break;

            case "353":
                var isJoined = Find(m[2]) is { IsJoined: true };
                if (isJoined) OnNames(Find(m[2])!, m.Last);
                if (!isJoined || _shownNames.Contains(Features.Fold(m[2]))) Info(Active, T("In {0}: {1}", m[2], m.Last.Trim()));
                break;
            case "366" when Find(m[1]) is { PendingNames: { } names } channel:
                names.Sort(CompareUsers);
                channel.Users = [.. names];
                channel.PendingNames = null;
                _shownNames.Remove(Features.Fold(m[1]));
                break;
            case "366":
                if (Find(m[1]) is not { IsJoined: true }) Info(Active, T("Ende der Nutzerliste von {0}", m[1]));
                break;

            case "431" or "432" or "433" or "436" or "437" when !_registered: await OnNickRefusedAsync(m); break;

            case "301": Info(Find(m[1]) ?? Active, T("{0} ist abwesend: {1}", m[1], m[2])); break;
            case "311": Info(Active, T("{0} ist {1}@{2} ({3})", m[1], m[2], m[3], m.Last)); break;
            case "312": Info(Active, T("{0} nutzt den Server {1} ({2})", m[1], m[2], m.Last)); break;
            case "317":
                _ = long.TryParse(m[2], out var idle);
                Info(Active, T("{0} ist seit {1:d\\.hh\\:mm\\:ss} untätig, verbunden seit {2}", m[1], TimeSpan.FromSeconds(Math.Clamp(idle, 0, int.MaxValue)), UnixTime(m[3])));
                break;
            case "319": Info(Active, T("{0} ist in {1}", m[1], m.Last)); break;
            case "330": Info(Active, T("{0} ist angemeldet als {1}", m[1], m[2])); break;
            case "318": Info(Active, T("Ende von /whois {0}", m[1])); break;
            case "313": Info(Active, T("{0} ist Netzbetreiber", m[1])); break;
            case "307" or "338" or "378" or "379" or "671": Info(Active, string.Join(' ', m.Parameters.Skip(1))); break;
            case "341": Info(Active, T("{0} wurde nach {1} eingeladen", m[1], m[2])); break;
            case "367" when OnBanList(m, isEnd: false): break;
            case "368" when OnBanList(m, isEnd: true): break;
            case "367": Info(Find(m[1]) ?? Active, T("Bann: {0}", m[2]) + (m[3].Length > 0 ? T(" von {0}", m[3]) : "")); break;
            case "368": Info(Find(m[1]) ?? Active, T("Ende der Bannliste")); break;

            case var _ when OnQueryReply(m): break;
            case { Length: 3 } code when code[0] is '4' or '5':
                var target = m.Parameters.Skip(1).Select(Find).FirstOrDefault(c => c is not null);
                (target ?? Active).Add(new(LineKind.Error, "", DescribeError(m)));
                if (code is "401" or "440" && IsServiceReplier(m[1].Split('@')[0])) ServiceReplied?.Invoke(m[1].Split('@')[0], DescribeError(m));
                if (Features.IsChannel(m[1])) FailBanRequest(m[1], m.Last);
                if (code == "401") EndEncryptionWith(m[1], T("Die Verschlüsselung ist beendet, weil {0} nicht mehr da ist.", m[1]));
                break;
            default: Info(Status, string.Join(' ', m.Parameters.Skip(char.IsAsciiDigit(m.Command[0]) ? 1 : 0))); break;
        }
    }

    private void OnWelcome(IrcMessage m)
    {
        ReadServerClock(m);
        _registered = true;
        Nick = m[0];
        State = SessionState.Connected;
        Info(Status, m.Last);

        GreetReadModule();
        _ = StartOnNetworkAsync();
    }

    private bool _channelsJoinedOnce;

    private void OnMessage(IrcMessage m, bool isNotice)
    {
        var nick = m.Nick ?? "";
        var text = m.Last;
        if (!m.IsFromUser && isNotice)
        {
            Info(Status, text);
            return;
        }
        if (OnReadModule(m)) return;
        var target = m[0].TrimStart([.. Features.PrefixSymbols]); // "@#channel" geht nur an Operatoren
        var isChannel = Features.IsChannel(target);
        if (_ignored.Any(i => Features.Same(i, nick))) return;
        var isReplayed = IsReplayed(m);
        // Von einem anderen Gerät am selben Bouncer, oder aus dessen Puffer.
        var isOwn = m.IsFromUser && IsMe(nick);
        var time = isReplayed ? m.Time!.Value.LocalDateTime : DateTime.Now;

        // Manche Dienste nennen in ihrer Antwort das Passwort, das gerade an sie ging.
        if (m.IsFromUser && !isOwn && !isChannel && !text.StartsWith('\x01') && IsServiceReplier(nick))
        {
            text = HideSecrets(text);
            if (!isReplayed) ServiceReplied?.Invoke(nick, IrcText.Strip(text));
        }

        if (text.StartsWith('\x01'))
        {
            var ctcp = text.Trim('\x01').Split(' ', 2);
            var command = ctcp[0].ToUpperInvariant();
            var argument = ctcp.Length > 1 ? ctcp[1] : "";
            if (command != "ACTION" || isNotice)
            {
                if (isReplayed)
                {
                    OnReplayedCtcp(nick, command, argument, isNotice, isChannel);
                    return;
                }
                if (isOwn && !IsMe(target)) return;
                if (command == SecureCommand && isNotice && !isChannel && m.IsFromUser && !IsMe(nick)) OnSecure(nick, argument, isNotice: true);
                else if (command == ReactionCommand && isNotice && !isChannel) OnReaction(nick, argument, isEncrypted: false);
                else if (command == SecureCommand && !isNotice && !isChannel && m.IsFromUser && !IsMe(nick)) OnSecure(nick, argument, isNotice: false);
                else if (command != "DCC" || !isChannel) OnCtcp(nick, command, argument, isNotice);
                return;
            }
            Incoming(LineKind.Action, argument);
            return;
        }

        if (isNotice && !isChannel)
        {
            if (OnReadableReaction(nick, text)) return;
            var window = Find(nick) ?? Active;
            var shown = !IsMe(target) && IsService(target) ? Redact(text) : text;
            var line = new ChatLine(LineKind.Notice, nick, shown) { Time = time, IsReplayed = isReplayed, IsBot = m.Tags.ContainsKey("bot"), MessageId = m.Tag("msgid"), ServerTime = m.Time };
            if (isReplayed && IsShown(window, line)) return;
            if (window.IsGuarded && window == Find(nick)) window.AddError(T("Die folgende Nachricht kam unverschlüsselt an."));
            window.Add(line);
            if (!isReplayed) RaiseScriptEvent(ScriptEvent.Notice, window.Kind == ConversationKind.Query ? window : Status, nick, IrcText.Strip(shown));
        }
        else Incoming(isNotice ? LineKind.Notice : LineKind.Message, text);

        void Incoming(LineKind kind, string content)
        {
            var partner = isOwn && !IsMe(target) ? target : nick;
            var conversation = isChannel ? Find(target) : Find(partner) ?? Create(ConversationKind.Query, partner);
            // An einen Dienst schreibt nur der Nutzer selbst, auch wenn er inzwischen anders heißt.
            if (!isChannel && !IsMe(target) && IsService(target)) content = Redact(content);
            // HistServ (Ergo) erzählt im Verlauf, wer kam und ging, auch mit dem eigenen Nick. Das ist keine Erwähnung.
            var mention = kind != LineKind.Notice && isChannel && !isOwn && !Features.Same(nick, "HistServ") && IsMentioned(content);
            if (conversation is null) return;
            if (ShowReplies && Embedded.ParseReply(content) is not null) _usesThisClient.Add(Features.Fold(nick));
            var line = new ChatLine(isOwn && kind == LineKind.Message ? LineKind.OwnMessage : kind, nick, content, mention) { Time = time, IsReplayed = isReplayed, IsBot = m.Tags.ContainsKey("bot"), MessageId = m.Tag("msgid"), ServerTime = m.Time };
            line.Reply = TaggedReply(conversation, m, content);
            if (isReplayed && IsShown(conversation, line)) return;
            if (conversation.IsGuarded) conversation.AddError(T("Die folgende Nachricht kam unverschlüsselt an."));
            conversation.Add(line);
            if (isReplayed || isOwn) return;
            var scriptEvent = kind switch { LineKind.Action => ScriptEvent.Action, LineKind.Notice => ScriptEvent.Notice, _ => ScriptEvent.Text };
            RaiseScriptEvent(scriptEvent, conversation, nick, IrcText.Strip(content));
        }
    }

    private void OnCtcp(string nick, string command, string argument, bool isReply)
    {
        if (isReply)
        {
            if (command == "VERSION" && OnVersionReply(nick, argument)) return;
            if (command == "PING" && long.TryParse(argument, out var sent))
                argument = T("{0:F2} Sekunden", Math.Max(0, Environment.TickCount64 - sent) / 1000.0);
            Info(Active, T("CTCP-Antwort {0} von {1}: {2}", command, nick, argument));
            return;
        }

        if (command == "DCC")
        {
            OnDcc(nick, argument);
            return;
        }

        Info(Status, T("CTCP-Anfrage {0} von {1}", command, nick));
        var reply = command switch
        {
            "VERSION" => Version,
            "PING" => argument,
            "TIME" => DateTime.Now.ToString("ddd dd MMM yyyy HH:mm:ss", CultureInfo.InvariantCulture),
            _ => null,
        };
        // Höchstens eine Antwort alle 2 Sekunden, sonst kann uns jemand damit aus dem Netz werfen.
        if (reply is null || reply.Length > 200 || DateTime.UtcNow - _lastCtcpReply < ReplyInterval) return;
        _lastCtcpReply = DateTime.UtcNow;
        Post($"NOTICE {nick} :\x01{command} {reply}\x01");
    }

    private void OnJoin(IrcMessage m)
    {
        if (!IsMe(m.Nick))
        {
            ForgetClient(m.Nick!);
            if (Find(m[0]) is not { } other) return;
            other.PutUser(MakeUser(m.Nick!, "") with { Account = Has("extended-join") ? AccountOrNull(m[1]) : null });
            JoinPart(other, m.Nick!, true, T("{0} ({1}) ist beigetreten", m.Nick, UserHost(m)));
            GuardAgainstJoins(other, m.Nick!);
            RaiseScriptEvent(ScriptEvent.Join, other, m.Nick!, "");
            return;
        }

        _hostMask = m.Prefix ?? "";
        var known = Find(m[0]);
        var channel = known ?? Create(ConversationKind.Channel, m[0]);
        channel.IsJoined = true;
        channel.PendingNames = null;
        if (_pendingKeys.Remove(Features.Fold(m[0]), out var key)) channel.Key = key;
        Event(channel, T("Du bist {0} beigetreten", m[0]));
        if (known is null) ActivationRequested?.Invoke(channel);
        Post($"MODE {m[0]}");
        AskWho(m[0]);
        AskLatest(m[0]);
    }

    private readonly Dictionary<string, string> _pendingKeys = [];
    /// <summary>Channels, deren Nutzerliste mit /names auch im Chat erscheinen soll.</summary>
    private readonly HashSet<string> _shownNames = [];
    /// <summary>Channels, deren Modi mit /mode auch im Chat erscheinen sollen.</summary>
    private readonly HashSet<string> _shownModes = [];

    private void OnPart(IrcMessage m)
    {
        if (Find(m[0]) is not { } channel) return;
        if (IsMe(m.Nick))
        {
            Conversations.Remove(channel);
            return;
        }
        channel.RemoveUser(m.Nick!);
        SetTyping(channel, m.Nick!, "done");
        JoinPart(channel, m.Nick!, false, T("{0} hat den Channel verlassen{1}", m.Nick, Reason(m[1])));
        RaiseScriptEvent(ScriptEvent.Part, channel, m.Nick!, m[1]);
    }

    private void OnQuit(IrcMessage m)
    {
        ForgetClient(m.Nick!);
        StopTyping(m.Nick!);
        RememberSplit(m.Nick!, m[0]);
        EndEncryptionWith(m.Nick!, T("Die Verschlüsselung ist beendet, weil {0} nicht mehr da ist.", m.Nick));
        foreach (var conversation in Conversations)
        {
            var isQuery = conversation.Kind == ConversationKind.Query && Features.Same(conversation.Name, m.Nick!);
            if (conversation.RemoveUser(m.Nick!) || isQuery)
                JoinPart(conversation, m.Nick!, false, T("{0} hat das Netz verlassen{1}", m.Nick, Reason(m[0])));
        }
        RaiseScriptEvent(ScriptEvent.Quit, Status, m.Nick!, m[0]);
    }

    private void OnNick(IrcMessage m)
    {
        var isMe = IsMe(m.Nick);
        if (isMe)
        {
            Nick = m[0];
            Info(Status, T("Du heißt jetzt {0}", m[0]));
        }

        if (_usesThisClient.Remove(Features.Fold(m.Nick!))) _usesThisClient.Add(Features.Fold(m[0]));

        foreach (var conversation in Conversations)
        {
            if (conversation.Kind == ConversationKind.Query && Features.Same(conversation.Name, m.Nick!))
            {
                Event(conversation, T("{0} heißt jetzt {1}", m.Nick, m[0]));
                var oldName = conversation.Name;
                conversation.Name = m[0];
                Renamed?.Invoke(conversation, oldName);
                // Unter dem neuen Nick kann ein anderer Schlüssel bekannt sein.
                if (conversation is { Encryption: EncryptionState.On, Channel: { } secure }) conversation.Trust = Identity!.Check(ContactOf(conversation), secure.RemoteKey);
            }
            if (conversation.FindUser(m.Nick!) is not { } user) continue;
            conversation.RemoveUser(user.Nick);
            conversation.PutUser(user with { Nick = m[0] });
            Event(conversation, isMe ? T("Du heißt jetzt {0}", m[0]) : T("{0} heißt jetzt {1}", m.Nick, m[0]));
        }
        RaiseScriptEvent(ScriptEvent.Nick, Status, m.Nick!, m[0]);
    }

    private void OnKick(IrcMessage m)
    {
        if (Find(m[0]) is not { } channel) return;
        if (IsMe(m[1]))
        {
            channel.IsJoined = false;
            channel.Users = [];
            channel.Add(new(LineKind.Error, "", T("{0} hat dich aus dem Channel geworfen{1}", m.Nick, Reason(m[2])), true));
            return;
        }
        channel.RemoveUser(m[1]);
        Event(channel, T("{0} hat {1} aus dem Channel geworfen{2}", m.Nick, m[1], Reason(m[2])));
        RaiseScriptEvent(ScriptEvent.Kick, channel, m[1], m[2]);
    }

    private void OnMode(IrcMessage m)
    {
        if (Find(m[0]) is not { Kind: ConversationKind.Channel } channel)
        {
            Info(Status, T("Modus von {0}: {1}", m[0], string.Join(' ', m.Parameters.Skip(1))));
            return;
        }

        var adding = true;
        var next = 2;
        var changesChannel = false;
        foreach (var mode in m[1])
        {
            if (mode is '+' or '-')
            {
                adding = mode == '+';
                continue;
            }
            var parameter = Features.ModeTakesParameter(mode, adding) ? m[next++] : "";
            if (!Features.PrefixModes.Contains(mode)) changesChannel = true;
            else if (channel.FindUser(parameter) is { } user)
                channel.PutUser(MakeUser(user.Nick, adding ? user.Modes + mode : user.Modes.Replace(mode.ToString(), "")) with { IsAway = user.IsAway, Account = user.Account });
        }

        Event(channel, T("{0} setzt Modus {1}", m.Nick, string.Join(' ', m.Parameters.Skip(1))));
        if (changesChannel) Post($"MODE {channel.Name}");
    }

    /// <summary>Sendet, ohne das Lesen aufzuhalten, falls der Flutschutz gerade wartet.</summary>
    private async void Post(string line)
    {
        try { await SendAsync(line); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or ArgumentException) { }
    }

    private void OnNames(Conversation channel, string names)
    {
        channel.PendingNames ??= [];
        foreach (var entry in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var full = entry.TrimStart([.. Features.PrefixSymbols]);
            var modes = entry[..^full.Length].Select(s => Features.PrefixModes[Features.PrefixSymbols.IndexOf(s)]);
            var nick = full.Split('!', 2)[0]; // userhost-in-names hängt den Host an.
            var known = channel.FindUser(nick);
            channel.PendingNames.Add(MakeUser(nick, modes.ToList()) with { IsAway = known?.IsAway ?? false, Account = known?.Account });
        }
    }

    private bool IsMe(string? nick) => nick is not null && Features.Same(nick, Nick);

    private static void Event(Conversation conversation, string text) => conversation.Add(new(LineKind.Event, "", text));

    private void JoinPart(Conversation conversation, string nick, bool joined, string text)
    {
        if (JoinParts == JoinPartMode.Hide) return;
        if (JoinParts == JoinPartMode.Summary && conversation.Kind == ConversationKind.Channel) conversation.AddPresence(nick, joined, text);
        else Event(conversation, text);
    }

    private static void Info(Conversation conversation, string text) => conversation.Add(new(LineKind.Info, "", text));

    private static string UserHost(IrcMessage m) => m.Prefix!.Split('!', 2) is [_, var host] ? host : "";

    private static string Reason(string text) => text.Length > 0 ? $" ({text})" : "";

    private static string UnixTime(string seconds) =>
        long.TryParse(seconds, out var value) && value is >= 0 and < 253402300800
            ? DateTimeOffset.FromUnixTimeSeconds(value).LocalDateTime.ToString(T("dd.MM.yyyy HH:mm"))
            : T("unbekannt");
}
