# Modern IRC Client

**English** · [Deutsch](README.de.md)

An IRC client for Windows and Linux that follows RFC 2812, with the things you expect from a chat program today. Built with C# and [Uno Platform](https://platform.uno).

![The client with a channel list, a chat and an inline image preview](website/public/img/chat-en.webp)

## Download

Get the latest version from the [releases page](https://github.com/diKsens/modern-irc-client/releases/latest):

- **Windows:** `ModernIrcClientApp-win-Setup.exe`, no administrator rights needed. The installer is not signed, so Windows warns you on first start.
- **Linux:** `ModernIrcClientApp.AppImage`. Video previews need VLC.

The installed client updates itself. You can turn that off in the settings.

## Features

- Several networks, TLS, automatic reconnect, login via SASL or services such as NickServ and Q, server password
- Your own services and commands that run automatically after connecting
- Channels, private chats, topic, user list with context menu, channel search
- A modern chat layout with avatars and grouped messages, or compact like mIRC; mIRC colours, themes and a theme editor
- Replies and reactions that add no extra lines for people using other clients
- Several chats side by side, your own folders and pinned chats
- Inbox for mentions, bookmarks, notes, friends list, logs, notifications
- Previews for images, videos, links and text, limited to sites you trust
- Share images, long texts and code through a server of your choice
- Encrypted private chats between users of this client
- DCC file transfer and chat
- Channel moderation with a ban list and flood protection
- Scripts in Python, JavaScript and mIRC format
- Bouncer support (modern-irc-bouncer, ZNC, soju)
- Quick access with Ctrl+K, search through the history with Ctrl+F, freely assignable keyboard shortcuts
- All RFC 2812 commands except `SERVICE` (`/help`)
- English and German user interface

The client uses the finished IRCv3 extensions as far as the server offers them (details in the [usage guide](docs/en/USAGE.md#ircv3)). Servers without IRCv3 work as before.

## Documentation

| Guide | Contents |
|---|---|
| [Usage](docs/en/USAGE.md) | Replies, folders, history, previews, DCC, moderation, themes, backup, updates |
| [Security](docs/en/SECURITY.md) | Encrypted chats, passwords, login rules |
| [Sharing](docs/en/SHARING.md) | Uploading images and texts |
| [Scripting](docs/en/SCRIPTING.md) | Script API and examples |
| [Bouncer](docs/en/BOUNCER.md) | modern-irc-bouncer, ZNC and soju |

## Bouncer (modern-irc-bouncer, ZNC, soju)

The client works with our own bouncer [modern-irc-bouncer](https://github.com/diKsens/modern-irc-bouncer#readme) (early stage), with ZNC and with soju. An optional ZNC module shares the read state between devices and keeps a searchable archive. See the [bouncer guide](docs/en/BOUNCER.md).

## Building from source

You need the .NET 10 SDK.

```sh
dotnet run --project IrcClient -f net10.0-desktop
dotnet test IrcClient.Core.Tests
```

To translate the client, see [Translating](docs/en/TRANSLATING.md).

## Licence

© 2026 diKsens. Modern IRC Client is licensed under the GNU General Public License version 3, see [LICENSE](LICENSE). It comes without any warranty; details are in sections 15 and 16 of the licence. Bundled libraries have their own licences, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
