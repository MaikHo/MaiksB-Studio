using Avalonia;
using Avalonia.Controls;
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
    internal Func<Window, IMarkdownNoteSaveFilePicker> DraftCopyPickerFactory { get; set; } =
        owner => new AvaloniaMarkdownNoteSaveFilePicker(owner);
    /// <summary>Search module projected into the document tab through native Avalonia bindings.</summary>
    public static readonly StyledProperty<SearchViewModel?> SearchProperty =
        AvaloniaProperty.Register<DocumentView, SearchViewModel?>(nameof(Search));

    /// <summary>Loads native bindings for the document module.</summary>
    public DocumentView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<Button>("OpenMarkdownDraftButton")!.Click += async (_, _) => await OpenMarkdownDraftAsync();
        this.WhenActivated(disposables =>
        {
            if (ViewModel?.Browser is { } browser) browser.Activator.Activate().DisposeWith(disposables);
            if (ViewModel?.Bookmarks is { } bookmarks) bookmarks.Activator.Activate().DisposeWith(disposables);

            var tabs = this.FindControl<TabControl>("WorkspaceTabs")!;
            void UpdateBookmarkVisibility() => ViewModel?.Bookmarks?.SetBookmarkTabVisible(
                ReferenceEquals(tabs.SelectedItem, this.FindControl<TabItem>("BookmarkTab")));
            EventHandler<SelectionChangedEventArgs> selectionChanged = (_, _) => UpdateBookmarkVisibility();
            tabs.SelectionChanged += selectionChanged;
            UpdateBookmarkVisibility();
            disposables.Add(Disposable.Create(() =>
            {
                tabs.SelectionChanged -= selectionChanged;
                ViewModel?.Bookmarks?.SetBookmarkTabVisible(false);
            }));
        });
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
