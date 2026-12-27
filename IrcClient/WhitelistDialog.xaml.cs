using System.Collections.ObjectModel;
using Microsoft.UI.Text;
using Windows.UI.Text;

namespace IrcClient;

/// <summary>Eine Zeile im Dialog. Neue sind fett, damit nach einem Import sichtbar ist, was dazukommt.</summary>
public sealed class WhitelistRow(string host, PreviewChoice choice, bool isNew = false)
{
    public string Host => host;
    public FontWeight Weight => isNew ? FontWeights.SemiBold : FontWeights.Normal;
    public bool Images { get; set; } = choice.Images;
    public bool Videos { get; set; } = choice.Videos;
    public bool Pages { get; set; } = choice.Pages;
    public PreviewChoice Choice => new(Images, Videos, Pages);
}

/// <summary>Pflegt die Seiten, deren Vorschau von selbst lädt. Alles gilt erst nach dem Speichern.</summary>
public sealed partial class WhitelistDialog : ContentDialog, ITallDialog
{
    private readonly WhitelistFile _file;
    private readonly PreviewWhitelist _before;
    private readonly ObservableCollection<WhitelistRow> _rows;

    public WhitelistDialog(WhitelistFile file)
    {
        _file = file;
        InitializeComponent();
        file.Reload();
        _before = file.Current;
        EntriesView.ItemsSource = _rows = [.. _before.Entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => new WhitelistRow(e.Key, e.Value))];
        Hint.Text = file.Error.Length > 0 ? T("Die Datei ist nicht lesbar: {0} Beim Speichern entsteht eine neue, die alte bleibt als {1}.defekt liegen.", file.Error, PreviewWhitelist.FileName)
            : file.Problems.Count > 0 ? T("Übergangen: ") + Problems(file.Problems)
            : T("Gespeichert in {0}", file.Path);
    }

    private PreviewWhitelist Edited => new(_rows.ToDictionary(r => r.Host, r => r.Choice));

    private void OnHostKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        OnAdd(sender, e);
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        // Ersatz für den Dateidialog, der auf manchen Linux-Desktops fehlt.
        if (Path.IsPathFullyQualified(HostBox.Text.Trim()))
        {
            if (Import(HostBox.Text.Trim())) HostBox.Text = "";
            return;
        }
        if (!PreviewWhitelist.TryParseHost(HostBox.Text, out var host))
        {
            Hint.Text = T("Gib eine Domain wie example.org oder einen Link ein.");
            return;
        }
        Hint.Text = Add(new(new Dictionary<string, PreviewChoice> { [host] = PreviewChoice.All })) is [var added] ? T("Neu: {0}", added) : T("{0} steht schon auf der Liste.", host);
        HostBox.Text = "";
    }

    private void OnAddDefaults(object sender, RoutedEventArgs e) => ShowAdded(Add(PreviewWhitelist.Default), []);

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        string? source;
        try { source = await Ui.PickFileAsync("*"); }
        catch (Exception ex) // Je nach Linux-Desktop fehlt der Dateidialog, und der Fehlertyp ist nicht festgelegt.
        {
            Hint.Text = T("Der Dateidialog lässt sich nicht öffnen ({0}). Trag stattdessen oben den vollen Pfad der Datei ein.", ex.Message);
            return;
        }
        if (source is not null) Import(source);
    }

    private bool Import(string source)
    {
        try
        {
            var list = WhitelistFile.Import(source, out var problems);
            ShowAdded(Add(list), problems);
            return true;
        }
        catch (IOException ex)
        {
            Hint.Text = T("Der Import geht nicht: {0}", ex.Message);
            return false;
        }
    }

    /// <summary>Nimmt Einträge oben in die Liste auf.</summary>
    /// <returns>Was dazukommt.</returns>
    private List<string> Add(PreviewWhitelist list)
    {
        var added = new List<string>();
        var old = Edited;
        foreach (var (host, choice) in old.Merge(list).Entries.OrderByDescending(e => e.Key, StringComparer.Ordinal))
        {
            var isKnown = old.Entries.TryGetValue(host, out var known);
            if (isKnown && known == choice) continue;
            if (isKnown) _rows.Remove(_rows.First(r => r.Host == host));
            _rows.Insert(0, new(host, choice, isNew: true));
            added.Insert(0, isKnown ? T("{0} (mehr Arten)", host) : host);
        }
        if (added.Count > 0) EntriesView.ScrollIntoView(_rows[0]);
        return added;
    }

    private void ShowAdded(List<string> added, IReadOnlyList<string> problems)
    {
        var text = added.Count == 0 ? T("Alles davon steht schon auf der Liste.")
            : T("{0} neu, oben fett: {1}{2}. Entferne, was du nicht möchtest. Es gilt erst nach dem Speichern.", added.Count, string.Join(", ", added.Take(12)), (added.Count > 12 ? " …" : ""));
        Hint.Text = problems.Count > 0 ? T("{0}\nÜbergangen: {1}", text, Problems(problems)) : text;
    }

    private static string Problems(IReadOnlyList<string> problems) => string.Join(" ", problems.Take(5)) + (problems.Count > 5 ? T(" Und {0} weitere.", problems.Count - 5) : "");

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is WhitelistRow row) _rows.Remove(row);
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (!Ui.OpenFolder(Path.GetDirectoryName(_file.Path)!)) Hint.Text = _file.Path;
    }

    private void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Ein getippter, aber nicht hinzugefügter Name soll nicht still verloren gehen.
        if (HostBox.Text.Trim().Length > 0)
        {
            // Was aus einer Datei dazukommt, soll vor dem Speichern erst zu sehen sein.
            var isImport = Path.IsPathFullyQualified(HostBox.Text.Trim());
            OnAdd(sender, new());
            if (isImport || HostBox.Text.Length > 0)
            {
                args.Cancel = true;
                return;
            }
        }
        try { _file.Save(_before, Edited); }
        catch (IOException ex)
        {
            Hint.Text = T("Speichern geht nicht: {0}", ex.Message);
            args.Cancel = true;
        }
    }
}
