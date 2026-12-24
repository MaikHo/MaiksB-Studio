using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class HeadlessApplicationIsolationTests
{
    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryIsolatedTestUsesTheRealAppAndGeneratesItemContainers(bool dark)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var list = new ItemsControl { ItemsSource = new[] { "first", "second" } };
        var window = new Window
        {
            Width = 480, Height = 320, Content = list,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            window.Show();
            window.Measure(new Size(480, 320));
            window.Arrange(new Rect(0, 0, 480, 320));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            Assert.Equal(2, list.ItemCount);
            Assert.True(Application.Current is App && Application.Current.Styles.Count > 0 && list.ItemsPanelRoot is not null
                && list.ContainerFromIndex(0) is not null && list.ContainerFromIndex(1) is not null,
                $"app={Application.Current?.GetType().Name}; styles={Application.Current?.Styles.Count}; items={list.ItemCount}; panel={list.ItemsPanelRoot?.GetType().Name}; bounds={list.Bounds}");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }
}
