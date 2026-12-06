using Avalonia;
using Avalonia.Controls;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Views;

/// <summary>Adapts the selected document value to the existing inert Markdown text controls.</summary>
public sealed class MarkdownDocumentPresenter : ContentControl
{
    /// <summary>Document selected by the presentation model.</summary>
    public static readonly StyledProperty<MarkdownDocument?> DocumentProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, MarkdownDocument?>(nameof(Document));

    /// <summary>Gets or sets the selected document rendered by this control.</summary>
    public MarkdownDocument? Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DocumentProperty)
            Content = Document is { } document ? SafeMarkdownView.Create(document.Content) : null;
    }
}
