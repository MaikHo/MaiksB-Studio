# Issue #114: optionale Fundstellenreferenz an einer Notiz

**Status:** technische Entscheidungsnotiz, kein implementierter Vertrag und keine Releasefreigabe
**Prüfbasis:** `main` `324580892b7f76094acb929d89800999b3abe1f4`  
**Scope:** ausschließlich die optional erfasste stabile Fundstelle einer lokalen Notiz.

## Vorhandene Verträge

`BookmarkReference` enthält Workspace-ID, Source-ID, kanonischen relativen Pfad und die exakte kleingeschriebene SHA-256-Revision. `TryCapture` nimmt die Identität nur aus dem Ergebnis eines erfolgreichen Source-Document-Opens; der Wert ist ausdrücklich keine Berechtigung.

`OpenBookmark` bindet die Referenz an den angefragten Workspace und Hostscope und liest den aktuellen Grant erneut. Es listet über `BrowseSourceDocuments`. Bei vollständiger oder unvollständiger Liste wird ein exakt passender einzelner Pfad gezielt geöffnet; ein autorisiertes Öffnen mit passender Workspace-/Source-/Pfad- und Inhaltsrevision liefert `Opened` samt Dokument. Ein fehlender Pfad ist nur nach vollständiger Liste `Missing`; bei unvollständiger Liste ist er `Unavailable`. Mehrere Treffer sind `Ambiguous`. Widerruf, fehlende Autorisierung, abweichende Revision oder sonstiger Fehler liefern kein Dokument. Der Use Case aktualisiert die Referenz in keinem dieser Fälle.

`WorkspaceNote` hat bislang nur ID, Text, Zeitpunkte und monotone Zeilenrevision. `WorkspaceValuesStore.UpdateNoteAsync` schreibt per SQLite-Transaktion mit `WHERE note_id=$expectedId AND revision=$expectedRevision`; veraltete Bearbeitungen liefern einen Konflikt. Notizen sind autoritative Zeilen in `workspace.sqlite`, getrennt von der Index-/FTS-Rolle. Der bestehende Export liest den autoritativen Notiztext und schreibt nur diesen Text.

`workspace.sqlite` steht auf Schema 6. Die Migrationen prüfen bekannte alte Formen und rollen fehlgeschlagene Änderungen pro Datei zurück. `ValidateWorkspaceSnapshotReadOnly` und `WorkspaceRestoreProbeTests` verlangen die exakte unterstützte Workspace-Form. Snapshot kopiert nur `workspace.sqlite`; FTS-Rebuild ändert die Notizdatei nicht. Ein produktiver Restore existiert nicht.

## Vorhandener Notes-Einstieg und Integrationspfad

Der Notes-Einstieg ist bereits produktiv komponiert. `MainWindow.axaml` bindet `NotesToggle` an `ToggleNotesPanelCommand` und zeigt `NotesPanel` mit `NotesView`; `MainWindow.axaml.cs` bindet das übergebene Notes-ViewModel an die View. `DesktopServices.CreateProvider` baut Search, Document und Bookmark zuerst, übergibt `BookmarkViewModel.SetCurrentDocument` an den Browse-Pfad und erzeugt danach das Notes-ViewModel. `NotesDesktopEntryHeadlessTests.ProductionWindowOpensTheNotesPanelFromTheMainView` prüft den sichtbaren Einstieg; weitere Headless-Prüfungen belegen Workspacewechsel und Edit-/Exportverhalten. Es braucht keinen zweiten Notes-Einstieg und keine Änderung an `MainWindow`/`DesktopShellViewModel` für die Fundstellenaktion.

Die bereits geöffnete Identität wird nur nach erfolgreichem Öffnen an `BookmarkViewModel.SetCurrentDocument` übergeben: Der Suchtrefferpfad tut dies über `DocumentViewModel.SetExplicitlyOpenedDocument`; der Browse-Pfad über den an `SourceBrowserViewModel` übergebenen Callback. `BookmarkViewModel` validiert mit `BookmarkReference.TryCapture`, aktueller Workspace-ID und aktivem Hostscope. Derzeit hält es diese geprüfte Referenz privat in `_currentReference`; `NotesViewModel` erhält weder sie noch `OpenBookmark` oder einen Presenter. `DesktopServices` ist die bestehende Composition-Grenze, an der diese Werte an eine ausdrückliche Notes-Aktion gebunden werden können. Dafür muss der Notes-Shell-/Togglepfad nicht neu gebaut werden.

PR #134 berührt Shell-Dateien, die für diesen Schnitt nicht nötig sind; der vorhandene Notes-Einstieg bleibt unberührt. PR #143 ist ein separater Avalonia-Upgrade-Kandidat; seine Änderungen werden nicht in diesen Branch übernommen und sind keine Produktvoraussetzung. Issue #157 ist ein separater sporadischer Headless-Befund zur Wiederöffnung eines Such-Lesezeichens, keine generelle Sperre des bestehenden Use Cases. Diese Arbeiten werden hier nicht verändert.

## Empfohlene kleinste Datenform

Die optionale Referenz sollte ein Wert auf der Notiz sein, der ausschließlich aus `BookmarkReference.TryCapture` eines erfolgreich geöffneten, autorisierten Dokuments entsteht. In der SQLite-Zeile entspricht ihr Vorhandensein nullable Feldern für Workspace-ID, Source-ID, kanonischen relativen Pfad und Revision. Alle vier Felder sind gemeinsam entweder leer oder vollständig validiert. Die Workspace-ID wird mitgespeichert und beim Lesen mit der gebundenen Datenbank-ID verglichen. Keine absoluten Pfade, URLs, Grants oder FTS-Treffer übernehmen.

Das ändert die Workspace-Datenform und muss daher Schema 7 einführen. Schema 6 muss in einer Transaktion auf Schema 7 migrieren; existierende Notizen erhalten keine Referenz und behalten ID, Text, Zeitpunkte sowie Revision. Der Notiz-CAS muss Text und Referenz in derselben Zeilenrevision schützen. Ein ausdrücklich bedientes Hinzufügen/Entfernen einer Referenz erhöht die Revision. Ein Text-Edit erhält die gespeicherte Referenz unverändert. Snapshot-Validierung und die synthetische Restoreprobe müssen die neue genaue Tabellenform akzeptieren; die Probe bleibt test-only. Migrations-Commit-Verweigerung muss den unveränderten Schema-6-Stand und Wiederanlauf belegen.

Ein ausdrücklich bedienter „Fundstelle übernehmen“-Befehl darf nur die aktuell gehaltene, validierte Referenz nach einem erfolgreichen Open verwenden. Er darf sie nicht aus einer Vorschau, Notiztext, Suchindex oder Dateipfad konstruieren. Öffnen einer Notizreferenz muss denselben `OpenBookmark`-Pfad wie Lesezeichen verwenden. Bei jedem Ergebnis außer `Opened` zeigt die Notes-Ansicht einen Status ohne Dokument und lässt Referenz und Notiz unverändert. Die Notiz bleibt unabhängig lesbar; der Standardexport bleibt ihr unveränderter Text.

## Prüfverträge für den Code-Schnitt

- **Positiv:** nur Identität aus erfolgreich geöffnetem Dokument; Workspace-/Source-ID, relativer Pfad und exakte Revision bleiben gleich; Notiz bleibt nach Neustart, Snapshot und FTS-Rebuild lesbar. Eine unvollständige Liste mit genau einem passenden Kandidaten darf nach aktueller Grant-/Scopeprüfung zum gezielten Open fortfahren.
- **Negativ:** Vorschau/fehlende Identität, falscher Workspace, Widerruf, geänderte Revision, fehlender oder mehrdeutiger Pfad und Persistenzfehler liefern kein Dokument und ändern keine Referenz. Ein fehlender Treffer ist bei unvollständiger Liste `Unavailable`, nicht `Missing`; ein exakter Kandidat darf gemäß bestehendem Vertrag trotzdem geöffnet werden.
- **CAS:** zwei Sessions mit derselben Notizrevision können nicht still Referenz/Text gegenseitig überschreiben; stale Update und Delete bleiben Konflikte.
- **Upgrade:** v6→v7 erhält alle existierenden Daten; verweigerter Commit lässt Form und Werte auf v6; reguläres Öffnen holt die Migration nach.
- **Snapshot/Restoreprobe:** Snapshot und die getrennte synthetische Restoreprobe erhalten dieselbe optionale Referenz; keine produktive Wiederherstellung oder Grantaktivierung.
- **Oberfläche:** bestehender Notes-Einstieg; explizites Erfassen und Öffnen, sichtbare sichere Statusmeldungen, Text-Export unverändert.

## Stand dieses Schritts

Der integrierte Notes-Einstieg und die bestehende Öffnungsidentität sind vorhanden; ein sicherer vertikaler Schnitt ist architektonisch möglich, ohne `MainWindow`/`DesktopShellViewModel` oder einen zweiten Einstieg zu ändern. Es bleiben echte Daten-/Vertragsänderungen: `WorkspaceNote`/`NoteOperations` und Notiz-Store, Schema-6→7-Migration, exakte Workspace-Validierung für Snapshot/Restoreprobe, eine explizite Notes-Aktion samt Reuse von `OpenBookmark` und die passenden Headless-/Integrationsproben.

Die kleinste betroffene Quelldateigruppe dafür ist `src/MaiksB.Studio.Core/Notes/WorkspaceNote.cs`, `NoteOperations.cs`, `IWorkspaceNoteStore.cs`; `src/MaiksB.Studio.Infrastructure/Persistence/WorkspaceDatabaseFiles.cs`, `WorkspaceStore.cs`, `Roles/WorkspaceValuesStore.cs`; sowie `src/MaiksB.Studio/DesktopServices.cs`, `ViewModels/BookmarkViewModel.cs`, `ViewModels/NotesViewModel.cs`, `Localization/NotesCopy.cs` und `Views/NotesView.axaml`. `MainWindow.axaml`, `MainWindow.axaml.cs` und `ViewModels/DesktopShellViewModel.cs` brauchen keine Änderung. Der Upgrade-/Datenbeleg gehört in `tests/MaiksB.Studio.Tests/WorkspaceMigrationTests.cs`, `WorkspaceNoteTests.cs`, `WorkspaceStoreTests.cs`, `WorkspaceSnapshotTests.cs`, `WorkspaceRestoreProbeTests.cs` und `NotesDesktopEntryHeadlessTests.cs`.

Auf diesem Cloud-Workspace ist `dotnet` nicht installiert. Speicherplatz und Inodes sind ausreichend, aber ohne SDK kann die angeforderte SQLite-/UI-Änderung nicht über den tatsächlichen Headless-/Test-Einstieg verifiziert werden. Eine Installation war ausgeschlossen. Daher wurden in diesem Schritt keine Produktdateien geändert.

Kleinste anschließende Testfolge: `NotesDesktopEntryHeadlessTests` für Erfassen/Öffnen und Workspacebindung; `WorkspaceStoreTests` für SQLite-Readback/CAS sowie Bookmark-Reopen-Fälle (falscher Workspace, Widerruf, geänderte Revision, fehlender/mehrdeutiger Pfad, unvollständige Liste mit und ohne exakten Kandidaten); `WorkspaceMigrationTests` für v6→v7 Erfolg, Commit-Rollback und Wiederanlauf; `WorkspaceSnapshotTests` und die getrennte `WorkspaceRestoreProbeTests` für Schema-/Referenz-Erhalt ohne produktiven Restore; bestehender `WorkspaceNoteTests` für Neustart-/FTS-Rebuild-Erhalt und Defaulttext-Export. Diese Prüfungen wurden nicht ausgeführt.
