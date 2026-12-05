using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using Avalonia.Threading;

namespace MaiksB.Studio.ViewModels;

/// <summary>Selectable interface language for the desktop shell.</summary>
public enum UiLanguage
{
    /// <summary>German interface text.</summary>
    Deutsch,

    /// <summary>English interface text.</summary>
    English
}

/// <summary>Localized labels displayed by the empty workspace shell.</summary>
/// <param name="AppTitle">The application title.</param>
/// <param name="WorkspaceLabel">The workspace section label.</param>
/// <param name="LanguageButton">The label for switching to the other language.</param>
/// <param name="EmptyTitle">The empty workspace heading.</param>
/// <param name="EmptyDescription">The explanation shown while no workspace is open.</param>
/// <param name="ImportFolder">The explicit source folder picker label.</param>
/// <param name="ScanComplete">Complete scan message with a document count placeholder.</param>
/// <param name="ScanIncomplete">Incomplete scan message.</param>
/// <param name="ScanUnreachable">Unavailable source message.</param>
/// <param name="ScanExcluded">Message shown for a selected but excluded source.</param>
/// <param name="ScanFailed">Failed scan message.</param>
/// <param name="ScanCancelled">Cancelled scan message.</param>
/// <param name="CancelImport">The active import cancel action.</param>
public sealed record WorkspaceCopy(
    string AppTitle,
    string WorkspaceLabel,
    string LanguageButton,
    string EmptyTitle,
    string EmptyDescription,
    string ImportFolder,
    string ScanComplete,
    string ScanIncomplete,
    string ScanUnreachable,
    string ScanExcluded,
    string ScanFailed,
    string ScanCancelled,
    string CancelImport)
{
    /// <summary>Returns the shell text from the localized resources for the requested language.</summary>
    /// <param name="language">The selected interface language.</param>
    /// <returns>Localized labels for the workspace shell.</returns>
    public static WorkspaceCopy For(UiLanguage language)
    {
        var culture = language switch
        {
            UiLanguage.Deutsch => WorkspaceResources.GermanCulture,
            UiLanguage.English => WorkspaceResources.EnglishCulture,
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
        };

        return new WorkspaceCopy(
            WorkspaceResources.GetString(nameof(AppTitle), culture),
            WorkspaceResources.GetString(nameof(WorkspaceLabel), culture),
            WorkspaceResources.GetString(nameof(LanguageButton), culture),
            WorkspaceResources.GetString(nameof(EmptyTitle), culture),
            WorkspaceResources.GetString(nameof(EmptyDescription), culture),
            WorkspaceResources.GetString(nameof(ImportFolder), culture),
            WorkspaceResources.GetString(nameof(ScanComplete), culture),
            WorkspaceResources.GetString(nameof(ScanIncomplete), culture),
            WorkspaceResources.GetString(nameof(ScanUnreachable), culture),
            WorkspaceResources.GetString(nameof(ScanExcluded), culture),
            WorkspaceResources.GetString(nameof(ScanFailed), culture),
            WorkspaceResources.GetString(nameof(ScanCancelled), culture),
            WorkspaceResources.GetString(nameof(CancelImport), culture));
    }
}

/// <summary>Reactive, testable state for the empty workspace screen.</summary>
public sealed class WorkspaceViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly MarkdownSourceScanner _scanner;
    private readonly IProgress<string>? _scanProgress;
    private MarkdownScanResult? _scan;
    private MarkdownScanResult? _lastCompleteScan;
    private UiLanguage _language = UiLanguage.Deutsch;
    private WorkspaceCopy _copy = WorkspaceCopy.For(UiLanguage.Deutsch);

    /// <summary>Creates the shell state and its language-toggle command.</summary>
    public WorkspaceViewModel() : this(new MarkdownSourceScanner()) { }

    /// <summary>Creates the shell with its testable Markdown scanner.</summary>
    public WorkspaceViewModel(MarkdownSourceScanner scanner, IProgress<string>? scanProgress = null)
    {
        _scanner = scanner;
        _scanProgress = scanProgress;
        ToggleLanguage = ReactiveCommand.Create(() =>
        {
            Language = Language == UiLanguage.Deutsch ? UiLanguage.English : UiLanguage.Deutsch;
        });

        this.WhenActivated(disposables =>
            this.WhenAnyValue(viewModel => viewModel.Language)
                .Select(WorkspaceCopy.For)
                .Subscribe(copy => Copy = copy)
                .DisposeWith(disposables));
    }

    /// <summary>Gets the activation owner for view-bound subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>Gets the command that switches between German and English.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLanguage { get; }

    /// <summary>Gets the latest scan, scoped to the explicitly selected workspace source.</summary>
    public MarkdownScanResult? Scan
    {
        get => _scan;
        private set
        {
            this.RaiseAndSetIfChanged(ref _scan, value);
            this.RaisePropertyChanged(nameof(ScanSummary));
        }
    }

    /// <summary>Gets the latest complete result; failed or cancelled attempts never replace it.</summary>
    public MarkdownScanResult? LastCompleteScan => _lastCompleteScan;

    /// <summary>Gets a localized summary without exposing local paths.</summary>
    public string ScanSummary => Scan is null ? string.Empty : Scan.Status switch
    {
        ScanStatus.Complete => string.Format(Copy.ScanComplete, Scan.Documents.Count),
        ScanStatus.Incomplete => Copy.ScanIncomplete,
        ScanStatus.Unreachable => Copy.ScanUnreachable,
        ScanStatus.Excluded => Copy.ScanExcluded,
        ScanStatus.Cancelled => Copy.ScanCancelled,
        _ => Copy.ScanFailed
    };

    /// <summary>Scans the selected source folder without modifying it.</summary>
    public async Task ImportFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        var result = await _scanner.ScanAsync(folder, cancellationToken, _scanProgress).ConfigureAwait(false);
        await ApplyScanResultAsync(result);
    }

    /// <summary>Shows a safe UI outcome for a picker failure, cancellation, or invalid URI.</summary>
    public Task RecordImportOutcomeAsync(ScanStatus status, string? errorCode = null) =>
        ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode));

    private async Task ApplyScanResultAsync(MarkdownScanResult result)
    {
        void Apply()
        {
            Scan = result;
            if (result.Status == ScanStatus.Complete)
            {
                _lastCompleteScan = result;
                this.RaisePropertyChanged(nameof(LastCompleteScan));
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Apply();
            return;
        }
        await Dispatcher.UIThread.InvokeAsync(Apply);
    }

    /// <summary>Gets or sets the selected interface language.</summary>
    public UiLanguage Language
    {
        get => _language;
        set => this.RaiseAndSetIfChanged(ref _language, value);
    }

    /// <summary>Gets the labels currently displayed by the shell.</summary>
    public WorkspaceCopy Copy
    {
        get => _copy;
        private set
        {
            this.RaiseAndSetIfChanged(ref _copy, value);
            this.RaisePropertyChanged(nameof(ScanSummary));
        }
    }
}
