using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

internal sealed class MarkdownImpactDialog : Window
{
    internal MarkdownImpactDialog(DocumentViewModel owner, MarkdownDraftViewModel draft)
    {
        var de = draft.Language == UiLanguage.Deutsch;
        Title = de ? "Hypothetische Auswirkungen" : "Hypothetical impact";
        Width = 640;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var mode = new ComboBox
        {
            ItemsSource = de ? new[] { "Umbenennung oder Verschiebung", "Löschung" }
                : new[] { "Rename or move", "Deletion" },
            SelectedIndex = 0
        };
        var path = new TextBox { Watermark = de ? "Relativer Zielpfad, z. B. Archiv/Notiz.md" : "Relative destination, e.g. Archive/Note.md" };
        var inspect = new Button { Content = de ? "Vorschau berechnen" : "Calculate preview" };
        var close = new Button { Content = de ? "Schließen" : "Close" };
        var output = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 8, Children = {
            new TextBlock { Text = draft.Snapshot?.Identity.RelativePath, TextWrapping = TextWrapping.Wrap },
            new TextBlock { TextWrapping = TextWrapping.Wrap, Text = de
                ? "Nur gespeicherte Markdown-Verweise dieser Quelle und Lesezeichen. Keine Änderungen oder Umleitungen. Andere Dateien und exklusiver Zugriff sind ungeprüft."
                : "Saved Markdown links in this source and bookmarks only. No changes or redirects. Other files and exclusive access are unverified." },
            mode, path, new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Children = { inspect, close } },
            output } };
        Content = new ScrollViewer { Margin = new Thickness(16), Content = panel };
        var lifetime = new CancellationTokenSource();
        long generation = 0;
        void InvalidatePreview()
        {
            generation++;
            output.Text = string.Empty;
        }
        void DraftChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (!draft.IsAuthorized || args.PropertyName == nameof(draft.Source)) Close();
            else if (args.PropertyName == nameof(draft.ImpactEpoch)) InvalidatePreview();
        }
        draft.PropertyChanged += DraftChanged;
        Closed += (_, _) =>
        {
            draft.PropertyChanged -= DraftChanged;
            lifetime.Cancel();
            lifetime.Dispose();
        };
        close.Click += (_, _) => Close();
        mode.SelectionChanged += (_, _) =>
        {
            path.IsVisible = mode.SelectedIndex == 0;
            InvalidatePreview();
        };
        path.TextChanged += (_, _) => InvalidatePreview();
        inspect.Click += async (_, _) =>
        {
            if (!inspect.IsEnabled || !IsVisible) return;
            var token = lifetime.Token;
            var request = ++generation;
            var epoch = draft.ImpactEpoch;
            var delete = mode.SelectedIndex == 1;
            inspect.IsEnabled = mode.IsEnabled = path.IsEnabled = false;
            output.Text = de ? "Prüfung läuft…" : "Checking…";
            MarkdownFileImpactResult? result = null;
            try
            {
                result = await owner.InspectImpactAsync(draft,
                    delete ? MarkdownFileImpactKind.Delete : MarkdownFileImpactKind.Relocate, delete ? null : path.Text, token);
            }
            catch (Exception error) when (error is OperationCanceledException or InvalidOperationException
                or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Display only the generic unavailable message for a still-current request.
            }
            if (token.IsCancellationRequested) return;
            inspect.IsEnabled = mode.IsEnabled = path.IsEnabled = true;
            // Re-enabling controls can synchronously dispatch a newer request or a reconciliation notice.
            if (token.IsCancellationRequested || request != generation || !IsVisible) return;
            output.Text = owner.CanPublishImpact(draft, epoch) ? Describe(result, de) : string.Empty;
        };
    }

    private static string Describe(MarkdownFileImpactResult? result, bool de)
    {
        if (result?.Status == MarkdownFileImpactStatus.KnownCollision)
            return de ? "Ziel kollidiert mit einem bekannten Pfad." : "Destination conflicts with a known path.";
        if (result?.Status == MarkdownFileImpactStatus.InvalidProposal)
            return de ? "Bitte einen anderen gültigen Markdown-Zielpfad wählen." : "Choose a different valid Markdown path.";
        if (result is not { Status: MarkdownFileImpactStatus.Observed })
            return de ? "Stand nicht überprüfbar. Dokument erneut öffnen." : "Cannot verify this snapshot. Reopen the document.";
        var lines = new List<string>();
        if (result.DirtyDocumentAffected)
            lines.Add(de ? "Offener Entwurf mit ungespeicherten Änderungen. Diese sind nicht eingerechnet."
                : "Open draft has unsaved changes. These are excluded.");
        if (result.Limited)
            lines.Add(de ? "Gekürzt auf 128 Einträge pro Kategorie." : "Limited to 128 entries per category.");
        lines.Add(de ? $"Betroffene Lesezeichen: {result.Bookmarks.Count}" : $"Affected bookmarks: {result.Bookmarks.Count}");
        lines.Add(de ? $"Geänderte Links: {result.Links.Count} (Ziel vorher → nachher, – ohne Treffer)"
            : $"Changed links: {result.Links.Count} (target before → after, – unresolved)");
        foreach (var link in result.Links)
        {
            var origin = link.OriginPath == link.OriginAfter ? link.OriginPath : $"{link.OriginPath} → {link.OriginAfter ?? "–"}";
            lines.Add($"{origin}  ·  {link.ResolvedBefore ?? "–"} → {link.ResolvedAfter ?? "–"}");
        }
        return string.Join(Environment.NewLine, lines);
    }
}
