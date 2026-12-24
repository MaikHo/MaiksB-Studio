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
using System.Windows.Input;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Renders a bounded, inert subset of Markdown AST nodes to native Avalonia controls.</summary>
internal sealed class MarkdownDocumentRenderer
{
    private const int MaxRenderNodes = 512;
    private const int MaxDepth = 8;
    private const int MaxTableCells = 128;
    private const int MaxFallbackLength = 240;
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UsePreciseSourceLocation()
        .Build();

    private readonly string _unsupported;
    private readonly string _limited;
    private readonly string _image;
    private readonly string _linkUnavailable;
    private readonly string _linkNotListed;
    private readonly string _linkAmbiguous;
    private readonly ICommand? _linkCommand;
    private readonly PresentedDocumentLinkContext? _linkContext;
    private int _renderNodes;
    private bool _limitReached;

    internal MarkdownDocumentRenderer(string unsupported, string limited, string image,
        string linkUnavailable = "Link unavailable in this source", ICommand? linkCommand = null,
        PresentedDocumentLinkContext? linkContext = null,
        string linkNotListed = "Target not in the current source list",
        string linkAmbiguous = "Ambiguous target in the current source list")
    {
        _unsupported = unsupported;
        _limited = limited;
        _image = image;
        _linkUnavailable = linkUnavailable;
        _linkNotListed = linkNotListed;
        _linkAmbiguous = linkAmbiguous;
        _linkCommand = linkCommand;
        _linkContext = linkContext;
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
            if (_limitReached || !TakeRenderNode(target)) return;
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

    private bool TakeRenderNode(Panel target)
    {
        if (_limitReached) return false;
        if (_renderNodes < MaxRenderNodes)
        {
            _renderNodes++;
            return true;
        }
        ReportLimit(target);
        return false;
    }

    private bool TakeRenderNode(InlineCollection target)
    {
        if (_limitReached) return false;
        if (_renderNodes < MaxRenderNodes)
        {
            _renderNodes++;
            return true;
        }
        target.Add(new Run($" … [{_limited}]") { FontStyle = FontStyle.Italic });
        _limitReached = true;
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
            if (_limitReached) break;
            if (item is not ListItemBlock listItem)
            {
                if (!TakeRenderNode(listPanel)) break;
                AddFallback(listPanel, item, source);
                continue;
            }
            if (!TakeRenderNode(listPanel)) break;
            var itemPanel = new StackPanel { Spacing = 3, Margin = new Thickness(depth * 12, 0, 0, 0) };
            var marker = list.IsOrdered ? $"{index++}{list.OrderedDelimiter} " : $"{list.BulletType} ";
            var firstParagraph = true;
            foreach (var child in listItem)
            {
                if (!TakeRenderNode(itemPanel)) break;
                if (child is ParagraphBlock paragraph)
                {
                    var text = RenderParagraph(paragraph.Inline, marker: firstParagraph ? marker : null);
                    firstParagraph = false;
                    itemPanel.Children.Add(text);
                }
                else if (child is ListBlock nested) RenderList(nested, itemPanel, source, depth + 1);
                else if (child is CodeBlock code) AddCode(itemPanel, code.Lines.ToString());
                else AddFallback(itemPanel, child, source);
                if (_limitReached) break;
            }
            if (firstParagraph) itemPanel.Children.Insert(0, new TextBlock { Text = marker });
            listPanel.Children.Add(itemPanel);
            if (_limitReached) break;
        }
        target.Children.Add(listPanel);
    }

    private void RenderTable(Table table, Panel target, string source, int depth)
    {
        var rows = table.OfType<TableRow>().Take(MaxTableCells + 1).ToArray();
        var cellCounts = rows.Select(row => row.OfType<TableCell>().Take(MaxTableCells + 1).Count()).ToArray();
        var cellCount = cellCounts.Sum();
        var columnCount = cellCounts.DefaultIfEmpty(0).Max();
        if (depth > MaxDepth || rows.Length > MaxTableCells || columnCount == 0 ||
            cellCount > MaxTableCells || _renderNodes + rows.Length + cellCount > MaxRenderNodes)
        {
            AddFallback(target, table, source);
            ReportLimit(target);
            return;
        }
        _renderNodes += rows.Length + cellCount;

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
                foreach (var paragraph in cell.OfType<ParagraphBlock>())
                {
                    if (!TakeRenderNode(cellPanel)) break;
                    cellPanel.Children.Add(RenderParagraph(paragraph.Inline, bold: rows[rowIndex].IsHeader, alignment: alignment));
                    if (_limitReached) break;
                }
                var border = new Border
                {
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(0.5),
                    Padding = new Thickness(6),
                    Child = cellPanel
                };
                Grid.SetRow(border, rowIndex);
                Grid.SetColumn(border, columnIndex++);
                grid.Children.Add(border);
                if (_limitReached || columnIndex >= columnCount) break;
            }
            if (_limitReached) break;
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
        if (container is null || _limitReached) return;
        if (depth > MaxDepth)
        {
            ReportLimit(output);
            return;
        }

        for (var node = container.FirstChild; node is not null && !_limitReached; node = node.NextSibling)
        {
            if (!TakeRenderNode(output)) return;
            switch (node)
            {
                case LiteralInline literal: output.Add(new Run(literal.Content.ToString())); break;
                case CodeInline code: output.Add(new Run(code.Content) { FontFamily = new FontFamily("monospace") }); break;
                case LineBreakInline lineBreak when lineBreak.IsHard: output.Add(new LineBreak()); break;
                case LineBreakInline: output.Add(new Run(" ")); break;
                case LinkInline link when link.IsImage: output.Add(new Run($"[{_image}: {InlinePlainText(link, output)}]")); break;
                case LinkInline link:
                    var target = link.Url ?? string.Empty;
                    RelativeLinkResolution? resolution = _linkContext is null ? null : BrowseSourceDocuments.ClassifyRelativeTarget(
                        _linkContext.OriginRelativePath, target, _linkContext.Candidates);
                    if (resolution?.Candidate is { } candidate && _linkCommand is not null)
                    {
                        output.Add(new InlineUIContainer
                        {
                            Child = new Button { Content = new TextBlock { Text = PlainLabel(link) },
                                Command = _linkCommand, CommandParameter = new MarkdownLinkProposal(_linkContext!, candidate), Padding = new Thickness(2, 0) }
                        });
                    }
                    else
                    {
                        AppendInlines(link, output, depth + 1);
                        // This only describes the displayed snapshot; it does not assert live file existence.
                        var status = resolution?.Disposition switch
                        {
                            RelativeLinkDisposition.NotListed => _linkNotListed,
                            RelativeLinkDisposition.Ambiguous => _linkAmbiguous,
                            _ => _linkUnavailable
                        };
                        output.Add(new Run($" [{status}]") { FontStyle = FontStyle.Italic });
                    }
                    break;
                case EmphasisInline emphasis when depth < MaxDepth:
                    Span span = emphasis.DelimiterCount > 1 ? new Bold() : new Italic();
                    AppendInlines(emphasis, span.Inlines, depth + 1);
                    output.Add(span);
                    break;
                case EmphasisInline emphasis:
                    output.Add(new Run(InlinePlainText(emphasis, output)));
                    if (!_limitReached) ReportLimit(output);
                    break;
                case HtmlInline html: output.Add(new Run(html.Tag)); break;
                default:
                    var fragment = node is ContainerInline nested ? InlinePlainText(nested, output) : node.ToString() ?? string.Empty;
                    output.Add(new Run($"[{_unsupported} {fragment}]") { FontStyle = FontStyle.Italic });
                    break;
            }
        }
    }

    private static string PlainLabel(LinkInline link)
    {
        var text = new StringBuilder();
        void Append(ContainerInline container, int depth)
        {
            if (depth > MaxDepth) return;
            for (var node = container.FirstChild; node is not null && text.Length < MaxFallbackLength; node = node.NextSibling)
            {
                if (node is LiteralInline literal) text.Append(literal.Content);
                else if (node is CodeInline code) text.Append(code.Content);
                else if (node is ContainerInline nested) Append(nested, depth + 1);
            }
        }
        Append(link, 0);
        return text.Length == 0 ? link.Url ?? string.Empty : text.ToString();
    }

    private string InlinePlainText(ContainerInline container, InlineCollection output, int depth = 0)
    {
        var result = new StringBuilder();
        AppendPlainText(container, result, output, depth);
        return result.ToString();
    }

    private void AppendPlainText(ContainerInline container, StringBuilder result, InlineCollection output, int depth)
    {
        if (depth > MaxDepth)
        {
            ReportLimit(output);
            return;
        }
        for (var node = container.FirstChild; node is not null && !_limitReached; node = node.NextSibling)
        {
            if (!TakeRenderNode(output)) return;
            if (node is LiteralInline literal) result.Append(literal.Content);
            else if (node is CodeInline code) result.Append(code.Content);
            else if (node is LineBreakInline) result.Append('\n');
            else if (node is ContainerInline nested) AppendPlainText(nested, result, output, depth + 1);
        }
    }

    private void AddCode(Panel target, string content) => target.Children.Add(new Border
    {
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

    private void ReportLimit(InlineCollection target)
    {
        if (_limitReached) return;
        _limitReached = true;
        target.Add(new Run($" [{_limited}]") { FontStyle = FontStyle.Italic });
    }

    private void ReportLimit(Panel target)
    {
        if (_limitReached) return;
        _limitReached = true;
        target.Children.Add(new TextBlock { Text = _limited, TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic });
    }
}
