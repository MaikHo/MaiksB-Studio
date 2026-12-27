using System.ComponentModel;
using System.Xml;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Adapts the native source editor and inert renderer to one draft; it performs no file I/O.</summary>
public sealed partial class MarkdownDraftView : UserControl
{
    private readonly TextEditor _editor;
    private MarkdownDraftViewModel? _draft;
    private bool _updating;
    private bool _handlingEditorChange;
    private bool _findToolsOpen;
    private MarkdownDraftMode? _layoutMode;
    private double _sourceSplitWeight = 0.5;

    /// <summary>Initializes the source editor without enabling links, automatic tab conversion or disk actions.</summary>
    public MarkdownDraftView()
    {
        InitializeComponent();
        _editor = this.FindControl<TextEditor>("RawEditor")!;
        _editor.IsReadOnly = true;
        _editor.Options.EnableHyperlinks = false;
        _editor.Options.EnableEmailHyperlinks = false;
        _editor.Options.ConvertTabsToSpaces = false;
        _editor.TextChanged += (_, _) => TextChanged();
        this.FindControl<Button>("SourceMode")!.Click += (_, _) => SetMode(MarkdownDraftMode.Source);
        this.FindControl<Button>("PreviewMode")!.Click += (_, _) => SetMode(MarkdownDraftMode.Preview);
        this.FindControl<Button>("SplitMode")!.Click += (_, _) => SetMode(MarkdownDraftMode.Split);
        this.FindControl<Button>("UndoEdit")!.Click += (_, _) => { if (_draft?.CanEdit == true) _editor.Undo(); };
        this.FindControl<Button>("RedoEdit")!.Click += (_, _) => { if (_draft?.CanEdit == true) _editor.Redo(); };
        this.FindControl<Button>("ToggleFindTools")!.Click += (_, _) => SetFindTools(!_findToolsOpen, focus: true);
        this.FindControl<Button>("FindNext")!.Click += (_, _) => FindNextMatch();
        this.FindControl<Button>("ReplaceSelection")!.Click += (_, _) => ReplaceCurrentMatch();
        var conflictScroll = this.FindControl<ScrollViewer>("ConflictNoticeScroll")!;
        conflictScroll.KeyDown += (_, args) =>
        {
            if (!conflictScroll.IsFocused || args.KeyModifiers != KeyModifiers.None) return;
            var max = Math.Max(0, conflictScroll.Extent.Height - conflictScroll.Viewport.Height);
            var position = args.Key switch
            {
                Key.Home => 0,
                Key.End => max,
                Key.PageUp => conflictScroll.Offset.Y - conflictScroll.Viewport.Height,
                Key.PageDown => conflictScroll.Offset.Y + conflictScroll.Viewport.Height,
                Key.Up => conflictScroll.Offset.Y - 16,
                Key.Down => conflictScroll.Offset.Y + 16,
                _ => double.NaN
            };
            if (double.IsNaN(position)) return;
            conflictScroll.Offset = new Avalonia.Vector(conflictScroll.Offset.X, Math.Clamp(position, 0, max));
            args.Handled = true;
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => AttachDraft(DataContext as MarkdownDraftViewModel);
        DetachedFromVisualTree += (_, _) => AttachDraft(null);
        AttachedToVisualTree += (_, _) => AttachDraft(DataContext as MarkdownDraftViewModel);
        ActualThemeVariantChanged += (_, _) => ApplyHighlighting();
        ApplyHighlighting();
        AttachDraft(DataContext as MarkdownDraftViewModel);
    }

    private void AttachDraft(MarkdownDraftViewModel? draft)
    {
        if (ReferenceEquals(_draft, draft)) return;
        if (_draft is not null) _draft.PropertyChanged -= OnDraftChanged;
        _draft = draft;
        _findToolsOpen = false;
        if (draft is not null) draft.PropertyChanged += OnDraftChanged;
        SetEditorText(draft?.Source ?? string.Empty);
        RefreshPresentation();
    }

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MarkdownDraftViewModel.Source)) SetEditorText(_draft!.Source);
        RefreshPresentation();
    }

    private void SetEditorText(string text)
    {
        if (string.Equals(_editor.Text, text, StringComparison.Ordinal)) return;
        if (_handlingEditorChange)
        {
            // Avoid replacing a document from inside its own TextChanged callback. The view is hidden on authority loss.
            var owner = _draft;
            Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_draft, owner)) SetEditorText(owner?.Source ?? string.Empty); });
            return;
        }
        _updating = true;
        try { _editor.Text = text; }
        finally { _updating = false; }
    }

    private void TextChanged()
    {
        if (_updating) return;
        _handlingEditorChange = true;
        try
        {
            if (_draft is null || !_draft.TryUpdateSource(_editor.Text))
                SetEditorText(_draft?.Source ?? string.Empty);
        }
        finally { _handlingEditorChange = false; }
    }

    private void SetMode(MarkdownDraftMode mode)
    {
        if (_draft is not null) _draft.Mode = mode;
    }

    private void RefreshPresentation()
    {
        var german = _draft?.Language != UiLanguage.English;
        var mode = _draft?.IsAuthorized == false ? MarkdownDraftMode.Preview : _draft?.Mode ?? MarkdownDraftMode.Preview;
        var editable = _draft?.CanEdit == true;
        _editor.IsReadOnly = !editable;
        Avalonia.Automation.AutomationProperties.SetName(_editor, german ? "Markdown-Quelltext" : "Markdown source");
        Avalonia.Automation.AutomationProperties.SetName(_editor.TextArea, german ? "Markdown-Quelltext" : "Markdown source");
        Avalonia.Automation.AutomationProperties.SetName(this.FindControl<ScrollViewer>("DraftPreviewScroll")!,
            german ? "Markdown-Vorschau" : "Markdown preview");
        _editor.IsVisible = mode != MarkdownDraftMode.Preview;
        var preview = this.FindControl<ScrollViewer>("DraftPreviewScroll")!;
        preview.IsVisible = mode != MarkdownDraftMode.Source;
        preview.Margin = mode == MarkdownDraftMode.Split ? new Avalonia.Thickness(8, 0, 0, 0) : new Avalonia.Thickness(0);
        var layout = this.FindControl<Grid>("EditorLayout")!;
        if (_layoutMode != mode)
        {
            // Remember the user's split width, and do not reset it on each source change.
            if (_layoutMode == MarkdownDraftMode.Split)
            {
                var total = layout.ColumnDefinitions[0].ActualWidth + layout.ColumnDefinitions[2].ActualWidth;
                if (total > 0) _sourceSplitWeight = Math.Clamp(layout.ColumnDefinitions[0].ActualWidth / total, 0.2, 0.8);
            }
            layout.ColumnDefinitions[0].MinWidth = 0;
            layout.ColumnDefinitions[2].MinWidth = 0;
            layout.ColumnDefinitions[0].Width = mode == MarkdownDraftMode.Preview ? new GridLength(0) :
                new GridLength(mode == MarkdownDraftMode.Split ? _sourceSplitWeight : 1, GridUnitType.Star);
            layout.ColumnDefinitions[1].Width = new GridLength(mode == MarkdownDraftMode.Split ? 6 : 0);
            layout.ColumnDefinitions[2].Width = mode == MarkdownDraftMode.Source ? new GridLength(0) :
                new GridLength(mode == MarkdownDraftMode.Split ? 1 - _sourceSplitWeight : 1, GridUnitType.Star);
            if (mode == MarkdownDraftMode.Split)
            {
                layout.ColumnDefinitions[0].MinWidth = 110;
                layout.ColumnDefinitions[2].MinWidth = 110;
            }
            _layoutMode = mode;
        }
        var divider = this.FindControl<GridSplitter>("DraftSplitDivider")!;
        divider.IsVisible = mode == MarkdownDraftMode.Split;
        Avalonia.Automation.AutomationProperties.SetName(divider, german ? "Quelltext- und Vorschaubreite ändern" : "Resize source and preview");
        this.FindControl<WrapPanel>("EditingTools")!.IsVisible = _editor.IsVisible;
        this.FindControl<WrapPanel>("FindTools")!.IsVisible = _editor.IsVisible && _findToolsOpen;
        void Label(string name, string de, string en, bool enabled = true)
        {
            var button = this.FindControl<Button>(name)!;
            button.Content = german ? de : en;
            button.IsEnabled = enabled;
        }
        Label("SourceMode", "Quelltext", "Source");
        Label("PreviewMode", "Vorschau", "Preview");
        Label("SplitMode", "Geteilte Ansicht", "Split view");
        this.FindControl<Button>("SourceMode")!.Classes.Set("accent", mode == MarkdownDraftMode.Source);
        this.FindControl<Button>("PreviewMode")!.Classes.Set("accent", mode == MarkdownDraftMode.Preview);
        this.FindControl<Button>("SplitMode")!.Classes.Set("accent", mode == MarkdownDraftMode.Split);
        Label("UndoEdit", "Rückgängig", "Undo", editable);
        Label("RedoEdit", "Wiederholen", "Redo", editable);
        Label("ToggleFindTools", _findToolsOpen ? "Suche schließen" : "Suchen / Ersetzen",
            _findToolsOpen ? "Close find" : "Find / replace");
        Label("FindNext", "Weitersuchen", "Find next");
        Label("ReplaceSelection", "Ersetzen", "Replace", editable);
        var findBox = this.FindControl<TextBox>("FindText")!;
        findBox.Watermark = german ? "Suchen" : "Find";
        Avalonia.Automation.AutomationProperties.SetName(findBox, german ? "Suchen" : "Find");
        var replacement = this.FindControl<TextBox>("ReplaceText")!;
        replacement.Watermark = german ? "Ersetzen durch" : "Replace with";
        Avalonia.Automation.AutomationProperties.SetName(replacement, german ? "Ersetzen durch" : "Replace with");
        replacement.IsEnabled = editable;
        this.FindControl<TextBlock>("DraftStatus")!.Text = _draft?.IsAuthorized == false
            ? (german ? "Freigabe nicht mehr gültig; Entwurf verborgen" : "Authorization ended; draft hidden")
            : _draft?.IsDirty == true
            ? (german ? "Ungespeicherte Änderungen" : "Unsaved changes")
            : (editable ? (german ? "Entwurf im Speicher" : "In-memory draft") : (german ? "Schreibgeschützt" : "Read-only"));
        var warning = this.FindControl<TextBlock>("OriginalConflictStatus")!;
        warning.Text = _draft?.ObservedConflict switch
        {
            SourceRevisionDifferenceKind.Changed => german
                ? "Konflikt: Der Originaltext wurde außerhalb dieses Entwurfs geändert. Dein Entwurf bleibt erhalten."
                : "Conflict: The original text changed outside this draft. Your draft is retained.",
            SourceRevisionDifferenceKind.Missing => german
                ? "Konflikt: Die ursprüngliche Datei fehlt im bestätigten Abgleich. Dein Entwurf bleibt erhalten."
                : "Conflict: The original file is missing from the confirmed scan. Your draft is retained.",
            SourceRevisionDifferenceKind.Ambiguous => german
                ? "Konflikt: Die ursprüngliche Datei ist im bestätigten Abgleich nicht eindeutig. Dein Entwurf bleibt erhalten."
                : "Conflict: The original file is ambiguous in the confirmed scan. Your draft is retained.",
            _ => string.Empty
        };
        if (_draft?.ObservedConflict is not null)
            warning.Text += german
                ? " Weiter bearbeiten oder bei Bedarf eine neue Kopie speichern. Zum erneuten Lesen: Entwurf bewusst schließen (Änderungen ggf. verwerfen), Dateiliste aktualisieren und die vorhandene, eindeutige Datei im Explorer erneut öffnen."
                : " Keep editing or save a separate new copy if needed. To reread the original: deliberately close the draft (discard changes if necessary), refresh the file list and reopen the file in the explorer if it exists and is unambiguous.";
        if (_draft?.ReconciliationUnconfirmed == true)
            warning.Text = (warning.Text + " " + (german
                ? "Hintergrundabgleich nicht bestätigt; erneut abgleichen."
                : "Background reconciliation unconfirmed; retry reconciliation.")).Trim();
        warning.IsVisible = warning.Text.Length != 0;
        var conflictScroll = this.FindControl<ScrollViewer>("ConflictNoticeScroll")!;
        Avalonia.Automation.AutomationProperties.SetName(conflictScroll, german ? "Konflikt- und Abgleichhinweis" : "Conflict and reconciliation notice");
        var renderer = this.FindControl<MarkdownDocumentPresenter>("DraftPreview")!;
        var copy = WorkspaceCopy.For(_draft?.Language ?? UiLanguage.Deutsch);
        renderer.UnsupportedContent = copy.MarkdownUnsupported;
        renderer.RenderLimitReached = copy.MarkdownLimitReached;
        renderer.ImageNotLoaded = copy.MarkdownImageNotLoaded;
        renderer.LinkUnavailable = copy.MarkdownLinkUnavailable;
        renderer.Document = _draft?.Preview;
    }

    private void SetFindTools(bool open, bool focus)
    {
        if (!_editor.IsVisible) return;
        _findToolsOpen = open;
        RefreshPresentation();
        if (focus)
        {
            if (open) this.FindControl<TextBox>("FindText")!.Focus();
            else _editor.TextArea.Focus();
        }
    }

    private bool FindNextMatch()
    {
        var query = this.FindControl<TextBox>("FindText")!.Text ?? string.Empty;
        if (query.Length == 0) return false;
        var text = _editor.Text;
        var start = Math.Clamp(_editor.SelectionStart + _editor.SelectionLength, 0, text.Length);
        var found = text.IndexOf(query, start, StringComparison.Ordinal);
        if (found < 0 && start != 0) found = text.IndexOf(query, StringComparison.Ordinal);
        if (found < 0) return false;
        _editor.Select(found, query.Length);
        _editor.ScrollToLine(_editor.Document.GetLineByOffset(found).LineNumber);
        return true;
    }

    private void ReplaceCurrentMatch()
    {
        if (_draft?.CanEdit != true) return;
        var query = this.FindControl<TextBox>("FindText")!.Text ?? string.Empty;
        if (query.Length == 0) return;
        if (!string.Equals(_editor.SelectedText, query, StringComparison.Ordinal) && !FindNextMatch()) return;
        _editor.Document.Replace(_editor.SelectionStart, _editor.SelectionLength,
            this.FindControl<TextBox>("ReplaceText")!.Text ?? string.Empty);
    }

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        // AvaloniaEdit 11.3.0 provides primary+Y; also support the conventional shifted Z.
        // Only intercept within the raw editor. Search/replace fields keep their own undo stack.
        if (args.Key == Key.Z && args.KeyModifiers == (primary | KeyModifiers.Shift) &&
            _editor.IsVisible && _editor.TextArea.IsKeyboardFocusWithin)
        {
            args.Handled = true;
            if (_draft?.CanEdit == true) _editor.Redo();
            return;
        }
        if ((args.KeyModifiers & primary) != primary || args.Key is not (Key.F or Key.H)) return;
        if (_draft?.Mode == MarkdownDraftMode.Preview) SetMode(MarkdownDraftMode.Split);
        if (!_editor.IsVisible) return;
        SetFindTools(true, focus: false);
        this.FindControl<TextBox>(args.Key == Key.H && _draft?.CanEdit == true ? "ReplaceText" : "FindText")!.Focus();
        args.Handled = true;
    }

    private void ApplyHighlighting()
    {
        // Presentation only; choose high-contrast palettes rather than the upstream light-only Markdown colors.
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var heading = dark ? "#9CDCFE" : "#005A8B";
        var emphasis = dark ? "#DCDCAA" : "#704000";
        var code = dark ? "#CE9178" : "#8B321A";
        var link = dark ? "#80CBC4" : "#005C58";
        var xml = $$"""
            <SyntaxDefinition name="B-Studio Markdown" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
              <Color name="Heading" foreground="{{heading}}" fontWeight="bold" />
              <Color name="Emphasis" foreground="{{emphasis}}" />
              <Color name="Code" foreground="{{code}}" />
              <Color name="Link" foreground="{{link}}" />
              <RuleSet>
                <Rule color="Heading">^\s{0,3}\#{1,6}(\s|$).*</Rule>
                <Rule color="Emphasis">\*\*[^*]+\*\*|__[^_]+__|\*[^*]+\*|_[^_]+_</Rule>
                <Rule color="Code">`[^`]+`|^\s{0,3}(```|~~~).*</Rule>
                <Rule color="Link">!?\[[^\]]+\]\([^)]*\)</Rule>
              </RuleSet>
            </SyntaxDefinition>
            """;
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        _editor.SyntaxHighlighting = HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
