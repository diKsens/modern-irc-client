# Scripts

[Deutsch](../SKRIPTE.md) · [Back to overview](../../README.md)

Scripts are in the `scripts` folder of the settings and are edited and enabled in the client under **Scripts**.
The file extension determines the language.

| Extension | Language | Engine |
| --- | --- | --- |
| `.py` | Python 3.4 with some newer features such as f-strings | IronPython, with standard library. Packages with C code such as NumPy don't run. |
| `.js` | Current JavaScript | Jint, without direct access to files and network |
| `.mrc` | Aliases, events and menus in mIRC format, without `if` and variables | built in |

Each script runs in its own thread. A call that takes longer than 5 seconds is stopped.
Each script can send 30 commands or messages per minute.

**Scripts run with your user rights.** Python can read files and start programs.
If a script wants to send a file with `/dcc send`, the client asks first.

## Sending system information

**Scripts → New → System info (/sys)** contains a ready-made Python script. Like every new script it is off until you enable it.

| Input | Effect |
| --- | --- |
| `/sys` | Sends one line with CPU, RAM, GPU, operating system and uptime |
| `/sys cpu ram` | Sends only these values |
| `/sys test` | Shows the line only to you |

The `SHOW` list at the top of the script defines what `/sys` shows without arguments. Computer name, user name, IP address and serial numbers are not read.

On Windows the values come from PowerShell, on Linux from `/proc`, `/sys` and `lspci`. Graphics card load and temperature are available for NVIDIA (`nvidia-smi`) and on Linux also for AMD.
Whatever can't be read is left out of the line.

## The `irc` object

| Call | Meaning |
| --- | --- |
| `command(name, function)` | New command `/name` |
| `on(event, function)` | React to `text`, `action`, `notice`, `join`, `part`, `kick`, `nick`, `quit` or `connect` |
| `menu(menu, title, function)` | Entry in the `nicklist`, `channel` or `query` context menu |
| `msg(target, text)`, `notice(target, text)` | Message to a nick or channel |
| `reply(text)` | Message in the window of the event |
| `exec(line)` | Runs an input line, e.g. `/join #test` |
| `echo(text)` | Shows text only to you |
| `users(channel)`, `channels()` | Lists |
| `me`, `network`, `channel` | Your nick, the network, the current channel |

The function receives an event `e` with `e.nick`, `e.channel`, `e.text`, `e.args` and `e.reply(text)`.
For `nick` the text is the new name, for `kick` the nick is the person who was kicked.

## Examples

To try an example: choose the language under **Scripts → New**, replace the content, save and enable the script.

None of the examples writes to a channel or to others by itself. Whatever reacts to events only shows something to you.
Keep it that way in your own scripts: automatic replies appear in everyone else's window.

### decide.py

`/decide Pizza, Pasta, Salad` picks one and writes the result to the chat.

```python
import random

def decide(e):
    options = [o.strip() for o in e.text.split(",") if o.strip()]
    if len(options) < 2:
        irc.echo("Usage: /decide Pizza, Pasta, Salad")
        return
    irc.reply(f"The choice is: {random.choice(options)}")

irc.command("decide", decide)
```

### notes.py

`/remember Buy milk` writes a line to the file `irc-notes.txt` in your user folder, `/notes` shows it to you.
Nothing is sent.

```python
import io
import os
import time

PATH = os.path.join(os.path.expanduser("~"), "irc-notes.txt")

def remember(e):
    if not e.text:
        irc.echo("Usage: /remember text")
        return
    with io.open(PATH, "a", encoding="utf-8") as f:
        f.write(time.strftime("%Y-%m-%d %H:%M ") + e.text + "\n")
    irc.echo("Noted.")

def show(e):
    if not os.path.exists(PATH):
        irc.echo("No notes yet.")
        return
    with io.open(PATH, encoding="utf-8") as f:
        for line in f.read().splitlines()[-10:]:
            irc.echo(line)

irc.command("remember", remember)
irc.command("notes", show)
```

### talkers.js

Counts who writes how much while the script is running. `/talkers` shows you the five most active people in the channel.

```javascript
const counts = {};

irc.on("text", e => {
  if (!e.channel) return;
  const channel = counts[e.channel] ??= {};
  channel[e.nick] = (channel[e.nick] ?? 0) + 1;
});

irc.command("talkers", () => {
  const list = Object.entries(counts[irc.channel] ?? {}).sort((a, b) => b[1] - a[1]).slice(0, 5);
  if (list.length === 0) irc.echo("Nothing counted yet.");
  for (const [nick, count] of list) irc.echo(`${nick}: ${count}`);
});
```

### menu.js

New entries in the context menu of the user list and of channels.

```javascript
irc.menu("nicklist", "Whois", e => irc.exec(`/whois ${e.nick}`));
irc.menu("nicklist", "Send private message", e => irc.exec(`/query ${e.nick}`));
irc.menu("channel", "How many are here?", e => irc.echo(`${e.channel}: ${irc.users(e.channel).length} people`));
```

### shortcuts.mrc

`/lunch` and `/back` set and end your away status, F3 shows the users of the channel.
If someone writes something containing "coffee" in a channel, only you get a hint.

```mirc
alias lunch { away Lunch break }
alias back { away }
alias F3 { names }

on *:TEXT:*coffee*:#:{ echo ☕ $nick is talking about coffee in $chan }

menu query {
  Tell the time:say It is $time here
}
```
