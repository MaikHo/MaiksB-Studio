using Avalonia;
using Avalonia.Controls;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Views;

/// <summary>Adapts the selected document value to the existing inert Markdown text controls.</summary>
public sealed class MarkdownDocumentPresenter : ContentControl
{
    /// <summary>Document selected by the presentation model.</summary>
    public static readonly StyledProperty<MarkdownDocument?> DocumentProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, MarkdownDocument?>(nameof(Document));

    /// <summary>Avalonia property for the localized unsupported-content label.</summary>
    public static readonly StyledProperty<string> UnsupportedContentProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, string>(nameof(UnsupportedContent), "Unsupported Markdown content");
    /// <summary>Avalonia property for the localized render-limit notice.</summary>
    public static readonly StyledProperty<string> RenderLimitReachedProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, string>(nameof(RenderLimitReached), "Some content was omitted because it exceeded the display limit.");
    /// <summary>Avalonia property for the inert image label.</summary>
    public static readonly StyledProperty<string> ImageNotLoadedProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, string>(nameof(ImageNotLoaded), "Image not loaded");

    /// <summary>Localized label used when Markdown content is outside the supported subset.</summary>
    public string UnsupportedContent { get => GetValue(UnsupportedContentProperty); set => SetValue(UnsupportedContentProperty, value); }
    /// <summary>Localized label used when the safe rendering bounds are reached.</summary>
    public string RenderLimitReached { get => GetValue(RenderLimitReachedProperty); set => SetValue(RenderLimitReachedProperty, value); }
    /// <summary>Localized label shown instead of loading an image.</summary>
    public string ImageNotLoaded { get => GetValue(ImageNotLoadedProperty); set => SetValue(ImageNotLoadedProperty, value); }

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
        if (change.Property == DocumentProperty || change.Property == UnsupportedContentProperty ||
            change.Property == RenderLimitReachedProperty || change.Property == ImageNotLoadedProperty)
        {
            Content = Document is { } document
                ? new MarkdownDocumentRenderer(UnsupportedContent, RenderLimitReached, ImageNotLoaded).Create(document.Content)
                : null;
        }
    }
}
