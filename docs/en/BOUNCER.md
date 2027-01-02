# Bouncer (modern-irc-bouncer, ZNC, soju)

[Deutsch](../BOUNCER.md) · [Back to overview](../../README.md)

A bouncer stays connected to the network for you and delivers what you missed when you connect again.

## Our own bouncer

Our own bouncer, [modern-irc-bouncer](https://github.com/diKsens/modern-irc-bouncer#readme), is still at an early stage. With it, right-click the network in the sidebar and choose "Manage bouncer …":

- **Networks:** add, change, remove, reconnect, fallback servers, channels, auto-op and away. Only the bouncer's admin adds new networks and sets server addresses; everyone else chooses from the admin's networks and enters their own nick, password and channels. Saved passwords are never shown, only replaced or deleted.
- **Devices:** see paired devices, revoke them and create codes for new ones.
- **Files:** whose files the bouncer accepts while no device is connected.
- **Scripts:** everyone can start, stop and reload scripts for themselves. Only the admin can upload (a file from the computer or one of their own scripts), create, edit and delete them, because scripts run with the bouncer's rights. Uploaded scripts are offered to all users and stay stopped until started. You become an admin on the server with `modern-irc-bouncer admin bouncer.json <user> on`.

Every logged-in device may manage the bouncer.

## ZNC and soju

Create one server entry per network, with the bouncer's address and port:

- **ZNC:** `user/network:password` as "Server password".
- **soju:** `user/network@device` as "Account", plus the account password (SASL).

The bouncer manages channels and NickServ, so neither needs to be entered in the client.

- Replayed messages appear with their original time (IRCv3 `server-time`). They don't raise notifications and don't trigger scripts, CTCP replies or DCC offers.
- Messages you write to channels from another device appear as yours. Private messages you wrote there are missing without the module below.
- End-to-end encrypted messages from the time without a connection cannot be read.
- ZNC only keeps 50 lines per channel unless you enlarge the buffer.

Tested with ZNC, not with soju.

## Shared read state (ZNC module)

With the module [`znc/modernirc.py`](../../znc/modernirc.py), what you have read on one device is read on all of them, and your own private messages appear on the others too.

1. Copy `modernirc.py` to `~/.znc/modules/` on the machine running ZNC (the container below already contains it).
2. Once: `/msg *status LoadMod modpython` (needs ZNC with Python support, on Debian the package `znc-python`).
3. Per network: `/msg *status LoadMod --type=network modernirc`.

Per network the module stores the read state, at most 100 of your own private messages from the last 24 hours, and the archive on the bouncer. It does not store messages to services such as NickServ or encrypted messages. Other clients notice nothing.

## Long-term archive

The same module writes messages from channels and private chats to an SQLite file, per user and network (`users/<user>/networks/<network>/moddata/modernirc/archive.db` in the ZNC data folder). The client's search (Ctrl+F) shows these hits marked "Archive", and a click shows the lines before and after. Scrolling to the very top of a channel or private chat (mouse wheel) loads older messages. Joins and topics are not archived.

The archive is on as soon as the module is loaded and keeps everything. You can configure it from the client:

| Command | Effect |
|---|---|
| `/msg *modernirc status` | Count, oldest entry, settings |
| `/msg *modernirc keep 90` | Keep only the last 90 days, `keep 0` everything |
| `/msg *modernirc exclude #channel` | Stop recording this channel or nick, `include` reverts it |
| `/msg *modernirc off` / `on` | Turn the archive off and on again |

Whoever administers the server can read all users' archives. Networks where some people still write Latin-1 need a fallback encoding in ZNC, otherwise their umlauts are lost: `/msg *status LoadMod controlpanel`, then `/msg *controlpanel SetNetwork Encoding $me $net ^ISO-8859-15`.

## ZNC as a container

[`znc/`](../../znc/) contains a `Dockerfile` and `compose.yml` for ZNC with the module, without a compiler (about 50 MB compressed):

```sh
cd znc
docker compose build
docker compose run --rm znc --makeconf   # create user, password, port and network
docker compose up -d
```

Then load `modpython` and, per network, `modernirc` as above. The container uses the host's network so that ZNC can use its addresses as vhost (`/msg *status SetBindHost <address>`).
