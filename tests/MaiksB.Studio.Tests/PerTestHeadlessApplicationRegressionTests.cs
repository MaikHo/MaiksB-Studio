using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class PerTestHeadlessApplicationRegressionTests
{
    private static int _sessionNumber;

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void FirstSessionUsesRealAppAndCreatesBoundListItem()
    {
        AssertRealAppAndBoundListItem();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void SecondSessionUsesRealAppAndCreatesBoundListItem()
    {
        AssertRealAppAndBoundListItem();
    }

    private static void AssertRealAppAndBoundListItem()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var sessionNumber = Interlocked.Increment(ref _sessionNumber);
        var applicationType = Application.Current?.GetType().FullName;
        var styleCount = Application.Current?.Styles.Count ?? -1;

        var model = new ListModel();
        var list = new ListBox();
        list.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(ListModel.Items)));
        var window = new Window { Content = list, DataContext = model, Width = 320, Height = 180 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.Measure(new Avalonia.Size(320, 180));
            window.Arrange(new Avalonia.Rect(0, 0, 320, 180));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, list.ItemCount);
            Assert.True(list.ContainerFromIndex(0) is ListBoxItem,
                $"session {sessionNumber} generated no first ListBoxItem; app={applicationType}, styles={styleCount}");
            Assert.True(list.ContainerFromIndex(1) is ListBoxItem,
                $"session {sessionNumber} generated no second ListBoxItem; app={applicationType}, styles={styleCount}");
            Assert.True(Application.Current is App,
                $"session {sessionNumber} used {Application.Current?.GetType().FullName}");
            Assert.Single(Application.Current!.Styles);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class ListModel
    {
        public IReadOnlyList<string> Items { get; } = new[] { "first", "second" };
    }
}
