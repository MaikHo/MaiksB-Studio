using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Three presentations of the same in-memory Markdown source.</summary>
public enum MarkdownDraftMode
{
    /// <summary>Editable source alone.</summary>
    Source,
    /// <summary>Inert rendered source alone.</summary>
    Preview,
    /// <summary>Source and derived live preview.</summary>
    Split
}

/// <summary>Presentation-only draft. A grant is not a file-operation authorization. No path is opened or written here.</summary>
public sealed class MarkdownDraftViewModel : ReactiveObject
{
    private MarkdownDocument _original;
    private bool _saveRunning;
    private string _source;
    private MarkdownDraftMode _mode = MarkdownDraftMode.Split;
    private UiLanguage _language;
    private bool _canEdit;
    private bool _isAuthorized = true;
    private SourceRevisionDifferenceKind? _observedConflict;
    private bool _reconciliationUnconfirmed;
    private bool _reconciliationRetryPending;
    private readonly Func<bool>? _isCurrent;
    internal MarkdownEditSnapshot? Snapshot { get; private set; }

    internal MarkdownDraftViewModel(MarkdownDocument original, bool canEdit, UiLanguage language)
    {
        _original = original ?? throw new ArgumentNullException(nameof(original));
        _source = original.Content;
        _canEdit = canEdit;
        _language = language;
    }

    internal MarkdownDraftViewModel(MarkdownEditSnapshot snapshot, UiLanguage language, Func<bool> isCurrent)
        : this(new MarkdownDocument(snapshot.Identity.RelativePath, snapshot.Content), true, language)
    { Snapshot = snapshot; _isCurrent = isCurrent ?? throw new ArgumentNullException(nameof(isCurrent)); }

    /// <summary>Whether the owning source projection still permits showing this draft. Invalidated text is retained privately.</summary>
    public bool IsAuthorized => _isAuthorized;

    /// <summary>Exact source, without parsing, formatting, line-ending conversion or Unicode normalization.</summary>
    public string Source => _isAuthorized ? _source : string.Empty;
    /// <summary>Derived read-only preview; never a source of persisted text.</summary>
    public MarkdownDocument? Preview => _isAuthorized ? new(_original.RelativePath, _source) : null;
    /// <summary>Ordinal comparison with the opened text; preview and view mode never affect it.</summary>
    public bool IsDirty => !string.Equals(_source, _original.Content, StringComparison.Ordinal);
    /// <summary>Sticky observed difference from the opened text; a later equal scan cannot erase this warning.</summary>
    public SourceRevisionDifferenceKind? ObservedConflict => _isAuthorized ? _observedConflict : null;
    /// <summary>A background scan/index attempt did not confirm its outcome; no live freshness is implied.</summary>
    public bool ReconciliationUnconfirmed => _isAuthorized && _reconciliationUnconfirmed;

    /// <summary>An explicit catch-up was requested, not yet confirmed by its watcher generation.</summary>
    public bool ReconciliationRetryPending => _isAuthorized && _reconciliationRetryPending;

    internal void MarkReconciliationRequested() =>
        this.RaiseAndSetIfChanged(ref _reconciliationRetryPending, true, nameof(ReconciliationRetryPending));

    // Even identical consecutive warnings invalidate snapshots started between them.
    internal long ImpactEpoch { get; private set; }

    internal void ObserveReconciliation(SourceRevisionDifferenceKind? difference, bool confirmed, bool impactChanged = false, bool completesRetry = false)
    {
        if (!_isAuthorized || _isCurrent?.Invoke() == false) return;
        if (difference is not null || !confirmed || impactChanged)
        {
            ImpactEpoch++;
            this.RaisePropertyChanged(nameof(ImpactEpoch));
        }
        if (difference is { } conflict)
            this.RaiseAndSetIfChanged(ref _observedConflict, conflict, nameof(ObservedConflict));
        this.RaiseAndSetIfChanged(ref _reconciliationUnconfirmed, !confirmed, nameof(ReconciliationUnconfirmed));
        if (completesRetry) this.RaiseAndSetIfChanged(ref _reconciliationRetryPending, false, nameof(ReconciliationRetryPending));
    }

    // A direct byte/identity check is distinct from a background text-index result.
    // Preserve existing Missing/Ambiguous evidence and the index-confirmation status.
    internal void ObserveOriginalCheckConflict()
    {
        if (!_isAuthorized || _isCurrent?.Invoke() == false) return;
        ImpactEpoch++;
        this.RaisePropertyChanged(nameof(ImpactEpoch));
        if (_observedConflict is null)
            this.RaiseAndSetIfChanged(ref _observedConflict, SourceRevisionDifferenceKind.Changed, nameof(ObservedConflict));
    }

    /// <summary>Presentation admission only, not a save authorization.</summary>
    public bool CanEdit => _canEdit && _isAuthorized && !_saveRunning;
    /// <summary>Source visibility is independent of draft content.</summary>
    public MarkdownDraftMode Mode { get => _mode; internal set => this.RaiseAndSetIfChanged(ref _mode, value); }
    /// <summary>UI language is independent of document characters.</summary>
    public UiLanguage Language { get => _language; internal set => this.RaiseAndSetIfChanged(ref _language, value); }

    internal bool TryUpdateSource(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!CanEdit) return false;
        if (_isCurrent?.Invoke() == false) { InvalidateAuthority(); return false; }
        if (string.Equals(_source, source, StringComparison.Ordinal)) return true;
        this.RaiseAndSetIfChanged(ref _source, source, nameof(Source));
        this.RaisePropertyChanged(nameof(Preview));
        this.RaisePropertyChanged(nameof(IsDirty));
        return true;
    }

    internal void SetSaveRunning(bool value)
    {
        if (_saveRunning == value) return;
        _saveRunning = value;
        this.RaisePropertyChanged(nameof(CanEdit));
    }

    internal void AcceptSavedSnapshot(MarkdownEditSnapshot snapshot)
    {
        Snapshot = snapshot;
        _original = new MarkdownDocument(snapshot.Identity.RelativePath, snapshot.Content);
        _observedConflict = null;
        _reconciliationUnconfirmed = true;
        _reconciliationRetryPending = false;
        ImpactEpoch++;
        this.RaisePropertyChanged(nameof(ObservedConflict));
        this.RaisePropertyChanged(nameof(ReconciliationUnconfirmed));
        this.RaisePropertyChanged(nameof(ReconciliationRetryPending));
        this.RaisePropertyChanged(nameof(IsDirty));
        this.RaisePropertyChanged(nameof(ImpactEpoch));
    }

    internal void InvalidateAuthority()
    {
        if (!_isAuthorized) return;
        _canEdit = false;
        this.RaiseAndSetIfChanged(ref _isAuthorized, false, nameof(IsAuthorized));
        this.RaisePropertyChanged(nameof(CanEdit));
        this.RaisePropertyChanged(nameof(Source));
        this.RaisePropertyChanged(nameof(Preview));
        this.RaisePropertyChanged(nameof(ObservedConflict));
        this.RaisePropertyChanged(nameof(ReconciliationUnconfirmed));
        this.RaisePropertyChanged(nameof(ReconciliationRetryPending));
    }

    // Freezes an already-open draft. Disposal, visibility and dirty-navigation decisions belong to the future owner.
    internal void Freeze() => this.RaiseAndSetIfChanged(ref _canEdit, false, nameof(CanEdit));
}
