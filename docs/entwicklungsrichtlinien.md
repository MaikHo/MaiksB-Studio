# Entwicklungsrichtlinien

**Version 1.0.1 – 2026-12-05**<br>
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

Der positive Ausschnitt zeigt eine lesende Suche ohne persistente Effekte. Ein getypter Use-Case-Ausgang unterscheidet Erfolg (auch mit null Treffern), erwarteten Fehler und Abbruch. Das ViewModel überträgt diese Ergebnisse in bindbaren Präsentationszustand. Der Use Case kennt keine UI- oder Infrastrukturtypen. Die Infrastrukturimplementierung wird am Composition Root registriert.

```csharp
using System;
using System.Collections.Generic;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using ReactiveUI;

/// <summary>Beschreibt das fachliche Ergebnis einer lesenden Suche.</summary>
public abstract record SearchOutcome;

/// <summary>Die Suche war erfolgreich; eine leere Trefferliste ist ein reguläres Ergebnis.</summary>
/// <param name="Hits">Die gefundenen Treffer; darf leer sein.</param>
public sealed record SearchSucceeded(IReadOnlyList<string> Hits) : SearchOutcome;

/// <summary>Die Suche wurde auf Anforderung abgebrochen.</summary>
public sealed record SearchCancelled : SearchOutcome;

/// <summary>Die Suche konnte aus einem erwarteten fachlichen Grund nicht ausgeführt werden.</summary>
/// <param name="UserMessage">Eine sichere, für die Oberfläche geeignete Meldung.</param>
public sealed record SearchFailed(string UserMessage) : SearchOutcome;

/// <summary>Führt eine lesende Dokumentsuche aus.</summary>
public interface ISearchDocuments
{
    /// <summary>Gibt Erfolg, erwarteten Fehler oder Abbruch als getyptes Ergebnis zurück.</summary>
    Task<SearchOutcome> ExecuteAsync(string query, CancellationToken cancellationToken);
}

/// <summary>Zeigt Suchergebnisse und den Ausführungszustand der Suche an.</summary>
public sealed class SearchViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly ISearchDocuments _searchDocuments;
    private IReadOnlyList<string> _hits = Array.Empty<string>();
    private string _status = "Bereit";

    /// <summary>Erstellt das Präsentationsmodell mit dem Such-Use-Case.</summary>
    /// <param name="searchDocuments">Der UI-unabhängige Such-Use-Case.</param>
    public SearchViewModel(ISearchDocuments searchDocuments)
    {
        _searchDocuments = searchDocuments;
        Search = ReactiveCommand.CreateFromTask<string, SearchOutcome>(
            (query, cancellationToken) => _searchDocuments.ExecuteAsync(query, cancellationToken));

        this.WhenActivated(disposables =>
        {
            Search.IsExecuting
                .Where(isExecuting => isExecuting)
                .Subscribe(_ =>
                {
                    Hits = Array.Empty<string>();
                    Status = "Suche läuft.";
                })
                .DisposeWith(disposables);
            Search.Subscribe(ApplyOutcome).DisposeWith(disposables);
            Search.ThrownExceptions
                .Subscribe(_ => Status = "Unerwarteter Fehler bei der Suche.")
                .DisposeWith(disposables);
        });
    }

    /// <summary>Stellt den Aktivierungslebenszyklus der ViewModel-Subscriptions bereit.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>Zeigt die fachliche Suchmeldung an.</summary>
    public string Status
    {
        get => _status;
        private set => this.RaiseAndSetIfChanged(ref _status, value);
    }

    /// <summary>Enthält die Treffer der letzten erfolgreichen Suche.</summary>
    public IReadOnlyList<string> Hits
    {
        get => _hits;
        private set => this.RaiseAndSetIfChanged(ref _hits, value);
    }

    /// <summary>Startet die Suche; die View bindet Busy-Zustand und Ausführbarkeit an den Command.</summary>
    public ReactiveCommand<string, SearchOutcome> Search { get; }

    private void ApplyOutcome(SearchOutcome outcome)
    {
        switch (outcome)
        {
            case SearchSucceeded success:
                Hits = success.Hits;
                Status = success.Hits.Count == 0 ? "Keine Treffer." : "Suche abgeschlossen.";
                break;
            case SearchCancelled:
                Status = "Suche abgebrochen.";
                break;
            case SearchFailed failure:
                Status = failure.UserMessage;
                break;
        }
    }
}
```

Die XAML-Schaltfläche bindet `Command` an `Search`; ReactiveCommand stellt dafür `ICommand`-`CanExecute`-Verhalten bereit. `Search.IsExecuting` ist ein `IObservable<bool>`, kein direkt bindbarer CLR-Wert. Ein Busy-Indikator kann an ein daraus abgeleitetes, exponiertes bindbares Property gebunden werden, etwa über ReactiveUI `ToProperty`. Die Use-Case-Implementierung wandelt eine angeforderte Cancellation in `SearchCancelled` um und gibt erwartete Fehler als `SearchFailed` zurück. Unerwartete Exceptions werden über `ThrownExceptions` beobachtet und nicht als leerer Erfolg ausgegeben.

`WhenActivated` entsorgt hier nur die registrierten Subscriptions. Es bricht keine laufende Suchoperation ab und schützt nicht vor verspäteten Ergebnissen. Produktionscode muss Cancellation oder einen Schutz vor Ergebnissen nach Deaktivierung separat verdrahten und testen. Der Ausschnitt zeigt weder diese Verdrahtung noch einen separaten Cancel-Command.

Die verwendeten Signaturen wurden gegen `Avalonia.ReactiveUI` 11.3.9 und die dadurch gelockte `ReactiveUI`-Version 20.1.1 geprüft. Der positive Ausschnitt wurde zusätzlich in einem temporären Scratch-Projekt mit Referenz auf das Desktopprojekt kompiliert; er ist ein API-Beispiel, kein vollständiger Produkt-Use-Case.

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

**Lieferreihenfolge:** #20 entscheidet zuerst die Sollarchitektur und stellt die erforderlichen Projektgrenzen her. Sobald diese Grenzen bestehen, ergänzt #20 vor den Refactorings #21–#24 ein schlankes Architekturtest-Gate: Model-/Application-Projekte dürfen keine Avalonia-, SQLite- oder konkreten Infrastructure-Assemblies referenzieren; erlaubte Projektreferenzen werden geprüft und kritische Regeln verständlich getestet. Automatisiert werden nur Regeln, die aus der freigegebenen Architektur folgen. Kostenpflichtige Tools und unnötige Pakete sind ausgeschlossen. Analyzer-Konfiguration kommt nur hinzu, wenn sie den konkreten Code verlässlich verbessert und ohne Paket-/Lizenzrisiko auskommt. Dieser Richtlinienauftrag nimmt keine Projektgrenzen oder Codeänderungen vorweg.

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

## Review-Checkliste und PR-Nachweis

- [ ] **Scope lesen:** Issue-Kriterien und PR-Zusammenfassung vergleichen; Abweichungen im PR-Review benennen.
- [ ] **Abhängigkeit nachverfolgen:** Geänderte Aufrufkette von View/Host bis Use Case und Adapter öffnen; im PR-Feld „Architekturprüfung“ eine repräsentative Datei-/Projektkette notieren.
- [ ] **Testaussagen prüfen:** Testnamen und Assertions für geändertes Verhalten ansehen; im PR-Feld „Tests“ Befehle, Ergebnisse und nicht geprüfte Plattformen festhalten.
- [ ] **Fehlerpfade durchgehen:** Erfolgs-, leeres, erwartetes Fehler- und Abbruchverhalten samt Freigabe-/Ressourcenfolgen verfolgen; das Ergebnis unter „Sicherheit/Fehlerbehandlung“ vermerken.
- [ ] **Änderungskontext abgleichen:** Diff, Verweise und betroffene ADR-/Bedrohungsmodell-/Lizenznachweise prüfen; im PR-Feld „Entscheidungen“ nötige Aktualisierungen oder „keine Ausnahme“ eintragen.
- [ ] **Gates und Restpunkte prüfen:** CI-Status sowie ungelöste Reviewbefunde ansehen; offene Punkte im PR als konkrete Nacharbeit mit Zuständigkeit festhalten.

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
