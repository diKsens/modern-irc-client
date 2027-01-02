using System.Text.Json;
using IrcClient.Scripting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IrcClient;

/// <summary>
/// Der Reiter "Skripte": Skripte des Bouncers ansehen und für sich starten und anhalten, als Admin auch hochladen,
/// ändern und löschen.
/// </summary>
public sealed partial class BouncerDialog
{
    /// <summary>So viele Zeichen nimmt der Bouncer je Skript an.</summary>
    private const int MaxScriptLength = 100_000;

    private sealed record RemoteScript(string Name, bool Active, string? Error, bool Shared);

    private List<RemoteScript> _remote = [];
    /// <summary>Das Netz und die Datei im Editor.</summary>
    private string? _scriptNetwork, _scriptFile;
    private string _scriptSaved = "";
    private bool _fillingScripts, _warnedUnsaved;

    private readonly ListView _scriptList = new() { MaxHeight = 160, SelectionMode = ListViewSelectionMode.Single };
    private readonly TextBlock _scriptHint = Hint(""), _noScripts = Hint(T("Es gibt noch keine Skripte für dieses Netz."));
    private readonly TextBlock _scriptError = new() { TextWrapping = TextWrapping.Wrap, Foreground = Ui.AlertBrush, IsTextSelectionEnabled = true, MaxLines = 4 };
    private readonly TextBox _editor = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"),
        IsSpellCheckEnabled = false, MinHeight = 220, MaxHeight = 360, VerticalContentAlignment = VerticalAlignment.Top,
    };
    private readonly Button _toggle = Sections.Button("\uE768", ""), _reload = Sections.Button("\uE72C", T("Neu laden")),
        _delete = Sections.Button("\uE74D", T("Löschen")), _newScript = Sections.Button("\uE710", T("Neu")), _upload = Sections.Button("\uE898", T("Hochladen")),
        _saveScript = new() { Content = T("Skript speichern") };
    private readonly TextBox _newName = new() { PlaceholderText = "name.py, name.js, name.mrc", MinWidth = 240 };

    private bool ScriptDirty => _scriptFile is not null && _editor.Text.ReplaceLineEndings("\n") != _scriptSaved;

    private RemoteScript? Selected => _scriptList.SelectedIndex is var i && i >= 0 && i < _remote.Count ? _remote[i] : null;

    private void BuildScriptTab()
    {
        AutomationProperties.SetName(_scriptList, T("Skripte"));
        _scriptList.ItemTemplate = (DataTemplate)Application.Current.Resources["ListTextTemplate"];
        AutomationProperties.SetName(_editor, T("Skripttext"));
        AutomationProperties.SetName(_scripts, T("Skripte"));
        AutomationProperties.SetName(_newName, T("Dateiname"));
        _scriptList.SelectionChanged += async (_, _) =>
        {
            if (_fillingScripts || Selected is not { } chosen || chosen.Name == _scriptFile) return;
            if (ScriptDirty)
            {
                SelectFile(_scriptFile);
                ShowError(T("Bitte erst das Skript speichern. Mit \"Schließen\" verwirfst du die Änderungen."));
                return;
            }
            await RunAsync(() => OpenScriptAsync(chosen.Name));
        };
        _editor.TextChanged += (_, _) =>
        {
            _warnedUnsaved = false;
            _saveScript.IsEnabled = ScriptDirty;
        };
        _toggle.Click += async (_, _) =>
        {
            if (Selected is not { } script) return;
            await RunAsync(async () =>
            {
                await AskAsync("setScript", ("network", _scriptNetwork), ("name", script.Name), ("active", !script.Active));
                await ReloadListAsync();
            });
        };
        _reload.Click += async (_, _) => await RunAsync(async () =>
        {
            await AskAsync("reloadScripts", ("network", _network!.Name));
            await ReloadListAsync();
        });
        Confirm(_delete, T("Dieses Skript auf dem Bouncer löschen"), async () =>
        {
            if (Selected is not { } script) return;
            await AskAsync("deleteScript", ("network", _scriptNetwork), ("name", script.Name));
            CloseEditor();
            await LoadScriptsAsync();
            Done(T("{0} ist gelöscht.", script.Name));
        });
        _saveScript.Click += async (_, _) => await RunAsync(async () =>
        {
            var text = _editor.Text.ReplaceLineEndings("\n");
            await WriteScriptAsync(_scriptFile!, text, replace: true);
            _scriptSaved = text;
            await ReloadListAsync();
            Done(Selected is { Active: true } ? T("Gespeichert und neu geladen.") : T("Gespeichert. Das Skript ist angehalten."));
        });

        var create = new Button { Content = T("Anlegen") };
        var newFlyout = new Flyout { Content = new StackPanel { Spacing = 8, Children = { _newName, create } } };
        _newScript.Flyout = newFlyout;
        create.Click += async (_, _) =>
        {
            var name = _newName.Text.Trim();
            newFlyout.Hide();
            await RunAsync(async () =>
            {
                var language = ScriptManager.LanguageOf(name) ?? throw new IOException(T("Der Name muss auf .py, .js oder .mrc enden."));
                if (_remote.Any(s => s.Name == name)) throw new IOException(T("Ein Skript mit diesem Namen gibt es schon."));
                await AddScriptAsync(name, language.Template);
                _newName.Text = "";
            });
        };

        var uploadMenu = new MenuFlyout();
        uploadMenu.Opening += (_, _) => FillUploadMenu(uploadMenu);
        _upload.Flyout = uploadMenu;

        var buttons = Sections.Buttons(_newScript, _upload, _toggle, _reload, _delete);
        _scriptTab.Children.Add(Sections.Card(T("Skripte"),
            Hint(T("Diese Skripte laufen auf dem Bouncer, auch wenn alle Geräte aus sind.")),
            _scriptHint, _scripts, _noScripts, _scriptList, buttons, _scriptError, _editor, _saveScript));
        Closing += (_, args) =>
        {
            // Ein zweites "Schließen" verwirft die Änderungen.
            if (!ScriptDirty || _warnedUnsaved) return;
            args.Cancel = _warnedUnsaved = true;
            _tabs.SelectedItem = _tabs.Items[3];
            ShowError(T("Das Skript ist noch nicht gespeichert. Noch einmal \"Schließen\" verwirft die Änderungen."));
        };
        ShowScripts();
    }

    /// <summary>Dateien von diesem Rechner: eine beliebige oder eines der eigenen Skripte des Clients.</summary>
    private void FillUploadMenu(MenuFlyout menu)
    {
        menu.Items.Clear();
        var pick = new MenuFlyoutItem { Text = T("Datei wählen …") };
        pick.Click += async (_, _) =>
        {
            string? path;
            try { path = await Ui.PickFileAsync(".py", ".js", ".mrc"); }
            catch (Exception ex)
            {
                ShowError(T("Die Dateiauswahl geht nicht: {0}", ex.Message));
                return;
            }
            if (path is not null) await RunAsync(() => UploadAsync(path));
        };
        menu.Items.Add(pick);

        var folder = AppSettings.ScriptFolder;
        var own = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Where(f => ScriptManager.LanguageOf(f) is not null).Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        if (own.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var path in own)
        {
            var item = new MenuFlyoutItem { Text = Path.GetFileName(path) };
            item.Click += async (_, _) => await RunAsync(async () =>
            {
                await UploadAsync(path);
                if (!ScriptDirty) Done(_done.Text + " " + T("Läuft es auch hier im Client, schalte es unter „Skripte“ aus, sonst antworten beide."));
            });
            menu.Items.Add(item);
        }
    }

    private async Task UploadAsync(string path)
    {
        var name = Path.GetFileName(path);
        if (ScriptManager.LanguageOf(name) is null) throw new IOException(T("Der Name muss auf .py, .js oder .mrc enden."));
        string text;
        try
        {
            if (new FileInfo(path).Length > MaxScriptLength * 4) throw TooLong();
            text = File.ReadAllText(path).ReplaceLineEndings("\n");
        }
        catch (UnauthorizedAccessException ex) { throw new IOException(ex.Message, ex); }
        if (text.Length > MaxScriptLength) throw TooLong();

        if (_remote.All(s => s.Name != name))
        {
            await AddScriptAsync(name, text);
            return;
        }
        // Vorhandenes nicht ungefragt ersetzen: der neue Text steht im Editor, erst "Speichern" schickt ihn.
        if (ScriptDirty) throw new IOException(T("Bitte erst das Skript speichern. Mit \"Schließen\" verwirfst du die Änderungen."));
        await OpenScriptAsync(name);
        SelectFile(name);
        _editor.Text = text;
        Done(ScriptDirty ? T("{0} gibt es schon. Mit \"Skript speichern\" ersetzt du es.", name) : T("{0} ist auf dem Bouncer schon genau so vorhanden.", name));
    }

    private async Task AddScriptAsync(string name, string text)
    {
        if (ScriptDirty) throw new IOException(T("Bitte erst das Skript speichern. Mit \"Schließen\" verwirfst du die Änderungen."));
        await WriteScriptAsync(name, text, replace: false);
        CloseEditor();
        await LoadScriptsAsync(name);
        Done(T("{0} liegt auf dem Bouncer und ist angehalten. Mit \"Starten\" läuft es.", name));
    }

    private Task<JsonElement> WriteScriptAsync(string name, string text, bool replace) =>
        text.Length > MaxScriptLength ? throw TooLong() : AskAsync("writeScript", ("network", _scriptNetwork), ("name", name), ("text", text), ("replace", replace));

    private static IOException TooLong() => new(T("Das Skript ist zu groß (höchstens {0} Zeichen).", MaxScriptLength));

    /// <summary>Holt die Liste neu und öffnet das gewählte Skript, ohne ungespeicherte Änderungen anzufassen.</summary>
    /// <param name="select">Dieses Skript soll danach gewählt sein.</param>
    private async Task LoadScriptsAsync(string? select = null)
    {
        if (_network?.Name != _scriptNetwork) CloseEditor();
        _scriptNetwork = _network?.Name;
        _remote = [];
        if (_scriptNetwork is not null && _state.ManageScripts is not null)
        {
            var answer = await AskAsync("listScripts", ("network", _scriptNetwork));
            if (answer.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Array)
                _remote = [.. scripts.EnumerateArray().Select(s => new RemoteScript(
                    s.GetProperty("name").GetString() ?? "", s.GetProperty("active").GetBoolean(),
                    s.TryGetProperty("error", out var error) ? error.GetString() : null,
                    s.TryGetProperty("shared", out var shared) && shared.ValueKind == JsonValueKind.True))];
        }

        var wanted = select ?? _scriptFile ?? _remote.FirstOrDefault()?.Name;
        if (_remote.All(s => s.Name != wanted)) wanted = _remote.FirstOrDefault()?.Name;
        FillScriptList(wanted);
        if (wanted != _scriptFile && !ScriptDirty)
        {
            CloseEditor();
            if (wanted is not null && _state.ManageScripts == true) await OpenScriptAsync(wanted);
        }
        ShowScripts();
    }

    /// <summary>Die Skripte laden im Hintergrund, erst danach stehen Fehler fest.</summary>
    private async Task ReloadListAsync()
    {
        await Task.Delay(1000);
        await LoadScriptsAsync();
    }

    private void FillScriptList(string? select)
    {
        _fillingScripts = true;
        _scriptList.Items.Clear();
        foreach (var script in _remote)
        {
            var status = !script.Active ? T("angehalten") : script.Error is null ? T("läuft") : T("Fehler");
            _scriptList.Items.Add(T("{0}  ({1})", script.Name, script.Shared ? T("{0}, für alle", status) : status));
        }
        _scriptList.SelectedIndex = _remote.FindIndex(s => s.Name == select);
        _fillingScripts = false;
    }

    private void SelectFile(string? name)
    {
        _fillingScripts = true;
        _scriptList.SelectedIndex = _remote.FindIndex(s => s.Name == name);
        _fillingScripts = false;
        ShowScripts();
    }

    private async Task OpenScriptAsync(string name)
    {
        // Ohne Freigabe gibt es nur die Liste.
        if (_state.ManageScripts == true)
        {
            CloseEditor();
            var answer = await AskAsync("readScript", ("network", _scriptNetwork), ("name", name));
            _scriptSaved = (answer.GetProperty("text").GetString() ?? "").ReplaceLineEndings("\n");
            _scriptFile = name;
            _editor.Text = _scriptSaved;
        }
        ShowScripts();
    }

    private void CloseEditor()
    {
        _scriptFile = null;
        _editor.Text = _scriptSaved = "";
    }

    private void ShowScripts()
    {
        var supported = _state.ManageScripts is not null;
        var allowed = _state.ManageScripts == true;
        var network = _network is not null;
        var script = Selected;
        _scriptHint.Text = !network ? "" : !supported ? T("Dieser Bouncer ist zu alt, um Skripte vom Client aus zu verwalten. Die Dateien legst du dort selbst ab.")
            : _state.Admin == false ? T("Skripte hinzufügen und ändern kann nur der Admin des Bouncers. Starten und anhalten kannst du sie für dich.")
            : !allowed ? T("Hochladen und Bearbeiten ist für dich nicht freigeschaltet, weil Skripte mit den Rechten des Bouncers laufen. Auf dem Server geht das mit: modern-irc-bouncer scripts bouncer.json <nutzer> on")
            : _state.Admin == true ? T("Hochgeladene Skripte stehen allen Nutzern zur Wahl. Jeder startet sie für sich.") : "";
        _scriptHint.Visibility = Ui.ShowText(_scriptHint.Text);
        // Ein älterer Bouncer nennt nur den Stand als Text.
        _scripts.Visibility = Ui.Show(network && !supported);
        _noScripts.Visibility = Ui.Show(network && supported && _remote.Count == 0);
        _scriptList.Visibility = Ui.Show(_remote.Count > 0);
        _reload.Visibility = Ui.Show(network);
        _newScript.Visibility = _upload.Visibility = Ui.Show(network && allowed);
        _toggle.Visibility = Ui.Show(script is not null);
        _delete.Visibility = Ui.Show(script is not null && allowed);
        _editor.Visibility = _saveScript.Visibility = Ui.Show(_scriptFile is not null);
        _saveScript.IsEnabled = ScriptDirty;
        if (_delete.Flyout is Flyout { Content: Button confirm })
            confirm.Content = script?.Shared == true ? T("Dieses Skript für alle Nutzer löschen") : T("Dieses Skript auf dem Bouncer löschen");
        if (script is not null)
        {
            var label = script.Active ? T("Anhalten") : T("Starten");
            _toggle.Content = Sections.Label(script.Active ? "\uE71A" : "\uE768", label);
            AutomationProperties.SetName(_toggle, label);
        }
        _scriptError.Text = script?.Error ?? "";
        _scriptError.Visibility = Ui.ShowText(_scriptError.Text);
    }
}
