using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class NotesDesktopEntryHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void ProductionWindowOpensTheNotesPanelFromTheMainView()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        try
        {
            window.Width = 560;
            window.Height = 400;
            window.Show();
            Layout(window);

            var toggle = window.FindControl<Button>("NotesToggle")!;
            var panel = window.FindControl<Border>("NotesPanel")!;
            var view = window.FindControl<NotesView>("NotesView")!;
            Assert.True(toggle.IsVisible);
            Assert.True(toggle.Bounds.Width > 0);
            Assert.True(toggle.Bounds.Height > 0);
            Assert.False(panel.IsVisible);
            Assert.Same(view.ViewModel, view.DataContext);
            Assert.Equal(view.ViewModel!.Copy.Heading, Assert.IsType<TextBlock>(toggle.Content).Text);

            PressEnter(window, toggle);
            Layout(window);
            Assert.True(panel.IsVisible);
            Assert.True(view.IsVisible);
            Assert.Equal("Kein Arbeitsbereich geöffnet.", view.FindControl<TextBlock>("NotesStatus")!.Text);
            Assert.True(view.FindControl<Button>("NotesNewButton")!.IsVisible);

            PressEnter(window, window.FindControl<Button>("LanguageButton")!);
            Assert.Equal("Notes", Assert.IsType<TextBlock>(toggle.Content).Text);
            PressEnter(window, window.FindControl<Button>("LanguageButton")!);
            Assert.Equal("Notizen", Assert.IsType<TextBlock>(toggle.Content).Text);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }

    private static void Layout(Window window)
    {
        var size = new Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Rect(0, 0, size.Width, size.Height));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
    }

    private static void PressEnter(Window window, Button button)
    {
        Layout(window);
        Assert.True(button.Focus(NavigationMethod.Tab, KeyModifiers.None));
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }
}
