# ADR 0017: Quellenverwaltung als spezialisiertes Präsentationsmodul

**Status:** Implementiert in `feature/45-source-manager`

**Datum:** 2026-12-06

## Kontext

Nach den Such- und Workspace-Schnitten lagen Import, manuelles Reindexieren, Widerruf, wiederholbare Indexbereinigung und Quellenstatus noch im `WorkspaceExplorerViewModel`. Core besitzt bereits die fachlichen Use Cases `ImportMarkdownSource`, `ReconcileSource` und `RevokeSource`. Ein neues UI-Modul soll diese Grenze präsentieren, nicht Grant-, Scan- oder Indexentscheidungen duplizieren.

## Entscheidung

`SourceManagerViewModel` besitzt Auswahl und Darstellung der freigegebenen Quellen sowie Import, Reindex, Widerruf, Cleanup-Retry und deren sicheren, lokalisierten Status. `SourceManagerView` bindet diese Zustände und ReactiveUI-Commands nativ an Avalonia. Zum damaligen Quellen-PR verblieb die Dokumentauswahl, Vorschau und revision-gebundene Trefferöffnung im Übergangs-`WorkspaceExplorerViewModel`; `SearchViewModel` blieb Eigentümer von Query, Treffern und Selektion. Die anschließende Dokumentextraktion und der Abschluss dieses Übergangs sind in [ADR 0018](adr/0018-document-presentation-module.md) festgehalten.

Die Quelle der sichtbaren Grantprojektion ist weiterhin genau ein unveränderlicher Snapshot in `WorkspacePresentationContext`. Das Quellenmodul liest diesen Snapshot und veröffentlicht nach Änderungen dessen neue Referenz. Es hält keine autoritative Grantkopie. `WorkspaceOperationLifecycle` bleibt der einzelne Fensterowner für Busy, Cancellation und Aktivierung. SourcesViewModel besitzt weder Workspace-Session noch Ressourcen-Owner und führt keine Dateisystem-/SQLite-Orchestrierung aus.

Import ruft Core `ImportMarkdownSource` auf. Nur ein noch aktueller Workspace-/Operationstoken und eine gültige Workspace-Epoche erlauben die explizite Übergabe des Ergebnisses an die Dokumentpräsentation. Der Übergang ist eine beim Fensteraufbau gebundene `Action<SourceScanPresentation>`. Widerruf ruft Core `RevokeSource` auf; erst die bestätigte Revocation blendet den Grant aus, entzieht den Quellen-Scope, und übergibt die Source-ID an die Dokumentkomponente, um deren Quellinhalt zu invalidieren. Index- und Scopeentscheidungen bleiben in Core/Stores.

Beim Workspace-Handoff werden die beiden workspacegebundenen Präsentationscallbacks unabhängig ausgeführt: ein synchroner Beobachterfehler im Dokument-/Suchmodul überspringt den Quellenreset nicht und umgekehrt. Benachrichtigungen innerhalb des Quellenmoduls versuchen danach noch die `Sources`-Bindingaktualisierung; ein einzelner Beobachterfehler bleibt sichtbar und wird nach diesen Publikationen erneut geworfen. Beim bestätigten Widerruf werden Such-/Dokumentinhalte vor optionalem Quellenstatus invalidiert, noch bevor der Core-Use-Case den Owner drainiert. So kann ein Statusbeobachterfehler die inaktive Quelle nicht während des Drains weiter in der UI zeigen.

Die vorhandene stale-hit-Reconciliation kann einen bestätigten neuen Indexstand an das Quellenmodul zurückmelden; die Composition Root bindet dafür einen schmalen Ergebniscallback. Er überträgt nur `SourceIndexedPresentation`, keine VM-Referenz. Damit bleibt fachlicher Besitz beim Quellenmodul, ohne einen direkten ViewModel-Kreis zu erzeugen. Beide Callbacks sind synchron und verwenden die bereits geltenden Epochen-/Dispatcherprüfungen.

## Verworfen

- Die vorhandene Explorer-VM nur umzubenennen: sie würde Dokumentöffnung und Quellenadministration weiterhin gemeinsam besitzen.
- Eine gebündelte `IWorkspacePresentation`-Schnittstelle oder einen Event-Bus einzuführen: die zwei konkreten Übergaben haben getrennte Richtungen und kleine, typisierte Nutzdaten; ein weiteres Routing wäre kein eigener Use Case.
- Eine zweite `ObservableCollection<SourceGrant>` zu halten: das würde Snapshot und Suche auseinanderlaufen lassen.
- Dokumentvorschau/Navigation zugleich umzubauen: dies vergrößert die Fehlerfläche und bindet keine notwendige Quellegrenze für diesen Schnitt. Der Dokument-Schnitt bleibt ausdrücklich offen.

## Nachweise und Grenzen

`WorkspaceViewModelUnitTests` prüft den Quellencommand mit Fake-Session und Fake-Resources ohne SQLite oder GUI. `WorkspaceWindowSmokeTests` prüft die reale Source-View, Binding-Command-Referenzen, `CanExecute`, Import, Quellenselektion sowie DE/EN-Beschriftungen in Avalonia Headless. `ThrowingErrorStatusObserverCannotRetainPreviousWorkspaceProjection` setzt eine A-Quelle tatsächlich als Auswahl, prüft B im gebundenen Quellenlist-Control und kontrolliert den Gegenfall eines werfenden Quellenstatusbeobachters sowie Pickerabbruch/-retry. `ThrowingSourceStatusObserverCannotRetainRevokedDocumentOrSearchResults` beobachtet unmittelbar vor dem Drain, dass bestätigter Widerruf Suche und Dokumentvorschau bereits ungültig gemacht hat. Die bestehenden Workspace-Wechsel-, Observerfehler-, Picker-Stale-, Busy-, Widerruf-, Suchscope- und Dokumentregressionen bleiben in denselben Testgruppen.

Zum Stand des Quellen-PR blieben Dokumentauswahl, Preview und Trefferöffnung als offene Folgescheibe bestehen; sie wurden danach mit [ADR 0018](adr/0018-document-presentation-module.md) abgeschlossen. Der Workspace-Owner und Operation-Lifecycle waren nicht Teil dieser Quellenextraktion. Headless belegt Bindings und Kontrollfluss, nicht native Dialogdarstellung auf Desktopbetriebssystemen.
