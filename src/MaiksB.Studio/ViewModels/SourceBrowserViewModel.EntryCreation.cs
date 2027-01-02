using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Linq;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SourceBrowserViewModel
{
    private string _newEntryPath = string.Empty;
    private MarkdownSourceCreateStatus? _entryCreateStatus;

    /// <summary>Relative path typed for one new file or folder in the displayed source.</summary>
    public string NewEntryPath
    {
        get => _newEntryPath;
        set => this.RaiseAndSetIfChanged(ref _newEntryPath, value ?? string.Empty);
    }

    /// <summary>Only explicitly writable local sources expose the entry creation panel.</summary>
    public bool CanCreateEntries => _source is { PermitsExplicitWrite: true } &&
        !OperatingSystem.IsWindows() && _operations.IsActive && _selectionLifetime is not null &&
        _presentation.CaptureOwner().Session is IWorkspaceMarkdownSourceCreateStore;
    /// <summary>Localized entry creation heading.</summary>
    public string CreateEntryHeading => _presentation.Language == UiLanguage.Deutsch ? "Neue Datei oder Ordner" : "New file or folder";
    /// <summary>Localized source-relative path label.</summary>
    public string CreateEntryPathLabel => _presentation.Language == UiLanguage.Deutsch ? "Relativer Pfad (z. B. docs/notiz.md)" : "Relative path (e.g. docs/note.md)";
    /// <summary>Localized file creation action.</summary>
    public string CreateFileLabel => _presentation.Language == UiLanguage.Deutsch ? "Markdown-Datei anlegen" : "Create Markdown file";
    /// <summary>Localized directory creation action.</summary>
    public string CreateFolderLabel => _presentation.Language == UiLanguage.Deutsch ? "Ordner anlegen" : "Create folder";
    /// <summary>Result of the last creation request, never a claim of index completion.</summary>
    public string EntryCreateStatus => _entryCreateStatus switch
    {
        MarkdownSourceCreateStatus.Created => _presentation.Language == UiLanguage.Deutsch
            ? "Angelegt. Explorer wird neu geladen; Indexstand noch nicht bestätigt. Leere Ordner erscheinen nach der ersten Markdown-Datei."
            : "Created. Explorer refresh requested; index not yet confirmed. Empty folders appear after their first Markdown file.",
        MarkdownSourceCreateStatus.AlreadyExists => _presentation.Language == UiLanguage.Deutsch ? "Ziel existiert bereits; nichts ersetzt." : "Target already exists; nothing replaced.",
        MarkdownSourceCreateStatus.NotAuthorized => _presentation.Language == UiLanguage.Deutsch ? "Nicht mehr freigegeben." : "No longer authorized.",
        MarkdownSourceCreateStatus.Unsupported => _presentation.Language == UiLanguage.Deutsch ? "Pfad oder Dateisystem nicht unterstützt." : "Unsupported path or filesystem.",
        MarkdownSourceCreateStatus.OutcomeUnknown => _presentation.Language == UiLanguage.Deutsch ? "Anlage nicht bestätigt. Ziel prüfen, nicht blind wiederholen." : "Creation not confirmed. Inspect the target; do not retry blindly.",
        MarkdownSourceCreateStatus.Cancelled => _presentation.Language == UiLanguage.Deutsch ? "Anlage abgebrochen." : "Creation cancelled.",
        MarkdownSourceCreateStatus.Failed => _presentation.Language == UiLanguage.Deutsch ? "Anlage fehlgeschlagen." : "Creation failed.",
        _ => string.Empty
    };

    /// <summary>Explicitly creates one new Markdown file, if the path is available.</summary>
    public ReactiveCommand<Unit, Unit> CreateFileCommand { get; private set; } = null!;
    /// <summary>Explicitly creates one new folder with no recursive parents.</summary>
    public ReactiveCommand<Unit, Unit> CreateFolderCommand { get; private set; } = null!;

    private void InitializeEntryCreation()
    {
        var idleWritable = this.WhenAnyValue(x => x.CanCreateEntries, x => x.NewEntryPath,
            (writable, path) => writable && !string.IsNullOrWhiteSpace(path))
            .CombineLatest(_operations.WhenAnyValue(x => x.IsBusy), (writable, busy) => writable && !busy);
        CreateFileCommand = ReactiveCommand.CreateFromTask(token => CreateEntryAsync(MarkdownSourceEntryKind.MarkdownFile, token), idleWritable);
        CreateFolderCommand = ReactiveCommand.CreateFromTask(token => CreateEntryAsync(MarkdownSourceEntryKind.Directory, token), idleWritable);
    }

    private void PublishEntryCreationProperties()
    {
        this.RaisePropertyChanged(nameof(CanCreateEntries));
        this.RaisePropertyChanged(nameof(CreateEntryHeading));
        this.RaisePropertyChanged(nameof(CreateEntryPathLabel));
        this.RaisePropertyChanged(nameof(CreateFileLabel));
        this.RaisePropertyChanged(nameof(CreateFolderLabel));
        this.RaisePropertyChanged(nameof(EntryCreateStatus));
    }

    private void ResetEntryCreationState()
    {
        _newEntryPath = string.Empty;
        _entryCreateStatus = null;
    }

    private void PublishEntryReset(ref List<Exception>? failures)
    {
        Publish(nameof(NewEntryPath), ref failures);
        Publish(nameof(CanCreateEntries), ref failures);
        Publish(nameof(EntryCreateStatus), ref failures);
    }

    private async Task CreateEntryAsync(MarkdownSourceEntryKind kind, CancellationToken commandToken)
    {
        if (!CanCreateEntries || _operations.IsBusy || _source is not { } source ||
            _selectionLifetime is not { } lifetime) return;
        var path = NewEntryPath;
        var generation = _listingGeneration;
        var selection = _selectionGeneration;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, lifetime.Token);
        await _operations.RunAsync(async (token, operation) =>
        {
            var capture = await _dispatcher.InvokeAsync(() => Capture(source));
            if (capture.Session is not IWorkspaceMarkdownSourceCreateStore store || capture.Resources is null ||
                !CanApply(capture, source, generation, selection, operation, token)) return;
            bool Current() => CanApply(capture, source, generation, selection, operation, token);
            var outcome = await new CreateMarkdownSourceEntry().ExecuteAsync(capture.Session, store, capture.Session.Id,
                source, path, kind, true, Current, token).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                if (!Current()) return;
                _entryCreateStatus = outcome;
                this.RaisePropertyChanged(nameof(EntryCreateStatus));
                if (outcome != MarkdownSourceCreateStatus.Created && outcome != MarkdownSourceCreateStatus.OutcomeUnknown) return;
                _browsePending = true;
                if (outcome == MarkdownSourceCreateStatus.Created && path == NewEntryPath) NewEntryPath = string.Empty;
                if (_presentation.ReconcilerForCurrentOwner(capture.Resources, source) is ISourceReconciliationNotifications notifications)
                    notifications.RequestCatchUp();
            });
        }, linked.Token, (_, _, _) => _dispatcher.Post(() =>
        {
            if (IsCurrent(source, generation, selection))
            {
                _entryCreateStatus = MarkdownSourceCreateStatus.Failed;
                this.RaisePropertyChanged(nameof(EntryCreateStatus));
            }
        }));
    }
}
