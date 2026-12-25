using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Modal in-memory draft host; ordinary shell navigation stays unavailable until a conscious close.</summary>
internal sealed class MarkdownDraftDialog : Window
{
    private readonly MarkdownDraftViewModel _draft;
    private readonly StackPanel _confirmation;
    internal bool ExplicitlyDiscarded { get; private set; }

    internal MarkdownDraftDialog(MarkdownDraftViewModel draft)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        var german = draft.Language == UiLanguage.Deutsch;
        Title = german ? "Markdown-Entwurf" : "Markdown draft";
        Width = 1000; Height = 700; MinWidth = 540; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var header = new TextBlock { Text = german
            ? "Entwurf im Arbeitsspeicher. Speichern in die Quelldatei ist noch nicht verfügbar."
            : "In-memory draft. Saving to the source file is not available yet.", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var close = new Button { Content = german ? "Schließen" : "Close" };
        close.Click += (_, _) => Close();
        var discard = new Button { Content = german ? "Entwurf ausdrücklich verwerfen" : "Discard draft explicitly" };
        discard.Click += (_, _) => { ExplicitlyDiscarded = true; Close(); };
        var keep = new Button { Content = german ? "Weiter bearbeiten" : "Keep editing" };
        _confirmation = new StackPanel { Spacing = 6, IsVisible = false,
            Children = { new TextBlock { Text = german ? "Ungespeicherte Änderungen gehen beim Verwerfen verloren." : "Discarding loses unsaved changes.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, Children = { discard, keep } } } };
        keep.Click += (_, _) => _confirmation.IsVisible = false;
        var footer = new StackPanel { Spacing = 6, Children = { close, _confirmation } };
        var editor = new MarkdownDraftView { DataContext = draft };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(12) };
        Grid.SetRow(editor, 1); Grid.SetRow(footer, 2);
        layout.Children.Add(header); layout.Children.Add(editor); layout.Children.Add(footer);
        Content = layout;
        Closing += (_, args) =>
        {
            if (!_draft.IsDirty || ExplicitlyDiscarded) return;
            args.Cancel = true;
            RequestCloseDecision();
        };
    }

    internal void RequestCloseDecision()
    {
        if (_draft.IsDirty) _confirmation.IsVisible = true;
        Activate();
    }
}
