# Issue #114: optionale Fundstellenreferenz an einer Notiz

**Status:** implementierter Schnitt im Draft-PR; keine Releasefreigabe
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

## Datenform des Schnitts

Die optionale Referenz sollte ein Wert auf der Notiz sein, der ausschließlich aus `BookmarkReference.TryCapture` eines erfolgreich geöffneten, autorisierten Dokuments entsteht. In der SQLite-Zeile entspricht ihr Vorhandensein nullable Feldern für Workspace-ID, Source-ID, kanonischen relativen Pfad und Revision. Alle vier Felder sind gemeinsam entweder leer oder vollständig validiert. Die Workspace-ID wird mitgespeichert und beim Lesen mit der gebundenen Datenbank-ID verglichen. Keine absoluten Pfade, URLs, Grants oder FTS-Treffer übernehmen.

Die Workspace-Datenform verwendet Schema 7. Schema 6 wird in einer Transaktion migriert; existierende Notizen erhalten keine Referenz und behalten ID, Text, Zeitpunkte sowie Revision. Der Notiz-CAS schützt Text und Referenz in derselben Zeilenrevision. Ein ausdrücklich bedientes Hinzufügen/Entfernen einer Referenz erhöht die Revision. Ein Text-Edit erhält die gespeicherte Referenz unverändert. Snapshot-Validierung und die synthetische Restoreprobe akzeptieren die neue genaue Tabellenform; die Probe bleibt test-only. Der Migrationstest belegt Commit-Rollback und Wiederanlauf.

Der Notes-Befehl „Fundstelle erfassen/entfernen“ verwendet nur die aktuell gehaltene, validierte Referenz nach einem erfolgreichen Open. Er konstruiert sie nicht aus Vorschau, Notiztext, Suchindex oder Dateipfad. Öffnen einer Notizreferenz verwendet denselben `OpenBookmark`-Pfad wie Lesezeichen. Bei jedem Ergebnis außer `Opened` zeigt die Notes-Ansicht einen sicheren Status ohne Dokument und lässt die gespeicherte Referenz unverändert. Die Notiz bleibt unabhängig lesbar; der Standardexport bleibt ihr unveränderter Text.

## Prüfverträge für den Code-Schnitt

- **Positiv:** nur Identität aus erfolgreich geöffnetem Dokument; Workspace-/Source-ID, relativer Pfad und exakte Revision bleiben gleich; Notiz bleibt nach Neustart, Snapshot und FTS-Rebuild lesbar. Eine unvollständige Liste mit genau einem passenden Kandidaten darf nach aktueller Grant-/Scopeprüfung zum gezielten Open fortfahren.
- **Negativ:** Vorschau/fehlende Identität, falscher Workspace, Widerruf, geänderte Revision, fehlender oder mehrdeutiger Pfad und Persistenzfehler liefern kein Dokument und ändern keine Referenz. Ein fehlender Treffer ist bei unvollständiger Liste `Unavailable`, nicht `Missing`; ein exakter Kandidat darf gemäß bestehendem Vertrag trotzdem geöffnet werden.
- **CAS:** zwei Sessions mit derselben Notizrevision können nicht still Referenz/Text gegenseitig überschreiben; stale Update und Delete bleiben Konflikte.
- **Upgrade:** v6→v7 erhält alle existierenden Daten; verweigerter Commit lässt Form und Werte auf v6; reguläres Öffnen holt die Migration nach.
- **Snapshot/Restoreprobe:** Snapshot und die getrennte synthetische Restoreprobe erhalten dieselbe optionale Referenz; keine produktive Wiederherstellung oder Grantaktivierung.
- **Oberfläche:** bestehender Notes-Einstieg; explizites Erfassen und Öffnen, sichtbare sichere Statusmeldungen, Text-Export unverändert.

## Stand dieses Schritts

Der Schnitt ist auf dem bestehenden Draft umgesetzt. `WorkspaceNote` hält eine optionale `BookmarkReference`; explizites Binden/Entfernen verwendet die Note-CAS-Revision. `WorkspaceValuesStore` vergleicht aktive Workspace-Grant und CAS in derselben SQLite-Transaktion; die Zeile speichert die vier Referenzwerte zusammen. Textänderungen behalten die Referenz. Lesen, aktuelle Workspace-ID und Snapshotvalidierung weisen partielle, fehlerhafte und fremd gebundene Referenzen zurück. Der existierende Notes-Panel-Einstieg verwendet `BookmarkViewModel` und dessen `OpenBookmark`-Use-Case; ein Fehlschlag liefert kein Dokument und löscht bei gleicher sichtbarer Quelle den bisherigen Dokumentinhalt. Die Markdown-Notiz bleibt unverändert reiner Text. MainWindow und DesktopShellViewModel wurden nicht geändert.

Schema 6→7 ist per validiertem Rollenvertrag und transaktionalem Tabellenumbau umgesetzt; alte Notizen behalten ID, Text, Zeitpunkte und Revision, alle Referenzfelder beginnen NULL. Snapshot- und synthetische Restoreprobe prüfen Referenzform, bewahren den Wert und aktivieren keinen alten Grant. Die neuen synthetischen Proben umfassen zwei konkurrierende Notizsnapshots, falschen Workspace, widerrufenen Grant, partielle Snapshotform, echtes Notes-Panel-Binden/Öffnen und Wiederöffnung nach Widerruf.

Prüfungen in der isolierten Arbeitskopie auf Basis des PR-Heads `1d0af57ede170e013b14821ee2bd691bbfe6130f`, mit .NET SDK 10.0.404, bestehendem NuGet-Cache und normalem Dateisystem:

- `dotnet restore MaiksB.Studio.sln --locked-mode` — erfolgreich.
- `dotnet build MaiksB.Studio.sln -c Release --no-restore` — erfolgreich; bestehende Avalonia-Warnung AVLN3001 zur Runtime-Ladebarkeit von MainWindow blieb bestehen.
- Selektive Release-Tests für WorkspaceMigration, WorkspaceNoteReference, WorkspaceNote, WorkspaceNoteMarkdownExport, WorkspaceStore/OpenBookmark, WorkspaceSnapshot, WorkspaceRestoreProbe, NotesPresentation, NotesDesktopEntry und NotesSourceReference — 63/63 bestanden.
- `dotnet test tests/MaiksB.Studio.Core.Tests/MaiksB.Studio.Core.Tests.csproj -c Release --no-restore` — 120/120 bestanden.

Nicht geprüft wurden native Desktopoberfläche/Barrierefreiheit und die vollständige plattformübergreifende CI-Matrix. Die Testprobe für Restore bleibt ein synthetisches Testfixture, kein Produkt-Restore. Standard-Markdown-Export wurde in der vorhandenen Notes-Testgruppe mitgeprüft.
