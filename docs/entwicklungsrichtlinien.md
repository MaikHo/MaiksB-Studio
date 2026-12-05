# Entwicklungsrichtlinien

**Version 1.0.0 – 2026-12-05**<br>
Diese verbindliche Richtlinie gilt für neue und geänderte Projektteile, menschliche Beiträge, Agenten-Delegationen und Reviews. Sie ergänzt [AGENTS.md](../AGENTS.md), [CONTRIBUTING.md](../CONTRIBUTING.md), [Architektur](architektur.md), [Bedrohungsmodell](bedrohungsmodell.md), [Teststrategie](teststrategie.md), ADRs und den jeweiligen Issue-Scope. Eigentümervorgaben, Sicherheits-, Lizenz-, Kosten- und Git-Regeln bleiben maßgeblich.

## Verantwortlichkeiten und Abhängigkeiten

Use Cases müssen unabhängig von Desktop-UI und technischer Infrastruktur aufrufbar sein, damit Desktop und ein späterer MCP-Host denselben Application-Kern verwenden können. Abhängigkeiten zeigen zum fachlichen Kern: Hosts rufen Application-Verträge auf; Infrastructure implementiert benötigte Verträge. Models und Use Cases referenzieren weder Avalonia noch SQLite- oder Dateisystem-Implementierungen. Microsoft DI wird am Composition Root verdrahtet. Schnittstellen entstehen an tatsächlichen Austausch-, Test- oder Schutzgrenzen, nicht vorsorglich für jede Klasse.

| Bereich | Verantwortung | Darf nicht übernehmen |
|---|---|---|
| View (XAML/Code-Behind) | Darstellung, Bindings, Templates und schmale UI-Adapter für native Funktionen wie Dateidialoge | Fachliche Regeln, Use-Case-Orchestrierung oder Persistenzzugriff |
| ViewModel / ReactiveUI-Präsentation | Bindbarer Präsentationszustand, ReactiveCommands, `CanExecute`, UI-Thread-Übergang und Aktivierungslebenszyklus | Avalonia-Control-Erzeugung, direkte SQLite-/Dateisystem-Orchestrierung oder fachliche Invarianten |
| Model | Fachliche Werte, Regeln und Invarianten; gültige Zustände explizit halten | UI-Typen, Datenbanktypen oder Host-Lifecycle |
| Application | UI-unabhängige Use Cases, Ablaufkoordination, Abbruch und fachliche Fehler-/Ergebnisverträge | Avalonia-Controls, SQL-Verbindungen oder konkrete Datei-/Provider-Implementierungen |
| Infrastructure | SQLite, Dateisystem, Prozess-/Provideradapter und technische Implementierungen der Verträge | UI-Präsentation oder eigenmächtige Änderung fachlicher Freigaberegeln |

## C#- und MVVM-Beispiele

Der positive Ausschnitt zeigt die Richtung: Das ViewModel spricht einen Use-Case-Vertrag an und exponiert nur Präsentationszustand. Der Use Case kennt keine UI- oder Infrastrukturtypen. Die Infrastrukturimplementierung wird am Composition Root registriert.

```csharp
/// <summary>Beschreibt das Ergebnis eines Quellenimports.</summary>
public sealed record ImportResult(int ImportedCount);

/// <summary>Importiert eine ausdrücklich ausgewählte Markdown-Quelle in einen Workspace.</summary>
public interface IImportMarkdown
{
    /// <summary>Führt den Import aus und berücksichtigt den Abbruch der aufrufenden Aktion.</summary>
    Task<ImportResult> ExecuteAsync(string selectedRoot, CancellationToken cancellationToken);
}

/// <summary>Koordiniert den UI-unabhängigen Markdown-Import.</summary>
public sealed class ImportMarkdownService(ISourceScanner scanner, IWorkspaceWriter writer)
    : IImportMarkdown
{
    /// <inheritdoc />
    public async Task<ImportResult> ExecuteAsync(
        string selectedRoot, CancellationToken cancellationToken)
    {
        var scan = await scanner.ScanAsync(selectedRoot, cancellationToken);
        if (!scan.IsComplete)
            return new ImportResult(0);

        await writer.SaveAsync(scan.Documents, cancellationToken);
        return new ImportResult(scan.Documents.Count);
    }
}

/// <summary>Stellt den Importzustand für die View dar.</summary>
public sealed class ImportViewModel(IImportMarkdown import) : ReactiveObject
{
    private string _status = string.Empty;

    /// <summary>Zeigt den aktuellen Status in der Oberfläche.</summary>
    public string Status
    {
        get => _status;
        private set => this.RaiseAndSetIfChanged(ref _status, value);
    }

    /// <summary>Startet einen Import für den ausdrücklich ausgewählten Quellenpfad.</summary>
    public ReactiveCommand<string, ImportResult> Import { get; } =
        ReactiveCommand.CreateFromTask<string, ImportResult>(
            (root, cancellationToken) => import.ExecuteAsync(root, cancellationToken));
}
```

Der View-Adapter darf einen nativen Ordnerdialog anzeigen und den ausgewählten Wert an den Command übergeben. Bei Aktivierungs-Subscriptions werden ReactiveUI-Mechanismen wie `WhenActivated` und Disposable-Lebenszyklen verwendet. `IsExecuting`, `CanExecute`, Fehler- und Abbruchzustände werden bevorzugt über ReactiveCommand statt manuell synchronisierte Buttonzustände modelliert.

```csharp
// Nicht zulässig: ViewModel hängt an Avalonia und erzeugt View-Controls.
public Control? Preview => SafeMarkdownView.Create(Document.Content);

// Nicht zulässig: ViewModel orchestriert Dateisystem und konkrete Persistenz.
public async Task OpenAsync(string path)
{
    var bytes = await File.ReadAllBytesAsync(path);
    using var connection = new SqliteConnection(_connectionString);
    // SQL und fachliche Abläufe im Präsentationsmodell vermischt.
}

// Nicht zulässig: Model hängt von UI und Infrastruktur ab.
public sealed class WorkspaceModel(SqliteConnection db)
{
    public Button CreateButton() => new();
}
```

## C#-Konventionen und Framework-Nutzung

- Fachliche Namen, PascalCase für Typen und öffentliche Member, `_camelCase` für private Felder, `I`-Präfix für Interfaces und `Async`-Suffix für asynchrone Methoden.
- Öffentliche APIs erhalten aussagekräftige XML-Dokumentation (`///`): Zweck, relevante Vorbedingungen, Ergebnisse, Fehler und Abbruchsemantik. `inheritdoc` ist passend, wenn der Vertrag bereits vollständig dokumentiert ist.
- Methoden und Klassen haben eine kohärente Aufgabe. KISS, SOLID und Separation of Concerns sind Prüffragen, keine Lizenz zu unnötigen Abstraktionen. Gemeinsame Logik wird nur bei gleicher fachlicher Bedeutung geteilt.
- Avalonia-, ReactiveUI-, .NET- und DI-Funktionen haben Vorrang vor parallelen Eigenimplementierungen. Eigenbau braucht einen belegten Bedarf und eine nachvollziehbare Abwägung.
- Es gibt keine pauschalen Zeilenlimits. Verantwortlichkeiten, Änderungsgründe, Abhängigkeiten und Änderungsrisiko bestimmen, ob eine Einheit zu groß ist.
- Neue Pakete brauchen einen konkreten Nutzen und bestehen das vorhandene [Lizenz-/SBOM-Gate](../DEPENDENCIES.md). Keine kostenpflichtigen Dienste oder unnötigen Abhängigkeiten.

## Tests und Sicherheit

Tests folgen einer Pyramide: schnelle Unit-Tests für Models, Use Cases und Präsentationszustand ohne UI-Host oder reale Infrastruktur; Integrationstests für SQLite, Dateisystem- und tatsächliche Adaptergrenzen; Avalonia-Headless-Tests für Bindings, Commands und UI-Lifecycle. Native Desktopstarts sind separat zu protokollieren. Ein Fehlerfix erhält eine Regression, die den Fehler sichtbar macht. Tests werden nicht deaktiviert oder Assertions gelockert, um CI grün zu bekommen.

Bestehende Workspace-Isolation, autoritative Freigaben, read-only Quellen, Größen-/Mengenlimits, sichere Markdown-Darstellung, Abbruch, Threading und Ressourcenfreigabe bleiben erhalten. Fehlerbehandlung bleibt nachvollziehbar; Logs enthalten keine Dokumentinhalte, Credentials oder privaten absoluten Nutzerpfade. Tests benutzen synthetische Daten. Grenzen und nicht zugesicherte Garantien werden präzise benannt, nicht impliziert.

## Automatische Gates und Review

### Jetzt automatisierbar

Die bestehende CI liefert verhältnismäßige Gates ohne neue Pakete: .NET 10.0.404 Locked Restore, Release-Build ohne Restore, Unit-/Integrationstests auf Linux, macOS x64/arm64 und Windows, Avalonia Headless-Smoke auf Linux sowie Python-Tests für SBOM-Graphinvarianten. Workflow-Rechte bleiben `contents: read`, Actions sind auf vollständige SHAs fixiert. Der Release-Build erzeugt die konfigurierte XML-Dokumentationsdatei; neue Pakete bleiben durch Lockfiles, Vulnerability- und Lizenzprüfung sowie SBOM-Workflow sichtbar.

Diese Gates können Quelltext kompilieren und getestetes Verhalten bestätigen, aber aktuell keine fachlich sinnvolle Schichtgrenze beweisen: Produktion liegt in einem Desktop-Projekt, und die Grenzen zwischen ViewModel, Use Cases und SQLite sind nicht als Projektabhängigkeiten kodiert. Ein zusätzliches Analyzerpaket oder fragiles Verzeichnis-/Namensmuster würde diese fehlende Grenze nicht verlässlich ersetzen. Bis #20 echte Projektgrenzen festlegt, wird kein solches Schein-Gate eingeführt.

### Nach #20 sinnvoll automatisierbar

Nach #20 und sobald konkrete, stabile Projektgrenzen sowie passende Tests existieren, kann #20 ein schlankes Architekturtest-Gate hinzufügen: verbieten, dass Model/Application-Projekte Avalonia-, SQLite- oder konkrete Infrastructure-Assemblies referenzieren; erlaubte Referenzrichtung der Projekte prüfen; ausgewählte kritische Referenzregeln durch Tests absichern. Es soll nur Regeln automatisieren, die aus freigegebener Architektur folgen und bei Verstoß verständlich fehlschlagen. Kostenpflichtige Tools und unnötige Pakete sind ausgeschlossen. Analyzer-Konfiguration wird nur ergänzt, wenn sie den konkreten Code verlässlich verbessert und ohne Paket-/Lizenzrisiko auskommt. Keine vorgezogenen Änderungen an Projektgrenzen im Rahmen dieser Richtlinie.

### Im Review zu prüfen

Architektur- und Reviewentscheidungen bleiben nötig für fachliche Kohäsion, passende Abstraktionsgrenzen, Invarianten, Datenflüsse, Sicherheits-/Fehlerfälle, Threading, Ressourcenzuständigkeit, Lesbarkeit, API-Dokumentationsqualität, Alternativen und den tatsächlichen Nutzerfluss. CI-Grün ist notwendig, aber keine alleinige Abnahme. Jeder PR dokumentiert eine Architekturprüfung zusätzlich zu Build-/CI-Nachweisen: Verantwortlichkeiten und Abhängigkeitsrichtung, ReactiveUI-/Framework-Nutzung, passende Tests, Sicherheitsinvarianten, Fehler-/Abbruch-/Ressourcenbehandlung und Dokumentationsänderungen. Auch „nicht betroffen“ wird knapp begründet.

## Definition of Done

Eine Änderung ist erst fertig, wenn:

1. Issue-Scope, Abhängigkeiten und Kriterien eingehalten sind und Delegation/Review diese Grenzen kennt.
2. Views, ViewModels, Models, Application und Infrastructure die obigen Verantwortlichkeiten behalten; Abhängigkeiten verlaufen in die vorgesehene Richtung.
3. Bestehende Frameworkmechanismen verwendet oder ein Eigenbau nachvollziehbar begründet ist.
4. Passende Unit-, Integrations-, Headless- und Regressionstests ausgeführt wurden; tatsächliche Befehle, Resultate, Umgebung und nicht ausgeführte Prüfungen im PR stehen.
5. Fehler, Abbruch, Threading und Ressourcenfreigabe angemessen behandelt werden; Sicherheits- und Isolationsinvarianten erhalten sind.
6. Relevante Architektur-/ADR-, Bedrohungsmodell-, Lizenz-, SBOM- und Nutzerdokumentation synchronisiert ist.
7. Diff und Links geprüft sind, CI-Ergebnis vorliegt und eine menschlich nachvollziehbare Architekturprüfung dokumentiert ist.

## Begründete Ausnahmen

Eine Ausnahme wird nie stillschweigend durch Code, Delegation oder einen grünen CI-Lauf genehmigt und lockert keine Eigentümervorgabe. Dokumentiere sie als versionierte ADR, wenn eine Architekturentscheidung oder längerfristige Abweichung betroffen ist, andernfalls als konkrete Review-Entscheidung im PR. Nenne Regel und betroffene Stelle, Grund, erwogene Alternativen, Sicherheits-/Wartbarkeitsrisiken, Schutzmaßnahmen, verantwortliche Entscheidungsperson und falls behebbar ein Folgeticket mit Ziel. Der PR muss die Entscheidung vor der Abnahme nachvollziehbar referenzieren. Eine Ausnahme ist eng begrenzt und keine allgemeine Präzedenz.

## Dokumentierte Übergangsschulden und Abbau

Die Richtlinie gilt ab ihrer Einführung für alle neuen und geänderten Module. Sie behauptet nicht, dass der bestehende Stand bereits konform ist. Am Ausgangscommit 91c4dac bündelt `WorkspaceViewModel` Präsentationszustand mit Workspaceöffnung, Import, Suche, Index-/Freigabeabläufen und Watcherkoordination; es referenziert `WorkspaceStore` und Scanner direkt, liest Markerdateien und erzeugt über die Markdown-Vorschau Avalonia-Controls. `MainWindow` enthält mehr als UI-spezifische Adapter, darunter manuelle Buttonzustände und Operationsabläufe. `WorkspaceStore` vereint unter anderem Datenbankidentität/-schema, Transaktionen, Grants, Indexierung und FTS-Suche. Ein isolierter Application-Kern und referenzprüfbare Schichtgrenzen existieren noch nicht.

- **#20** legt die Ist-/Sollarchitektur, gemeinsame UI-unabhängige Use Cases, Projektgrenzen und prüfbare Referenzregeln fest; es ist Voraussetzung für ein belastbares automatisches Architekturgate.
- **#21** verschiebt Operationslebenszyklus, Abbruch, Busy-/Fehlerzustand und Aktionen aus dem Fenster in ReactiveUI-Commands/Application-Grenzen; native Dialoge und Window-Lifecycle bleiben schmale Adapter.
- **#22** reduziert das Workspace-ViewModel auf Präsentation und verlagert Workspace-, Import-, Such-, Index- und Freigabeabläufe in UI-unabhängige Use Cases; Control-Erzeugung wandert aus dem ViewModel in Presentation/View.
- **#23** trennt fachliche Werte/Verträge und kohärente Persistenz-/Such-/Quellenadapter von der derzeit gebündelten SQLite-Implementierung, ohne Isolation, Widerruf oder Schema-Kompatibilität zu ändern.
- **#24** trennt Markdown-Dokumentmodell und sicheres Rendering, erweitert Darstellung nur innerhalb seines gesonderten Umfangs und erhält die Inertheit aktiver Inhalte und externen Zugriffe.

Diese Tickets bauen Schulden schrittweise und testgestützt ab; sie erlauben keine stillschweigende Lockerung von Sicherheitsgrenzen oder eine generelle Ausnahme für bestehende Dateien. Änderungen an ihnen müssen die Richtlinie mitprüfen.
