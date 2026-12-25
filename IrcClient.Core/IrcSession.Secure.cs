using System.Security.Cryptography;
using System.Text;

namespace IrcClient.Core;

public enum EncryptionState
{
    Off,
    /// <summary>Per CTCP VERSION wird geprüft, ob die Gegenseite diesen Client nutzt.</summary>
    Checking,
    /// <summary>Angefragt, die Gegenseite muss noch zustimmen.</summary>
    Offered,
    /// <summary>Die Gegenseite fragt an, der Nutzer muss noch zustimmen.</summary>
    Incoming,
    /// <summary>Zugestimmt, der Aufbau läuft noch.</summary>
    Confirming,
    On,
    /// <summary>Abgebrochen. Bis zur Entscheidung des Nutzers wird nichts gesendet, damit nichts versehentlich unverschlüsselt rausgeht.</summary>
    Ended,
}

/// <summary>
/// Verschlüsselte private Chats. Beide Seiten müssen ausdrücklich zustimmen. Alles läuft als CTCP und nur an Leute, deren Client
/// als dieser hier erkannt ist, klassische Clients bekommen also nie unlesbaren Text. Was automatisch beantwortet werden kann, geht
/// als PRIVMSG raus, automatische Antworten als NOTICE. Auf eine NOTICE folgt nach RFC 2812 nie eine weitere.
/// </summary>
public sealed partial class IrcSession
{
    private const string SecureCommand = "E2E";
    private const byte SecureText = 0, SecureAction = 1, SecureReaction = 2;

    /// <summary>null, wenn der eigene Schlüssel fehlt. Dann gibt es keine Verschlüsselung.</summary>
    public SecureIdentity? Identity { get; set; }
    /// <summary>Ob andere einen verschlüsselten Chat anbieten dürfen.</summary>
    public bool AcceptSecureOffers { get; set; } = true;

    /// <summary>Jemand bietet einen verschlüsselten Chat an.</summary>
    public event Action<Conversation>? SecureOffered;

    /// <summary>Bietet der Gegenseite Verschlüsselung an, wenn sie diesen Client nutzt.</summary>
    public async Task StartEncryptionAsync(Conversation query)
    {
        if (query.Kind != ConversationKind.Query || query.Encryption is not (EncryptionState.Off or EncryptionState.Ended)) return;
        if (Identity is not { } identity)
        {
            query.AddError(T("Verschlüsselung geht nicht, weil dein Schlüssel nicht geladen werden konnte."));
            return;
        }
        if (!_registered)
        {
            query.AddError(T("Dafür musst du verbunden sein."));
            return;
        }

        var before = query.Encryption;
        try
        {
            if (!UsesThisClient(query.Name))
            {
                query.Encryption = EncryptionState.Checking;
                await LookupAsync([query.Name]);
                if (query.Encryption != EncryptionState.Checking) return; // Abgebrochen, oder die Gegenseite war schneller.
                if (!UsesThisClient(query.Name))
                {
                    query.Encryption = before;
                    query.AddError(T("{0} nutzt diesen Client nicht oder antwortet nicht. Verschlüsselt schreiben geht nur, wenn beide ihn nutzen.", query.Name));
                    return;
                }
            }
            ResetChannel(query, new(isInitiator: true, identity.PrivateKey, Binding(Nick, query.Name)), EncryptionState.Offered);
            await SendSecureAsync(query.Name, "OFFER", query.Channel!.WriteHandshake());
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            ResetChannel(query, null, before);
            query.AddError(T("Die Anfrage wurde nicht gesendet: {0}", ex.Message));
        }
    }

    /// <summary>Nimmt ein Angebot der Gegenseite an.</summary>
    public async Task AcceptEncryptionAsync(Conversation query)
    {
        if (query.Encryption != EncryptionState.Incoming) return;
        try
        {
            var answer = query.Channel!.WriteHandshake();
            query.Encryption = EncryptionState.Confirming;
            await SendSecureAsync(query.Name, "ACCEPT", answer);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or CryptographicException)
        {
            EndEncryption(query, T("Der verschlüsselte Chat kam nicht zustande: {0}", ex.Message));
        }
    }

    /// <summary>Beendet, lehnt ab oder bricht ab, je nach Stand. Danach geht alles wieder unverschlüsselt, außer nach dem Ablehnen in einem geschützten Chat.</summary>
    public async Task StopEncryptionAsync(Conversation query)
    {
        var state = query.Encryption;
        if (state == EncryptionState.Off) return;
        // Wer eine fremde Anfrage ablehnt, hat damit nicht erlaubt, einen bisher geschützten Chat offen weiterzuführen.
        var staysGuarded = state == EncryptionState.Incoming && query.IsGuarded;
        ResetChannel(query, null, staysGuarded ? EncryptionState.Ended : EncryptionState.Off);
        if (state == EncryptionState.On) query.AddInfo(T("Du hast die Verschlüsselung beendet. Ab jetzt schreibt ihr unverschlüsselt."));
        if (state is EncryptionState.Checking or EncryptionState.Ended || !_registered) return;
        try { await SendSecureAsync(query.Name, "END"); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException) { }
    }

    /// <summary>Zum Vergleichen über einen anderen Weg, leer ohne verschlüsselte Verbindung.</summary>
    public string SafetyNumber(Conversation query) =>
        Identity is { } identity && query.Channel is { IsReady: true } channel ? SecureChannel.SafetyNumber(identity.PublicKey, channel.RemoteKey) : "";

    /// <summary>Merkt sich den jetzigen Schlüssel der Gegenseite.</summary>
    /// <param name="isVerified">Ob der Nutzer die Sicherheitsnummer verglichen hat.</param>
    public void TrustKey(Conversation query, bool isVerified)
    {
        if (Identity is not { } identity || query.Channel is not { IsReady: true } channel) return;
        try { identity.Trust(ContactOf(query), channel.RemoteKey, isVerified); }
        catch (IOException ex) { query.AddError(T("Der Schlüssel von {0} wurde nicht gespeichert: {1}", query.Name, ex.Message)); }
        query.Trust = identity.Check(ContactOf(query), channel.RemoteKey);
    }

    private string ContactOf(Conversation query) => $"{_options.Host.ToLowerInvariant()} {Features.Fold(query.Name)}";

    private Task SendSecureAsync(string nick, string type, byte[]? data = null) =>
        SendAsync($"{(type == "END" ? "NOTICE" : "PRIVMSG")} {nick} :\x01{SecureCommand} {type}{(data is null ? "" : " " + Convert.ToBase64String(data))}\x01");

    /// <summary>Beide Seiten müssen dasselbe Netz und dieselben Nicks sehen, sonst könnte jemand eine Anfrage unter seinem Namen weiterreichen.</summary>
    private string Binding(string initiator, string responder) =>
        string.Join('\n', (Features.Network ?? "").ToLowerInvariant(), Features.Fold(initiator), Features.Fold(responder));

    private static void ResetChannel(Conversation query, SecureChannel? channel, EncryptionState state)
    {
        query.Channel?.Dispose();
        query.Channel = channel;
        query.Encryption = state;
    }

    private void EndEncryption(Conversation query, string reason)
    {
        // Ein abgelaufenes Angebot, dem der Nutzer nie zugestimmt hat, braucht keine Entscheidung.
        ResetChannel(query, null, query.IsGuarded ? EncryptionState.Ended : EncryptionState.Off);
        query.AddError(reason);
    }

    /// <summary>Beendet laufende Verschlüsselungen, zum Beispiel weil die Gegenseite weg ist.</summary>
    private void EndEncryptionWith(string nick, string reason)
    {
        if (Find(nick) is { HasEncryption: true } query) EndEncryption(query, reason);
    }

    private void EndAllEncryption(string reason)
    {
        foreach (var query in Conversations.Where(c => c.HasEncryption).ToList()) EndEncryption(query, reason);
    }

    private async Task SaySecurelyAsync(Conversation query, string text, bool isAction)
    {
        RequireSecure(query);
        foreach (var part in IrcText.Split(text, SecureBudget(query)))
        {
            await SendSealedAsync(query, isAction ? SecureAction : SecureText, part);
            query.Add(new(isAction ? LineKind.Action : LineKind.OwnMessage, Nick, part) { IsEncrypted = true });
        }
    }

    private static void RequireSecure(Conversation query)
    {
        if (query.Encryption == EncryptionState.Ended)
            throw new InvalidOperationException(T("Nicht gesendet: Die Verschlüsselung ist beendet. Starte sie neu oder schreib ausdrücklich unverschlüsselt weiter."));
        if (query.Encryption != EncryptionState.On) throw new InvalidOperationException(T("Nicht gesendet: Die Verschlüsselung steht noch nicht."));
        if (query.Trust == KeyTrust.Changed) throw new InvalidOperationException(T("Nicht gesendet: Der Schlüssel von {0} hat sich geändert. Prüfe ihn zuerst.", query.Name));
    }

    private int SecureBudget(Conversation query)
    {
        var encoded = TextBudget("PRIVMSG", query.Name) - $"\x01{SecureCommand} DATA \x01".Length;
        return encoded / 4 * 3 - SecureChannel.Overhead - 1;
    }

    private async Task SendSealedAsync(Conversation query, byte kind, string text)
    {
        RequireSecure(query);
        var sealedText = query.Channel!.Encrypt([kind, .. Encoding.UTF8.GetBytes(text)]);
        try { await SendSecureAsync(query.Name, "DATA", sealedText); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            // Fehlt der Gegenseite eine Nachricht, kann sie auch keine spätere mehr lesen.
            if (query.HasEncryption) EndEncryption(query, T("Die Verschlüsselung ist beendet, weil eine Nachricht nicht gesendet wurde."));
            throw;
        }
    }

    private void OnSecure(string nick, string argument, bool isNotice)
    {
        var fields = argument.Split(' ', 2);
        if (isNotice != (fields[0] is "CONFIRM" or "END")) return;
        var data = new byte[IrcConnection.MaxLineBytes];
        if (!Convert.TryFromBase64String(fields.Length > 1 ? fields[1] : "", data, out var length)) return;
        data = data[..length];
        _usesThisClient[Features.Fold(nick)] = true;

        var query = Find(nick);
        switch (fields[0])
        {
            case "OFFER": OnSecureOffer(nick, data); break;
            case "ACCEPT" when query is { Encryption: EncryptionState.Offered }:
                Try(query, () =>
                {
                    query.Channel!.ReadHandshake(data);
                    Post($"NOTICE {query.Name} :\x01{SecureCommand} CONFIRM {Convert.ToBase64String(query.Channel.WriteHandshake())}\x01");
                    OnSecured(query);
                });
                break;
            case "CONFIRM" when query is { Encryption: EncryptionState.Confirming }:
                Try(query, () =>
                {
                    query.Channel!.ReadHandshake(data);
                    OnSecured(query);
                });
                break;
            case "DATA" when query is { Encryption: EncryptionState.On }: Try(query, () => OnSealed(query, nick, query.Channel!.Decrypt(data))); break;
            case "DATA":
                (query ?? Create(ConversationKind.Query, nick)).AddError(T("{0} hat verschlüsselt geschrieben, aber es besteht keine verschlüsselte Verbindung mehr. Die Nachricht ist nicht lesbar.", nick));
                if (DateTime.UtcNow - _lastCtcpReply < ReplyInterval) break;
                _lastCtcpReply = DateTime.UtcNow;
                Post($"NOTICE {nick} :\x01{SecureCommand} END\x01");
                break;
            case "END" when query is { HasEncryption: true }:
                EndEncryption(query, query.Encryption switch
                {
                    EncryptionState.Offered => T("{0} hat den verschlüsselten Chat abgelehnt.", nick),
                    EncryptionState.Incoming => T("{0} hat die Anfrage zurückgezogen.", nick),
                    _ => T("{0} hat die Verschlüsselung beendet.", nick),
                });
                break;
        }

        void Try(Conversation target, Action read)
        {
            try { read(); }
            catch (CryptographicException)
            {
                EndEncryption(target, target.Encryption == EncryptionState.On
                    ? T("Die Verschlüsselung ist beendet, weil eine Nachricht verändert wurde oder verloren ging.")
                    : T("Der verschlüsselte Chat kam nicht zustande. Vielleicht nutzt die andere Seite eine ältere Version, oder jemand hat die Anfrage weitergereicht."));
                if (!isNotice) Post($"NOTICE {target.Name} :\x01{SecureCommand} END\x01");
            }
        }
    }

    private void OnSecureOffer(string nick, byte[] data)
    {
        var query = Find(nick);
        // Fragen beide gleichzeitig an, gilt das Angebot des alphabetisch ersten Nicks.
        if (query is { Encryption: EncryptionState.Offered } && string.CompareOrdinal(Features.Fold(Nick), Features.Fold(nick)) < 0) return;
        if (Identity is not { } identity || !AcceptSecureOffers)
        {
            if (DateTime.UtcNow - _lastCtcpReply < ReplyInterval) return;
            _lastCtcpReply = DateTime.UtcNow;
            Post($"NOTICE {nick} :\x01{SecureCommand} END\x01");
            return;
        }

        var channel = new SecureChannel(isInitiator: false, identity.PrivateKey, Binding(nick, Nick));
        try { channel.ReadHandshake(data); }
        catch (CryptographicException)
        {
            channel.Dispose();
            return;
        }
        query ??= Create(ConversationKind.Query, nick);
        var state = query.Encryption;
        ResetChannel(query, channel, EncryptionState.Incoming);
        if (state is EncryptionState.Checking or EncryptionState.Offered)
        {
            _ = AcceptEncryptionAsync(query); // Der Nutzer will es selbst gerade einschalten.
            return;
        }
        if (state == EncryptionState.Incoming) return;
        if (state == EncryptionState.On) query.AddError(T("{0} hat die Verschlüsselung neu angefragt. Die bisherige ist damit beendet, bis zu deiner Entscheidung wird nichts gesendet.", nick));
        else query.AddInfo(T("{0} möchte verschlüsselt schreiben.", nick));
        SecureOffered?.Invoke(query);
    }

    private void OnSecured(Conversation query)
    {
        var key = query.Channel!.RemoteKey;
        query.Trust = Identity!.Check(ContactOf(query), key);
        query.Encryption = EncryptionState.On;
        query.AddInfo(T("Ab jetzt schreibt ihr Ende-zu-Ende-verschlüsselt."));
        if (query.Trust == KeyTrust.Changed)
            query.AddError(T("Der Schlüssel von {0} ist ein anderer als beim letzten Mal. Das passiert nach einer Neuinstallation, es kann aber auch jemand anders sein.", query.Name));
        else if (query.Trust == KeyTrust.Unverified) TrustKey(query, isVerified: false);
    }

    private void OnSealed(Conversation query, string nick, byte[] plain)
    {
        if (plain.Length == 0) return;
        var text = Encoding.UTF8.GetString(plain, 1, plain.Length - 1);
        if (plain[0] == SecureReaction)
        {
            OnReaction(nick, text, isEncrypted: true);
            return;
        }
        text = string.Concat(text.Select(c => c is '\r' or '\n' or '\0' or '\x01' ? ' ' : c));
        var isAction = plain[0] == SecureAction;
        query.Add(new(isAction ? LineKind.Action : LineKind.Message, nick, text) { IsEncrypted = true });
        RaiseScriptEvent(isAction ? ScriptEvent.Action : ScriptEvent.Text, query, nick, IrcText.Strip(text));
    }
}
