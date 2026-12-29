using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Views;

/// <summary>Modal in-memory draft host; ordinary shell navigation stays unavailable until a conscious close.</summary>
internal sealed class MarkdownDraftDialog : Window
{
    private readonly MarkdownDraftViewModel _draft;
    private readonly StackPanel _confirmation;
    private bool _fileActionRunning;
    internal bool ExplicitlyDiscarded { get; private set; }

    internal MarkdownDraftDialog(MarkdownDraftViewModel draft, DocumentViewModel? owner = null,
        Func<Window, IMarkdownNoteSaveFilePicker>? pickerFactory = null)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        var german = draft.Language == UiLanguage.Deutsch;
        Title = german ? "Markdown-Entwurf" : "Markdown draft";
        Width = 1000; Height = 700; MinWidth = 540; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Bind(BackgroundProperty, new DynamicResourceExtension("StudioCanvasBrush"));
        var header = new TextBlock { Text = german
            ? "Original bleibt unverändert: Exklusiver Dateizugriff nicht nachgewiesen. Nur neue Kopie speichern."
            : "Original remains unchanged: exclusive file access is not verified. Save a new copy only.", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var close = new Button { Content = german ? "Schließen" : "Close" };
        close.Click += (_, _) => Close();
        var discard = new Button { Content = german ? "Entwurf ausdrücklich verwerfen" : "Discard draft explicitly" };
        discard.Click += (_, _) => { if (_fileActionRunning) return; ExplicitlyDiscarded = true; Close(); };
        var keep = new Button { Content = german ? "Weiter bearbeiten" : "Keep editing" };
        _confirmation = new StackPanel { Spacing = 6, IsVisible = false,
            Children = { new TextBlock { Text = german ? "Ungespeicherte Änderungen gehen beim Verwerfen verloren." : "Discarding loses unsaved changes.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, Children = { discard, keep } } } };
        keep.Click += (_, _) => _confirmation.IsVisible = false;
        var copyStatus = CreateStatusTextBlock();
        Action refreshRetry = () => { };
        Action refreshOriginal = () => { };
        var export = new Button { Content = german ? "Neue Kopie speichern…" : "Save new copy…", IsEnabled = false };
        if (owner is not null && pickerFactory is not null)
        {
            void RefreshCopy()
            {
                export.IsEnabled = !_fileActionRunning && owner.CanExportEditorCopy(_draft);
                refreshRetry();
                refreshOriginal();
            }
            System.ComponentModel.PropertyChangedEventHandler changes = (_, _) => RefreshCopy();
            _draft.PropertyChanged += changes;
            Closed += (_, _) => _draft.PropertyChanged -= changes;
            RefreshCopy();
            export.Click += async (_, _) =>
            {
                if (_fileActionRunning || !owner.CanExportEditorCopy(_draft)) return;
                _fileActionRunning = true;
                RefreshCopy();
                copyStatus.Text = string.Empty;
                try
                {
                    var operation = pickerFactory(this).PickFileAsync(german ? "Neue Markdown-Kopie speichern" : "Save a new Markdown copy", default);
                    var path = await operation.AwaitSelectionAsync(default, default);
                    if (path is null) return;
                    var result = await owner.ExportEditorCopyAsync(_draft, path);
                    copyStatus.Text = result switch
                    {
                        MarkdownDraftCopyStatus.Exported => german ? "Kopie gespeichert. Das Original bleibt unverändert; der Entwurf bleibt offen." : "Copy saved. The original is unchanged; the draft remains open.",
                        MarkdownDraftCopyStatus.DestinationExists => german ? "Datei existiert bereits; nichts wurde überschrieben." : "The file already exists; nothing was overwritten.",
                        MarkdownDraftCopyStatus.DestinationNotAllowed => german ? "Wähle eine neue Markdown-Datei außerhalb verwalteter Daten und eingebundener Quellen." : "Choose a new Markdown file outside managed data and connected sources.",
                        MarkdownDraftCopyStatus.NotAuthorized => german ? "Die Quellfreigabe ist nicht mehr gültig." : "The source grant is no longer current.",
                        MarkdownDraftCopyStatus.Unsupported => german ? "Die Plattform, das Dateisystem oder die Kodierung unterstützt diese sichere Kopie nicht." : "The platform, filesystem or encoding does not support this safe copy.",
                        MarkdownDraftCopyStatus.OutcomeUnknown => german ? "Kopierziel konnte nach Veröffentlichung nicht bestätigt werden. Entwurf behalten, Ziel prüfen; nicht blind erneut speichern." : "Copy destination could not be verified after publication. Keep the draft and inspect the target; do not retry blindly.",
                        MarkdownDraftCopyStatus.Cancelled => german ? "Abgebrochen; das Original bleibt unverändert." : "Cancelled; the original remains unchanged.",
                        _ => german ? "Kopie konnte nicht sicher erstellt werden. Der Entwurf bleibt erhalten." : "The copy could not be created safely. The draft is retained."
                    };
                }
                catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or OperationCanceledException)
                {
                    copyStatus.Text = german ? "Kopie konnte nicht sicher erstellt werden. Der Entwurf bleibt erhalten." : "The copy could not be created safely. The draft is retained.";
                }
                finally { _fileActionRunning = false; RefreshCopy(); }
            };
        }
        var retry = new Button { Content = german ? "Abgleich erneut anfordern" : "Request reconciliation again", IsVisible = false };
        var retryStatus = CreateStatusTextBlock();
        if (owner is not null)
        {
            void RefreshRetry()
            {
                retry.IsVisible = _draft.IsAuthorized && _draft.ReconciliationUnconfirmed;
                retry.IsEnabled = retry.IsVisible && !_draft.ReconciliationRetryPending && !_fileActionRunning;
                if (!retry.IsVisible) retryStatus.Text = string.Empty;
                else if (_draft.ReconciliationRetryPending)
                    retryStatus.Text = _draft.Language == UiLanguage.Deutsch ? "Abgleich angefordert…" : "Reconciliation requested…";
                else retryStatus.Text = string.Empty;
                retry.Content = _draft.Language == UiLanguage.Deutsch ? "Abgleich erneut anfordern" : "Request reconciliation again";
            }
            refreshRetry = RefreshRetry;
            System.ComponentModel.PropertyChangedEventHandler retryChanges = (_, _) => RefreshRetry();
            _draft.PropertyChanged += retryChanges;
            Closed += (_, _) => _draft.PropertyChanged -= retryChanges;
            RefreshRetry();
            retry.Click += (_, _) =>
            {
                if (_fileActionRunning || !retry.IsEnabled || !retry.IsVisible) return;
                if (!owner.RetryDraftReconciliation(_draft))
                    retryStatus.Text = _draft.Language == UiLanguage.Deutsch
                        ? "Abgleich konnte nicht angefordert werden. Entwurf bleibt erhalten."
                        : "Reconciliation could not be requested. The draft is retained.";
            };
        }
        var originalStatus = CreateStatusTextBlock();
        var originalCheck = new Button { Content = german ? "Originalzustand prüfen" : "Check original state",
            IsVisible = owner is not null, IsEnabled = false };
        if (owner is not null)
        {
            refreshOriginal = () =>
            {
                originalCheck.IsEnabled = !_fileActionRunning && owner.CanCheckEditorOriginal(_draft);
                if (!_draft.IsAuthorized) originalStatus.Text = string.Empty;
            };
            System.ComponentModel.PropertyChangedEventHandler originalChanges = (_, args) =>
            {
                if (args.PropertyName == nameof(MarkdownDraftViewModel.ImpactEpoch)) originalStatus.Text = string.Empty;
                refreshOriginal();
            };
            _draft.PropertyChanged += originalChanges;
            Closed += (_, _) => _draft.PropertyChanged -= originalChanges;
            refreshOriginal();
            originalCheck.Click += async (_, _) =>
            {
                if (_fileActionRunning || !owner.CanCheckEditorOriginal(_draft)) return;
                var checkedEpoch = _draft.ImpactEpoch;
                _fileActionRunning = true;
                refreshOriginal();
                export.IsEnabled = false;
                refreshRetry();
                originalStatus.Text = string.Empty;
                try
                {
                    var result = await owner.CheckEditorOriginalAsync(_draft);
                    if (!_draft.IsAuthorized) return;
                    // A newer source observation may run before this continuation.
                    // Never restore a superseded positive check; a new explicit check is required.
                    originalStatus.Text = result switch
                    {
                        MarkdownSavePreparationDisposition.Unchanged when checkedEpoch != _draft.ImpactEpoch => german
                            ? "Quellenstand geändert oder nicht bestätigt. Originalzustand erneut prüfen."
                            : "Source snapshot changed or is unconfirmed. Check the original state again.",
                        MarkdownSavePreparationDisposition.Unchanged => german
                            ? "Byte-Revision und verfügbare Dateiidentität stimmten bei der Prüfung überein. Keine Schreibfreigabe."
                            : "Byte revision and available file identity matched when checked. Not permission to write.",
                        MarkdownSavePreparationDisposition.Conflict => german
                            ? "Originalzustand stimmt nicht mehr überein. Entwurf bleibt erhalten."
                            : "Original state no longer matches. The draft is retained.",
                        MarkdownSavePreparationDisposition.NotAuthorized => german
                            ? "Die Quellfreigabe ist nicht mehr gültig." : "The source grant is no longer current.",
                        MarkdownSavePreparationDisposition.Cancelled => german
                            ? "Prüfung abgebrochen." : "Check cancelled.",
                        _ => german ? "Originalzustand konnte nicht bestätigt werden." : "Original state could not be verified."
                    };
                }
                finally
                {
                    _fileActionRunning = false;
                    refreshOriginal();
                    if (pickerFactory is not null) export.IsEnabled = owner.CanExportEditorCopy(_draft);
                    refreshRetry();
                }
            };
        }
        var impact = new Button { Content = german ? "Auswirkungen prüfen…" : "Preview impact…", IsVisible = owner is not null };
        impact.Click += async (_, _) =>
        {
            if (!_fileActionRunning && owner is not null && draft.IsAuthorized)
                await new MarkdownImpactDialog(owner, draft) { RequestedThemeVariant = RequestedThemeVariant }.ShowDialog(this);
        };
        var footer = new StackPanel { Spacing = 6, Children = {
            new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, Children = {
                new Button { Content = german ? "Speichern (Original)" : "Save (original)", IsEnabled = false },
                originalCheck, export, impact, retry, close } },
            originalStatus, copyStatus, retryStatus, _confirmation } };
        var editor = new MarkdownDraftView { DataContext = draft };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(12) };
        Grid.SetRow(editor, 1); Grid.SetRow(footer, 2);
        layout.Children.Add(header); layout.Children.Add(editor); layout.Children.Add(footer);
        Content = layout;
        Closing += (_, args) =>
        {
            if (_fileActionRunning) { args.Cancel = true; return; }
            if (!_draft.IsDirty || ExplicitlyDiscarded) return;
            args.Cancel = true;
            RequestCloseDecision();
        };
    }

    private static TextBlock CreateStatusTextBlock()
    {
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
        status.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBlock.TextProperty)
                status.IsVisible = !string.IsNullOrEmpty(status.Text);
        };
        return status;
    }

    internal void RequestCloseDecision()
    {
        if (!_fileActionRunning && _draft.IsDirty) _confirmation.IsVisible = true;
        Activate();
    }
}
