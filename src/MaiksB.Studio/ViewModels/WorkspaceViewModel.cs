using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Localization;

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
public sealed record WorkspaceCopy(
    string AppTitle,
    string WorkspaceLabel,
    string LanguageButton,
    string EmptyTitle,
    string EmptyDescription)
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
            WorkspaceResources.GetString(nameof(EmptyDescription), culture));
    }
}

/// <summary>Reactive, testable state for the empty workspace screen.</summary>
public sealed class WorkspaceViewModel : ReactiveObject, IActivatableViewModel
{
    private UiLanguage _language = UiLanguage.Deutsch;
    private WorkspaceCopy _copy = WorkspaceCopy.For(UiLanguage.Deutsch);

    /// <summary>Creates the shell state and its language-toggle command.</summary>
    public WorkspaceViewModel()
    {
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
        private set => this.RaiseAndSetIfChanged(ref _copy, value);
    }
}
