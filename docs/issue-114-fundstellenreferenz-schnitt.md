# Issue #114: optionale Fundstellenreferenz an einer Notiz

**Status:** technische Entscheidungsnotiz, kein implementierter Vertrag und keine Produkt- oder Releasefreigabe  
**Prüfbasis:** `main` `324580892b7f76094acb929d89800999b3abe1f4`  
**Scope:** ausschließlich die optional erfasste stabile Fundstelle einer lokalen Notiz.

## Vorhandene Verträge

`BookmarkReference` enthält Workspace-ID, Source-ID, kanonischen relativen Pfad und die exakte kleingeschriebene SHA-256-Revision. `TryCapture` nimmt die Identität nur aus dem Ergebnis eines erfolgreichen Source-Document-Opens; der Wert ist ausdrücklich keine Berechtigung. `OpenBookmark` bindet die Referenz an den angefragten Workspace und den Hostscope, liest den aktuellen Grant erneut und verwendet `BrowseSourceDocuments`. Nur bei vollständiger eindeutiger Pfadauflösung und gleicher Revision wird Dokumentinhalt zurückgegeben. Geänderte, fehlende, entzogene, fremde, mehrdeutige oder unvollständige Quellen liefern keinen Dokumentinhalt und aktualisieren die Referenz nicht.

`WorkspaceNote` hat bislang nur ID, Text, Zeitpunkte und monotone Zeilenrevision. `WorkspaceValuesStore.UpdateNoteAsync` schreibt per SQLite-Transaktion mit `WHERE note_id=$expectedId AND revision=$expectedRevision`; veraltete Bearbeitungen liefern einen Konflikt. Notizen sind autoritative Zeilen in `workspace.sqlite`, getrennt von der Index-/FTS-Rolle. Der bestehende Export liest den autoritativen Notiztext und schreibt nur diesen Text.

`workspace.sqlite` steht auf Schema 6. Die Migrationen prüfen bekannte alte Formen und rollen fehlgeschlagene Änderungen pro Datei zurück. `ValidateWorkspaceSnapshotReadOnly` und `WorkspaceRestoreProbeTests` verlangen die exakte unterstützte Workspace-Form. Snapshot kopiert nur `workspace.sqlite`; FTS-Rebuild ändert die Notizdatei nicht. Ein produktiver Restore existiert nicht.

## Empfohlene kleinste Datenform

Die optionale Referenz sollte ein Wert auf der Notiz sein, der ausschließlich aus `BookmarkReference.TryCapture` eines erfolgreich geöffneten, autorisierten Dokuments entsteht. In der SQLite-Zeile entspricht ihr Vorhandensein nullable Feldern für Workspace-ID, Source-ID, kanonischen relativen Pfad und Revision. Alle vier Felder sind gemeinsam entweder leer oder vollständig validiert. Die Workspace-ID wird mitgespeichert und beim Lesen mit der gebundenen Datenbank-ID verglichen. Keine absolute Pfade, URLs, Freigaben, Grantdaten oder FTS-Treffer übernehmen.

Das ändert die Workspace-Datenform und muss daher Schema 7 einführen. Schema 6 muss in einer Transaktion auf Schema 7 migrieren; existierende Notizen erhalten keine Referenz und behalten ID, Text, Zeitpunkte sowie Revision. Der Notiz-CAS muss Text und Referenz in derselben Zeilenrevision schützen. Ein explizites Hinzufügen/Entfernen einer Referenz erhöht die Revision. Ein Text-Edit erhält die gespeicherte Referenz unverändert. Snapshot-Validierung und die synthetische Restoreprobe müssen die neue genaue Tabellenform akzeptieren; die Probe bleibt test-only. Migrations-Commit-Verweigerung muss den unveränderten Schema-6-Stand und Wiederanlauf belegen.

Ein ausdrücklich bedienter „Fundstelle übernehmen“-Befehl darf nur die aktuell gehaltene, validierte Referenz nach einem erfolgreichen Open verwenden. Er darf sie nicht aus einer Vorschau, Notiztext, Suchindex oder Dateipfad konstruieren. Öffnen einer Notizreferenz muss denselben `OpenBookmark`-Pfad wie Lesezeichen verwenden. Bei jedem Ergebnis außer `Opened` zeigt die Anwendung einen Status ohne Dokument und lässt Referenz und Notiz unverändert. Die Notiz bleibt unabhängig lesbar; der Standardexport bleibt ihr unveränderter Text.

## Konkrete Integrationsgrenze

Am Prüfstand gibt es noch keinen produktiven Einstieg zur Notes-Ansicht. PR #134 belegt `MainWindow`, `DesktopShellViewModel`, `WorkspaceSetupViewModel` und gemeinsame Shell-/Testdateien für den Notes-Einstieg. PR #143 belegt unter anderem `DesktopServices`, `BookmarkViewModel`, `DocumentViewModel` und ihre Views für den Framework-Kandidaten. Issue #157 untersucht separat einen sporadischen Bookmark-Reopen-Headless-Befund. Ein vertrauenswürdiger Übergang von der erfolgreich geöffneten Dokumentidentität zur ausdrücklich bedienten Notes-Aktion braucht genau diese bestehende Composition-/Open-Grenze. Sie lässt sich nicht allein durch eine SQLite-Spalte oder ein zusätzliches Core-Interface herstellen. Diese Dateien wurden in diesem Schnitt deshalb nicht geändert.

Vor einem vertikalen Code-Schnitt müssen die offenen Arbeiten an dieser Composition-/Open-Grenze abgeschlossen oder ihre Heads neu auf Überschneidung geprüft werden. Danach kann ein einzelner Notes-UI-Befehl mit synthetischen positiven und negativen Fällen an den bestehenden Verträgen ergänzt werden, ohne Bookmark-, Grant-, Restore-, Export- oder Quellenpolitik zu erweitern.

## Prüfverträge für den anschließenden Code-Schnitt

- Positiv: nur Identität aus erfolgreich geöffnetem Dokument; Workspace-/Source-ID, relativer Pfad und exakte Revision bleiben gleich; Notiz bleibt nach Neustart, Snapshot und FTS-Rebuild lesbar.
- Negativ: Vorschau/fehlende Identität, falscher Workspace, Widerruf, geänderte Revision, fehlender oder mehrdeutiger Pfad, unvollständige Liste und Persistenzfehler liefern kein Dokument und ändern keine Referenz.
- CAS: zwei Sessions mit derselben Notizrevision können nicht still Referenz/Text gegenseitig überschreiben; stale Update und Delete bleiben Konflikte.
- Upgrade: v6→v7 erhält alle existierenden Daten; verweigerter Commit lässt Form und Werte auf v6; reguläres Öffnen holt die Migration nach.
- Restoreprobe: synthetisches Snapshot-Artefakt enthält dieselbe optionale Referenz; keine produktive Wiederherstellung oder Grantaktivierung.
- Oberfläche: nur der tatsächlich verwendete Notes-Einstieg; explizites Erfassen und Öffnen, sichtbare sichere Statusmeldungen, Textexport unverändert.

## Stand dieses Schritts

Diese Notiz dokumentiert die konkrete Code- und Testgrenze. Sie ändert weder Quellcode noch Daten, Grants, Schema, Restoreverhalten oder Netzwerkverhalten. Ein lokaler .NET-Test-/Buildlauf ist zusätzlich derzeit nicht möglich: im Cloud-Workspace ist `dotnet` nicht installiert; eine SDK-Installation war ausgeschlossen.
