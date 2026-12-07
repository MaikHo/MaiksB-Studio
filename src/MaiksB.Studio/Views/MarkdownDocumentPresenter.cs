using Avalonia;
using Avalonia.Controls;
using System.Windows.Input;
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
    /// <summary>Localized label for internal links that are not in the current authorized listing.</summary>
    public static readonly StyledProperty<string> LinkUnavailableProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, string>(nameof(LinkUnavailable), "Link unavailable in this source");
    /// <summary>Command that receives an explicit, relative Markdown target after a user activates a link.</summary>
    public static readonly StyledProperty<ICommand?> LinkCommandProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, ICommand?>(nameof(LinkCommand));
    /// <summary>Relative targets currently present in the bounded authorized listing.</summary>
    public static readonly StyledProperty<IReadOnlyCollection<string>?> LinkTargetsProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, IReadOnlyCollection<string>?>(nameof(LinkTargets));

    /// <summary>Localized label used when Markdown content is outside the supported subset.</summary>
    public string UnsupportedContent { get => GetValue(UnsupportedContentProperty); set => SetValue(UnsupportedContentProperty, value); }
    /// <summary>Localized label used when the safe rendering bounds are reached.</summary>
    public string RenderLimitReached { get => GetValue(RenderLimitReachedProperty); set => SetValue(RenderLimitReachedProperty, value); }
    /// <summary>Localized label shown instead of loading an image.</summary>
    public string ImageNotLoaded { get => GetValue(ImageNotLoadedProperty); set => SetValue(ImageNotLoadedProperty, value); }
    /// <summary>Localized explanation shown for non-navigable link targets.</summary>
    public string LinkUnavailable { get => GetValue(LinkUnavailableProperty); set => SetValue(LinkUnavailableProperty, value); }
    /// <summary>Explicit UI command for user-activated internal link targets.</summary>
    public ICommand? LinkCommand { get => GetValue(LinkCommandProperty); set => SetValue(LinkCommandProperty, value); }
    /// <summary>Targets eligible for presentation as buttons in the current source listing.</summary>
    public IReadOnlyCollection<string>? LinkTargets { get => GetValue(LinkTargetsProperty); set => SetValue(LinkTargetsProperty, value); }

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
            change.Property == RenderLimitReachedProperty || change.Property == ImageNotLoadedProperty ||
            change.Property == LinkUnavailableProperty || change.Property == LinkCommandProperty || change.Property == LinkTargetsProperty)
        {
            Content = Document is { } document
                ? new MarkdownDocumentRenderer(UnsupportedContent, RenderLimitReached, ImageNotLoaded,
                    LinkUnavailable, LinkCommand, LinkTargets).Create(document.Content)
                : null;
        }
    }
}
