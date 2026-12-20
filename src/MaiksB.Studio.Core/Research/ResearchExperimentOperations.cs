using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Research;

/// <summary>Coordinates manual experiment creation and reading through an explicitly selected workspace capability.</summary>
public sealed class ResearchExperimentOperations
{
    /// <summary>Creates a previously validated experiment only in the capability bound to the selected workspace.</summary>
    public async Task<ResearchExperimentWriteResult> CreateAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, ResearchExperiment experiment,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(experiment);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        cancellationToken.ThrowIfCancellationRequested();
        await store.CreateResearchExperimentAsync(experiment, cancellationToken).ConfigureAwait(false);
        return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.Completed, experiment);
    }

    /// <summary>Reads an experiment only from the capability bound to the selected workspace.</summary>
    public async Task<ResearchExperimentReadResult> GetAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentReadResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.GetResearchExperimentAsync(experimentId, cancellationToken).ConfigureAwait(false);
        return new ResearchExperimentReadResult(experiment is null
            ? ResearchExperimentOperationStatus.NotFound
            : ResearchExperimentOperationStatus.Completed, experiment);
    }

    /// <summary>Lists experiments only from the capability bound to the selected workspace.</summary>
    public async Task<ResearchExperimentListResult> ListAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentListResult(ResearchExperimentOperationStatus.WorkspaceMismatch,
                Array.Empty<ResearchExperiment>());
        cancellationToken.ThrowIfCancellationRequested();
        var experiments = await store.ListResearchExperimentsAsync(cancellationToken).ConfigureAwait(false);
        return new ResearchExperimentListResult(ResearchExperimentOperationStatus.Completed, experiments);
    }

    /// <summary>Changes the question of one existing experiment through the selected workspace capability.</summary>
    public async Task<ResearchExperimentWriteResult> UpdateQuestionAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId, string question,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (string.IsNullOrWhiteSpace(question))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidQuestion, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.UpdateResearchExperimentQuestionAsync(experimentId, question, cancellationToken)
            .ConfigureAwait(false);
        return new ResearchExperimentWriteResult(experiment is null
            ? ResearchExperimentOperationStatus.NotFound
            : ResearchExperimentOperationStatus.Completed, experiment);
    }

    /// <summary>Changes the setup of one existing experiment through the selected workspace capability.</summary>
    public async Task<ResearchExperimentWriteResult> UpdateSetupAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId, string setup,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (string.IsNullOrWhiteSpace(setup))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidSetup, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.UpdateResearchExperimentSetupAsync(experimentId, setup, cancellationToken)
            .ConfigureAwait(false);
        return new ResearchExperimentWriteResult(experiment is null
            ? ResearchExperimentOperationStatus.NotFound
            : ResearchExperimentOperationStatus.Completed, experiment);
    }

    /// <summary>Changes the software and data versions of one existing experiment through the selected workspace capability.</summary>
    public async Task<ResearchExperimentWriteResult> UpdateVersionsAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId, string softwareVersion, string dataVersion,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (string.IsNullOrWhiteSpace(softwareVersion) || string.IsNullOrWhiteSpace(dataVersion))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidVersions, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.UpdateResearchExperimentVersionsAsync(experimentId, softwareVersion, dataVersion, cancellationToken)
            .ConfigureAwait(false);
        return new ResearchExperimentWriteResult(experiment is null
            ? ResearchExperimentOperationStatus.NotFound
            : ResearchExperimentOperationStatus.Completed, experiment);
    }

    /// <summary>Changes ordered reproduction steps through the selected workspace capability.</summary>
    public async Task<ResearchExperimentWriteResult> UpdateReproductionStepsAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId, IReadOnlyList<string> reproductionSteps,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (reproductionSteps is null || reproductionSteps.Count == 0 || reproductionSteps.Any(string.IsNullOrWhiteSpace))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidReproductionSteps, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.UpdateResearchExperimentReproductionStepsAsync(experimentId, reproductionSteps, cancellationToken)
            .ConfigureAwait(false);
        return new ResearchExperimentWriteResult(experiment is null
            ? ResearchExperimentOperationStatus.NotFound
            : ResearchExperimentOperationStatus.Completed, experiment);
    }

    /// <summary>Changes ordered plain-text source references through the selected workspace capability.</summary>
    public async Task<ResearchExperimentWriteResult> UpdateSourceReferencesAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId, IReadOnlyList<string> sourceReferences,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (sourceReferences is null || sourceReferences.Count == 0 || sourceReferences.Any(string.IsNullOrWhiteSpace))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidSourceReferences, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.UpdateResearchExperimentSourceReferencesAsync(experimentId, sourceReferences, cancellationToken)
            .ConfigureAwait(false);
        return new ResearchExperimentWriteResult(experiment is null
            ? ResearchExperimentOperationStatus.NotFound
            : ResearchExperimentOperationStatus.Completed, experiment);
    }

    private static bool Matches(WorkspaceId selectedWorkspace, IWorkspaceResearchExperimentStore store) =>
        !string.IsNullOrEmpty(selectedWorkspace.Value) &&
        string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal);
}

/// <summary>Outcome of creating a manual research experiment.</summary>
public sealed record ResearchExperimentWriteResult(ResearchExperimentOperationStatus Status,
    ResearchExperiment? Experiment);

/// <summary>Outcome of reading a manual research experiment.</summary>
public sealed record ResearchExperimentReadResult(ResearchExperimentOperationStatus Status,
    ResearchExperiment? Experiment);

/// <summary>Outcome of listing manual research experiments.</summary>
public sealed record ResearchExperimentListResult(ResearchExperimentOperationStatus Status,
    IReadOnlyList<ResearchExperiment> Experiments);

/// <summary>Result status for workspace-bound manual research operations.</summary>
public enum ResearchExperimentOperationStatus
{
    /// <summary>The operation completed successfully.</summary>
    Completed,
    /// <summary>The selected workspace did not match the bound capability.</summary>
    WorkspaceMismatch,
    /// <summary>The requested experiment was not present in the selected workspace.</summary>
    NotFound,
    /// <summary>The requested question is empty or whitespace.</summary>
    InvalidQuestion,
    /// <summary>The setup is empty or whitespace.</summary>
    InvalidSetup,
    /// <summary>At least one version is empty or whitespace.</summary>
    InvalidVersions,
    /// <summary>The ordered reproduction steps are empty or contain an empty entry.</summary>
    InvalidReproductionSteps,
    /// <summary>The ordered source references are empty or contain an empty entry.</summary>
    InvalidSourceReferences
}
