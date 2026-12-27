using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class MarkdownDraftEditorHeadlessTests
{
    private const string Raw = "# Heading\r\n## Unterüberschrift\n\r**Fett** *Kursiv*\r\n[Verweis](../Dokumentation.md)\n\n| Spalte A | Spalte B |\r\n| --- | --- |\n| 1 | <em>Rohtext</em> |\r\n\n<div data-example=\"literal\">HTML bleibt Quelltext</div>\n:::unknown\n👩🏽‍💻 ä e\u0301\t\n";

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(false)]
    [InlineData(true)]
    public void ActualEditorPreservesRawTextAndThreeModes(bool dark)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var vm = new MarkdownDraftViewModel(new MarkdownDocument("a/Notes.md", Raw), true, UiLanguage.Deutsch);
        var view = new MarkdownDraftView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 600,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var editor = view.FindControl<TextEditor>("RawEditor")!;
            var preview = view.FindControl<MarkdownDocumentPresenter>("DraftPreview")!;
            var scroll = view.FindControl<ScrollViewer>("DraftPreviewScroll")!;
            Assert.Equal(Raw, editor.Text);
            Assert.Equal(Raw, preview.Document!.Content);
            Assert.NotNull(editor.SyntaxHighlighting);
            Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, view.ActualThemeVariant);
            Assert.Equal(Color.Parse(dark ? "#9CDCFE" : "#005A8B"), editor.SyntaxHighlighting.GetNamedColor("Heading").Foreground.GetColor(null!));
            Assert.True(editor.ShowLineNumbers);
            Assert.False(editor.Options.EnableHyperlinks);
            Assert.False(editor.Options.EnableEmailHyperlinks);
            Assert.False(editor.IsReadOnly);
            Assert.True(editor.IsVisible && scroll.IsVisible);
            Assert.False(vm.IsDirty);
            Assert.Null(preview.LinkCommand);
            Assert.Null(preview.LinkContext);
            view.FindControl<Button>("SourceMode")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(editor.IsVisible && !scroll.IsVisible);
            view.FindControl<Button>("PreviewMode")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(!editor.IsVisible && scroll.IsVisible);
            view.FindControl<Button>("SplitMode")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(editor.IsVisible && scroll.IsVisible);
            Assert.True(editor.TextArea.Focus());
            editor.CaretOffset = 0;
            window.KeyTextInput("## Neu");
            editor.Document.Insert("## Neu".Length, "\n");
            Assert.Equal("## Neu\n" + Raw, vm.Source);
            Assert.Equal(vm.Source, preview.Document!.Content);
            Assert.True(vm.IsDirty);
            Assert.True(editor.Undo());
            Assert.True(editor.Undo());
            Assert.Equal(Raw, vm.Source);
            Assert.False(vm.IsDirty);
            Assert.True(editor.Redo());
            Assert.True(editor.Redo());
            Assert.Equal("## Neu\n" + Raw, vm.Source);
            vm.Language = UiLanguage.English;
            Assert.Equal("Source", view.FindControl<Button>("SourceMode")!.Content);
            Assert.Equal("Unsaved changes", view.FindControl<TextBlock>("DraftStatus")!.Text);
            Assert.Equal("## Neu\n" + Raw, editor.Text);
            Assert.Equal(vm.Source, preview.Document!.Content);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public void ReadOnlyAndFreezeRejectMutationsAndRetainOriginalText()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var vm = new MarkdownDraftViewModel(new MarkdownDocument("a.md", Raw), false, UiLanguage.English);
        var view = new MarkdownDraftView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var editor = view.FindControl<TextEditor>("RawEditor")!;
            Assert.True(editor.IsReadOnly);
            Assert.True(editor.TextArea.Focus());
            window.KeyTextInput("x");
            Assert.Equal(Raw, editor.Text);
            Assert.False(vm.TryUpdateSource("x"));
            Assert.False(view.FindControl<Button>("ReplaceSelection")!.IsEnabled);
            Assert.False(view.FindControl<Button>("UndoEdit")!.IsEnabled);
            Assert.Equal(Raw, editor.Text);
            Assert.False(vm.IsDirty);
            var writable = new MarkdownDraftViewModel(new MarkdownDocument("b.md", Raw), true, UiLanguage.English);
            view.DataContext = writable;
            editor.Document.Insert(0, "!");
            writable.Freeze();
            Assert.True(editor.IsReadOnly);
            Assert.False(writable.TryUpdateSource("x"));
            Assert.Equal("!" + Raw, writable.Source);
            Assert.True(writable.IsDirty);
        }
        finally { window.Close(); }
    }
    [AvaloniaFact, Trait("Suite", "Headless")]
    public void LiteralFindAndReplaceUseTheNativeDocumentUndoStack()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var vm = new MarkdownDraftViewModel(new MarkdownDocument("a.md", Raw), true, UiLanguage.English);
        var view = new MarkdownDraftView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var editor = view.FindControl<TextEditor>("RawEditor")!;
            Assert.False(view.FindControl<WrapPanel>("FindTools")!.IsVisible);
            Assert.Contains("accent", view.FindControl<Button>("SplitMode")!.Classes);
            Assert.True(editor.TextArea.Focus());
            var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            window.KeyPress(Key.F, modifier, PhysicalKey.F, "f");
            window.KeyRelease(Key.F, modifier, PhysicalKey.F, "f");
            Assert.True(view.FindControl<TextBox>("FindText")!.IsFocused);
            Assert.True(view.FindControl<WrapPanel>("FindTools")!.IsVisible);
            // The replacement shortcut must also be routed to the actual editor shell.
            var previewMode = view.FindControl<Button>("PreviewMode")!;
            Assert.True(previewMode.Focus());
            previewMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(previewMode.IsFocused);
            window.KeyPress(Key.H, modifier, PhysicalKey.H, "h");
            window.KeyRelease(Key.H, modifier, PhysicalKey.H, "h");
            Assert.Equal(MarkdownDraftMode.Split, vm.Mode);
            Assert.True(view.FindControl<TextBox>("ReplaceText")!.IsFocused);
            Assert.Contains("accent", view.FindControl<Button>("SplitMode")!.Classes);
            Assert.Equal(Raw, vm.Source);
            view.FindControl<TextBox>("FindText")!.Text = "**Fett**";
            view.FindControl<Button>("FindNext")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("**Fett**", editor.SelectedText);
            view.FindControl<TextBox>("ReplaceText")!.Text = "**Bold**";
            view.FindControl<Button>("ReplaceSelection")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Raw.Replace("**Fett**", "**Bold**", StringComparison.Ordinal), vm.Source);
            Assert.True(editor.TextArea.Focus());
            window.KeyPress(Key.Z, modifier, PhysicalKey.Z, "z");
            window.KeyRelease(Key.Z, modifier, PhysicalKey.Z, "z");
            Assert.Equal(Raw, vm.Source);
            Assert.False(vm.IsDirty);
            // AvaloniaEdit 11.3.0 currently binds Redo to platform-primary+Y on all RIDs.
            window.KeyPress(Key.Y, modifier, PhysicalKey.Y, "y");
            window.KeyRelease(Key.Y, modifier, PhysicalKey.Y, "y");
            Assert.Equal(Raw.Replace("**Fett**", "**Bold**", StringComparison.Ordinal), vm.Source);
            Assert.True(vm.IsDirty);
            view.FindControl<Button>("UndoEdit")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Raw, vm.Source);
            Assert.False(vm.IsDirty);
            view.FindControl<Button>("RedoEdit")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(vm.IsDirty);
            vm.Freeze();
            view.FindControl<Button>("ReplaceSelection")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Raw.Replace("**Fett**", "**Bold**", StringComparison.Ordinal), vm.Source);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public void PlatformPrimaryShiftZRedoesOnlyFocusedEditableMarkdownSource()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var vm = new MarkdownDraftViewModel(new MarkdownDocument("a.md", Raw), true, UiLanguage.English);
        var view = new MarkdownDraftView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var editor = view.FindControl<TextEditor>("RawEditor")!;
            var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            var redo = primary | RawInputModifiers.Shift;
            Assert.True(editor.TextArea.Focus());
            editor.Document.Insert(0, "## New\n");
            Assert.Equal("## New\n" + Raw, vm.Source);
            window.KeyPress(Key.Z, primary, PhysicalKey.Z, "z");
            window.KeyRelease(Key.Z, primary, PhysicalKey.Z, "z");
            Assert.Equal(Raw, vm.Source);
            Assert.False(vm.IsDirty);
            window.KeyPress(Key.Z, redo, PhysicalKey.Z, "Z");
            window.KeyRelease(Key.Z, redo, PhysicalKey.Z, "Z");
            Assert.Equal("## New\n" + Raw, vm.Source);
            Assert.True(vm.IsDirty);
            Assert.Equal(vm.Source, view.FindControl<MarkdownDocumentPresenter>("DraftPreview")!.Document!.Content);
            Assert.True(editor.Undo());
            Assert.Equal(Raw, vm.Source);
            view.FindControl<Button>("ToggleFindTools")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(view.FindControl<TextBox>("FindText")!.Focus());
            window.KeyPress(Key.Z, redo, PhysicalKey.Z, "Z");
            window.KeyRelease(Key.Z, redo, PhysicalKey.Z, "Z");
            Assert.Equal(Raw, vm.Source);
            Assert.False(vm.IsDirty);
            var previewMode = view.FindControl<Button>("PreviewMode")!;
            previewMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(previewMode.Focus());
            window.KeyPress(Key.Z, redo, PhysicalKey.Z, "Z");
            window.KeyRelease(Key.Z, redo, PhysicalKey.Z, "Z");
            Assert.Equal(MarkdownDraftMode.Preview, vm.Mode);
            Assert.Equal(Raw, vm.Source);
            view.FindControl<Button>("SplitMode")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(editor.TextArea.Focus());
            window.KeyPress(Key.Z, redo | RawInputModifiers.Alt, PhysicalKey.Z, "Z");
            window.KeyRelease(Key.Z, redo | RawInputModifiers.Alt, PhysicalKey.Z, "Z");
            Assert.Equal(Raw, vm.Source);
            vm.Freeze();
            window.KeyPress(Key.Z, redo, PhysicalKey.Z, "Z");
            window.KeyRelease(Key.Z, redo, PhysicalKey.Z, "Z");
            Assert.Equal(Raw, vm.Source);
            Assert.False(vm.IsDirty);
        }
        finally { window.Close(); }
    }

}
