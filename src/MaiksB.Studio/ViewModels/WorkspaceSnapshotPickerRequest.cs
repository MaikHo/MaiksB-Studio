namespace MaiksB.Studio.ViewModels;

/// <summary>Safe native-dialog request for one explicit workspace snapshot destination.</summary>
/// <param name="Title">Localized dialog title.</param>
/// <param name="CancellationToken">Cancellation observed after the native picker returns.</param>
public sealed record WorkspaceSnapshotPickerRequest(string Title, CancellationToken CancellationToken);
