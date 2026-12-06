using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Text;

namespace MaiksB.Studio.Views;

/// <summary>Renders a bounded, inert subset of Markdown AST nodes to native Avalonia controls.</summary>
internal sealed class MarkdownDocumentRenderer
{
    private const int MaxNodes = 512;
    private const int MaxDepth = 8;
    private const int MaxTableCells = 128;
    private const int MaxInlineNodes = 256;
    private const int MaxFallbackLength = 240;
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UsePreciseSourceLocation()
        .Build();

    private readonly string _unsupported;
    private readonly string _limited;
    private readonly string _image;
    private int _nodes;
    private int _inlineNodes;
    private bool _limitReported;

    internal MarkdownDocumentRenderer(string unsupported, string limited, string image)
    {
        _unsupported = unsupported;
        _limited = limited;
        _image = image;
    }

    internal Control Create(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var root = new StackPanel { Spacing = 10 };
        var document = Markdown.Parse(markdown, Pipeline);
        RenderBlocks(document, root, markdown, 0);
        return root;
    }

    private void RenderBlocks(ContainerBlock blocks, Panel target, string source, int depth)
    {
        foreach (var block in blocks)
        {
            if (!TakeNode(target)) return;
            if (depth > MaxDepth) { AddFallback(target, block, source); continue; }
            switch (block)
            {
                case HeadingBlock heading:
                    target.Children.Add(RenderParagraph(heading.Inline, fontSize: Math.Max(16, 30 - heading.Level * 2), bold: true));
                    break;
                case ParagraphBlock paragraph:
                    target.Children.Add(RenderParagraph(paragraph.Inline));
                    break;
                case FencedCodeBlock fenced:
                    AddCode(target, fenced.Lines.ToString());
                    break;
                case CodeBlock code:
                    AddCode(target, code.Lines.ToString());
                    break;
                case ListBlock list:
                    RenderList(list, target, source, depth + 1);
                    break;
                case QuoteBlock quote:
                    var quotePanel = new StackPanel { Spacing = 6, Margin = new Thickness(12, 0, 0, 0) };
                    RenderBlocks(quote, quotePanel, source, depth + 1);
                    target.Children.Add(new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(8, 0), Child = quotePanel });
                    break;
                case ThematicBreakBlock:
                    target.Children.Add(new Border { Height = 1, Background = Brushes.Gray, Margin = new Thickness(0, 5) });
                    break;
                case Table table:
                    RenderTable(table, target, source, depth + 1);
                    break;
                default:
                    AddFallback(target, block, source);
                    break;
            }
        }
    }

    private bool TakeNode(Panel target)
    {
        if (++_nodes <= MaxNodes) return true;
        ReportLimit(target);
        return false;
    }

    private void RenderList(ListBlock list, Panel target, string source, int depth)
    {
        if (depth > MaxDepth)
        {
            AddFallback(target, list, source);
            ReportLimit(target);
            return;
        }

        var listPanel = new StackPanel { Spacing = 4 };
        var index = int.TryParse(list.OrderedStart, out var start) ? start : 1;
        foreach (var item in list)
        {
            if (item is not ListItemBlock listItem) { AddFallback(listPanel, item, source); continue; }
            if (!TakeNode(listPanel)) break;
            var itemPanel = new StackPanel { Spacing = 3, Margin = new Thickness(depth * 12, 0, 0, 0) };
            var marker = list.IsOrdered ? $"{index++}{list.OrderedDelimiter} " : $"{list.BulletType} ";
            var firstParagraph = true;
            foreach (var child in listItem)
            {
                if (child is ParagraphBlock paragraph)
                {
                    var text = RenderParagraph(paragraph.Inline, marker: firstParagraph ? marker : null);
                    firstParagraph = false;
                    itemPanel.Children.Add(text);
                }
                else if (child is ListBlock nested) RenderList(nested, itemPanel, source, depth + 1);
                else if (child is CodeBlock code) AddCode(itemPanel, code.Lines.ToString());
                else AddFallback(itemPanel, child, source);
            }
            if (firstParagraph) itemPanel.Children.Insert(0, new TextBlock { Text = marker });
            listPanel.Children.Add(itemPanel);
        }
        target.Children.Add(listPanel);
    }

    private void RenderTable(Table table, Panel target, string source, int depth)
    {
        var rows = table.OfType<TableRow>().Take(MaxTableCells + 1).ToArray();
        var columnCount = rows.Select(row => row.Take(MaxTableCells + 1).Count()).DefaultIfEmpty(0).Max();
        if (depth > MaxDepth || columnCount == 0 || (long)rows.Length * columnCount > MaxTableCells)
        {
            AddFallback(target, table, source);
            ReportLimit(target);
            return;
        }

        var grid = new Grid { ColumnSpacing = 0, RowSpacing = 0 };
        for (var col = 0; col < columnCount; col++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var row = 0; row < rows.Length; row++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            var columnIndex = 0;
            foreach (var cell in rows[rowIndex].OfType<TableCell>())
            {
                var alignment = columnIndex < table.ColumnDefinitions.Count
                    ? table.ColumnDefinitions[columnIndex].Alignment switch
                    {
                        TableColumnAlign.Center => TextAlignment.Center,
                        TableColumnAlign.Right => TextAlignment.Right,
                        _ => TextAlignment.Left
                    }
                    : TextAlignment.Left;
                var cellPanel = new StackPanel { Spacing = 2 };
                foreach (var paragraph in cell.OfType<ParagraphBlock>()) cellPanel.Children.Add(RenderParagraph(paragraph.Inline, alignment: alignment));
                var border = new Border
                {
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(0.5),
                    Padding = new Thickness(6),
                    Child = cellPanel
                };
                if (rows[rowIndex].IsHeader) border.Background = Brushes.LightGray;
                Grid.SetRow(border, rowIndex);
                Grid.SetColumn(border, columnIndex++);
                grid.Children.Add(border);
                if (columnIndex >= columnCount) break;
            }
        }
        target.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid });
    }

    private TextBlock RenderParagraph(ContainerInline? inlines, double fontSize = 14, bool bold = false, TextAlignment alignment = TextAlignment.Left, string? marker = null)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = fontSize, TextAlignment = alignment };
        if (bold) text.FontWeight = FontWeight.SemiBold;
        if (marker is not null) text.Inlines!.Add(new Run(marker) { FontWeight = FontWeight.SemiBold });
        AppendInlines(inlines, text.Inlines!, 0);
        return text;
    }

    private void AppendInlines(ContainerInline? container, InlineCollection output, int depth)
    {
        if (container is null || (_limitReported && _inlineNodes >= MaxInlineNodes)) return;
        var count = 0;
        for (var node = container.FirstChild; node is not null && count++ < MaxInlineNodes; node = node.NextSibling)
        {
            if (++_inlineNodes > MaxInlineNodes)
            {
                if (!_limitReported) output.Add(new Run($" … [{_limited}]") { FontStyle = FontStyle.Italic });
                _limitReported = true;
                return;
            }
            switch (node)
            {
                case LiteralInline literal: output.Add(new Run(literal.Content.ToString())); break;
                case CodeInline code: output.Add(new Run(code.Content) { FontFamily = new FontFamily("monospace"), Background = Brushes.LightGray }); break;
                case LineBreakInline: output.Add(new LineBreak()); break;
                case LinkInline link when link.IsImage: output.Add(new Run($"[{_image}: {InlinePlainText(link)}]")); break;
                case LinkInline link: AppendInlines(link, output, depth + 1); break;
                case EmphasisInline emphasis when depth < MaxDepth:
                    Span span = emphasis.DelimiterCount > 1 ? new Bold() : new Italic();
                    AppendInlines(emphasis, span.Inlines, depth + 1);
                    output.Add(span);
                    break;
                case EmphasisInline emphasis:
                    output.Add(new Run(InlinePlainText(emphasis)));
                    output.Add(new Run($" [{_limited}]") { FontStyle = FontStyle.Italic });
                    break;
                case HtmlInline html: output.Add(new Run(html.Tag)); break;
                default:
                    var fragment = node is ContainerInline nested ? InlinePlainText(nested) : node.ToString() ?? string.Empty;
                    output.Add(new Run($"[{_unsupported} {fragment}]") { FontStyle = FontStyle.Italic });
                    break;
            }
        }
        if (count > MaxInlineNodes && !_limitReported) { output.Add(new Run($" … [{_limited}]") { FontStyle = FontStyle.Italic }); _limitReported = true; }
    }

    private static string InlinePlainText(ContainerInline container)
    {
        var result = new StringBuilder();
        var visited = 0;
        AppendPlainText(container, result, depth: 0, ref visited);
        return result.ToString();
    }

    private static void AppendPlainText(ContainerInline container, StringBuilder output, int depth, ref int visited)
    {
        if (depth > MaxDepth || visited >= MaxInlineNodes) { output.Append(" …"); return; }
        for (var node = container.FirstChild; node is not null && visited++ < MaxInlineNodes; node = node.NextSibling)
        {
            if (node is LiteralInline literal) output.Append(literal.Content);
            else if (node is CodeInline code) output.Append(code.Content);
            else if (node is LineBreakInline) output.Append('\n');
            else if (node is ContainerInline nested) AppendPlainText(nested, output, depth + 1, ref visited);
        }
        if (visited >= MaxInlineNodes) output.Append(" …");
    }

    private void AddCode(Panel target, string content) => target.Children.Add(new Border
    {
        Background = Brushes.LightGray,
        Padding = new Thickness(8),
        Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = content, FontFamily = new FontFamily("monospace"), TextWrapping = TextWrapping.NoWrap }
        }
    });

    private void AddFallback(Panel target, MarkdownObject node, string source)
    {
        var span = node.Span;
        var fragment = span.Start >= 0 && span.End >= span.Start && span.Start < source.Length
            ? source.Substring(span.Start, Math.Min(Math.Min(span.Length, MaxFallbackLength), source.Length - span.Start))
            : node.GetType().Name;
        target.Children.Add(new Border
        {
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            Child = new StackPanel { Spacing = 3, Children = { new TextBlock { Text = _unsupported, FontWeight = FontWeight.SemiBold }, new TextBlock { Text = fragment, TextWrapping = TextWrapping.Wrap } } }
        });
    }

    private void ReportLimit(Panel target)
    {
        if (_limitReported) return;
        _limitReported = true;
        target.Children.Add(new TextBlock { Text = _limited, TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic });
    }
}
