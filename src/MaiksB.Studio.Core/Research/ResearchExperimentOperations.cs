using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Research;

/// <summary>Coordinates manual experiment creation and reading through an explicitly selected workspace capability.</summary>
public sealed class ResearchExperimentOperations
{
    /// <summary>Maximum UTF-16 code units for manually entered raw observations.</summary>
    public const int MaximumRawObservationsLength = ResearchExperiment.MaximumRawObservationsLength;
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

    /// <summary>Replaces or explicitly clears one experiment's raw observations through its selected workspace capability.</summary>
    public async Task<ResearchExperimentWriteResult> UpdateRawObservationsAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId, string expectedRawObservations,
        string rawObservations,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (expectedRawObservations is null || rawObservations is null ||
            rawObservations.Length > MaximumRawObservationsLength)
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidRawObservations, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.UpdateResearchExperimentRawObservationsAsync(experimentId, expectedRawObservations,
                rawObservations, cancellationToken)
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

    /// <summary>Changes one measure through the selected workspace capability after validating the exact ordered snapshot.</summary>
    public async Task<ResearchExperimentWriteResult> UpdateMeasureAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId, int measureIndex,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (expectedMeasures is null || expectedMeasures.Count == 0 || measure is null || measureIndex < 0 || measureIndex >= expectedMeasures.Count ||
            expectedMeasures.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name) ||
                string.IsNullOrWhiteSpace(item.Value) || item.Unit is not null && string.IsNullOrWhiteSpace(item.Unit)) ||
            string.IsNullOrWhiteSpace(measure.Name) || string.IsNullOrWhiteSpace(measure.Value) ||
            measure.Unit is not null && string.IsNullOrWhiteSpace(measure.Unit))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidMeasure, null);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.UpdateResearchExperimentMeasureAsync(experimentId, measureIndex, expectedMeasures, measure, cancellationToken)
            .ConfigureAwait(false);
        return new ResearchExperimentWriteResult(experiment is null
            ? ResearchExperimentOperationStatus.NotFound
            : ResearchExperimentOperationStatus.Completed, experiment);
    }

    /// <summary>Appends one validated measure only when the saved ordered measure snapshot still matches.</summary>
    public async Task<ResearchExperimentWriteResult> AppendMeasureAsync(WorkspaceId selectedWorkspace,
        IWorkspaceResearchExperimentStore store, string experimentId,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.WorkspaceMismatch, null);
        if (string.IsNullOrWhiteSpace(experimentId))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidExperimentId, null);
        if (expectedMeasures is null || measure is null ||
            expectedMeasures.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name) ||
                string.IsNullOrWhiteSpace(item.Value) || item.Unit is not null && string.IsNullOrWhiteSpace(item.Unit)) ||
            string.IsNullOrWhiteSpace(measure.Name) || string.IsNullOrWhiteSpace(measure.Value) ||
            measure.Unit is not null && string.IsNullOrWhiteSpace(measure.Unit))
            return new ResearchExperimentWriteResult(ResearchExperimentOperationStatus.InvalidMeasure, null);
        var expectedSnapshot = expectedMeasures.ToArray();
        var measureSnapshot = new ResearchExperimentMeasure(measure.Name, measure.Value, measure.Unit);
        cancellationToken.ThrowIfCancellationRequested();
        var experiment = await store.AppendResearchExperimentMeasureAsync(experimentId, expectedSnapshot, measureSnapshot, cancellationToken)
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
    InvalidSourceReferences,
    /// <summary>The selected measure or replacement is invalid.</summary>
    InvalidMeasure,
    /// <summary>The requested experiment identity is empty or whitespace.</summary>
    InvalidExperimentId,
    /// <summary>Raw observations exceed the UTF-16 length limit or are null.</summary>
    InvalidRawObservations
}
