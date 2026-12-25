using Avalonia;
using Avalonia.Controls;
using System.Windows.Input;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.ViewModels;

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
    /// <summary>Localized label for a target absent from the current source list.</summary>
    public static readonly StyledProperty<string> LinkNotListedProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, string>(nameof(LinkNotListed), "Target not in the current source list");
    /// <summary>Localized label for duplicate target identities in the current source list.</summary>
    public static readonly StyledProperty<string> LinkAmbiguousProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, string>(nameof(LinkAmbiguous), "Ambiguous target in the current source list");
    /// <summary>Command that receives an explicit, relative Markdown target after a user activates a link.</summary>
    public static readonly StyledProperty<ICommand?> LinkCommandProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, ICommand?>(nameof(LinkCommand));
    /// <summary>Authority snapshot bound to the exact source document currently displayed.</summary>
    public static readonly StyledProperty<PresentedDocumentLinkContext?> LinkContextProperty =
        AvaloniaProperty.Register<MarkdownDocumentPresenter, PresentedDocumentLinkContext?>(nameof(LinkContext));

    /// <summary>Localized label used when Markdown content is outside the supported subset.</summary>
    public string UnsupportedContent { get => GetValue(UnsupportedContentProperty); set => SetValue(UnsupportedContentProperty, value); }
    /// <summary>Localized label used when the safe rendering bounds are reached.</summary>
    public string RenderLimitReached { get => GetValue(RenderLimitReachedProperty); set => SetValue(RenderLimitReachedProperty, value); }
    /// <summary>Localized label shown instead of loading an image.</summary>
    public string ImageNotLoaded { get => GetValue(ImageNotLoadedProperty); set => SetValue(ImageNotLoadedProperty, value); }
    /// <summary>Localized explanation shown for non-navigable link targets.</summary>
    public string LinkUnavailable { get => GetValue(LinkUnavailableProperty); set => SetValue(LinkUnavailableProperty, value); }
    /// <summary>Localized explanation when no candidate matches the current list.</summary>
    public string LinkNotListed { get => GetValue(LinkNotListedProperty); set => SetValue(LinkNotListedProperty, value); }
    /// <summary>Localized explanation when multiple candidates match.</summary>
    public string LinkAmbiguous { get => GetValue(LinkAmbiguousProperty); set => SetValue(LinkAmbiguousProperty, value); }
    /// <summary>Explicit UI command for user-activated internal link targets.</summary>
    public ICommand? LinkCommand { get => GetValue(LinkCommandProperty); set => SetValue(LinkCommandProperty, value); }
    /// <summary>Navigation identity for this exact displayed source projection.</summary>
    public PresentedDocumentLinkContext? LinkContext { get => GetValue(LinkContextProperty); set => SetValue(LinkContextProperty, value); }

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
            change.Property == LinkUnavailableProperty || change.Property == LinkNotListedProperty ||
            change.Property == LinkAmbiguousProperty || change.Property == LinkCommandProperty || change.Property == LinkContextProperty)
        {
            if (Document is { } text && text.RelativePath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                Content = new TextBlock { Text = text.Content, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
                return;
            }
            Content = Document is { } document
                ? new MarkdownDocumentRenderer(UnsupportedContent, RenderLimitReached, ImageNotLoaded,
                    LinkUnavailable, LinkCommand, LinkContext, LinkNotListed, LinkAmbiguous).Create(document.Content)
                : null;
        }
    }
}
