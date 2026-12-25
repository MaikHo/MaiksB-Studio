using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class SelectedEmbeddingShellHeadlessTests
{
    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("complete")]
    [InlineData("selection")]
    [InlineData("profile")]
    [InlineData("revoke")]
    [InlineData("stale")]
    [InlineData("dimension")]
    [InlineData("cancel")]
    [InlineData("invalid")]
    public async Task OnlyExplicitCurrentSelectedHitCanProduceEmbeddingStatus(string action)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new Controlled();
        using var services = DesktopServices.CreateProvider(null, provider);
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            var source = root.CreateSubdirectory("source").FullName;
            var path = Path.Combine(source, "chosen.md");
            await File.WriteAllTextAsync(path, "chosen marker apples");
            await File.WriteAllTextAsync(Path.Combine(source, "other.md"), "other secret unrelated");
            await shell.Sources.ImportFolderAsync(source);
            shell.Search.SearchQuery = "chosen marker";
            await shell.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            var hit = Assert.Single(shell.Search.Results);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            view.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 1;
            var results = view.FindControl<SearchResultsView>("EmbeddedSearchResultsView")!;
            results.FindControl<Expander>("EmbeddingExpander")!.IsExpanded = true;
            results.FindControl<ListBox>("SearchResultList")!.SelectedItem = Assert.Single(shell.Search.PresentedResults);
            Assert.Same(hit, shell.Search.SelectedHit);
            var model = results.FindControl<TextBox>("EmbeddingModel")!;
            model.Text = "synthetic-embed";
            results.FindControl<TextBox>("EmbeddingRevision")!.Text = "synthetic-v1";
            results.FindControl<TextBox>("EmbeddingDimensions")!.Text = action == "dimension" ? "3" : action == "invalid" ? "0" : "2";
            Assert.Contains(hit.Revision, results.FindControl<TextBlock>("EmbeddingSelection")!.Text);
            Assert.Equal(0, provider.Calls);
            Assert.Same(shell.Search.EmbedSelectedCommand, results.FindControl<Button>("EmbedSelectedButton")!.Command);
            if (action == "stale") await File.WriteAllTextAsync(path, "changed marker apples");
            var run = shell.Search.EmbedSelectedCommand.Execute().ToTask();
            if (action is "stale" or "invalid")
            {
                await run.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(0, provider.Calls);
                Assert.Contains(action == "stale" ? "veraltet" : "Kein Ergebnis", shell.Search.EmbeddingStatus);
                return;
            }
            await provider.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, provider.Calls);
            Assert.Equal("chosen marker apples", Assert.Single(provider.Request!.Inputs));
            Assert.Equal("synthetic-embed", provider.Request.ModelId);
            if (action == "cancel") await shell.Operations.CancelOperationCommand.Execute().ToTask();
            if (action == "selection") shell.Search.SelectedHit = null;
            if (action == "profile") model.Text = "different";
            if (action == "revoke") await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(hit.SourceId);
            if (action is "selection" or "profile" or "cancel") Assert.True(provider.Token.IsCancellationRequested);
            provider.Release.TrySetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(10));
            if (action == "complete")
            {
                Assert.Contains("Geprüfte Vektoren: 1", shell.Search.EmbeddingStatus);
                await shell.Search.EmbedSelectedCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(1, provider.Calls); // actual SQLite cache reused
            }
            else
            {
                Assert.DoesNotContain("Geprüfte Vektoren", shell.Search.EmbeddingStatus);
                if (action == "cancel") Assert.Contains("Abgebrochen", shell.Search.EmbeddingStatus);
            }
        }
        finally
        {
            provider.Release.TrySetResult();
            if (window.IsVisible) window.Close();
            var owner = shell.Presentation.CaptureOwner().Resources;
            if (owner is not null) await owner.DisposeAsync();
            root.Delete(true);
        }
    }

    private sealed class Controlled : ILocalEmbeddingProvider
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls { get; private set; }
        internal EmbeddingProbeRequest? Request { get; private set; }
        internal CancellationToken Token { get; private set; }
        public async Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken)
        {
            Request = request; Token = cancellationToken; Calls++;
            Entered.TrySetResult();
            await Release.Task; // deliberately ignores cancellation
            return new(request.ModelId, request.Inputs.Select(_ => (IReadOnlyList<float>)new float[] { 1, 0 }).ToArray());
        }
    }
}
