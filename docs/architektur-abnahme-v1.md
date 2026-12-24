# Architektur-Endabnahme – Bericht v1.1

**Status:** Entscheidungsvorlage zur unabhängigen Endabnahme nach Issue #34; keine Produktfreigabe
**Erstellt und zuletzt revidiert:** 2026-12-06
**Prüfbasis:** main / eac9905a89bbe065ef6eaa3dfcddf733d8c6b9bc, Tree 64254c80aa6cb44ae88367c3ff2f53d1ebdcc634
**Vergleichsstände:** 91c4dac70bcd72b43920c0f2ef999d582361ce4a; Zwischenstand 110f268a4b6931702f7b8cbb66a6b36cc062737f
**Umfang:** Architektur und dokumentierte Nachweise des bestehenden Produkts. Dieser Bericht ändert keinen Produktcode, XAML, Build oder Paketgraph.

## Empfehlung in einem Satz

**Empfehlung: Die geprüfte Grundarchitektur zur gemeinsamen Endabnahme annehmen.** Die beiden Nachbefunde aus der ersten Prüfung sind korrigiert und separat unabhängig belegt. Dieses Votum ist weder die Schließung von #34 noch eine Produkt-, Security- oder Release-Freigabe. Die unabhängige Endentscheidung liegt bei Maik und seinem Reviewer; neue Produktmodule erst nach ausdrücklicher Freigabe durch Maik.

## Prüfmaßstab und Belegqualität

Issue [#34](https://github.com/MaikHo/MaiksB-Studio/issues/34) verlangt die Prüfung des ganzen Hosts und durchgehender Aufrufketten, nicht nur des letzten Diffs. Der authentische Nachtrag von MaikHo setzt #45 als P0, lässt #25 beim Eigentümer und bindet #26 an Sicherheits- und Freigabeentscheidungen. Dieselben Grenzen stehen in [AGENTS.md](../AGENTS.md), [Entwicklungsrichtlinien](entwicklungsrichtlinien.md), [Architektur](architektur.md), [Bedrohungsmodell](bedrohungsmodell.md), [Teststrategie](teststrategie.md), [Definition of Done / Contribution](../CONTRIBUTING.md), [DEPENDENCIES.md](../DEPENDENCIES.md) und den ADRs. PR- und Issue-Texte wurden nur als technische Belege, nicht als zusätzliche Freigaben verwendet.

Der Bericht unterscheidet:

- **Quellcodebefund:** auf dem angegebenen Commit nachvollziehbare Typen, Methoden und Projektkanten.
- **Eigener Testlauf:** von Dot auf exakt genanntem Quellstand ausgeführt. Historische Nachweise werden davon getrennt und nicht als erneute Ausführung gewertet.
- **GitHub-CI:** nur für die genannte SHA, Eventart und Run-ID.
- **Nicht geprüfte Plattformoberfläche:** native GUI, IDE-XAML-Previewer, erzwungener OS-/Session-Shutdown und fremde Prozesse werden nicht aus Headless oder CI abgeleitet.

## Entwicklung des Verantwortungszuschnitts

| Stand | SHA / Tree | WorkspaceViewModel.cs Git-Zeilenzahl | Architekturbedeutung |
|---|---|---:|---|
| Ausgangslage | 91c4dac70bcd72b43920c0f2ef999d582361ce4a | 638 | Präsentationszustand und mehrere Abläufe saßen gemeinsam im Workspace-VM; Store bündelte SQL-Rollen; Renderer/Control-Erzeugung lag an der Präsentationslogik. |
| Zwischenstand | 110f268a4b6931702f7b8cbb66a6b36cc062737f / b7ce04719b0cb7480ad2d86760e6f376552c2c70 | 1370 | Dokument-/UI-Übergaben und neue Modulgrenzen waren sichtbar, aber das größere Workspace-VM diente noch als Übergangs- und Koordinationsort. Die höhere Zeilenzahl ist kein Qualitätsmaß. |
| Architekturstand vor den Nachbefunden | 6ee2300eaab61ba72e5897f886889367dba5ca7c / ac2e98dddc3bdb5904c783c7d26db5f469312230 | 235 | Workspace-Auswahl, Quellenverwaltung, Suche und Dokumentvorschau liegen in eigenen VMs und Views; Fensterkomposition, gemeinsamer Context/Operations-Lifecycle und notwendige Übergaben bleiben ausdrücklich am Host. |
| aktueller Abnahmestand | eac9905a89bbe065ef6eaa3dfcddf733d8c6b9bc / 64254c80aa6cb44ae88367c3ff2f53d1ebdcc634 | 235 | Gleiche Modulstruktur; sprachneutrale Statusprojektionen und explizite Retirement-Grenze im vorhandenen Workspace-Handoff. |

Die Editorzählung 639 → 1371 zählt eine zusätzliche Zeile und ist nur ein Symptom. Am Architekturstand vor den Nachbefunden umfassten die vier Modul-VMs plus DesktopShellViewModel, WorkspacePresentationContext, WorkspaceOperationLifecycle, DesktopServices und MainWindow.axaml.cs zusammen **2.054 Quellzeilen**. Auch diese Summe ist kein Gütemaß: entscheidend sind die tatsächlichen Daten- und Kontrollgrenzen.

Der frühere Main-Commit 6ee2300eaab61ba72e5897f886889367dba5ca7c und der am 6. Dezember getestete PR-#44-Commit 5461811629fd53bc751fdfdc74a6b3c540b1259d haben denselben vollständigen Git-Tree ac2e98dddc3bdb5904c783c7d26db5f469312230. Die Commit-Eltern unterscheiden sich. Tests auf diesem Tree sind historischer Inhaltsbeleg. Den finalen Quellbaum mit beiden Korrekturen habe ich separat geprüft.

## Komponenten- und Abhängigkeitsbild

```mermaid
flowchart TB
  subgraph Host[Desktop-Host · MaiksB.Studio]
    App[App]
    Compose[DesktopServices · Microsoft DI composition]
    Window[MainWindow · native Window-/Pickeradapter]
    Shell[DesktopShellViewModel · Modulreferenzen]
    WS[WorkspaceViewModel]
    SM[SourceManagerViewModel]
    Search[SearchViewModel]
    Doc[DocumentViewModel]
    WV[WorkspaceView]
    SV[SourceManagerView]
    SeV[SearchView / SearchResultsView]
    DV[DocumentView]
    Presenter[MarkdownDocumentPresenter]
    Renderer[MarkdownDocumentRenderer]
    Ctx[WorkspacePresentationContext · Owner/Snapshot/Epochen]
    Ops[WorkspaceOperationLifecycle · Aktivierung/Busy/Cancel/Picker]
    UI[UI Dispatcher]
    App --> Compose --> Window
    Window --> Shell
    Shell --> WS
    Shell --> SM
    Shell --> Search
    Shell --> Doc
    Window --> WV
    Window --> SV
    Window --> SeV
    Window --> DV
    WV -.binds.-> WS
    SV -.binds.-> SM
    SeV -.binds.-> Search
    DV -.binds.-> Doc
    DV --> Presenter --> Renderer
    WS --> Ctx
    SM --> Ctx
    Search --> Ctx
    Doc --> Ctx
    WS --> Ops
    SM --> Ops
    Search --> Ops
    Doc --> Ops
    UI -.marshals UI commits.-> WS
    UI -.marshals UI commits.-> SM
    UI -.marshals UI commits.-> Search
    UI -.marshals UI commits.-> Doc
  end
  subgraph Core[MaiksB.Studio.Core · BCL-only]
    Open[OpenWorkspace.PrepareAsync]
    Import[ImportMarkdownSource]
    Reconcile[ReconcileSource]
    Revoke[RevokeSource]
    SearchUC[SearchDocuments]
    Hit[OpenSearchHit]
    Ports[Core Ports / IDs / Outcomes]
    Open --> Ports
    Import --> Ports
    Reconcile --> Ports
    Revoke --> Ports
    SearchUC --> Ports
    Hit --> Ports
  end
  subgraph Infra[MaiksB.Studio.Infrastructure]
    Identity[WorkspaceIdentityResolver]
    Factories[WorkspaceStoreFactory / WorkspaceResourcesFactory]
    Session[WorkspaceStore · Session-Fassade]
    Values[WorkspaceValuesStore · Werte/Grants]
    Index[DerivedIndexStore · FTS/Index]
    Scanner[MarkdownSourceScanner]
    Owner[WorkspaceResources]
    Reconciler[MarkdownSourceReconciler · ISourceReconciler]
    Identity --> Session
    Factories --> Session
    Session --> Values
    Session --> Index
    Factories --> Owner
    Owner --> Reconciler
    Admission[WorkspaceIndexWriteAdmission · flüchtiges Gate]
    Owner -->|via Session-Port geschlossen| Admission
    Index -->|prüft vor Transaktionsbeginn| Admission
    Reconciler --> Scanner
  end
  Compose --> Infra
  WS --> Open
  SM --> Import
  SM --> Revoke
  Search --> SearchUC
  Doc --> Hit
  SM -->|current owner lookup| Ctx
  Doc -->|current owner lookup| Ctx
  Ctx -->|bound ISourceReconciler| Owner
  Reconciler --> Reconcile
  Infra -.implements.-> Ports
```

Das C4-ähnliche Bild ist kein vollständiger DI-Graph. Die Produktionsrichtung: Desktop kennt Core und Infrastructure; Infrastructure implementiert Core-Verträge; Core referenziert weder Avalonia noch Microsoft DI, SQLite- oder konkrete Dateisystemadapter. Testprojekte ergänzen eigene Testkanten und gehören nicht zum Produktionsgraph.

## Durchgehende Abläufe und tatsächliche Verantwortungen

### Composition Root, Fenster und gemeinsamer Betrieb

App erstellt in App() den ServiceProvider über DesktopServices.CreateProvider(). DesktopServices registriert Scanner, Core-Use-Cases, Resolver, Session-/Ressourcenfabriken und Dispatcher bei Microsoft DI. Pro MainWindow wird eine Fensterinstanz mit **einem** WorkspacePresentationContext und **einem** WorkspaceOperationLifecycle zusammengesetzt; daran hängen Workspace-, Source-Manager-, Search- und Document-VM. DesktopShellViewModel hält Modulreferenzen und gemeinsames Busy-/Lifecycle-Binding, nicht eine Kopie der Fachzustände.

Die Views binden an ihr jeweiliges Modul. MainWindow hält die native Grenze für Ordnerdialog und Fensterevents: [OnClosing](../src/MaiksB.Studio/MainWindow.axaml.cs#L76) cancelt den normalen Close und meldet ihn an App. [App.OnShutdownRequested](../src/MaiksB.Studio/App.axaml.cs#L51) cancelt auch den abbrechbaren Framework-Hook; BeginControlledShutdown verhindert parallele Versuche, CompleteControlledShutdownAsync wartet asynchron auf den bestehenden Coordinator und reiht die finale Shutdown-Phase auf dem Dispatcher ein. DesktopShutdownCoordinator.RequestShutdownAsync deaktiviert Operations und Picker am Dispatcher, stoppt Watcher, drainiert diese Tasks innerhalb des Budgets und beginnt erst danach das terminale Dispose des Ressourcenowners. Der DI-Provider wird am App.Exit-Rand von OnExit freigegeben. Das Fenster selbst besitzt keine Core-Shutdown-Policy. ADRs [0019](adr/0019-window-operation-lifecycle.md) und [0020](adr/0020-ordered-desktop-shutdown.md) dokumentieren Reihenfolge, Fehlerzustände und Plattformgrenzen.

```mermaid
sequenceDiagram
  actor User as Nutzer
  participant Window as MainWindow / Picker
  participant VM as WorkspaceViewModel
  participant UC as Core OpenWorkspace.PrepareAsync
  participant Ports as Identity / Session / Resources Ports
  participant Infra as Infrastructure Adapter
  participant Dispatcher as UI Dispatcher
  participant Context as WorkspacePresentationContext
  participant Compose as DesktopServices callback
  participant OldOwner as verdrängter WorkspaceResources-Owner
  User->>Window: Root im nativen Picker auswählen
  Window->>VM: Picker-Ergebnis / OpenWorkspaceCoreAsync(root)
  VM->>UC: PrepareAsync(root, cancellation)
  UC->>Ports: Resolver, SessionFactory, ResourcesFactory
  Ports->>Infra: gebundene Marker-/SQLite-/Owneradapter
  Infra-->>UC: Identität, Session, Grants, passive Resources
  UC->>UC: überlappende aktive Grants ggf. deaktivieren
  Note over UC,Infra: Vorbereitung kann Marker/Stores erzeugen und autoritative Grants ändern. Kein Rollbackversprechen
  UC-->>VM: WorkspaceOpenPreparation
  VM->>Dispatcher: OnUiAsync (nur nach Attempt-/Session-/Cancelprüfung)
  Dispatcher->>Context: Ressourcen übertragen, AdoptWorkspace(Session, Owner, Snapshot)
  Context->>OldOwner: Retire vor Publikation, kein Drain im Dispatcher
  Context-->>VM: vorheriger Owner + neuer Workspace-Epoch
  VM->>Compose: ApplyWorkspaceAdoption(Preparation)
  Compose->>Compose: Document-, Search- und Source-Module zurücksetzen
  VM->>Infra: neuer Owner Activate() nach Publikation
  VM-->>Window: Workspace-Bindings/Status publiziert
  VM->>OldOwner: DisposeAsync() nach UI-Übergabe, falls vorhanden
  Note over VM,OldOwner: Nicht übernommene vorbereitete Ressourcen werden im finally ebenfalls asynchron freigegeben
```

WorkspaceViewModel.OpenWorkspaceCoreAsync ruft OpenWorkspace.PrepareAsync auf, nicht ExecuteAsync. Die Vorbereitung bleibt UI-unabhängig, ist aber nicht insgesamt schreibfrei: Core kann bei überlappenden aktiven Grants DisableSourceAsync aufrufen, Workspace-Identitätsmarker/Stores können initialisiert werden, und persistente Änderungen werden bei später verworfener oder abgebrochener Präsentationsübergabe nicht automatisch zurückgerollt. Passive Ressourcen werden erst nach Prüfung im UI-Übergang übernommen. Der tatsächliche Ablauf ist: Preparation → UI-Dispatchergrenze (inline, falls Threadzugriff besteht) → Context.AdoptWorkspace (Admission des alten Owners schließen) → DesktopServices.ApplyWorkspaceAdoption Callback für die Modulresets → Propertypublikation und Aktivierung des neuen Owners → finally-DisposeAsync des verdrängten Owners. Ein nicht übernommener Owner wird ebenfalls freigegeben. Synchron werfende Observer werden an den Modulgrenzen gesammelt; der Host behauptet keinen Rollback.

### Import, Reconciliation und Widerruf

SourceManagerViewModel besitzt Auswahl, Import, Reindex, Widerruf, Retry und Quellenstatus; SourceManagerView bindet Commands, CanExecute und lokalisierte Zustände. ImportMarkdownSource führt den Use Case aus: explizite Rootbindung, Überlappungsprüfung, vollständiger Scan, erneute Grantprüfung und erst danach autoritativer Grant; Indexcommit ist getrennt. Ohne Workspace bleibt Import read-only und ruft keinen Session-/Schreibport auf. Bei Reindex ruft SourceManagerViewModel über [WorkspacePresentationContext.ReconcilerForCurrentOwner](../src/MaiksB.Studio/ViewModels/WorkspacePresentationContext.cs#L162) den zum erfassten Owner gebundenen ISourceReconciler ab; DocumentViewModel macht dasselbe beim stale Treffer. Infrastructure [MarkdownSourceReconciler.ReconcileAsync](../src/MaiksB.Studio.Infrastructure/Sources/MarkdownSourceReconciler.cs#L60) serialisiert manuelle und Watcher-Signale, validiert Source-/Root-Bindung und delegiert an Core [ReconcileSource.ExecuteAsync](../src/MaiksB.Studio.Core/Sources/ReconcileSource.cs#L52). Die VMs rufen den Use Case nicht direkt auf. Nur vollständige exakt gebundene Scans werden indexiert und als Indexed gemeldet.

RevokeSource arbeitet auf dem expliziten Session- und Ownerpaar: Identitäts-/Grantprüfung, Deaktivierung, UI-Ausblendung, Drain des Quell-Owners, erneute Autorisierungsprüfung und abgeleitete Indexbereinigung. Bei unklarem Commit oder fehlgeschlagenem Drain wird Cleanup nicht als Erfolg dargestellt. Die Freigabe bleibt im Core/autoritativen Store; UI-Snapshots sind Scopeprojektionen, keine Grantkopien. Belege: ADR [0008](adr/0008.md), [0010](adr/0010.md), [0011](adr/0011.md), [0017](adr/0017-source-manager-presentation.md), sowie tests/MaiksB.Studio.Core.Tests/{ImportMarkdownSourceTests,ReconcileSourceTests,SourceRevocationTests}.cs.

### Suche und revisionsgebundener Treffer

SearchViewModel besitzt Suchtext, Command, Ergebnisliste und Selektion; SearchView/SearchResultsView zeigen Suche und verfügbaren Status. SearchDocuments.ExecuteAsync erhält explizite Workspace-ID und Hostscope, validiert Query und Limit, bildet die Schnittmenge mit aktiven Grants **vor** Adapteraufruf und entfernt nach der Abfrage deaktivierte/grantfremde Ergebnisse. WorkspaceStore.SearchAsync filtert aktive Source-IDs im SQLite-/FTS-Scope vor LIMIT und verifiziert aktive Grants erneut nach der Abfrage. Das ViewModel prüft Session-/Workspace-/Quellenepochen vor UI-Commit.

DocumentViewModel besitzt Dokumentauswahl, Scan-/Previewprojektion und Treffercommand. OpenSearchHit bindet Hit und Session an dieselbe Workspace-ID, prüft aktuellen Grant/Root vor und nach bounded Scan und verlangt vollständigen Scan, relativen Pfad und übereinstimmende SHA-256-Revision. Stale Hit startet nur Reconciliation des erfassten Owners über dessen ISourceReconciler; UI übernimmt nur bestätigtes Indexed unter denselben Epoch-/Scope-Guards. DocumentViewModel besitzt keine Markdown-Renderer-Abhängigkeit: DocumentView.axaml bindet SelectedDocument an MarkdownDocumentPresenter, der beim Propertywechsel den MarkdownDocumentRenderer erzeugt. Belege: [SearchDocuments.cs](../src/MaiksB.Studio.Core/Search/SearchDocuments.cs), [OpenSearchHit.cs](../src/MaiksB.Studio.Core/Search/OpenSearchHit.cs), [WorkspaceStore.cs](../src/MaiksB.Studio.Infrastructure/Persistence/WorkspaceStore.cs), [SearchViewModel.cs](../src/MaiksB.Studio/ViewModels/SearchViewModel.cs), [DocumentViewModel.cs](../src/MaiksB.Studio/ViewModels/DocumentViewModel.cs), [DocumentView.axaml](../src/MaiksB.Studio/Views/DocumentView.axaml), [MarkdownDocumentPresenter.cs](../src/MaiksB.Studio/Views/MarkdownDocumentPresenter.cs), [MarkdownDocumentRenderer.cs](../src/MaiksB.Studio/Views/MarkdownDocumentRenderer.cs) sowie [SearchDocumentsTests.cs](../tests/MaiksB.Studio.Core.Tests/SearchDocumentsTests.cs) und [OpenSearchHitTests.cs](../tests/MaiksB.Studio.Core.Tests/OpenSearchHitTests.cs).

### Datenhaltung, Rollen und Ressourcen

WorkspaceStore ist eine Session-/Koordinationsfassade. Sie öffnet kurzlebige Verbindungen und koordiniert nur notwendige Cross-Role-Abläufe. WorkspaceValuesStore hält workspacegebundene Werte und autoritative Grantzustände; DerivedIndexStore hält abgeleitete Markdown-/FTS-Daten. Factory übergibt getrennte, an Workspace-ID gebundene Rollenöffner. Schema/Migration und zwei Dateien werden nicht durch UI oder Core direkt bedient. Grant und FTS-Index sind getrennte Commitbereiche: keine Zwei-Datei-Transaktion und keine fremdprozessübergreifende Atomaritätsgarantie. Belege: Infrastructure/Persistence/Roles/{WorkspaceRoleOpeners,WorkspaceValuesStore,DerivedIndexStore}.cs, WorkspaceStore.cs, ADR [0013](adr/0013.md) und [0012](adr/0012.md).

MarkdownSourceScanner ist der technische bounded File-Scanner. Größen-, Tiefen-, Dateityp- und Ausschlussregeln sowie Complete/Incomplete/Failed unterscheiden Vollständigkeit von Teilergebnissen. FileSystemWatcher und Periodik sind Hinweise und führen zurück zu ReconcileSource; der Ressourcenowner besitzt Aktivierung, Serialisierung, Drain und wiederholbare Freigabe. WorkspaceIdentityResolver schützt Marker- und Storebindungen fail-closed. Diese Prüfungen vor dem Zugriff sind keine Dateisystemsandbox. Details und Race-Klassen stehen in [Bedrohungsmodell](bedrohungsmodell.md).

### Präsentationsmodule, Markdown und XAML

WorkspaceViewModel ist ein Workspace-/Öffnungsmodul und hat keine Control-Erzeugung. SourceManagerViewModel, SearchViewModel und DocumentViewModel besitzen getrennte Präsentationszustände. DesktopShellViewModel komponiert; MainWindow verbindet native Views, Picker und Window-Lifecycle. WorkspacePresentationContext ist der eine Owner für Workspaceidentität, Ressourcenreferenz, Epochengrenzen und unveränderliche Source-Projektion; WorkspaceOperationLifecycle der eine Fensterowner für gemeinsame Aktivierung/Busy/Cancel/Pickerabschluss. Ein expliziter Modulcallback an der Composition Root sorgt dafür, dass ein synchron werfender Observer den Reset eines anderen Moduls nicht überspringt. Es gibt keinen Eventbus, globalen Locator oder zweiten Sessionowner. ADRs [0014](adr/0014-desktop-presentation-boundaries.md), [0015](adr/0015-suchpraesentation-als-erstes-spezialisiertes-modul.md), [0016](adr/0016-workspace-shell-boundary.md), [0017](adr/0017-source-manager-presentation.md) und [0018](adr/0018-document-presentation-module.md) dokumentieren schrittweise Zuständigkeit und Übergaben.

MarkdownDocument bleibt UI-neutraler Text. MarkdownDocumentPresenter und MarkdownDocumentRenderer bilden Markdig-AST in native Avalonia-Controls ab; HTML ist deaktiviert, nur Pipe-Tabellen gezielt aktiviert, Begrenzungen/Fallbacks sind sichtbar und lokalisiert. Der Controlbaum hat keine aktiven Hyperlinks, Image-Loads, HTML-/Script-/Mermaid-Ausführung oder Process-/URL-Öffnung. Interne Navigation wurde nicht implementiert; sie bleibt explizit außerhalb des aktuellen Renderer-Slices und Issue #24 ist dafür nicht vollständig erledigt. [ADR 0022](adr/0022-native-markdown-presentation.md) dokumentiert Versionsbindung und Grenzen.

Für Avalonia 11.3.9 ist die eine MainWindow.axaml-URI-Warnung AVLN3001 sichtbar statt global unterdrückt. Das Strict-Build lässt nur diesen Code als Warnung passieren; tools/verify_avalonia_xaml_warning.py erlaubt nur bekannte Datei und URI und eine negative synthetische XAML-Probe weist eine zusätzliche Warnung zurück. Andere Warnungen bleiben Fehler. Compiler-Populate, URI-Lader und IDE-Previewer sind verschiedene Pfade. Echter IDE-Previewer wurde nicht ausgeführt; Headless ist kein Previewerbeleg. Siehe [ADR 0021](adr/0021-avalonia-xaml-warning-gate.md).

### Lokalisierung als explizites Abnahmekriterium

[PR #61](https://github.com/MaikHo/MaiksB-Studio/pull/61) ersetzt die gespeicherten Anzeigenstrings durch sprachneutrale Statuskategorien. Search hält zusätzlich die Trefferzahl; Document hält z. B. „Index aktualisiert“ als Kategorie. Der sichtbare Text wird mit aktueller [WorkspaceCopy](../src/MaiksB.Studio/Localization/WorkspaceCopy.cs) abgeleitet. Bereits im SourceManager verwendete Formatierfunktionen passen zu dessen variableren Meldungen; für die endlichen Search-/Document-Fälle sind lokale Typen expliziter. Kein neuer Lokalisierungsdienst, keine Abhängigkeit von Core oder Infrastruktur auf UI.

Die Sprachsubscription aktualisiert die echten Avalonia-Bindings bei DE → EN → DE und bei Reaktivierung. Eine Regression zeigte, dass Document mit dem alten `Skip(1)` zwar die neue Sprache im Context hatte, der sichtbare TextBlock aber deutsch blieb. Ich reproduzierte das mit exakt dieser Rückänderung; der unveränderte Fix bestand denselben Test. [SearchViewModelTests](../tests/MaiksB.Studio.Tests/SearchViewModelTests.cs) und [WorkspaceWindowSmokeTests](../tests/MaiksB.Studio.Tests/WorkspaceWindowSmokeTests.cs) prüfen laufende Suche, Treffer und Nulltreffer, Fehler, IndexRefresh, tatsächliche De-/Reaktivierung beider Views und keine zusätzliche Fachoperation bei Sprachwechsel. [Unabhängige PR-Abnahme](https://github.com/MaikHo/MaiksB-Studio/pull/61#issuecomment-7463651508).

Ein konkreter Wartbarkeitstrade-off bleibt der gemeinsame WorkspaceCopy-Katalog und sein breites Record: Ein einheitlicher Katalog erleichtert konsistente DE/EN-Umschaltung und vermeidet doppelte Sprachzustände, koppelt aber Änderungen in einem Präsentationsmodul an dieselbe Ressourcenkatalog-/Propertybenachrichtigungsstruktur. Eine mechanische Aufteilung je ViewModel könnte Labels und gemeinsame Sprache doppeln. Der Bericht empfiehlt daher keine pauschale Zerlegung; bei künftig stabilen, kohäsiven Ressourcengruppen sollte eine Modulaufteilung an den tatsächlichen Änderungs- und Ownershipgrenzen geprüft werden.

Die expliziten Modulcallbacks bleiben für den aktuellen Umfang vertretbar; bei zusätzlichen Modulen insbesondere verhindern, dass DesktopServices fachliche Koordination anhäuft. SourceManagerViewModel ist trotz seines Umfangs fachlich weitgehend kohärent; keine künstliche Zerlegung empfohlen.

Ein zweiter konkreter Trade-off ist WorkspacePresentationContext: ein gemeinsamer Context hält Owner, Session, Scope-Snapshot und Epochen konsistent, macht aber die Fenstergrenze zu einem Koordinationspunkt mit gezielten Modulcallbacks. Änderungen an Adoption/Widerruf müssen weiterhin Resetreihenfolge, Observerfehler und Epochengrenzen über alle betroffenen Module testen. Mehrere Contexts oder ein allgemeiner Eventbus würden diese Kohärenz-/Fehlerprobleme nicht automatisch lösen und könnten zweite Zustandsautorität schaffen.

### Reindex: bestätigte Ursache und verbleibende Commitgrenze

[Befund und Kontrollen](https://github.com/MaikHo/MaiksB-Studio/issues/34#issuecomment-7463137326): Im alten Ablauf konnte B bereits publiziert sein, während der Dispatcher-Await noch offen und A noch nicht disposed war. Ein nicht kooperativer Scan aus A konnte in dieser Lücke die FTS-Zeile von A ersetzen. Die UI-Epochen verhinderten die Projektion in B, nicht den SQLite-Schreibvorgang in A. Der ursprüngliche sporadische Fehllauf brach am fehlenden alten Treffer ab; die Assertion zum neuen Treffer lief nicht. Die gerichteten Proben belegen daher einen realen Mechanismus mit demselben Symptom, nicht die genaue Reihenfolge des alten Einzelereignisses.

[PR #62](https://github.com/MaikHo/MaiksB-Studio/pull/62), [unabhängige PR-Abnahme](https://github.com/MaikHo/MaiksB-Studio/pull/62#issuecomment-7464686288) und [ADR 0023](adr/0023-reindex-owner-retirement.md) ziehen eine engere Grenze. Der Context ruft beim erfolgreichen Handoff `Retire()` am bisherigen Ressourcenowner auf, bevor B sichtbar wird. Die Ressourcenfactory verlangt die Retirement-Fähigkeit des konkreten Adapters. Jeder Retirement-Aufruf schließt die idempotente, kurz synchronisierte Admission vor der lokalen Zustandsmarkierung, auch wenn Terminal-Dispose und Handoff überlappen. Das beseitigt die [zusätzlich gerichtete reproduzierte Zwischenlücke](https://github.com/MaikHo/MaiksB-Studio/pull/62#issuecomment-7464241778); die UI wartet weder auf einen Scanner noch auf Cancellation-Callbacks oder Drain. Die SQLite-Transaktion prüft die Admission unmittelbar vor ihrem Beginn. Der Owner stoppt und drainiert A weiterhin asynchron außerhalb des Übergangs. Core und Präsentation bleiben unabhängig von SQLite; der typisierte Ausgang `OwnerRetired` veröffentlicht keine Dokumente.

Manuell liefert eine Testbarriere den veränderten Scan ohne Dateimutation. Der getrennte Watcher-Test nutzt eine reale Änderung, keine manuelle Anforderung; die Eventzahl spielt keine Rolle. Beide warten auf den Scan und auf den vollzogenen UI-Commit von B, halten aber die Dispatcher-Fertigmeldung zurück. Die getrennten FTS-Abfragen ergeben ohne Retirement **0 alte / 1 neuer Treffer**, mit Fix **1 alter / 0 neue Treffer**, bei jeweils einer Zeile; in B erscheinen keine Daten aus A. Risikobewertung: akzeptabel für die Architektur. Eine bereits zugelassene Transaktion kann enden; es gibt keine Rollback-, Reihenfolge- oder Mehrprozesszusage. Grant-Widerruf und dessen Bereinigung bleiben absichtlich separat. Keine Sleeps oder pauschalen Wiederholungen als Ersatz für den Nachweis.

## Test- und Lieferkettennachweise

Die gültigen Projektregeln stehen in [Teststrategie](teststrategie.md): fachliche Fake-Unit-Tests ohne SQLite/GUI; SQLite-/Filesystem-Integration an echten Adaptern; Avalonia Headless für reale Bindings, Commands, Controlbäume und UI-Epochen; native GUI separat. Architektur-Gates prüfen Projekt-/Paketkanten und konkrete Portoberflächen. Tests prüfen Fehlerpfade und Schutzinvarianten. Dokumentierte rot/grün-Beispiele betreffen fehlerhafte Ownerübernahme/Observer, verspätete Picker, Marker-Rennen, Cancel während Store-Open, Search/Revoke/Reconcile-Revalidierung, XAML-Allowlist-Negativprobe und Themekontrast/Inertheit.

**Dokumentierte lokale Verifikation des identischen Trees vor Main-Integration** (docs/teststrategie.md, Renderer nach Themekorrektur; Linux x64, SDK 10.0.404; in dieser Sitzung nicht erneut ausgeführt):

- Locked Restore und aktives Avalonia-Strict-Gate bestanden; nur die bekannte MainWindow-AVLN3001 blieb sichtbar.
- Core/Architektur 96/96; Desktop Unit 48/48; Integration 46/46; Headless 40/40; komplette Solution 230/230.
- Vulnerability-Audit in fünf Projekten ohne gemeldete verwundbare Pakete; SBOM-Graph-Test 1/1. SPDX 2.3: 53 NuGet-Pakete, 5 Projekte, SHA-256 e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e, bytegleich zum versionierten Artefakt.
- GitHub PR-CI auf Commit 5461811629fd53bc751fdfdc74a6b3c540b1259d mit demselben Tree: [Run 47683420781](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47683420781), 5/5 erfolgreich. Separater Push-Lauf [47683416919](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47683416919), 5/5. Main-Commit-Push-Lauf [47683960159](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47683960159), 5/5. Für den Main-Commit wurde kein pull_request-Event gefunden.
- Keine native Produkt-GUI und keine IDE-Previewer-Session behauptet.

**Verifikation der ursprünglichen Berichtssitzung:** Remote main, Commit und Tree wurden per git ls-remote, git fetch und git show geprüft. git show bestätigte die Zeilenzahlen. Die Cloud-Shell hatte dort kein dotnet ausführbar; Locked Restore, Strict Release, .NET-Tests, Audit und SBOM wurden nicht lokal neu ausgeführt. Diese Einschränkung ist nicht als lokaler Testlauf zu lesen.

**Eigene Prüfungen nach den Korrekturen, Linux x64 / .NET SDK 10.0.404:**

| Prüfstand | Eigene Ausführung | Separat verifizierte GitHub-CI |
|---|---|---|
| PR #61, Head e8ea8054679affa176b9108a776fc0f7e77fa5d1 | 231/231 Gesamtlösung; separat 40 Headless und 46 Integration; Reaktivierung mit `Skip(1)` gezielt rot und danach grün. | [47692475378](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47692475378), 5/5, `pull_request`. |
| PR #62, Head bbba39c7581bf7a25bbbc33cc11a0d77f269dda6; identischer Quellbaum zu obigem Main-Commit | 235/235 Gesamtlösung (97 Core/Architektur und 138 Desktop); getrennt 41 Headless, 46 Integration und 51 Unit. Beide Handoff-Fälle ohne Retirement gezielt rot; die wieder eingeführte frühzeitige Retirement-Rückkehr scheiterte am gerichteten Paralleltest. Unveränderter Fix bestand die vier Zieltests erneut. | [47699197376](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47699197376), 5/5, `pull_request`. |

Auf beiden exakten Quellständen: Locked Restore mit NuGet-Audit, Strict XAML mit nur der zugelassenen MainWindow-AVLN3001, SBOM-Test 1/1 sowie bytegleiche SPDX. Maik bestätigte unabhängig die fünf CI-Jobs des früheren Main-Stands und die fünf CI-Jobs der früheren Fassung von [PR #60](https://github.com/MaikHo/MaiksB-Studio/pull/60); er hat dafür keinen eigenen .NET-Lauf angegeben. Keine nativen GUI-, IDE-Previewer-, OS-Watcher- oder OS-Shutdown-Prüfungen durch Dot. Linux-Headless mit echtem Datei-Watcher und CI-Agenten auf mehreren Betriebssystemen sind getrennte Evidenz, keine dokumentierten nativen Desktopstarts.

### Lizenz und SBOM

[DEPENDENCIES.md](../DEPENDENCIES.md) verzeichnet Versionen, deklarierte Lizenzen, direkte/transitive NuGet-Knoten und natives SQLite/Skia-/HarfBuzz-Risiko. Der Lockgraph und SPDX erfassen fünf Projekte und 53 NuGet-Pakete. Der Architektur-Slice #24 hat keine Abhängigkeit hinzugefügt; Markdig 1.6.0 war bereits vorhanden. Die dokumentierte Alternativenprüfung verwirft Markdown.Avalonia.Tight wegen zusätzlicher transitive Renderpakete/Handlerfläche und MarkView.Avalonia wegen Avalonia-12-Anforderung und erweitertem aktiven Umfang. Der Vulnerability-Audit ist kein vollständiger Binär-, Lizenzpflichten- oder Release-SBOM-Audit: DEPENDENCIES.md weist Detailprüfungen einzelner nativer RID-Binärdateien und noch nicht erzeugte Releaseartefakte ausdrücklich als offen aus.

## Ausnahmen, offene Schulden und Freigabegrenzen

| Thema | Befund / Auswirkung | Zuständigkeit |
|---|---|---|
| **#24 interne Markdown-Navigation** | Renderer zeigt Links ohne aktive Navigation. Der Darstellungsumfang ist nicht #24-Vollumfang. | Offen lassen und separat abnehmen. Keine Navigationserlaubnis oder Produktfreigabe aus diesem Bericht. |
| **#25 Branch-/Ruleset-Schutz** | #25 ist offen. Owner-Kommentar dokumentiert, dass Main-Schutz zurückgestellt wurde und Maik ihn später selbst aktiviert. PR-Regel ist dokumentiert, aber bis dahin nicht technisch erzwungen. | Nur Maik entscheidet/ändert Repository-Einstellungen. Keine Settings wurden hier verändert. |
| **#26 Dateisystem-/TOCTOU-Gate** | #26 ist offen. Scanner/Resolver nutzen No-follow, Typ-/Markergrößen- und Rootbindungen sowie bounded Scans; Prüfungen vor dem Öffnen sind keine handlebasierte Isolation gegen gleichzeitige Manipulation desselben lokalen Benutzerkontexts. | Vor produktiver Freigabe nach #26 und Release-Gate #11 prüfen; nicht als behoben ableiten. |
| **DE/EN-Statuswechsel** | #61 korrigiert gespeicherte Anzeigetexte und Reaktivierung; echte Headless-Bindings und Unit-Nachweise vorhanden. | Kein Ersatz für native Plattform-/Usabilityprüfung. |
| **Grant und FTS-Datei** | Autoritative Grants in workspace.sqlite, abgeleitete FTS-Daten in index.sqlite; Commit-/Fehlergrenzen sind getrennt. | Keine Zwei-Datei-Atomarität, fremdprozessübergreifende Konsistenz oder Rollbackzusage nach Commitstart. |
| **Dateisystem/Ressourcen** | Scanner-, Root-, Symlink-/Reparse-, Größen- und Epochengrenzen begrenzen normale lokale Abläufe. Fremdprozessänderungen nach Prüfung bleiben möglich; Netzwerk-/Wechselmedien sind nicht überall zuverlässig als lokal klassifizierbar. | Kein Sandbox-, forensisches Löschen- oder Race-Freiheitsversprechen. Restrisiken sind Eigentümerentscheidung nach #26. |
| **Watcher / Cancellation** | Watcher bleiben Hinweise. Die Owner-Admission stoppt neue Ersatz-/Rebuild-Transaktionen nach Retirement; der asynchrone Drain bleibt separat. Picker-/Scanner-Cancellation bleibt kooperativ. | Keine Rücknahme bereits zugelassener Transaktionen; native Watcher-Plattformläufe und Fremdprozessgrenzen bleiben außerhalb des Nachweises. |
| **Shutdown** | Normaler Fenster-/App-Close hat geordneten Drain mit Budget, Retry und sicherem Status. | Erzwungener OS-/Session-/Prozessabbruch, Stromverlust, blockierter Dispatcher und native OS-Schließpolitik liegen außerhalb der Garantie. Kein nativer OS-Shutdown wurde ausgeführt. |
| **XAML Previewer** | Compiler-URI-Warnung wird eng gegatet; Runtime-/Headless-Populate ist abgedeckt. | IDE-Previewer wurde in dieser Cloud nicht ausgeführt und ist kein bestätigter Design-Time-Pfad. |
| **Weitere Produktmodule** | #25 und #26 sind keine in diesem Bericht erfüllten Arbeitspakete; #24 Navigation bleibt ausstehend. | Keine Backup/Restore/Migration, MCP/RAG, Notizen oder sonstige Module beginnen, bevor gemeinsame Endabnahme und ausdrückliche Eigentümerfreigabe erfolgen. |

## Entscheidungsvorschlag für Maik und ChatGPT

1. Architekturentscheidungen und tatsächliche Modul-/Projektgrenzen gemeinsam unabhängig reviewen; besonders Owner-, Epoch-, Grant-, Revision- und Fehler-/Cancellation-Grenzen am Code und an Tests nachgehen.
2. Dieser Bericht ist ein Belegkatalog und eine Empfehlung. Er ersetzt weder Maiks Eigentümerentscheidung noch unabhängige Abnahme und stellt keine Release-, Security- oder Produktfreigabe dar.
3. Erst nach ausdrücklicher gemeinsamer Endabnahme kann Maik ausdrücklich über nächste Produktmodule entscheiden. Bis dahin bleibt die #34-Sperre aktiv.

## Stabile, klickbare Codepfade

- Composition und Fenster: [App.OnShutdownRequested / BeginControlledShutdown / CompleteControlledShutdownAsync / OnExit](../src/MaiksB.Studio/App.axaml.cs#L51), [DesktopServices.CreateProvider / ApplyWorkspaceAdoption](../src/MaiksB.Studio/DesktopServices.cs), [MainWindow.OnClosing](../src/MaiksB.Studio/MainWindow.axaml.cs#L76), [DesktopShutdownCoordinator.RequestShutdownAsync](../src/MaiksB.Studio/DesktopShutdownCoordinator.cs#L41), [WorkspaceOperationLifecycle.DeactivateAndDrainAsync / WaitForNativePickerCompletionAsync](../src/MaiksB.Studio/ViewModels/WorkspaceOperationLifecycle.cs#L98).
- Workspace-Handoff: [WorkspaceViewModel.OpenWorkspaceCoreAsync](../src/MaiksB.Studio/ViewModels/WorkspaceViewModel.cs#L147), [OpenWorkspace.PrepareAsync](../src/MaiksB.Studio.Core/Workspaces/OpenWorkspace.cs#L22), [WorkspacePresentationContext.AdoptWorkspace](../src/MaiksB.Studio/ViewModels/WorkspacePresentationContext.cs#L42), [Workspace Resources Contracts](../src/MaiksB.Studio.Core/Workspaces/WorkspaceResources.cs).
- Modul-VMs und Views: [WorkspaceViewModel](../src/MaiksB.Studio/ViewModels/WorkspaceViewModel.cs), [SourceManagerViewModel](../src/MaiksB.Studio/ViewModels/SourceManagerViewModel.cs), [SearchViewModel](../src/MaiksB.Studio/ViewModels/SearchViewModel.cs), [DocumentViewModel](../src/MaiksB.Studio/ViewModels/DocumentViewModel.cs); Views: [WorkspaceView](../src/MaiksB.Studio/Views/WorkspaceView.axaml), [SourceManagerView](../src/MaiksB.Studio/Views/SourceManagerView.axaml), [SearchView](../src/MaiksB.Studio/Views/SearchView.axaml), [DocumentView](../src/MaiksB.Studio/Views/DocumentView.axaml).
- Source-Reconciliation-Grenze: [SourceManagerViewModel.ReindexCoreAsync](../src/MaiksB.Studio/ViewModels/SourceManagerViewModel.cs#L290), [DocumentViewModel.ReconcileStaleHitAsync](../src/MaiksB.Studio/ViewModels/DocumentViewModel.cs#L213), [WorkspacePresentationContext.ReconcilerForCurrentOwner](../src/MaiksB.Studio/ViewModels/WorkspacePresentationContext.cs#L162), [MarkdownSourceReconciler.ReconcileAsync](../src/MaiksB.Studio.Infrastructure/Sources/MarkdownSourceReconciler.cs#L60), [ReconcileSource.ExecuteAsync](../src/MaiksB.Studio.Core/Sources/ReconcileSource.cs#L52).
- Suche/Treffer: [SearchDocuments.ExecuteAsync](../src/MaiksB.Studio.Core/Search/SearchDocuments.cs), [OpenSearchHit.ExecuteAsync](../src/MaiksB.Studio.Core/Search/OpenSearchHit.cs), [WorkspaceStore.SearchAsync](../src/MaiksB.Studio.Infrastructure/Persistence/WorkspaceStore.cs), [MarkdownDocumentPresenter](../src/MaiksB.Studio/Views/MarkdownDocumentPresenter.cs), [MarkdownDocumentRenderer](../src/MaiksB.Studio/Views/MarkdownDocumentRenderer.cs).
- Core-Quellenabläufe: [ImportMarkdownSource.ExecuteAsync](../src/MaiksB.Studio.Core/Sources/SourceImport.cs), [ReconcileSource.ExecuteAsync](../src/MaiksB.Studio.Core/Sources/ReconcileSource.cs), [RevokeSource.ExecuteAsync](../src/MaiksB.Studio.Core/Sources/RevokeSource.cs), [MarkdownSourceScanner](../src/MaiksB.Studio.Infrastructure/Sources/MarkdownSourceScanner.cs).
- Rollen/Tests/Lieferkette: [WorkspaceValuesStore](../src/MaiksB.Studio.Infrastructure/Persistence/Roles/WorkspaceValuesStore.cs), [DerivedIndexStore](../src/MaiksB.Studio.Infrastructure/Persistence/Roles/DerivedIndexStore.cs), [OpenWorkspaceTests](../tests/MaiksB.Studio.Core.Tests/OpenWorkspaceTests.cs), [ImportMarkdownSourceTests](../tests/MaiksB.Studio.Core.Tests/ImportMarkdownSourceTests.cs), [ReconcileSourceTests](../tests/MaiksB.Studio.Core.Tests/ReconcileSourceTests.cs), [SourceRevocationTests](../tests/MaiksB.Studio.Core.Tests/SourceRevocationTests.cs), [SearchDocumentsTests](../tests/MaiksB.Studio.Core.Tests/SearchDocumentsTests.cs), [OpenSearchHitTests](../tests/MaiksB.Studio.Core.Tests/OpenSearchHitTests.cs), [MarkdownPresentationTests](../tests/MaiksB.Studio.Tests/MarkdownPresentationTests.cs), [DEPENDENCIES.md](../DEPENDENCIES.md), [SBOM](../artifacts/maiksb-studio.spdx.json).

- Retirement-Grenze: [WorkspaceResourcesFactory und Owner](../src/MaiksB.Studio.Infrastructure/Sources/WorkspaceResourcesFactory.cs), [WorkspaceIndexWriteAdmission](../src/MaiksB.Studio.Infrastructure/Persistence/WorkspaceIndexWriteAdmission.cs), [DerivedIndexStore](../src/MaiksB.Studio.Infrastructure/Persistence/Roles/DerivedIndexStore.cs), [gerichtete Headless-Tests](../tests/MaiksB.Studio.Tests/WorkspaceWindowSmokeTests.cs), [Retirement- und Adaptertests](../tests/MaiksB.Studio.Tests/WorkspaceResourcesTests.cs).

## Versionsbezug

Revision v1.1 prüft eac9905a89bbe065ef6eaa3dfcddf733d8c6b9bc (Tree 64254c80aa6cb44ae88367c3ff2f53d1ebdcc634). Der Dateipfad bleibt für bestehende Links stabil. [Historische v1-Fassung](https://github.com/MaikHo/MaiksB-Studio/blob/727ddd777d622711ccb4a1dc999802cb5d8e4647/docs/architektur-abnahme-v1.md) auf Basis 6ee2300eaab61ba72e5897f886889367dba5ca7c. Die Berichtsdifferenz enthält keine Produktänderungen; #61 und #62 kamen separat auf main. Bei abweichendem Produktstand sind die betroffenen Nachweise neu zu prüfen.
