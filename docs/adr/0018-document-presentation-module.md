# ADR 0018: Dokumentauswahl und Trefferöffnung als spezialisiertes Präsentationsmodul

**Status:** Implementiert in `feature/45-document-view`

**Datum:** 2026-12-06

## Kontext und Ziel

Nach den Schnitten aus ADR 0015–0017 enthielt das verbliebene `WorkspaceExplorerViewModel` noch Dokumentauswahl, Scan-/Previewprojektion, Stale-Reconciliation, Suchtrefferöffnung, Such-VM-Referenz und Shell-Lokalisierung. Die letzte #45-Scheibe sollte ein echtes `DocumentViewModel` mit nativer View schaffen, ohne den vorhandenen inerten Markdown-Renderer, Core-Autorisierung oder Workspace-/Operationsbesitz zu duplizieren.

## Entscheidung und Datenfluss

`DocumentViewModel` besitzt `Scan`, `LastCompleteScan`, `SelectedDocument`, Dokumentstatus, Fehlerkategorie, die Reaktion auf bestätigten Quellenverlust und den revisionsgebundenen `OpenResultCommand`. Die neue `DocumentView` bindet Dokumentliste und Auswahl, Scan-/Fehlerstatus, den bestehenden `MarkdownDocumentPresenter` und den Trefferbefehl. Sie führt weder Parser noch fachlichen Workflow aus.

`SearchViewModel` bleibt Eigentümer von Query, Ergebnisliste und ausgewähltem `SearchHit`. `DesktopServices` komponiert beide Module. Die Document-VM erhält für `CanExecute` den reaktiven SelectedHit-Wertstrom sowie einen Auswahlabgleich, nicht das Such-ViewModel. Der native `DocumentView` hat eine `StyledProperty<SearchViewModel?> Search`, die MainWindow einmalig bei der View-Komposition setzt. Avalonia-Bindings geben den Wert direkt an die eingebettete `SearchResultsView` weiter, binden den Tabtitel an `ResultsLabel` und den `CommandParameter` an `SelectedHit`. Die `ListBox` schreibt die Auswahl per TwoWay-Binding zurück an Search. Der Setter führt keine Control-Suche, manuelle Synchronisierung oder wiederholte `WhenActivated`-Registrierung aus. Es entsteht kein VM-Zyklus und kein persistenter zweiter Trefferzustand.

Der Pfad zum Öffnen bleibt:

1. Document-VM erfasst auf dem UI-Dispatcher die zusammengehörige Session-/Resource-Referenz, Workspace-Epoche, Quellenepoche und den unveränderten erlaubten Scope aus `WorkspacePresentationContext`.
2. Core `OpenSearchHit` prüft Workspace, aktiven Grant und Root vor und nach bounded Scan sowie den exakten relativen Pfad und die gespeicherte Revision. Nur der typisierte `Opened`-Ausgang enthält Scan und neutrales Dokument.
3. Die UI-Übergabe verlangt erneut aktuelle Operation, Session/Owner, sichtbare nicht widerrufene Quellprojektion, autorisierte Rootprojektion und unveränderte Suchauswahl. Erst dann werden Scan, `LastCompleteScan` und Dokument gemeinsam gesetzt. Stale-Ergebnisse nutzen den vorhandenen Reconciler des erfassten Owners und melden Refresh nur nach bestätigter Indexierung.

Import-/Reindex-Scanübergaben erreichen dieselbe `DocumentViewModel.ApplySourceScan`-Grenze über einen typisierten Composition-Callback. Workspaceübernahme und bestätigter Widerruf werden an `DesktopServices` an die betroffenen Module verteilt. Workspacewechsel versucht Reset von Dokument, Suche und Source Manager unabhängig; synchroner Beobachterfehler in einem Modul überspringt die anderen nicht, wird nach der vollständigen Übergabe wieder ausgelöst. Bestätigter Widerruf entfernt Suche und Dokumentprojektion vor dem Drain. Der gemeinsam verwendete Owner-/Source-Snapshot, `WorkspaceOperationLifecycle`, Cancellation und Generationen verbleiben einmalig in ihrem bestehenden Context/Lifecycle.

`WorkspaceViewModel` besitzt die einzelne Spracheinstellung im gemeinsamen Context und den Sprachwechsel. Die Modullabels werden aus bestehenden `resx`-Ressourcen abgeleitet. `DesktopShellViewModel` ist die Shell-Komposition: es hält Modulreferenzen und reicht die gleiche `WorkspaceOperationLifecycle`-Referenz weiter, die bereits am Workspace und den Modulen verwendet wird. Es kopiert weder Busy-Zustand noch Session oder Ressourcen. `WorkspaceViewModel` stellt für diese bestehende Komposition schmalen internen Zugriff auf genau den vorhandenen Context und Lifecycle bereit. `MainWindow` aktiviert/deaktiviert direkt diesen Lifecycle und aktiviert den im selben Context erfassten aktuellen Ressourcen-Owner; die Busy-Anzeige bindet an `DesktopShellViewModel.Operations.IsBusy`. Die Document-VM stellt keine Aktivierungs-/Deaktivierungsoperationen mehr bereit und die Shell bindet nicht über `Document.Operations`. CTS-, Cancellation-, Watcher- und Shutdownsemantik bleiben unverändert. `MainWindow` stellt Workspace-, Such-, Quellen- und Dokumentviews zusammen und registriert native Picker-Interactions. Der Shellbereich behält stets sichtbaren Suchstatus und Busy-Anzeige.

## Abwägungen

- Die frühere Explorer-VM nur umzubenennen hätte Such- und Shellzustand sowie die direkte Search-VM-Referenz erhalten. Stattdessen wurde die Dokumentverantwortung separat extrahiert und der frühere Typ entfernt.
- Ein Shell-Event-Bus oder generischer Presentation-Broker wäre für die drei bereits feststehenden Übergaben (Scan, Indexbestätigung, Workspace-/Quellenwechsel) unnötig. Die Composition Root übergibt kleine typisierte Werte/Callbacks.
- Die Fensteraktivierung über das Dokumentmodul weiterzureichen vermischt Zuständigkeiten und bindet Workspace, Suche und Quellen an die Existenz der Dokumentview. Stattdessen greift die Shell auf dieselbe bereits erzeugte Lifecycle-/Contextinstanz zu; ein zweiter Owner oder eine neue Lifecycle-Schicht entsteht nicht.
- Trefferliste und Commandparameter im View-Code manuell zu synchronisieren wurde verworfen. Das vorhandene Avalonia-Binding und eine einzelne bindbare Übergabe des Suchmoduls decken Auswahl, Sprache und Wiederanzeige ab.
- Das Suchergebnis bleibt ein `CommandParameter` und das Dokumentmodul fragt den aktuellen SelectedHit-Wert vor Commit erneut ab. Eine Kopie des Trefferdatensatzes im Shellzustand würde dessen Workspace-/Quellen-/Revisionsbindung nicht verbessern.
- Ein eigener Renderer, Markdown-/Linknavigation, neue Paketabhängigkeit oder Änderung an FTS-/Grantregeln war weder erforderlich noch im Scope. Der vorhandene native Presenter bleibt inaktiv für externe Inhalte.

## Verantwortung vor/nach diesem Schnitt

| Bereich | Vor | Nach |
|---|---|---|
| Workspace/Owner-Übergang | Workspace-VM, gemeinsamer Context | unverändert: Workspace-VM + ein Context/Resources-Owner |
| Quellen/Grantprojektion | SourceManager + geteilter unveränderlicher Context | unverändert; keine zweite Grantquelle |
| Suche | SearchViewModel, aber teilweise im Explorer geroutet | Query/Ergebnisse/Selektion ausschließlich SearchViewModel |
| Dokument/Preview | Dokumentzustand und Trefferöffnung in Explorer | Dokumentauswahl, Scan-/Previewzustand und Trefferöffnung in DocumentViewModel/DocumentView |
| Shell | Workspace-VM war Window-Datacontext/Sprach- und Suchweiterleitung | DesktopShellViewModel hält nur Modulreferenzen; MainWindow komponiert Views |
| Sprache/Operations | Gemeinsamer Context bzw. Lifecycle mit Explorer UI-Bindings | Sprache wird im Workspace-Modul bedient, Copy bleibt aus dem gemeinsamen Context; gemeinsamer OperationsLifecycle unverändert |

Damit entfallen im Übergangs-Explorer die Dokument-/Such-/Sprachverantwortungen und die gesamte Übergangsdatei mit dem bisherigen gebündelten VM ist entfernt. Die entfernte Komplexität ist keine geringere Anzahl fachlicher Guards: Core-Prüfungen, UI-Epochen-/Auswahl-/Scopeprüfung sowie gemeinsamer Lifecycle bleiben notwendig, weil diese getrennte Autoritäts- und Commitgrenzen schützen.

## #45-Abgleich und offene Kriterien

Die konkreten Präsentationsmodule (Workspace, SourceManager, Search und Document) und ihre nativen Views sind jetzt getrennt. `MainWindow` delegiert an die Composition Root und die Modulviews; es enthält keinen fachlichen Workflow. DI, ReactiveUI, vorhandene Picker-Interaction, Avalonia-Activation/Dispatcher und bestehende resx werden genutzt.

Für das gesamte #45-Gate bleiben eine unabhängige Architekturabnahme aller Module sowie der versionierte Endabnahmebericht/Issueabschluss durch den Eigentümer offen. Dies ist kein Verweis auf fehlende Implementierung dieser Dokument-Scheibe. #46 (weitere Operations-/Lifecyclegrenze), #47 (Shutdown), #48–50 und #34 werden hier nicht vorweggenommen. Native GUI-Starts sind mit Avalonia Headless nicht belegt.

## Nachweise

`DocumentModuleOpensOnlyTheSelectedRevisionThroughFakeWorkspacePorts` übt den echten Document-Command und Core `OpenSearchHit` mit Fake-Workspace-Session, kontrolliertem Scanner und temporären Verzeichnissen ohne SQLite oder Avalonia-Host aus; er prüft aktuellen Treffer, vollständigen rootgebundenen Scan, neutrales Dokument und keine Schreibaufrufe. Die bestehende read-only Import-Unit-Probe erreicht die Dokumentprojektion über SourceManager/Core-Import mit Fake-Scanner, ohne Session/Schreibseite. `DocumentViewBindsSelectionPreviewAndRevisionCheckedHitCommand` lädt die reale Document-View headless, importiert bei ausgeblendeter Dokumentview über das Quellenmodul, wählt einen Treffer in der tatsächlich eingebetteten `SearchResultsView`-ListBox, prüft den gebundenen Commandparameter und den effektiven deaktivierten Zustand ohne Auswahl. Der Test wechselt zwischen Dokument- und Suchtreffertab sowie DE/EN und prüft, dass die native Bindung aktuell bleibt. Ein vorhandener Headless-Fall bestätigt Suchoperation und Status auch bei ausgewähltem Markdown-Tab; der neue Test prüft, dass Shell und SourceManager dieselbe Lifecycle-Instanz sehen. Die bestehenden A→B-, widerruf-/drain-, Cancellation-, Late-Result-, Picker-, Fehler-/Locale-, Pending- und Sources-/Search-Bindingsregressionen bleiben unter ihren vorhandenen Tests.

## Gesamtsicht auf die vier #45-Scheiben

| Slice | Präsentationsverantwortung | Grenze / überprüfter Datenfluss |
|---|---|---|
| Suche (PR #51, ADR 0015) | `SearchViewModel` besitzt Query, Ergebnisse und Selektion | `SearchDocuments` entscheidet den autorisierten Core-Scope; Auswahl wird als einzelner Trefferwert weitergegeben |
| Workspace/Shell (PR #52, ADR 0016) | `WorkspaceViewModel` besitzt Auswahl, Rootanzeige und Prepared-Owner-Handoff | `OpenWorkspace` bereitet vor; ein Context übernimmt Session, Resources, Root, Epoche und Sources-Snapshot gemeinsam |
| Quellen (PR #53, ADR 0017) | `SourceManagerViewModel` besitzt Quellenauswahl, Import, Reindex, Widerruf, Cleanup-Retry und Status | Core Use Cases bleiben Grant-/Indexautorität; eine gemeinsame Sources-Projektion speist Anzeige und Suchscope |
| Dokument (PR #54, diese ADR) | `DocumentViewModel` besitzt Dokumentauswahl, Scan-/Previewprojektion und Trefferöffnung | `OpenSearchHit` prüft Grant/Root/Revision; UI-Commit prüft erneut Owner-, Scope-, Epoch- und Auswahlzustand |

`MainWindow` komponiert die vier nativen Views und die vorhandenen Pickeradapter. `DesktopShellViewModel` trägt nur Modulreferenzen sowie Referenzen auf den einen gemeinsamen Fenster-Lifecycle/Context für Shellbindung und Aktivierung; es forwardet keine fachlichen Properties oder Commands. `DesktopServices` verdrahtet die typisierten Übergaben an tatsächlichen Modulgrenzen. Zwischen den spezialisierten VMs gibt es keinen Rückzyklus. Die vier gelieferten Vertikalslices decken die modulare Umsetzung von #45 ab; unabhängige Reviewabnahme und Eigentümer-Endfreigabe von #45 bleiben für das separate #34-Gate offen. Dies ist kein vorgezogener Endabnahmebericht. Weitere Lifecycle-/Shutdownänderungen (#46/#47), Paketisierung (#48/#49), Vorschau-/Produktumfang (#50) und Markdown-Linknavigation (#24/#44) sind hier nicht enthalten.

| #45-Kriterium | Stand nach den vier Scheiben |
|---|---|
| Ist-/Soll-Ownership, Session/Ressourcen und gerichteter Datenfluss | ADR 0015–0018 dokumentieren Suche, Workspace-Handoff, Quellenprojektion und Dokumentöffnung. Genau ein Context besitzt Session/Resources/Epochen/Sources-Snapshot; Core/Stores besitzen Grants und Indexentscheidungen. |
| Getrennte Präsentationsmodelle und passende native Views | Such-, Workspace-, SourceManager- und Document-VM/View sind in den abhängigen PRs #51–#54 vertikal umgesetzt; MainWindow komponiert statt Feature-Properties weiterzureichen. |
| DI, ReactiveUI/Avalonia-Mechanismen, gemeinsame Zustände einmalig | `DesktopServices` komponiert bestehende Use Cases, VMs, Dispatcher und Context. MainWindow aktiviert den vorhandenen Lifecycle/Resources-Owner; native Bindings transportieren Suchregion, Auswahl und Trefferparameter. |
| Workspacewechsel, Widerruf, Cancellation, Late Results, Fehler/Locale | Bestehende Safety-/Regressionstests bleiben aktiv; Workspace-/Quellenreset versucht die betroffenen Module unabhängig von synchronen Observerfehlern und bestätigt Widerruf blendet Such-/Dokumentprojektion vor Drain aus. |
| Isolierte Unit-, Core-/Integration- und Headless-Bindingsprüfungen | Jede Präsentationsverantwortung hat Fake-/UI-freie Unit-Prüfungen; SQLite-Integration und Avalonia Headless decken echte Adapter, Bindings und modulübergreifende Übergänge ab. Native GUI bleibt separat. |
| Architekturreview und Endabnahme | Diese ADR dokumentiert Verantwortungen und Abwägungen. Unabhängige Reviewabnahme und Eigentümerfreigabe von #45/#34 bleiben offen; kein #34-Endbericht wird mit diesem PR vorweggenommen. |

Die gesamte Matrix und Resultate werden im Pull Request für den endgültigen Commit angegeben. Headless prüft Framework-Bindings und Kontrollfluss, aber weder Plattformdialogdarstellung noch einen nativen GUI-Start.
