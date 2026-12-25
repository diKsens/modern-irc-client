using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IrcClient;

/// <summary>Systembenachrichtigungen: unter Windows über ein Symbol im Infobereich, unter Linux über notify-send.</summary>
public sealed partial class Notifier : IDisposable
{
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(3);

    private DateTime _last;
    private nint _window;
    private bool _hasIcon;

    /// <summary>Zeigt höchstens alle drei Sekunden eine Meldung. Liefert false, wenn das System sie ablehnt.</summary>
    public bool Show(string title, string text, bool sound, bool isMessage = true)
    {
        if (DateTime.UtcNow - _last < MinInterval) return true;
        if (isMessage) _last = DateTime.UtcNow; // Ein Onlinestatus soll keine Nachricht verdrängen.

        if (text.Length > 200) text = text[..200] + "…";
        if (OperatingSystem.IsWindows()) return ShowWindows(title, text, sound);
        if (!OperatingSystem.IsLinux()) return false;

        // Der Text kommt aus dem Netz: maskieren, weil notify-send einfaches HTML versteht, und nie als Option lesen.
        var shown = Run("notify-send", "--app-name=Modern IRC Client", "--", title, WebUtility.HtmlEncode(text));
        if (sound) Run("canberra-gtk-play", "-i", "message-new-instant");
        return shown;
    }

    private static bool Run(string program, params string[] arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false });
            return process is not null;
        }
        catch (Win32Exception) { return false; } // Programm ist nicht installiert.
    }

    [SupportedOSPlatform("windows")]
    private bool ShowWindows(string title, string text, bool sound)
    {
        if (_window == 0)
        {
            using var process = Process.GetCurrentProcess();
            _window = process.MainWindowHandle;
            if (_window == 0) return false;
        }

        var data = Create(_window);
        data.Flags = NifIcon | NifTip;
        data.Icon = LoadIcon(0, IdiApplication);
        data.Tip = "Modern IRC Client";
        if (!_hasIcon) _hasIcon = Shell_NotifyIcon(NimAdd, ref data);

        data.Flags = NifInfo;
        data.InfoTitle = title.Length > 60 ? title[..60] : title;
        data.Info = text;
        data.InfoFlags = NiifInfo | NiifNoSound;
        var shown = Shell_NotifyIcon(NimModify, ref data);

        var flash = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = _window, Flags = FlashTray | FlashUntilForeground, Count = 3 };
        FlashWindowEx(ref flash);
        if (sound) MessageBeep(MbIconAsterisk);
        return shown;
    }

    public void Dispose()
    {
        if (!_hasIcon || !OperatingSystem.IsWindows()) return;
        var data = Create(_window);
        Shell_NotifyIcon(NimDelete, ref data);
        _hasIcon = false;
    }

    private static NotifyIconData Create(nint window) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = window, Id = 1, Tip = "", Info = "", InfoTitle = "",
    };

    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NifIcon = 2, NifTip = 4, NifInfo = 0x10, NiifInfo = 1, NiifNoSound = 0x10;
    private const uint FlashTray = 2, FlashUntilForeground = 12, MbIconAsterisk = 0x40;
    private const nint IdiApplication = 32512;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags, Count, Timeout;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MessageBeep(uint type);
}
