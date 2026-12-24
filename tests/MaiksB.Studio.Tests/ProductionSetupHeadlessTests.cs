using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Sources;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class ProductionSetupHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ProductionSetupCanChooseWorkspaceAndCancelWithoutBypassingWorkspaceGuard()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var root = Directory.CreateTempSubdirectory();
        var first = root.CreateSubdirectory("first").FullName;
        var second = root.CreateSubdirectory("second").FullName;
        var choices = new Queue<string?>([null, second]);
        var calls = 0;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(first);
            using var handler = shell.Workspace.PickFolder.RegisterHandler(context =>
            {
                calls++;
                context.SetOutput(new FolderPickerOperation(Task.FromResult(choices.Dequeue())));
            });
            await shell.Setup.OpenCommand.Execute(Unit.Default).ToTask();
            Assert.True(shell.Setup.IsOpen);
            Assert.False(window.FindControl<Button>("NotesToggle")!.IsEffectivelyEnabled);
            await shell.Setup.OpenWorkspaceCommand.Execute(Unit.Default).ToTask();
            Assert.Equal(1, calls);
            Assert.Equal(first, shell.Workspace.WorkspacePath);
            Assert.True(shell.Setup.IsWorkspaceStep);
            await shell.Setup.FinishCommand.Execute(Unit.Default).ToTask();

            // The wizard may be displayed, but must still honor the note editor's
            // actual precondition before prompting for any different workspace.
            var notes = shell.Notes!;
            await shell.ToggleNotesPanelCommand.Execute(Unit.Default).ToTask();
            await notes.NewNoteCommand.Execute(Unit.Default).ToTask();
            notes.EditorText = "unsaved draft";
            Assert.True(notes.HasUnsavedChanges);
            await shell.Setup.OpenCommand.Execute(Unit.Default).ToTask();
            await shell.Setup.OpenWorkspaceCommand.Execute(Unit.Default).ToTask();
            Assert.Equal(1, calls);
            Assert.Equal(first, shell.Workspace.WorkspacePath);
            Assert.Equal("unsaved draft", notes.EditorText);
            Assert.True(notes.HasUnsavedChanges);
            Assert.True(shell.Setup.IsWorkspaceStep);
            await shell.Setup.FinishCommand.Execute(Unit.Default).ToTask();
            await shell.ToggleNotesPanelCommand.Execute(Unit.Default).ToTask();
            await notes.DiscardCommand.Execute(Unit.Default).ToTask();
            Assert.False(notes.HasUnsavedChanges);
            await shell.Setup.OpenCommand.Execute(Unit.Default).ToTask();
            await shell.Setup.OpenWorkspaceCommand.Execute(Unit.Default).ToTask();
            Assert.Equal(2, calls);
            Assert.Equal(second, shell.Workspace.WorkspacePath);
            Assert.True(shell.Setup.IsSourceStep);
            await shell.Setup.FinishCommand.Execute(Unit.Default).ToTask();
            Assert.True(shell.Setup.IsClosed);
            Assert.Equal(second, shell.Workspace.WorkspacePath);
        }
        finally
        {
            if (shell.Setup.IsOpen) await shell.Setup.FinishCommand.Execute(Unit.Default).ToTask();
            window.Close();
            if (shell.Presentation.CaptureOwner().Resources is { } resources) await resources.DisposeAsync();
            root.Delete(recursive: true);
        }
    }
}
