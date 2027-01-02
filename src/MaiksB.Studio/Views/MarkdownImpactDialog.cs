using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Core.Sources;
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
        MinWidth = 460;
        MinHeight = 340;
        this.Bind(BackgroundProperty, new DynamicResourceExtension("StudioCanvasBrush"));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var file = draft.Snapshot?.Identity.RelativePath ?? string.Empty;
        var separator = file.LastIndexOf('/');
        var parent = separator > 0 ? file[..separator] : null;
        var folder = new CheckBox
        {
            IsVisible = parent is not null,
            Content = de ? $"Gesamten Ordner prüfen: {parent}" : $"Preview entire folder: {parent}",
            ContentTemplate = new FuncDataTemplate<string>((label, _) => new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap })
        };
        Avalonia.Automation.AutomationProperties.SetName(folder, (string)folder.Content);
        var mode = new ComboBox
        {
            ItemsSource = de ? new[] { "Umbenennung oder Verschiebung", "Löschung" }
                : new[] { "Rename or move", "Deletion" },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var path = new TextBox { Watermark = de ? "Relativer Zielpfad, z. B. Archiv/Notiz.md" : "Relative destination, e.g. Archive/Note.md" };
        var inspect = new Button { Content = de ? "Vorschau berechnen" : "Calculate preview" };
        var close = new Button { Content = de ? "Schließen" : "Close" };
        var move = new Button { Content = de ? "Verschieben ausdrücklich bestätigen" : "Explicitly confirm move", IsVisible = false, IsEnabled = false };
        var remove = new Button { Content = de ? "Datei ausdrücklich entfernen" : "Explicitly remove file", IsVisible = false, IsEnabled = false };
        var output = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var mutationOutput = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 8, Children = {
            new TextBlock { Text = draft.Snapshot?.Identity.RelativePath, TextWrapping = TextWrapping.Wrap },
            new TextBlock { TextWrapping = TextWrapping.Wrap, Text = de
                ? "Unterstützte relative Markdown-Verweise dieser Quelle, Lesezeichen und Notizreferenzen. Lernpfade, Experimente und Gespräche sind nicht geprüft. Keine Änderungen oder Umleitungen. Dateiliste aus dem Scan (Markdown und ausdrücklich freigegebenes TXT). Andere Inhalte, Symlinks und leere Ordner sind unbekannt."
                : "Supported relative Markdown links in this source, bookmarks and note references. Learning paths, experiments and conversations are excluded. No changes or redirects. File list from the scan (Markdown and explicitly authorized TXT). Other contents, symlinks and empty folders are unknown." },
            folder, mode, path, output, mutationOutput } };
        var body = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { inspect, move, remove, close } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 8, Margin = new Thickness(12) };
        Grid.SetRow(actions, 1);
        layout.Children.Add(body);
        layout.Children.Add(actions);
        Content = layout;
        var lifetime = new CancellationTokenSource();
        long generation = 0;
        long moveEpoch = -1;
        string? moveDestination = null;
        bool moving = false;
        Closing += (_, args) => { if (moving) args.Cancel = true; };
        void InvalidatePreview()
        {
            generation++;
            move.IsVisible = move.IsEnabled = remove.IsVisible = remove.IsEnabled = false;
            moveDestination = null;
            if (!moving) output.Text = string.Empty;
        }
        void DraftChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (!draft.IsAuthorized || args.PropertyName == nameof(draft.Source)) Close();
            else if (args.PropertyName == nameof(draft.ImpactEpoch))
            {
                var hadPreview = !string.IsNullOrEmpty(output.Text);
                InvalidatePreview();
                if (hadPreview && !moving) output.Text = de
                    ? "Quellenstand geändert oder nicht bestätigt. Bitte Vorschau neu berechnen."
                    : "Source snapshot changed or is unconfirmed. Recalculate the preview.";
            }
        }
        draft.PropertyChanged += DraftChanged;
        Closed += (_, _) =>
        {
            draft.PropertyChanged -= DraftChanged;
            lifetime.Cancel();
            lifetime.Dispose();
        };
        close.Click += (_, _) => Close();
        var fileHint = path.Watermark;
        folder.IsCheckedChanged += (_, _) =>
        {
            path.Text = string.Empty;
            path.Watermark = folder.IsChecked == true
                ? (de ? "Relativer Zielordner, z. B. Archiv/Notizen" : "Relative destination folder, e.g. Archive/Notes")
                : fileHint;
            InvalidatePreview();
        };
        mode.SelectionChanged += (_, _) =>
        {
            path.IsVisible = mode.SelectedIndex == 0;
            InvalidatePreview();
        };
        path.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBox.TextProperty) InvalidatePreview();
        };
        move.Click += async (_, _) =>
        {
            if (moving || !move.IsEnabled || moveDestination is not { } destination ||
                !owner.CanMoveEditorOriginal(draft, moveEpoch, destination)) return;
            moving = true;
            mutationOutput.Text = string.Empty;
            move.IsEnabled = remove.IsEnabled = inspect.IsEnabled = folder.IsEnabled = mode.IsEnabled = path.IsEnabled = close.IsEnabled = false;
            try
            {
                var result = await owner.MoveEditorOriginalAsync(draft, moveEpoch, destination, lifetime.Token);
                if (!draft.IsAuthorized) return;
                mutationOutput.Text = result switch
                {
                    MarkdownSourceMoveStatus.Moved => de ? $"Verschoben nach {destination}. Öffne die neue Datei ausdrücklich im Explorer. Verweise unverändert; Indexstand noch nicht bestätigt." : $"Moved to {destination}. Explicitly open the new file in Explorer. References unchanged; index state not yet confirmed.",
                    MarkdownSourceMoveStatus.AlreadyExists => de ? "Ziel existiert. Keine Datei ersetzt." : "Target exists. No file replaced.",
                    MarkdownSourceMoveStatus.Conflict => de ? "Original oder Elternpfad geändert. Erneut öffnen und prüfen." : "Original or parent changed. Reopen and check.",
                    MarkdownSourceMoveStatus.OutcomeUnknown => de ? "Verschiebung nicht bestätigt. Beide Pfade prüfen, nicht blind wiederholen." : "Move unconfirmed. Inspect both paths; do not retry blindly.",
                    MarkdownSourceMoveStatus.NotAuthorized => de ? "Freigabe nicht mehr gültig." : "Grant no longer current.",
                    _ => de ? "Verschiebung nicht durchgeführt." : "Move not completed."
                };
            }
            finally
            {
                moving = false; InvalidateMove();
                close.IsEnabled = inspect.IsEnabled = folder.IsEnabled = mode.IsEnabled = path.IsEnabled = true;
                if (!draft.IsAuthorized) Close();
            }
        };
        remove.Click += async (_, _) =>
        {
            if (moving || !remove.IsEnabled || !owner.CanDeleteEditorOriginal(draft, moveEpoch)) return;
            moving = true;
            mutationOutput.Text = string.Empty;
            move.IsEnabled = remove.IsEnabled = inspect.IsEnabled = folder.IsEnabled = mode.IsEnabled = path.IsEnabled = close.IsEnabled = false;
            try
            {
                var result = await owner.DeleteEditorOriginalAsync(draft, moveEpoch, lifetime.Token);
                if (!draft.IsAuthorized) return;
                mutationOutput.Text = result.Status switch
                {
                    MarkdownSourceDeleteStatus.Removed => de ? "Datei aus Quelle entfernt. Private Sicherung: " : "File removed from source. Private recovery: ",
                    MarkdownSourceDeleteStatus.OutcomeUnknown => de ? "Entfernung nicht bestätigt. Original und Sicherung prüfen, nicht wiederholen: " : "Removal unconfirmed. Inspect original and recovery; do not retry: ",
                    MarkdownSourceDeleteStatus.Conflict => de ? "Originalzustand geändert. Entwurf bleibt erhalten." : "Original changed. Draft retained.",
                    MarkdownSourceDeleteStatus.NotAuthorized => de ? "Freigabe nicht mehr gültig." : "Grant no longer current.",
                    _ => de ? "Datei nicht entfernt." : "File not removed."
                };
                if (result.RecoveryEntry is not null) mutationOutput.Text += result.RecoveryEntry;
            }
            finally
            {
                moving = false; InvalidateMove();
                close.IsEnabled = inspect.IsEnabled = folder.IsEnabled = mode.IsEnabled = path.IsEnabled = true;
                if (!draft.IsAuthorized) Close();
            }
        };
        void InvalidateMove() { move.IsVisible = move.IsEnabled = remove.IsVisible = remove.IsEnabled = false; moveDestination = null; }
        inspect.Click += async (_, _) =>
        {
            if (!inspect.IsEnabled || !IsVisible) return;
            var token = lifetime.Token;
            InvalidateMove();
            var request = ++generation;
            var epoch = draft.ImpactEpoch;
            var delete = mode.SelectedIndex == 1;
            inspect.IsEnabled = folder.IsEnabled = mode.IsEnabled = path.IsEnabled = false;
            output.Text = de ? "Prüfung läuft…" : "Checking…";
            MarkdownFileImpactResult? result = null;
            try
            {
                result = await owner.InspectImpactAsync(draft,
                    delete ? MarkdownFileImpactKind.Delete : MarkdownFileImpactKind.Relocate, delete ? null : path.Text, token,
                    folder.IsChecked == true ? parent : null);
            }
            catch (Exception error) when (error is OperationCanceledException or InvalidOperationException
                or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Display only the generic unavailable message for a still-current request.
            }
            if (token.IsCancellationRequested) return;
            inspect.IsEnabled = folder.IsEnabled = mode.IsEnabled = path.IsEnabled = true;
            // Re-enabling controls can synchronously dispatch a newer request or a reconciliation notice.
            if (token.IsCancellationRequested || request != generation || !IsVisible) return;
            output.Text = owner.CanPublishImpact(draft, epoch) ? Describe(result, de) : string.Empty;
            if (!delete && folder.IsChecked != true && result?.Status == MarkdownFileImpactStatus.Observed &&
                path.Text is { } destination && owner.CanMoveEditorOriginal(draft, epoch, destination))
            {
                moveEpoch = epoch; moveDestination = destination; move.IsVisible = move.IsEnabled = true;
                output.Text += de ? $"\n\nBestätigung verschiebt genau {file} → {destination}. Keine Verweise werden umgeschrieben. Fremdänderungen bleiben ein Restrisiko."
                    : $"\n\nConfirmation moves exactly {file} → {destination}. References are not rewritten. Concurrent external changes remain a residual risk.";
            }
            if (delete && folder.IsChecked != true && result?.Status == MarkdownFileImpactStatus.Observed &&
                owner.CanDeleteEditorOriginal(draft, epoch))
            {
                moveEpoch = epoch; remove.IsVisible = remove.IsEnabled = true;
                output.Text += de ? $"\n\nBestätigung entfernt ausschließlich {file} aus der Quelle und behält die tatsächliche Datei in privater Sicherung. Kein Ordner, keine weiteren Dateien, keine Verweisänderung."
                    : $"\n\nConfirmation removes only {file} from the source and retains the actual file in private recovery. No folder, no other files, no reference changes.";
            }
        };
    }

    private static string Describe(MarkdownFileImpactResult? result, bool de)
    {
        if (result?.Status == MarkdownFileImpactStatus.KnownCollision)
            return de ? "Ziel kollidiert mit einem bekannten Pfad." : "Destination conflicts with a known path.";
        if (result?.Status == MarkdownFileImpactStatus.InvalidProposal)
            return de ? "Bitte einen anderen gültigen Zielpfad wählen." : "Choose a different valid destination path.";
        if (result is not { Status: MarkdownFileImpactStatus.Observed })
            return de ? "Stand nicht überprüfbar. Dokument erneut öffnen." : "Cannot verify this snapshot. Reopen the document.";
        var lines = new List<string>();
        if (result.DirtyDocumentAffected)
            lines.Add(de ? "Offener Entwurf mit ungespeicherten Änderungen. Diese sind nicht eingerechnet."
                : "Open draft has unsaved changes. These are excluded.");
        if (result.Limited)
            lines.Add(de ? "Gekürzt auf 128 Einträge pro Kategorie." : "Limited to 128 entries per category.");
        lines.Add(de ? $"Betroffene Dateien im Scan: {result.Documents.Count}" : $"Affected files in scan: {result.Documents.Count}");
        foreach (var document in result.Documents)
            lines.Add($"{document.Before} → {document.After ?? "–"}");
        lines.Add(de ? $"Betroffene Lesezeichen: {result.Bookmarks.Count}" : $"Affected bookmarks: {result.Bookmarks.Count}");
        foreach (var bookmark in result.Bookmarks)
        {
            var unverified = result.UnverifiedBookmarks.Contains(bookmark)
                ? (de ? " (Pfad oder Revision nicht bestätigt)" : " (path or revision unconfirmed)") : string.Empty;
            lines.Add($"{bookmark.RelativePath} · {bookmark.Revision}{unverified}");
        }
        if (result.UnverifiedBookmarks.Count > 0)
            lines.Add(de ? $"Nicht bestätigte angezeigte Lesezeichen: {result.UnverifiedBookmarks.Count}"
                : $"Unverified shown bookmarks: {result.UnverifiedBookmarks.Count}");
        if (result.NoteReferences is { } references)
        {
            lines.Add(de ? $"Aktuelle Notizreferenzen: {references.Count}" : $"Current note references: {references.Count}");
            foreach (var reference in references)
                lines.Add($"{reference.RelativePath} · {reference.Revision}");
            if (result.UnverifiedNoteReferences > 0)
                lines.Add(de ? $"Nicht bestätigte Notizreferenzen (Pfad oder Revision): {result.UnverifiedNoteReferences}"
                    : $"Unverified note references (path or revision): {result.UnverifiedNoteReferences}");
        }
        else
            lines.Add(de ? "Notizreferenzen unbekannt (Lesefehler oder mehr als 128 Notizen)."
                : "Note references unknown (read unavailable or more than 128 notes).");
        if (result.UnexaminedLinkOccurrences > 0)
            lines.Add(de ? $"Nicht ausgewertete Markdown-Linkziele im Scan: {result.UnexaminedLinkOccurrences} (Pfadsyntax nicht unterstützt, auch externe Links; Auswirkungen unbekannt)."
                : $"Unexamined Markdown link targets in scan: {result.UnexaminedLinkOccurrences} (unsupported path syntax, including external links; impact unknown).");
        lines.Add(de ? $"Geänderte Links und Rückverweise: {result.Links.Count} (Ziel vorher → nachher, – ohne Treffer)"
            : $"Changed links and backlinks: {result.Links.Count} (target before → after, – unresolved)");
        foreach (var link in result.Links)
        {
            var origin = link.OriginPath == link.OriginAfter ? link.OriginPath : $"{link.OriginPath} → {link.OriginAfter ?? "–"}";
            lines.Add($"{origin}  ·  {link.ResolvedBefore ?? "–"} → {link.ResolvedAfter ?? "–"}");
        }
        lines.Add(de ? "Andere Quellen sowie wörtliche Referenzen in Lernpfaden, Rechercheexperimenten und Gesprächen sind nicht ausgewertet."
            : "Other sources and literal references in learning paths, research experiments and conversations are not examined.");
        return string.Join(Environment.NewLine, lines);
    }
}
