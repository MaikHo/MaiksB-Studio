using Avalonia.Markup.Xaml;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Sources;
using System.Reactive.Disposables;
using Avalonia.Controls;
using ReactiveUI;

namespace MaiksB.Studio.Views;

/// <summary>Native view for explicit workspace selection and its safe display state.</summary>
public sealed partial class WorkspaceView : ReactiveUserControl<WorkspaceViewModel>
{
    internal Func<Window, IWorkspaceSnapshotSaveFilePicker> SnapshotPickerFactory { get; set; } =
        owner => new AvaloniaWorkspaceSnapshotSaveFilePicker(owner);

    internal Func<Window, IWorkspaceSnapshotRestorePicker> RestorePickerFactory { get; set; } =
        owner => new AvaloniaWorkspaceSnapshotRestorePicker(owner);

    /// <summary>Loads the workspace selector bindings and owns its native dialog adapter.</summary>
    public WorkspaceView()
    {
        AvaloniaXamlLoader.Load(this);
        this.WhenActivated(disposables =>
        {
            if (ViewModel is not { } viewModel) return;
            viewModel.PickWorkspaceSnapshotFile.RegisterHandler(context =>
            {
                var owner = TopLevel.GetTopLevel(this) as Window ??
                    throw new InvalidOperationException("The workspace snapshot picker requires its owning window.");
                context.SetOutput(SnapshotPickerFactory(owner).PickFileAsync(context.Input.Title,
                    context.Input.CancellationToken));
            }).DisposeWith(disposables);
            viewModel.PickWorkspaceRestoreSnapshotFile.RegisterHandler(context =>
            {
                var owner = TopLevel.GetTopLevel(this) as Window ??
                    throw new InvalidOperationException("The workspace restore picker requires its owning window.");
                context.SetOutput(RestorePickerFactory(owner).PickSnapshotFileAsync(context.Input.Title,
                    context.Input.CancellationToken));
            }).DisposeWith(disposables);
            viewModel.PickWorkspaceRestoreTargetParent.RegisterHandler(context =>
            {
                var owner = TopLevel.GetTopLevel(this) as Window ??
                    throw new InvalidOperationException("The workspace restore picker requires its owning window.");
                context.SetOutput(RestorePickerFactory(owner).PickTargetParentFolderAsync(context.Input.Title,
                    context.Input.CancellationToken));
            }).DisposeWith(disposables);
            viewModel.Activator.Activate().DisposeWith(disposables);
        });
    }
}
