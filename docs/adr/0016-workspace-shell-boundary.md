# ADR 0016: Workspace-Auswahl als Shell-Modul

**Status:** Vorgeschlagener nächster vertikaler Schnitt für #45

**Datum:** 2026-12-06

## Kontext

Nach dem Suchschnitt #51 besaß `WorkspaceExplorerViewModel` weiterhin Workspace-Auswahl und den gesamten Prepare-/Owner-Handoff zusammen mit Quellen-, Dokument- und Importzustand. Die Oberfläche war weiterhin ein einzelnes `MainWindow`-Binding. Die lokale fachliche Öffnung existiert bereits als Core-Use-Case `OpenWorkspace`; `WorkspaceOpenPreparation` hält Session und passive Ressourcen bis zur expliziten Übergabe an den Host.

## Entscheidung

`WorkspaceViewModel` besitzt die workspacebezogene Präsentation: aktiven Root/Anzeigenamen aus dem gemeinsamen Owner-Kontext, `OpenWorkspaceCommand`, Picker-Interaction, sichere lokalisierte Fehlermeldung und Generationsprüfung für konkurrierende Öffnungen. Es orchestriert unverändert Core `OpenWorkspace.PrepareAsync` und übergibt die vorbereiteten Ressourcen auf dem bestehenden UI-Dispatcher an `WorkspacePresentationContext.AdoptWorkspace`. Der Context bleibt genau einmaliger Besitzer von Session, Ressourcen, Root, Workspace-/Quellenepoche und der gemeinsamen unveränderlichen Sources-Projektion.

Die Übernahme findet unter der lokalen Öffnungssperre statt; danach läuft UI-Publikation ohne diese Sperre. `MainWindow` komponiert die `WorkspaceView` und den bestehenden `WorkspaceExplorerViewModel` mit der Workspace-VM. Eine bei der Komposition gebundene, enge `Action<WorkspaceOpenPresentation>`-Übergabe lässt den noch nicht extrahierten Quellen-/Dokumentbereich seinen workspacegebundenen Scan, Auswahl-, Widerruf- und Suchzustand zurücksetzen. Es entsteht kein Rückverweis vom Workspace-Modul auf das Übergangsmodul und kein VM-Zyklus. Die Ressourcen werden nach der UI-Übergabe aktiviert; der verdrängte Owner wird anschließend genau einmal asynchron freigegeben. Bei einem synchron werfenden UI-Beobachter bleibt die bereits übernommene Session aktiv; ein Rollback persistent vorbereiteter Schritte oder des Ownerwechsels wird nicht zugesichert.

`MainWindow.axaml` bleibt hier der Shell-/View-Composition-Root. Ein zusätzliches Shell-ViewModel würde in diesem Schnitt nur dieselben Moduleigenschaften durchreichen; es würde keine eigenen shellweiten Zustände oder Use Cases besitzen. Microsoft DI baut pro Fenster einen Context, einen Operationslifecycle und die drei Präsentationsmodelle. Die vorhandene `WorkspaceOperationLifecycle` bleibt die einmalige Aktivierungs-, Busy- und Cancellation-Grenze. `SearchViewModel` bleibt unabhängig; Workspaceöffnung übergibt ihm keinen Suchworkflow.

## Datenfluss und Zuständigkeit

`MainWindow` komponiert `WorkspaceViewModel`, `SearchViewModel` und `WorkspaceExplorerViewModel`. Die Workspace-VM ruft `OpenWorkspace` auf, der Composition Root stellt die Application-/Infrastructure-Adapter bereit, und `WorkspacePresentationContext` publiziert den Ownerzustand. Danach ruft die am Root gebundene enge Übergabe den workspacegebundenen Reset des Übergangsmoduls auf. `WorkspaceView` bindet nur Root-Anzeige, lokalisierte Workspace-Labels, Status und `OpenWorkspaceCommand`.

Der Quellen-/Dokumentbereich bleibt ausdrücklich Übergangscode und wird hier nicht als neuer `SourceManagerViewModel` behauptet. Die Quellenliste und Suche lesen weiterhin denselben Owner-Snapshot. Autoritative Grants, Prepare-/Commit-Reihenfolge, Watcheraktivierung, Indexfilter, UI-Epochen, Cancellation und Ablehnung verspäteter Ergebnisse bleiben unverändert.

## Alternativen

- **Das bestehende `WorkspaceViewModel` nur als Workspace-Modul umbenennen:** abgelehnt; dies würde Quellen- und Dokumentworkflows weiterhin unter dem Workspace-Owner lassen.
- **Ein neues Shell-ViewModel mit vollständiger Property-/Methodenweiterleitung:** abgelehnt; dafür gibt es in dieser Scheibe keinen eigenen Shellzustand.
- **Event-Bus, statische Locator oder zweiter Session-/Lifecycle-Owner:** abgelehnt; die bereits vorhandene per-Fenster-Komposition und Contextgrenze genügen.
- **Source-/Dokumentmodul zugleich vollständig extrahieren:** auf späteren eigenen Slices belassen; die aktuelle Änderung isoliert zuerst die Workspace-Übernahme, ohne Quellen- oder Dokumentlogik neu zu implementieren.

## Tests und Grenzen

`WorkspaceViewModelUnitTests.WorkspaceModuleOwnsExplicitSelectionAndPublishesPreparedOwner` verwendet Fake-Session und Ressourcen ohne SQLite/GUI und prüft aktiven Root, Anzeigenamen und den resultierenden Suchscope. `WorkspaceObserverFailureAfterOwnerTransitionStillDisposesSupersededOwner` prüft den realen A→B-Übergang, sichtbaren Source-Snapshot, Aktivierung und genau einmalige Freigabe beim geworfenen PropertyObserver. Avalonia Headless prüft das Workspace-View-Binding und den echten Picker-/Commandpfad samt Wechsel.

Diese Scheibe extrahiert noch kein eigenes SourceManager- oder DocumentViewModel. `WorkspaceExplorerViewModel` bleibt ein offenes Übergangsmodul für Import, Reindex, Widerruf, Suchzusammensetzung und Dokumentvorschau. Shutdown (#47), weitere Module und das Endgate #34 bleiben offen.
