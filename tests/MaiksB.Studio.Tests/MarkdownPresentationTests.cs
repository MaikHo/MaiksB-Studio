using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Views;
using Xunit;

namespace MaiksB.Studio.Tests;

[Trait("Suite", "Unit")]
public sealed class MarkdownPresentationTests
{
    private static Control Render(string markdown) => new MarkdownDocumentRenderer("Unsupported content", "Display limit reached", "Image not loaded")
        .Create(markdown);

    private static IEnumerable<Control> Descendants(Control root)
    {
        yield return root;
        if (root is ContentControl { Content: Control content })
            foreach (var child in Descendants(content)) yield return child;
        if (root is Panel panel)
            foreach (var child in panel.Children.OfType<Control>())
                foreach (var nested in Descendants(child)) yield return nested;
        if (root is Decorator { Child: { } decoratorChild })
            foreach (var child in Descendants(decoratorChild)) yield return child;
        if (root is ItemsControl items)
            foreach (var child in items.Items.OfType<Control>())
                foreach (var nested in Descendants(child)) yield return nested;
    }

    private static string VisibleText(Control root) => string.Join("\n", Descendants(root).OfType<TextBlock>().Select(text =>
        text.Text ?? string.Concat(text.Inlines?.Select(FlattenInline) ?? Enumerable.Empty<string>())));

    private static string FlattenInline(Inline inline) => inline switch
    {
        Run run => run.Text ?? string.Empty,
        Span span => string.Concat(span.Inlines?.Select(FlattenInline) ?? Enumerable.Empty<string>()),
        LineBreak => "\n",
        _ => inline.ToString() ?? string.Empty
    };

    [Fact]
    public void InlineFormattingLiteralAnglesAndHardBreakRemainVisible()
    {
        var root = Render("A <ordinary> & **bold** *italic* `x < y`  \nnext");
        var blocks = Descendants(root).OfType<TextBlock>().ToArray();
        var visible = VisibleText(root);

        Assert.Contains("A <ordinary> & ", visible);
        Assert.Contains("bold", visible);
        Assert.Contains("italic", visible);
        Assert.Contains("x < y", visible);
        Assert.Contains("next", visible);
        var codeBlock = Render("```text\na  b\n\tindented\n```");
        Assert.Contains("a  b\n\tindented", VisibleText(codeBlock));
        var inlineNodes = blocks.SelectMany(block => block.Inlines?.ToArray() ?? Array.Empty<Inline>()).ToArray();
        Assert.NotEmpty(inlineNodes.OfType<Bold>());
        Assert.NotEmpty(inlineNodes.OfType<Italic>());
        Assert.NotEmpty(inlineNodes.OfType<LineBreak>());
        Assert.Contains(inlineNodes.OfType<Run>(), run => run.FontFamily?.Name == "monospace");
    }

    [Fact]
    public void NestedListsPreserveMarkersAndOrderedStart()
    {
        var root = Render("4. First\n   - nested\n   - **deeper**\n5. Second");
        var visible = VisibleText(root);
        Assert.Contains("4.", visible);
        Assert.Contains("5.", visible);
        Assert.Contains("-", visible);
        Assert.Contains("nested", visible);
        Assert.Contains("deeper", visible);
        Assert.Contains("Second", visible);
    }

    [Fact]
    public void PipeTableCreatesAlignedNativeGrid()
    {
        var root = Render("| left | center | right |\n|:--|:--:|--:|\n| A | B | C |");
        var grid = Assert.Single(Descendants(root).OfType<Grid>());
        Assert.Equal(3, grid.ColumnDefinitions.Count);
        Assert.Equal(6, grid.Children.Count);
        var texts = Descendants(root).OfType<TextBlock>().ToArray();
        Assert.Contains(texts, text => text.TextAlignment == TextAlignment.Left && text.Inlines?.Any(inline => inline.ToString()?.Contains("A") == true) == true);
        Assert.Contains(texts, text => text.TextAlignment == TextAlignment.Center);
        Assert.Contains(texts, text => text.TextAlignment == TextAlignment.Right);
    }

    [Fact]
    public void UnsupportedAndBoundedContentHasVisibleFallback()
    {
        var unsupported = Render(string.Concat(Enumerable.Repeat("> ", 12)) + "visible payload");
        Assert.Contains("Unsupported content", VisibleText(unsupported));
        Assert.Contains("visible payload", VisibleText(unsupported));

        var many = string.Join("\n\n", Enumerable.Range(0, 600).Select(index => $"paragraph {index}"));
        var limited = Render(many);
        Assert.Contains("Display limit reached", VisibleText(limited));
        Assert.True(Descendants(limited).Count() <= 520);
    }


    [Fact]
    public void OneListItemCannotBypassTheDocumentRenderBudget()
    {
        var markdown = "- root item\n\n" + string.Join("\n\n", Enumerable.Range(0, 560).Select(index => $"  follow-up paragraph {index}"));
        var root = Render(markdown);
        var controls = Descendants(root).ToArray();
        var textBlocks = controls.OfType<TextBlock>().ToArray();

        Assert.True(textBlocks.Length <= 512, $"Expected the shared render budget, observed {textBlocks.Length} TextBlocks.");
        Assert.True(controls.Length <= 520, $"Expected bounded list layout controls, observed {controls.Length}.");
        Assert.Contains("follow-up paragraph 0", VisibleText(root));
        Assert.Contains("Display limit reached", VisibleText(root));
        Assert.DoesNotContain("follow-up paragraph 559", VisibleText(root));
    }

    [Fact]
    public void SmallTablesAndNestedBlocksShareTheSameBudget()
    {
        var smallMarkdown = string.Join("\n\n", Enumerable.Range(0, 2).Select(index =>
            $"| header {index} |\n| --- |\n| early cell {index} |")) + "\n\n> nested quote\n>\n> - nested item";
        var small = Render(smallMarkdown);
        Assert.DoesNotContain("Display limit reached", VisibleText(small));
        Assert.Contains("early cell 0", VisibleText(small));
        Assert.Contains("nested item", VisibleText(small));

        var earlyTables = string.Join("\n\n", Enumerable.Range(0, 30).Select(index =>
            $"| header {index} |\n| --- |\n| table-cell-{index} |"));
        var lateTables = string.Join("\n\n", Enumerable.Range(30, 90).Select(index =>
            $"| header {index} |\n| --- |\n| table-cell-{index} |"));
        var mixedTablesAndNestedBlocks = earlyTables + "\n\n> nested section\n>\n> - nested checkpoint\n\n" + lateTables;
        var limited = Render(mixedTablesAndNestedBlocks);
        var controls = Descendants(limited).ToArray();
        Assert.True(controls.Length <= 1024, $"Expected bounded controls, observed {controls.Length}.");
        Assert.Contains("table-cell-0", VisibleText(limited));
        Assert.Contains("nested checkpoint", VisibleText(limited));
        Assert.Contains("Display limit reached", VisibleText(limited));
        Assert.DoesNotContain("table-cell-119", VisibleText(limited));
    }

    [Fact]
    public void SoftBreakRemainsSpacingWhileExplicitHardBreakCreatesLineBreak()
    {
        var root = Render("soft\nbreak  \nhard\nnext");
        var paragraph = Assert.Single(Descendants(root).OfType<TextBlock>());
        var lines = paragraph.Inlines!.OfType<LineBreak>().ToArray();
        var visible = VisibleText(root);

        Assert.Single(lines);
        Assert.Contains("soft break", visible);
        Assert.Contains("break\nhard next", visible);
    }

    [Fact]
    public void LinksImagesHtmlAndCodeStayInertNativeText()
    {
        var root = Render("[visible label](https://example.invalid) ![picture](https://example.invalid/image)\n\n<script>literal</script>\n\n```mermaid\ngraph TD\n```");
        var controls = Descendants(root).ToArray();
        Assert.DoesNotContain(controls, control => control is Image or Button or HyperlinkButton);
        Assert.DoesNotContain(controls, control => control.GetType().Name.Contains("Hyperlink", StringComparison.Ordinal));
        var visible = VisibleText(root);
        Assert.Contains("visible label", visible);
        Assert.Contains("Image not loaded", visible);
        Assert.Contains("literal", visible);
        Assert.Contains("<script>", visible);
        Assert.Contains("graph TD", visible);
        Assert.DoesNotContain("https://", visible);
    }

    [Theory]
    [InlineData(UiLanguage.Deutsch)]
    [InlineData(UiLanguage.English)]
    public void LinkPresentationDistinguishesMissingAndAmbiguousTargetsWithoutMakingThemClickable(UiLanguage language)
    {
        var copy = WorkspaceCopy.For(language);
        var context = new PresentedDocumentLinkContext("workspace", "source", 1, 1, "docs/index.md", "revision", 1,
            [new MarkdownDocumentCandidate("docs/ambiguous.md", 1), new MarkdownDocumentCandidate("docs/ambiguous.md", 2),
             new MarkdownDocumentCandidate("docs/unique.md", 3)]);
        var command = new UnusedLinkCommand();
        var presenter = new MarkdownDocumentPresenter
        {
            LinkUnavailable = copy.MarkdownLinkUnavailable,
            LinkNotListed = copy.MarkdownLinkNotListed,
            LinkAmbiguous = copy.MarkdownLinkAmbiguous,
            LinkCommand = command,
            LinkContext = context,
            Document = new MarkdownDocument("docs/index.md", "[missing](missing.md) [ambiguous](ambiguous.md) [unsafe](https://example.invalid) [unique](unique.md)")
        };
        var root = Assert.IsType<StackPanel>(presenter.Content);
        var visible = VisibleText(root);
        Assert.Contains($"missing [{copy.MarkdownLinkNotListed}]", visible);
        Assert.Contains($"ambiguous [{copy.MarkdownLinkAmbiguous}]", visible);
        Assert.Contains($"unsafe [{copy.MarkdownLinkUnavailable}]", visible);
        var inlineButton = Assert.Single(Descendants(root).OfType<TextBlock>()
            .SelectMany(block => block.Inlines?.OfType<InlineUIContainer>() ?? []).Select(container => container.Child));
        var button = Assert.IsType<Button>(inlineButton);
        var proposal = Assert.IsType<MarkdownLinkProposal>(button.CommandParameter);
        Assert.Same(context, proposal.Presentation);
        Assert.Equal("docs/unique.md", proposal.Candidate.RelativePath);
        Assert.Equal(0, command.Executions);
        presenter.LinkContext = null;
        root = Assert.IsType<StackPanel>(presenter.Content);
        Assert.DoesNotContain(copy.MarkdownLinkNotListed, VisibleText(root));
        Assert.DoesNotContain(copy.MarkdownLinkAmbiguous, VisibleText(root));
        Assert.Empty(Descendants(root).OfType<TextBlock>()
            .SelectMany(block => block.Inlines?.OfType<InlineUIContainer>() ?? []));
    }

    private sealed class UnusedLinkCommand : System.Windows.Input.ICommand
    {
        public int Executions { get; private set; }
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => Executions++;
    }

    [Fact]
    public void PresenterKeepsSelectedDocumentAsTheOnlyDocumentInput()
    {
        var presenter = new MarkdownDocumentPresenter
        {
            UnsupportedContent = "Unsupported content",
            RenderLimitReached = "Display limit reached",
            ImageNotLoaded = "Image not loaded",
            Document = new MarkdownDocument("note.md", "**selected**")
        };
        Assert.Contains("selected", VisibleText(Assert.IsType<StackPanel>(presenter.Content)));
        presenter.Document = null;
        Assert.Null(presenter.Content);
    }

}

[Collection("Avalonia headless")]
public sealed class MarkdownThemeContrastHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void CodeAndTableTextKeepReadableContrastInLightAndDarkThemes()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var failures = new List<string>();
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var presenter = new MarkdownDocumentPresenter
            {
                UnsupportedContent = "Unsupported content",
                RenderLimitReached = "Display limit reached",
                ImageNotLoaded = "Image not loaded",
                Document = new MarkdownDocument("contrast.md",
                    "Inline `inline-code-marker`\n\n```text\ncode-block-marker\n```\n\n| header-marker | value |\n| --- | --- |\n| body | cell |")
            };
            var window = new Window { RequestedThemeVariant = theme, Content = presenter };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(theme, window.ActualThemeVariant);

            foreach (var marker in new[] { "inline-code-marker", "code-block-marker", "header-marker" })
            {
                var text = Assert.Single(Descendants(window).OfType<TextBlock>(), block =>
                    block.Text?.Contains(marker, StringComparison.Ordinal) == true ||
                    string.Concat(block.Inlines?.Select(FlattenInline) ?? Enumerable.Empty<string>()).Contains(marker, StringComparison.Ordinal));
                failures.AddRange(ContrastFailures(text, marker, window));
            }

            window.Close();
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        yield return root;
        if (root is ContentControl { Content: Control content })
            foreach (var child in Descendants(content)) yield return child;
        if (root is Panel panel)
            foreach (var child in panel.Children.OfType<Control>())
                foreach (var nested in Descendants(child)) yield return nested;
        if (root is Decorator { Child: { } decoratorChild })
            foreach (var child in Descendants(decoratorChild)) yield return child;
        if (root is ItemsControl items)
            foreach (var child in items.Items.OfType<Control>())
                foreach (var nested in Descendants(child)) yield return nested;
    }

    private static string FlattenInline(Inline inline) => inline switch
    {
        Run run => run.Text ?? string.Empty,
        Span span => string.Concat(span.Inlines?.Select(FlattenInline) ?? Enumerable.Empty<string>()),
        LineBreak => "\n",
        _ => inline.ToString() ?? string.Empty
    };

    private static IEnumerable<string> ContrastFailures(TextBlock text, string marker, Window window)
    {
        var foreground = Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color;
        var background = EffectiveBackground(text, window);
        if (ContrastRatio(foreground, background) < 4.5)
            yield return $"{marker} in {window.ActualThemeVariant}: foreground {foreground}, background {background}, contrast {ContrastRatio(foreground, background):F2}:1.";

        foreach (var run in text.Inlines?.OfType<Run>() ?? Enumerable.Empty<Run>())
        {
            if (run.Background is not ISolidColorBrush runBackground || runBackground.Color.A == 0) continue;
            if (ContrastRatio(foreground, runBackground.Color) < 4.5)
                yield return $"Inline run containing {marker} in {window.ActualThemeVariant}: foreground {foreground}, background {runBackground.Color}, contrast {ContrastRatio(foreground, runBackground.Color):F2}:1.";
        }
    }

    private static Color EffectiveBackground(Control control, Window window)
    {
        foreach (var ancestor in control.GetVisualAncestors().OfType<Control>())
        {
            if (ancestor is Border { Background: ISolidColorBrush brush } && brush.Color.A == 255) return brush.Color;
        }
        return Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color;
    }

    private static double ContrastRatio(Color first, Color second)
    {
        var lighter = Math.Max(Luminance(first), Luminance(second));
        var darker = Math.Min(Luminance(first), Luminance(second));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255d;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
}
