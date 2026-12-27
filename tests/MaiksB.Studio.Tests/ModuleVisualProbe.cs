using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

/// <summary>Separate actual Skia captures for the existing desktop modules, using an isolated synthetic workspace.</summary>
[Collection("Avalonia headless")]
public sealed class ModuleVisualProbe
{
    /// <summary>Open each module through the real keyboard-accessible entry. No model connection is requested.</summary>
    [Fact, Trait("Suite", "Visual")]
    public async Task CaptureModules()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(VisualLayoutProbe.SkiaApplication));
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.True(await session.Dispatch(async () => { await CaptureModulesAsync(); return true; }, timeout.Token));
        }
        finally { await Task.Run(session.Dispose); }
    }

    private static async Task CaptureModulesAsync()
    {
        var root = Directory.CreateTempSubdirectory("b-studio-modules-");
        var workspace = root.CreateSubdirectory("Example-Workspace");
        var source = root.CreateSubdirectory("Synthetic-Source");
        var file = Path.Combine(source.FullName, "Guide.md");
        const string markdown = "# Example documentation\n\n## Overview\n\nA **synthetic** Markdown example.\n\n- One\n- Two\n\n```csharp\npublic sealed record Example(string Name);\n```\n";
        await File.WriteAllTextAsync(file, markdown);
        var temporaryOutput = root.CreateSubdirectory("Screenshots");
        var output = Environment.GetEnvironmentVariable("B_STUDIO_VISUAL_CAPTURE_DIR") ?? temporaryOutput.FullName;
        Directory.CreateDirectory(output);
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        window.Width = 1280; window.Height = 720;
        var primary = window.FindControl<Grid>("PrimaryContent")!;
        var dock = window.FindControl<Grid>("DockedPanel")!;
        var divider = window.FindControl<GridSplitter>("PanelDivider")!;
        var notesView = window.FindControl<NotesView>("NotesView")!;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(workspace.FullName);
            await shell.Sources.ImportFolderAsync(source.FullName);
            shell.Sources.SelectedSource = Assert.Single(shell.Sources.Sources);
            var browser = shell.Document.Browser!;
            await WaitFor(() => browser.Candidates.Count > 0);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(shell.Document);
            browser.SelectedCandidate = Assert.Single(browser.Candidates);
            await browser.OpenDocumentCommand.Execute(browser.SelectedCandidate).ToTask();
            Assert.NotNull(shell.Document.SelectedDocument);
            shell.SelectedThemeIndex=1;
            var originalDocument = shell.Document.SelectedDocument;

            foreach (var size in new[] { new Size(1280,720), new Size(900,620), new Size(560,400) })
            {
                window.Width=size.Width;window.Height=size.Height;
                var suffix = ((int)size.Width).ToString();
                if (size.Width != 1280)
                {
                    shell.Workspace.Language = UiLanguage.English;
                    shell.SelectedThemeIndex = 2;
                }
                Capture(window, "context-"+suffix);
                Press(window, window.FindControl<Button>("NotesToggle")!);
                await WaitFor(() => shell.IsNotesPanelOpen);
                Capture(window, "notes-"+suffix);
                AssertDock(size);
                if (size.Width == 1280)
                {
                    var previousWidth = dock.Bounds.Width;
                    Assert.True(divider.Focus(NavigationMethod.Tab));
                    window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, "");
                    window.KeyRelease(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, "");
                    Capture(window, "notes-resized");
                    var adjustedWidth = dock.Bounds.Width;
                    Assert.True(Math.Abs(adjustedWidth - previousWidth) > 0.5);
                    Press(window, window.FindControl<Button>("CloseNotesPanel")!);
                    await WaitFor(() => !shell.IsNotesPanelOpen);
                    Assert.True(primary.IsEffectivelyVisible && !dock.IsEffectivelyVisible);
                    Press(window, window.FindControl<Button>("NotesToggle")!);
                    await WaitFor(() => shell.IsNotesPanelOpen);
                    Capture(window,"notes-reopened");
                    Assert.InRange(dock.Bounds.Width, adjustedWidth - 1, adjustedWidth + 1);
                }
                if (size.Width == 560)
                {
                    var panel = window.FindControl<Border>("NotesPanel")!;
                    var scroll = Assert.Single(panel.GetVisualDescendants().OfType<ScrollViewer>(),
                        item => item.Content == notesView);
                    Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                    Press(window, notesView.FindControl<Button>("NotesNewButton")!);
                    await WaitFor(() => shell.Notes!.CanEdit);
                    var editorBox = notesView.FindControl<TextBox>("NotesEditor")!;
                    editorBox.BringIntoView();
                    Capture(window, "notes-min-editor");
                    Assert.True(scroll.Offset.Y > 0);
                    editorBox.Text = "Synthetic note, not source content.";
                    await WaitFor(() => shell.Notes!.HasUnsavedChanges);
                    var close = window.FindControl<Button>("CloseNotesPanel")!;
                    // Closing a transient panel must not discard the existing notes draft.
                    Press(window, close);
                    await WaitFor(() => !shell.IsNotesPanelOpen);
                    Assert.True(shell.Notes!.HasUnsavedChanges);
                    Press(window, window.FindControl<Button>("NotesToggle")!);
                    await WaitFor(() => shell.IsNotesPanelOpen);
                    Assert.Equal("Synthetic note, not source content.", editorBox.Text);
                    var save = notesView.FindControl<Button>("NotesSaveButton")!;
                    save.BringIntoView();
                    Capture(window, "notes-min-save");
                    Press(window, save);
                    await WaitFor(() => !shell.Notes!.HasUnsavedChanges && shell.Notes.Notes.Count == 1);
                }
                Press(window, window.FindControl<Button>("CloseNotesPanel")!);
                await WaitFor(() => !shell.IsNotesPanelOpen);
                Assert.True(primary.IsEffectivelyVisible && !dock.IsEffectivelyVisible);
                Assert.Same(originalDocument, shell.Document.SelectedDocument);
                Press(window, window.FindControl<Button>("LocalProviderToggle")!);
                await WaitFor(() => shell.IsLocalProviderPanelOpen);
                Capture(window, "models-"+suffix);
                AssertDock(size);
                Press(window, window.FindControl<Button>("CloseLocalProviderPanel")!);
                await WaitFor(() => !shell.IsLocalProviderPanelOpen);
                Press(window, window.FindControl<Button>("ChatToggle")!);
                await WaitFor(() => shell.Chat!.IsEnabled);
                Capture(window, "chat-"+suffix);
                AssertDock(size);
                Press(window, window.FindControl<Button>("CloseChatPanel")!);
                await WaitFor(() => !shell.Chat!.IsEnabled);
                Assert.True(primary.IsEffectivelyVisible && !dock.IsEffectivelyVisible);
                Assert.Same(originalDocument, shell.Document.SelectedDocument);
                Press(window, window.FindControl<Button>("ResearchToggle")!);
                await WaitFor(() => shell.Research?.CanCreate == true);
                Capture(window, "research-"+suffix);
                Press(window, window.FindControl<Button>("ResearchToggle")!);
                await WaitFor(() => shell.Research is null);
                Press(window, window.FindControl<Button>("LearningToggle")!);
                await WaitFor(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
                Capture(window, "learning-"+suffix);
                Press(window, window.FindControl<Button>("LearningToggle")!);
                await WaitFor(() => shell.Learning is null);
                Assert.Equal(markdown, await File.ReadAllTextAsync(file));
            }

            window.Width = 1280; window.Height = 720;
            shell.Workspace.Language = UiLanguage.Deutsch;
            shell.SelectedThemeIndex = 1;
            await shell.Sources.PrepareAccessModeCommand.Execute().ToTask();
            await shell.Sources.ConfirmAccessModeCommand.Execute().ToTask();
            await WaitFor(() => browser.Candidates.Count > 0);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(shell.Document);
            browser.SelectedCandidate = Assert.Single(browser.Candidates);
            await browser.OpenDocumentCommand.Execute(browser.SelectedCandidate).ToTask();
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var openDraft = documentView.FindControl<Button>("OpenMarkdownDraftButton")!;
            Capture(window,"editor-entry");
            Assert.True(openDraft.IsEnabled);
            Press(window, openDraft);
            await WaitFor(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            Capture(dialog, "editor-source");
            var editor = Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>());
            Press(dialog, editor.FindControl<Button>("PreviewMode")!);
            Capture(dialog, "editor-preview");
            Press(dialog, editor.FindControl<Button>("SplitMode")!);
            Capture(dialog, "editor-split");
            var editorLayout = editor.FindControl<Grid>("EditorLayout")!;
            var raw = editor.FindControl<AvaloniaEdit.TextEditor>("RawEditor")!;
            var preview = editor.FindControl<ScrollViewer>("DraftPreviewScroll")!;
            var split = editor.FindControl<GridSplitter>("DraftSplitDivider")!;
            var findTools = editor.FindControl<WrapPanel>("FindTools")!;
            Assert.True(raw.IsEffectivelyVisible && preview.IsEffectivelyVisible && split.IsEffectivelyVisible);
            Assert.Equal("Markdown-Quelltext", Avalonia.Automation.AutomationProperties.GetName(raw.TextArea));
            Assert.Equal("Markdown-Vorschau", Avalonia.Automation.AutomationProperties.GetName(preview));
            Assert.False(findTools.IsEffectivelyVisible);
            var priorWidth = raw.Bounds.Width;
            Assert.True(split.Focus(NavigationMethod.Tab));
            dialog.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, "");
            dialog.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, "");
            Capture(dialog, "editor-split-resized");
            var modifiedWidth = raw.Bounds.Width;
            Assert.True(Math.Abs(modifiedWidth - priorWidth) > 0.5);
            Press(dialog, editor.FindControl<Button>("SourceMode")!);
            Capture(dialog,"editor-source-full");
            Assert.True(raw.IsEffectivelyVisible && !preview.IsEffectivelyVisible);
            Press(dialog, editor.FindControl<Button>("SplitMode")!);
            Capture(dialog,"editor-split-restored");
            Assert.InRange(raw.Bounds.Width, modifiedWidth - 1, modifiedWidth + 1);
            dialog.Width = dialog.MinWidth; dialog.Height = dialog.MinHeight;
            Capture(dialog,"editor-split-minimum");
            Assert.True(editorLayout.Bounds.Height > 150);
            Assert.InRange(raw.Bounds.Width, 110, 410);
            Assert.InRange(preview.Bounds.Width, 102, 410);
            Press(dialog, editor.FindControl<Button>("ToggleFindTools")!);
            Capture(dialog,"editor-find-minimum");
            Assert.True(findTools.IsEffectivelyVisible);
            Assert.True(editor.FindControl<TextBox>("FindText")!.IsFocused);
            editor.FindControl<TextBox>("FindText")!.Text = "synthetic";
            Press(dialog, editor.FindControl<Button>("FindNext")!);
            Assert.Equal("synthetic", raw.SelectedText);
            Press(dialog, editor.FindControl<Button>("ToggleFindTools")!);
            Capture(dialog,"editor-find-closed-minimum");
            Assert.False(findTools.IsEffectivelyVisible);
            Assert.Equal(markdown, raw.Text);
            // Presentation-only counterprobe: supply the existing reconciliation state directly.
            // Source/watcher behaviour is covered by the separate editor-opening suite.
            var draft = Assert.IsType<MaiksB.Studio.ViewModels.MarkdownDraftViewModel>(editor.DataContext);
            draft.ObserveReconciliation(MaiksB.Studio.Core.Sources.SourceRevisionDifferenceKind.Changed, confirmed: false);
            Capture(dialog, "editor-conflict-minimum");
            var conflict = editor.FindControl<ScrollViewer>("ConflictNoticeScroll")!;
            Assert.True(conflict.IsEffectivelyVisible && conflict.Extent.Height > conflict.Viewport.Height);
            Assert.True(conflict.Focus(NavigationMethod.Tab));
            dialog.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, "");
            dialog.KeyRelease(Key.End, RawInputModifiers.None, PhysicalKey.End, "");
            Capture(dialog, "editor-conflict-scroll-minimum");
            Assert.True(conflict.Offset.Y > 0);
            raw.Document.Insert(0, "# Unsaved test\n");
            Assert.True(draft.IsDirty);
            dialog.Close();
            Capture(dialog, "editor-dirty-close-minimum");
            Assert.True(dialog.IsVisible);
            var discard = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Entwurf ausdrücklich verwerfen"));
            Assert.True(discard.IsEffectivelyVisible && discard.IsEffectivelyEnabled);
            Assert.True(discard.Focus(NavigationMethod.Tab));
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            // Enter closes the headless TopLevel on key-down; no key-up can be delivered to a closed window.
            await WaitFor(() => !dialog.IsVisible);
            Assert.Equal(markdown, await File.ReadAllTextAsync(file));
            shell.Workspace.Language = UiLanguage.English;
            shell.SelectedThemeIndex = 2;
            await WaitFor(() => openDraft.IsEffectivelyEnabled);
            Press(window, openDraft);
            await WaitFor(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var darkDialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var darkEditor = Assert.Single(darkDialog.GetVisualDescendants().OfType<MarkdownDraftView>());
            Press(darkDialog, darkEditor.FindControl<Button>("SplitMode")!);
            darkDialog.Width = 900; darkDialog.Height = 620;
            Capture(darkDialog, "editor-split-en-dark");
            Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, darkDialog.ActualThemeVariant);
            Assert.Equal("Find / replace", darkEditor.FindControl<Button>("ToggleFindTools")!.Content);
            Assert.Equal("Markdown source", Avalonia.Automation.AutomationProperties.GetName(darkEditor.FindControl<AvaloniaEdit.TextEditor>("RawEditor")!.TextArea));
            Assert.Equal(markdown, darkEditor.FindControl<AvaloniaEdit.TextEditor>("RawEditor")!.Text);
            var impactButton = Assert.Single(darkDialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Preview impact…"));
            Press(darkDialog, impactButton);
            await WaitFor(() => darkDialog.OwnedWindows.OfType<MarkdownImpactDialog>().Any(item => item.IsVisible));
            var impact = Assert.Single(darkDialog.OwnedWindows.OfType<MarkdownImpactDialog>());
            impact.Width = impact.MinWidth; impact.Height = impact.MinHeight;
            Capture(impact, "impact-min-en-dark");
            Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, impact.ActualThemeVariant);
            var pathInput = Assert.Single(impact.GetVisualDescendants().OfType<TextBox>(), box => box.Watermark?.StartsWith("Relative destination", StringComparison.Ordinal) == true);
            pathInput.Text = "Archive/Guide.md";
            var calculate = Assert.Single(impact.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Calculate preview"));
            Press(impact, calculate);
            await WaitFor(() => impact.GetVisualDescendants().OfType<TextBlock>().Any(x =>
                x.Text?.Contains("Affected Markdown files:", StringComparison.Ordinal) == true));
            Capture(impact, "impact-result-min-en-dark");
            var closeImpact = Assert.Single(impact.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Close"));
            Assert.True(closeImpact.IsEffectivelyVisible && closeImpact.IsEffectivelyEnabled);
            Assert.True(closeImpact.Focus(NavigationMethod.Tab));
            impact.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await WaitFor(() => !impact.IsVisible);
            darkDialog.Close();
            await WaitFor(() => !darkDialog.IsVisible);
            Assert.Equal(markdown, await File.ReadAllTextAsync(file));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<MarkdownDraftDialog>().ToArray()) dialog.Close();
            window.ApproveClose(); window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            await shell.Sources.DisposeWatchersAsync();
            Directory.Delete(root.FullName, true);
        }

        void AssertDock(Size size)
        {
            Assert.True(dock.IsEffectivelyVisible);
            Assert.Equal(size.Width >= 1120, primary.IsEffectivelyVisible);
            Assert.Equal(size.Width >= 1120, divider.IsEffectivelyVisible);
            if (size.Width >= 1120)
            {
                Assert.True(primary.Bounds.Right <= dock.Bounds.Left);
                Assert.InRange(dock.Bounds.Width, 360, 560);
            }
            else Assert.InRange(dock.Bounds.Width, size.Width - 34, size.Width - 30);
        }

        void Capture(Window top, string name)
        {
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var size = new Size(top.Width, top.Height);
            top.Measure(size); top.Arrange(new Rect(size));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = top.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame");
            Assert.Equal(new PixelSize((int)size.Width, (int)size.Height), bitmap.PixelSize);
            bitmap.Save(Path.Combine(output,name+".png"));
        }
    }

    private static void Press(Window window, Button button)
    {
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        Assert.True(button.Focus(NavigationMethod.Tab));
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitFor(Func<bool> ready)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < limit) await Task.Delay(20);
        Assert.True(ready());
    }
}
