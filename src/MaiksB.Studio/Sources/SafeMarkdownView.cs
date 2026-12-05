using Avalonia.Controls;
using Avalonia.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MaiksB.Studio.Sources;

/// <summary>Creates native text controls from a deliberately small, inert Markdown subset.</summary>
public static class SafeMarkdownView
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    /// <summary>Parses Markdown to AST, then maps block text to native Avalonia controls. Links, images and HTML stay inert.</summary>
    public static Control Create(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var stack = new StackPanel { Spacing = 10 };
        foreach (var block in Markdown.Parse(markdown, Pipeline))
        {
            switch (block)
            {
                case HeadingBlock heading:
                    stack.Children.Add(new TextBlock { Text = InlineText(heading.Inline), FontSize = Math.Max(16, 28 - heading.Level * 2), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
                    break;
                case ParagraphBlock paragraph:
                    stack.Children.Add(new TextBlock { Text = InlineText(paragraph.Inline), TextWrapping = TextWrapping.Wrap });
                    break;
                case FencedCodeBlock code:
                    stack.Children.Add(new TextBlock { Text = code.Lines.ToString(), FontFamily = new FontFamily("monospace"), TextWrapping = TextWrapping.Wrap });
                    break;
                case ListBlock list:
                    foreach (var item in list)
                        if (item is ListItemBlock listItem)
                            stack.Children.Add(new TextBlock { Text = "• " + string.Join(" ", listItem.OfType<ParagraphBlock>().Select(p => InlineText(p.Inline))), TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(14, 0) });
                    break;
            }
        }
        return stack;
    }

    private static string InlineText(ContainerInline? container)
    {
        if (container is null) return string.Empty;
        var output = new System.Text.StringBuilder();
        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    var text = literal.Content.ToString();
                    if (!(text.Contains('<') && text.Contains('>'))) output.Append(text);
                    break;
                case CodeInline code: output.Append(code.Content); break;
                case LineBreakInline: output.Append(' '); break;
                case LinkInline link: output.Append(InlineText(link)); break;
                case HtmlInline: break;
            }
        }
        return output.ToString();
    }
}
