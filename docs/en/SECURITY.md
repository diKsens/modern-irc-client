# Encryption and passwords

[Deutsch](../SICHERHEIT.md) · [Back to overview](../../README.md)

## Encrypted private chats

- The open lock at the top of a private chat offers encryption to the other person. It only starts once they agree. The client first asks via CTCP VERSION whether they use it too, so classic clients never receive unreadable text.
- While the connection is being set up, or after encryption was aborted, nothing is sent until you start again or explicitly continue unencrypted. The same applies if you decline a new request in an encrypted chat.
- Network and nicks are part of the handshake, so nobody can pass on a request under their own name. If a nick changes in the middle of it, you have to ask again.
- "Verify" shows a safety number. If both see the same one, nobody is in between. If the key for a nick changes later, the client warns you and only sends after you confirm.
- The server still sees who writes to whom and when, and how long the messages are. DCC, including files, is not encrypted.
- Without the matching setting, encrypted messages are not written to the log or into notification texts, and previews only load on click. The client asks before bookmarking one, because bookmarks are stored readable. Scripts see the readable text.
- Protocol: Noise_XX_25519_ChaChaPoly_SHA256 with [Noise.NET](https://github.com/Metalnem/noise) and libsodium; every connection gets new keys. Noise.NET has not changed since 2018, and this client has not had an independent audit. Your own key is stored in `schluessel.json` in the settings folder.

## Client certificate

Under "Networks" you can identify with your own certificate per network (CertFP, TLS only). The client creates it when you turn it on and shows the fingerprint to register with the server, NickServ or your bouncer. The key is stored without a password in the client's `zertifikate` folder and is not part of backups. A new computer gets a new certificate. "Import certificate" takes over a PEM file with certificate and key that was created elsewhere.

If your bouncer supports pairing, "Networks" > "Pair with a bouncer" and its one-time code are enough. The client creates the certificate and adds the networks, no password needed.

## Passwords

- The client only saves passwords if you enable it for a network, and then in the system's password store: Credential Manager on Windows, the keyring on Linux (libsecret with GNOME Keyring or KWallet). They are never in the settings or in backups. Without such a store, saving is not available.
- A saved password only applies to the server you entered it for, and without TLS only after you agree. If you turn saving off or remove the network, it is deleted.
- Other programs and scripts running under your user account can usually read the password store too.
- Without TLS the client asks before sending a password.
- If SASL is not possible, it sends the password only to services you have set up for the network, see below.
- For messages to NickServ, to configured services and to addresses such as `Q@CServe.quakenet.org`, the window and the log only show the first word.

## Services and rules after connecting

In the connect dialog every network has a list of rules under "After connecting" that run in order, also after a reconnect. NickServ is one of them and can be left out.

- There are templates for NickServ, Q (QuakeNet), X (Undernet) and AuthServ (GameSurge). "Custom service" sends a message to any recipient, "Custom command" runs a line such as `/mode $me +i`. Rules can be copied from other networks.
- Placeholders: `$me` is your nick, `$konto` your account (otherwise the nick), `$passwort` the account password. `[$konto]` is dropped if no account is entered.
- Rules run before or after joining the channels, optionally with a pause afterwards, so the service already knows you when you join.
- Rules with `$passwort` need an entered or saved password, so with automatic connecting they only run if you saved it. After a SASL login they are unnecessary and skipped. In commands, `$passwort` only works with `/raw`, e.g. `/raw AUTH $konto $passwort`.
- Enter services with their server where possible (`Q@CServe.quakenet.org`). In networks without that service anyone can take a nick without a server and receive your password that way.
