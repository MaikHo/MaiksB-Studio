namespace MaiksB.Studio.Localization;

/// <summary>German and English presentation text for the local-provider status module.</summary>
public sealed record LocalModelProviderCopy(
    string PanelTitle,
    string ChooseProvider,
    string ChooseModel,
    string CheckConnection,
    string LoadModels,
    string ProbeTextStream,
    string Cancel,
    string ProbeNotice,
    string NotChecked,
    string Checking,
    string Connected,
    string Unavailable,
    string LoadingModels,
    string ModelsAvailable,
    string NoModels,
    string StreamingProbe,
    string StreamSucceeded,
    string TimedOut,
    string Cancelled,
    string ConnectionFailed,
    string RequestRejected,
    string ModelUnavailable,
    string ModelNotLocal,
    string InvalidResponse,
    string ResponseLimitExceeded,
    string Failed)
{
    /// <summary>Gets presentation text for the specified UI language and stable status value.</summary>
    public static LocalModelProviderCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new(
            "Lokale Modelle", "Lokalen Anbieter auswählen", "Modell auswählen", "Verbindung prüfen", "Modelle laden", "Synthetischen Textstream testen", "Abbrechen",
            "Dieser Test sendet nur einen fest eingebauten synthetischen Prompt, keine Dokumentinhalte.",
            "Noch nicht geprüft.", "Verbindung wird geprüft …", "Anbieter erreichbar.", "Anbieter nicht verfügbar.",
            "Modelle werden geladen …", "Modelle verfügbar.", "Keine geeigneten Modelle gefunden.",
            "Synthetischer Textstream wird geprüft …", "Textstream erfolgreich.",
            "Zeitüberschreitung beim lokalen Anbieter.", "Vorgang abgebrochen.",
            "Lokaler Anbieter nicht erreichbar.", "Anbieter hat die Anfrage abgelehnt.",
            "Ausgewähltes Modell ist nicht verfügbar.", "Modell ist nicht als lokal freigegeben.",
            "Antwortformat des lokalen Anbieters ist ungültig.", "Antwort des lokalen Anbieters überschreitet das Größenlimit.",
            "Lokaler Anbieter konnte nicht geprüft werden."),
        UiLanguage.English => new(
            "Local models", "Choose a local provider", "Choose a model", "Check connection", "Load models", "Test synthetic text stream", "Cancel",
            "This test sends only a fixed synthetic prompt, never document content.",
            "Not checked yet.", "Checking connection …", "Provider is reachable.", "Provider is unavailable.",
            "Loading models …", "Models available.", "No eligible models found.",
            "Testing synthetic text stream …", "Text stream succeeded.",
            "The local provider timed out.", "Operation cancelled.",
            "The local provider could not be reached.", "The provider rejected the request.",
            "The selected model is unavailable.", "The model is not approved for local inference.",
            "The local provider response is invalid.", "The provider response exceeded its limit.",
            "The local provider could not be checked."),
        _ => throw new ArgumentOutOfRangeException(nameof(language))
    };

    /// <summary>Formats safe status text from a culture-independent presentation state.</summary>
    public string Status(LocalModelProviderPresentationState state, int modelCount = 0) => state switch
    {
        LocalModelProviderPresentationState.NotChecked => NotChecked,
        LocalModelProviderPresentationState.Checking => Checking,
        LocalModelProviderPresentationState.Connected => Connected,
        LocalModelProviderPresentationState.Unavailable => Unavailable,
        LocalModelProviderPresentationState.LoadingModels => LoadingModels,
        LocalModelProviderPresentationState.ModelsAvailable => string.Format(
            System.Globalization.CultureInfo.InvariantCulture, "{0} ({1})", ModelsAvailable, modelCount),
        LocalModelProviderPresentationState.NoModels => NoModels,
        LocalModelProviderPresentationState.StreamingProbe => StreamingProbe,
        LocalModelProviderPresentationState.StreamSucceeded => StreamSucceeded,
        LocalModelProviderPresentationState.TimedOut => TimedOut,
        LocalModelProviderPresentationState.Cancelled => Cancelled,
        LocalModelProviderPresentationState.ConnectionFailed => ConnectionFailed,
        LocalModelProviderPresentationState.RequestRejected => RequestRejected,
        LocalModelProviderPresentationState.ModelUnavailable => ModelUnavailable,
        LocalModelProviderPresentationState.ModelNotLocal => ModelNotLocal,
        LocalModelProviderPresentationState.InvalidResponse => InvalidResponse,
        LocalModelProviderPresentationState.ResponseLimitExceeded => ResponseLimitExceeded,
        LocalModelProviderPresentationState.Failed => Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}

/// <summary>Culture-independent state of explicit local-provider operations.</summary>
public enum LocalModelProviderPresentationState
{
    /// <summary>No provider operation has been requested.</summary>
    NotChecked,
    /// <summary>A prompt-free connection check is running.</summary>
    Checking,
    /// <summary>The prompt-free connection check succeeded.</summary>
    Connected,
    /// <summary>The prompt-free connection check completed and the endpoint reported unavailable.</summary>
    Unavailable,
    /// <summary>A prompt-free model-list request is running.</summary>
    LoadingModels,
    /// <summary>One or more eligible models were returned.</summary>
    ModelsAvailable,
    /// <summary>The model-list request succeeded with no eligible results.</summary>
    NoModels,
    /// <summary>An explicit bounded synthetic text-stream check is running.</summary>
    StreamingProbe,
    /// <summary>A non-empty text delta and terminal completion were observed.</summary>
    StreamSucceeded,
    /// <summary>The adapter's configured request timeout elapsed.</summary>
    TimedOut,
    /// <summary>The user or caller cancelled the operation.</summary>
    Cancelled,
    /// <summary>The explicitly configured local endpoint could not be reached.</summary>
    ConnectionFailed,
    /// <summary>The provider rejected the request.</summary>
    RequestRejected,
    /// <summary>The selected model is no longer available.</summary>
    ModelUnavailable,
    /// <summary>The selected model is not approved for local inference.</summary>
    ModelNotLocal,
    /// <summary>The provider response did not satisfy the expected protocol.</summary>
    InvalidResponse,
    /// <summary>The provider response exceeded its configured bound.</summary>
    ResponseLimitExceeded,
    /// <summary>An unexpected failure occurred; details are intentionally not presented.</summary>
    Failed
}
