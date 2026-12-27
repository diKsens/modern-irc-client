# Usage

[Deutsch](../BEDIENUNG.md) · [Back to overview](../../README.md)

## Replies and reactions

Replies and reactions never send extra lines to classic clients. A reply is an ordinary message with a short quote, readable in any IRC client:

```
↩ anna "Good morning everyone!": Hello!
```

- The quote is the beginning of the message, at most 30 characters, without colours. Quotation marks inside it become `'`.
- It is matched to that person's newest fitting message.
- Reactions never go to the channel. They are sent as a `NOTICE` to the person who wrote the message. A classic client shows a line such as `[#channel] 👍 → "Good morning everyone!"`, and taking the reaction back adds no further line.
- This client shows that line directly under the message. Recognised users get reactions as CTCP and see them under the message: `REACTION #channel +👍 anna "Good morning everyone!"`, with `-` to take it back. This applies to up to five people in the channel; many servers treat more as flooding.
- A reply or a reaction shows that someone uses this client. A reaction never queries anyone with `CTCP VERSION`, because many classic clients display such a request. So people who have not sent either yet don't see other people's reactions. You can query someone at any time with "Query version" in their menu.
- Both can be turned off in the settings.

## IRCv3

On connecting, the client asks the server what it supports and enables only that. Without IRCv3 everything stays plain RFC 2812.

- **Replies and reactions:** replies from other IRCv3 clients show the quote, their reactions appear under the message. Your replies also carry the reply tag.
- **Reactions for everyone:** if the network supports `message-tags`, everyone with an IRCv3 client sees your reaction under the message. The person you react to also gets the readable notice until it is known that their client shows tags.\n- **History and read state:** if the server supports `draft/chathistory` (e.g. soju, Ergo, modern-irc-bouncer), the client fetches what you missed after joining and reconnecting, finds private chats with new messages and loads older ones when you scroll up. With `draft/read-marker`, what you read on one device counts as read on all.\n- **Retracting:** if the server offers `draft/message-redaction`, you can retract your own messages, and as an operator those of others. Classic clients still see them, and copies in logs, inbox or bookmarks stay. Editing is not possible, IRCv3 has nothing for it yet.\n- **Typing indicator:** who is typing is shown above the input box. Others see that you are typing only after you enable it in the settings.
- **User list:** people who are away are dimmed, hovering shows their account.
- **Your own messages:** with `echo-message` they get the server's message ID, so others can reply and react to them.
- **Friends:** if the server supports `MONITOR`, it reports right away who comes and goes.
- **Enforced encryption (`sts`):** if a server requires TLS, the client reconnects encrypted and remembers it.
- Also: SASL, `server-time`, bot labels, invitations of others, readable server replies (`FAIL`, `WARN`, `NOTE`).

## Several chats at once

- Ctrl+click in the chat list, or the right-click menu, opens a chat next to the current one, up to four side by side. Each view has its own input box. The user list belongs to the view you are working in.
- The right-click menu can also give a chat its own window. If you close it, the chat stays in the list.
- A chat is only ever open in one place. If you select it again, the focus moves there.

## Folders and pinned chats

The folder button above the chat list switches between "By network" and "In folders". The folder view shows pinned chats at the top, then your own folders, then everything else by network.

- Right-click a chat: pin it, put it in a folder, move it up or down.
- Right-click a heading: sort by name, move, rename or delete the folder. The chats of a deleted folder stay open.
- A folder remembers its chats even when they are closed or not connected. Folders are stored in the settings and therefore also in the backup.

## History, notifications and saved items

- People joining or leaving are summarised in one line. A click shows all details. In the settings you can also choose single messages or none. The log always contains every message separately, unless you choose "Don't show".
- Keywords count as a mention, like your own nick, but only as whole words. During quiet hours there are no notifications and no sounds.
- With a right-click in the chat list, a chat notifies you about every message, only about mentions, or not at all.
- The bell opens the inbox (up to 300 entries) and the bookmarks (up to 2000). The inbox lists mentions, replies and private messages from all networks. Each private chat has one entry there that jumps to the first unread message. The number on the bell counts unread items; muted chats don't count.
- The star on a message sets a bookmark. Without logs the client only remembers the inbox until you quit, and encrypted messages are only written there with their text if encrypted chats are saved too.
- Right-click a person to add notes about a nick.
- All of this stays on your own computer.

## Media overview

- The picture button in a channel's header shows all its images, videos, links and files, newest first. You can also reach it with Ctrl+K.
- It is built from the open chat and the channel's logs. Each link appears once, with its latest mention. "Files" are links to files such as ZIP or PDF, not DCC transfers.
- The overview only loads by itself from sites on the whitelist, even if previews in the chat are set to "Always". Otherwise a tile loads after you click "Load preview". If previews are off or a type is deselected, you only get a list and nothing is fetched.
- The speech bubble on each entry takes you to the message.

## Previews

A preview of the first link appears under a message: an image, a video or a card with title and description. A click opens images and videos large, YouTube and web pages in the browser.

If the link leads to a text (code, Markdown, a log, for example on dpaste.com or Zipline), the card shows the first ten lines, with highlighted code and formatted Markdown. A click shows the whole text with "Copy" and "Open in browser". At most 256 KB are loaded, and images in Markdown never. For the whitelist, texts count as web pages; they can be turned off separately.

- Loading a preview reveals your IP address to the server behind the link. The client therefore loads by itself only from sites on the whitelist, otherwise after a click. You can change this in the settings, and turn previews off entirely or separately for images, videos and web pages.
- Previews never request addresses in your local network, not even while playing videos. Size, time and image dimensions are limited.
- On Windows the video library is included; on Linux VLC must be installed.

### Whitelist

The whitelist is in `vorschau-whitelist.yaml` in the settings folder: `%LocalAppData%\ModernIrcClient` on Windows, `~/.local/share/ModernIrcClient` on Linux. The program folder is replaced by every update, this folder is not. On first start it contains well-known services such as YouTube, Imgur and Wikipedia.

The types are written in German in the file: `bilder` (images), `videos` and `webseiten` (web pages).

```yaml
whitelist:
  - imgur.com                       # everything, including subdomains
  - example.org: [bilder, videos]   # only these types
  - ads.example.org: []             # never by itself, even though example.org is listed
```

- "Settings", then "Edit whitelist …": add and remove sites and allow them per type. Right-clicking "Load preview" in the chat puts the site on the list.
- "Import …" adds the entries of another file and shows what is new first. Nothing is removed. Without a file dialog you can type the full path into the input box. To share your list, just pass on the file.
- Changes made in an editor apply to new messages without a restart. When the client saves, comments and order are kept. It skips unusable entries and names them in the dialog. If the whole file is damaged, nothing loads by itself.
- An entry only applies to `https` links, and redirects must lead to listed sites too.
- If a new version brings more services, "Add default list" adds them. An update never changes the file by itself.

## DCC

DCC connects two computers directly, without the IRC server. You have to accept every request yourself. The other side sees your IP address, and the transfer is not encrypted.

- Without an open port the client offers passive DCC; the other side must then be reachable.
- With your own port anyone can connect there. If the address does not recognisably match the nick, the client asks before connecting.
- On Windows, received files are marked as coming from the internet so that SmartScreen can warn about them.
- If both are behind a router, at least one side has to forward a port there and enter it in the settings.
- Interrupted downloads stay in the download folder as `.teil` files. If the same nick offers the file again, it continues from there (`DCC RESUME`).

## Moderating channels

- The "Channel" button above the chat (or right-click a channel, then "Manage channel"): topic, modes, key, user limit and ban list in one window. Without operator rights you can only look, except for the topic in channels without +t.
- Automatic protection is off until you turn it on for a channel. It kicks people who write too fast, optionally with a temporary ban on the host, or closes the channel for a while after a wave of joins (`+i`). People returning after a netsplit don't count as a wave.
- It only runs while the client is open and you are an operator. If you quit before it ends, the ban and `+i` stay until someone removes them. If many people share a host, for example with web chats, a ban hits all of them.

## NickServ, ChanServ and Q

Right-click the network or a channel to open the services as a window: Q on QuakeNet, NickServ and ChanServ elsewhere. "Manage channel" has a button that leads there, for example to get op.

- NickServ: log in, regain your nick, register an account, change password and email, add a certificate, delete the account.
- ChanServ: get op, access rights, bans, topic and settings, register a channel, transfer or drop it.
- Q: log in and account, access rights (CHANLEV), bans, channel flags, modes and welcome message.

The service's replies appear in the same window. Anything hard to undo asks first. Passwords are not shown or logged. The window sends nothing on its own. The NickServ and ChanServ commands are those of Libera.Chat (Atheme); other networks differ in places.

## Themes

The settings offer ready-made themes, among them mIRC Classic, Nord, Dracula and High contrast. "Edit …" next to the selection opens the theme editor: colours, font and font size of the chat change immediately, and built-in themes are saved as your own copy. Every `.json` file in the theme folder appears in the selection and can also be edited by hand. Only `background` and `text` are required; there are also `name`, `panel`, `accent`, `link`, `mention`, `nicks`, `font` and `fontSize`. When the editor overwrites a file, the old content is kept next to it as `.alt`. The client automatically makes text, link and nick colours that are too faint readable.

## Backup

- "Settings", then "Back up or restore …": networks, settings, themes, scripts, notes, bookmarks and the preview whitelist in one ZIP file. Passwords are never included, not even saved ones. Logs, inbox and the key for encrypted chats are left out on purpose.
- A backup is read at the next start; the previous state is then kept in the folder `sicherungen`. Download folder, DCC settings and update source stay those of the computer.
- Scripts from someone else's backup can access your files, and rules can send your password to others. Only restore your own.

## Problem report

If something goes wrong: Settings > Program > **Problem report**. You see the whole report before you copy or save it. Nothing is ever sent on its own.

It contains the version, your system, the main switches, details about the connections and the latest errors. It does not contain chats, nicks, channel names, passwords or your own server addresses. After an unexpected error the client shows the report once at the next start.

## Updates

The installed version looks for updates at start and every six hours, downloads them in the background and installs them on restart or exit. You can turn this off in the settings. `UpdateSource` in `settings.json` takes a folder or an HTTPS address as another source.
