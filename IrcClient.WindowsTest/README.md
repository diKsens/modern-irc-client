# Windows test

[Deutsch](README.de.md)

Clicks through the main points of the test checklist in the finished Windows client, through UI Automation. It runs in the Build workflow before a release; if one point fails, nothing is released. It needs no real network and no credentials: `setup.ps1` builds [Ergo](https://github.com/ergochat/ergo) and [modern-irc-bouncer](https://github.com/diKsens/modern-irc-bouncer) (current `main`) on the build machine, and a second user is simulated.

Covered: first start, TLS, channel and private messages, drafts, inbox, reactions, replies, receiving a file over DCC, client certificate, NickServ window, pairing with the bouncer, missed messages, problem report, the large dialogs, settings after a restart.

Not covered: real services such as Q, public networks, sending files, previews, video, installer and update (tested separately), look and feel.

Run it only on a throwaway machine: it **deletes the client's settings** and installs a test certificate, and refuses to start outside of CI. To run it without releasing anything, start the Build workflow on a branch. After a failure the log has the window contents, and the artifact `Windows-Test` has screenshots.

New dialogs need no special code: the test finds controls by their visible German label or `x:Name`.
