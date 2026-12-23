namespace MaiksB.Studio.Core.Research;

/// <summary>Workspace-bound capability for validated, manually recorded research experiments.</summary>
public interface IWorkspaceResearchExperimentStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Adds one validated experiment to this workspace.</summary>
    Task CreateResearchExperimentAsync(ResearchExperiment experiment,
        CancellationToken cancellationToken = default);

    /// <summary>Changes only the question of one existing validated experiment and returns its stored value.</summary>
    Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question,
        CancellationToken cancellationToken = default);

    /// <summary>Changes only the optional raw observation text of one existing experiment; empty text clears it.</summary>
    Task<ResearchExperiment?> UpdateResearchExperimentRawObservationsAsync(string experimentId, string expectedRawObservations,
        string rawObservations,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("This research store does not support raw observation editing.");

    /// <summary>Changes only the setup of one existing validated experiment and returns its stored value.</summary>
    Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup,
        CancellationToken cancellationToken = default);

    /// <summary>Changes only the software and data versions of one existing validated experiment and returns its stored value.</summary>
    Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId, string softwareVersion, string dataVersion,
        CancellationToken cancellationToken = default);

    /// <summary>Replaces only the ordered reproduction steps of one existing validated experiment.</summary>
    Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
        IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default);

    /// <summary>Replaces only the ordered manual source references of one existing experiment.</summary>
    Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
        IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default);

    /// <summary>Changes one indexed measure only when the ordered measure snapshot still matches.</summary>
    Task<ResearchExperiment?> UpdateResearchExperimentMeasureAsync(string experimentId, int measureIndex,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("This research store does not support measure editing.");

    /// <summary>Appends exactly one measure only when the ordered measure snapshot still matches.</summary>
    Task<ResearchExperiment?> AppendResearchExperimentMeasureAsync(string experimentId,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("This research store does not support measure appending.");

    /// <summary>Reads one experiment by its stable identifier.</summary>
    Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists the experiments available in this workspace.</summary>
    Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(
        CancellationToken cancellationToken = default);
}
