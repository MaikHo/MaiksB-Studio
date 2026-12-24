namespace MaiksB.Studio.ViewModels;

/// <summary>Localized native-dialog request for one explicit workspace restore selection.</summary>
/// <param name="Title">Dialog title.</param>
/// <param name="CancellationToken">Cancellation observed after the picker returns.</param>
public sealed record WorkspaceRestorePickerRequest(string Title, CancellationToken CancellationToken);
