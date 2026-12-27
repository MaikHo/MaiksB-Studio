using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using System.Reactive.Linq;
using Avalonia.Markup.Xaml;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Sources;
using Avalonia.ReactiveUI;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio.Views;

/// <summary>Native document selection, inert preview, and revision-checked result presentation.</summary>
public sealed partial class DocumentView : ReactiveUserControl<DocumentViewModel>
{
    private bool _openingEditor;
    private const double CompactWidth = 680;
    private bool _compact;
    private double _expandedNavigationWidth = 300;

    /// <summary>Source manager composed by the shell in the same navigation pane; no new model or operation owner.</summary>
    public static readonly StyledProperty<Control?> SourceManagerContentProperty =
        AvaloniaProperty.Register<DocumentView, Control?>(nameof(SourceManagerContent));

    /// <summary>The existing source management control, optionally supplied by the containing shell.</summary>
    public Control? SourceManagerContent
    {
        get => GetValue(SourceManagerContentProperty);
        set => SetValue(SourceManagerContentProperty, value);
    }
    internal Func<Window, IMarkdownNoteSaveFilePicker> DraftCopyPickerFactory { get; set; } =
        owner => new AvaloniaMarkdownNoteSaveFilePicker(owner);
    /// <summary>Search module projected into the document tab through native Avalonia bindings.</summary>
    public static readonly StyledProperty<SearchViewModel?> SearchProperty =
        AvaloniaProperty.Register<DocumentView, SearchViewModel?>(nameof(Search));

    /// <summary>Loads native bindings for the document module.</summary>
    public DocumentView()
    {
        AvaloniaXamlLoader.Load(this);
        var navigationToggle = this.FindControl<ToggleButton>("NavigationToggle")!;
        var sourceToggle = this.FindControl<ToggleButton>("SourceSectionToggle")!;
        navigationToggle.IsCheckedChanged += (_, _) => ApplyNavigationLayout();
        sourceToggle.Click += (_, _) => SelectNavigationSection(sources: true);
        this.FindControl<ToggleButton>("DocumentSectionToggle")!.Click += (_, _) => SelectNavigationSection(sources: false);
        SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < CompactWidth;
            if (_compact == compact) return;
            if (!_compact && navigationToggle.IsChecked == true)
                RememberNavigationWidth();
            _compact = compact;
            if (_compact && ViewModel?.SelectedDocument is not null)
                navigationToggle.IsChecked = false;
            ApplyNavigationLayout();
        };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == SourceManagerContentProperty)
                SelectNavigationSection(SourceManagerContent is not null);
        };
        SelectNavigationSection(SourceManagerContent is not null);
        ApplyNavigationLayout();
        this.FindControl<Button>("SearchResultsNavigationButton")!.Click += (_, _) => ShowSearchResults();
        this.FindControl<Button>("OpenMarkdownDraftButton")!.Click += async (_, _) => await OpenMarkdownDraftAsync();
        this.WhenActivated(disposables =>
        {
            if (ViewModel is { } current)
            {
                // A background projection update must not close a pane the user is
                // currently using. Only a document assignment during an explicit
                // open command (or direct selection of a scan preview) navigates.
                var opening = new List<IObservable<bool>>
                {
                    current.OpenResultCommand.IsExecuting,
                    current.OpenBacklinkCommand.IsExecuting
                };
                if (current.Browser is { } sourceBrowser)
                {
                    opening.Add(sourceBrowser.OpenDocumentCommand.IsExecuting);
                    opening.Add(sourceBrowser.OpenLinkedDocumentCommand.IsExecuting);
                    opening.Add(sourceBrowser.OpenBacklinkCommand.IsExecuting);
                    opening.Add(sourceBrowser.BackCommand.IsExecuting);
                }
                if (current.Bookmarks is { } bookmark)
                    opening.Add(bookmark.OpenCommand.IsExecuting);
                var isOpening = Observable.CombineLatest(opening).Select(states => states.Any(active => active));
                current.WhenAnyValue(model => model.SelectedDocument).Skip(1)
                    .WithLatestFrom(isOpening, (document, explicitOpen) => (document, explicitOpen))
                    .Where(change => change.document is not null && change.explicitOpen)
                    .Subscribe(_ => ShowOpenedDocument()).DisposeWith(disposables);

                var scanPreview = this.FindControl<ListBox>("ScannedPreviewList")!;
                EventHandler<SelectionChangedEventArgs> previewSelection = (_, _) =>
                {
                    if (scanPreview.IsKeyboardFocusWithin && scanPreview.SelectedItem is not null)
                        ShowOpenedDocument();
                };
                scanPreview.SelectionChanged += previewSelection;
                Disposable.Create(() => scanPreview.SelectionChanged -= previewSelection).DisposeWith(disposables);
            }
            if (ViewModel?.Browser is { } browser) browser.Activator.Activate().DisposeWith(disposables);
            if (ViewModel?.Bookmarks is { } bookmarks) bookmarks.Activator.Activate().DisposeWith(disposables);

            var tabs = this.FindControl<TabControl>("WorkspaceTabs")!;
            void UpdateBookmarkVisibility() => ViewModel?.Bookmarks?.SetBookmarkTabVisible(
                ReferenceEquals(tabs.SelectedItem, this.FindControl<TabItem>("BookmarkTab")));
            EventHandler<SelectionChangedEventArgs> selectionChanged = (_, args) =>
            {
                if (ReferenceEquals(args.Source, tabs)) SelectNavigationSection(sources: false);
                UpdateBookmarkVisibility();
            };
            tabs.SelectionChanged += selectionChanged;
            UpdateBookmarkVisibility();
            disposables.Add(Disposable.Create(() =>
            {
                tabs.SelectionChanged -= selectionChanged;
                ViewModel?.Bookmarks?.SetBookmarkTabVisible(false);
            }));
        });
    }


    // Layout adaptation is view-only: no new workspace, source, permission or document operation.
    // In a narrow window the toggle switches the *entire* available area between navigation
    // and document. In a wide window it controls a resizable sidebar. Keep both controls
    // attached: a collapsed pane must not create another module or change its selection.
    private void ApplyNavigationLayout()
    {
        var grid = this.FindControl<Grid>("WorkArea")!;
        var toggle = this.FindControl<ToggleButton>("NavigationToggle")!;
        var navigation = this.FindControl<Border>("NavigationPane")!;
        var splitter = this.FindControl<GridSplitter>("NavigationSplitter")!;
        var document = this.FindControl<ScrollViewer>("DocumentPane")!;
        var isOpen = toggle.IsChecked == true;
        if (!_compact && !isOpen && navigation.IsVisible)
            RememberNavigationWidth();
        var navColumn = grid.ColumnDefinitions[0];
        var dividerColumn = grid.ColumnDefinitions[1];
        var documentColumn = grid.ColumnDefinitions[2];
        navColumn.MinWidth = 0;
        navColumn.MaxWidth = double.PositiveInfinity;
        navColumn.Width = isOpen
            ? (_compact ? new GridLength(1, GridUnitType.Star) : new GridLength(_expandedNavigationWidth))
            : new GridLength(0);
        if (isOpen && !_compact)
        {
            navColumn.MinWidth = 200;
            navColumn.MaxWidth = 420;
        }
        dividerColumn.Width = new GridLength(isOpen && !_compact ? 6 : 0);
        documentColumn.Width = _compact && isOpen ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        var showDocument = !_compact || !isOpen;
        if ((!isOpen && navigation.IsKeyboardFocusWithin) ||
            (!showDocument && document.IsKeyboardFocusWithin))
            toggle.Focus(NavigationMethod.Tab);
        navigation.IsVisible = isOpen;
        splitter.IsVisible = isOpen && !_compact;
        document.IsVisible = showDocument;
        document.Margin = isOpen && !_compact ? new Thickness(12, 0, 0, 0) : new Thickness(0);
    }

    private void RememberNavigationWidth()
    {
        var width = this.FindControl<Grid>("WorkArea")!.ColumnDefinitions[0].ActualWidth;
        if (width >= 200 && width <= 420) _expandedNavigationWidth = width;
    }

    private void SelectNavigationSection(bool sources)
    {
        sources &= SourceManagerContent is not null;
        var sourcesToggle = this.FindControl<ToggleButton>("SourceSectionToggle")!;
        var documentsToggle = this.FindControl<ToggleButton>("DocumentSectionToggle")!;
        var sourceSection = this.FindControl<ContentControl>("SourceSection")!;
        var documentSection = this.FindControl<ScrollViewer>("DocumentNavigationScroll")!;
        if (!sources && sourceSection.IsKeyboardFocusWithin) documentsToggle.Focus(NavigationMethod.Tab);
        if (sources && documentSection.IsKeyboardFocusWithin) sourcesToggle.Focus(NavigationMethod.Tab);
        sourcesToggle.IsChecked = sources;
        documentsToggle.IsChecked = !sources;
        sourceSection.IsVisible = sources;
        documentSection.IsVisible = !sources;
    }

    private void ShowOpenedDocument()
    {
        SelectNavigationSection(sources: false);
        if (_compact)
            this.FindControl<ToggleButton>("NavigationToggle")!.IsChecked = false;
    }

    /// <summary>Shows the existing search-tab snapshot after a user-triggered search; no extra search is performed.</summary>
    internal void ShowSearchResults()
    {
        SelectNavigationSection(sources: false);
        this.FindControl<ToggleButton>("NavigationToggle")!.IsChecked = true;
        this.FindControl<TabControl>("WorkspaceTabs")!.SelectedItem = this.FindControl<TabItem>("SearchResultsTab");
    }

    internal async Task OpenMarkdownDraftAsync()
    {
        var model = ViewModel;
        if (_openingEditor || model is null || TopLevel.GetTopLevel(this) is not Window parent || !model.CanOpenEditorDraft) return;
        _openingEditor = true;
        var status = this.FindControl<TextBlock>("MarkdownDraftOpenStatus")!;
        status.Text = string.Empty;
        MarkdownDraftViewModel? draft = null;
        MarkdownDraftDialog? dialog = null;
        try
        {
            draft = await model.OpenEditorDraftAsync();
            if (draft is null || (!draft.IsAuthorized && !draft.IsDirty))
            {
                status.Text = model.EditorLanguage == Localization.UiLanguage.Deutsch
                    ? "Entwurf konnte nicht geöffnet werden. Quelle und Revision erneut prüfen."
                    : "Draft could not be opened. Check the source and revision again.";
                return;
            }
            // An invalidated dirty draft may be reopened only as a hidden buffer to discard or keep; content stays inaccessible.
            dialog = new MarkdownDraftDialog(draft, model, DraftCopyPickerFactory) { RequestedThemeVariant = parent.RequestedThemeVariant };
            await dialog.ShowDialog(parent);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            status.Text = model.EditorLanguage == Localization.UiLanguage.Deutsch
                ? "Editorfenster konnte nicht geöffnet werden. Ein vorhandener Entwurf bleibt erhalten."
                : "Editor window could not open. Any existing draft is retained.";
        }
        finally
        {
            if (draft is not null) model.ReleaseEditorDraft(draft, dialog?.ExplicitlyDiscarded == true);
            _openingEditor = false;
        }
    }

    /// <summary>The separately owned search module supplied once by the window composition.</summary>
    public SearchViewModel? Search
    {
        get => GetValue(SearchProperty);
        set => SetValue(SearchProperty, value);
    }
}
