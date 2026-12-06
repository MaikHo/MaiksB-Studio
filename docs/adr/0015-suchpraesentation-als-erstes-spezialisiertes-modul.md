# ADR 0015: Suchpräsentation als erstes spezialisiertes Modul

**Status:** Vorgeschlagen für den ersten vertikalen Schnitt von #45/#46

**Datum:** 2026-12-06

## Kontext

`WorkspaceViewModel` vereinte Workspace-Auswahl, Quellen, Dokumentvorschau und Suche. Die Suche besitzt bereits den UI-unabhängigen Core-Port `SearchDocuments`; Query, Ergebnisliste und Selektion bilden daher die kleinste sinnvoll vertikal trennbare Präsentationsverantwortung. Eine bloße Dateiverschiebung würde die Abhängigkeiten nicht ändern: Such-UI darf keine zweite Session, Grantentscheidung oder Workspace-Epoche besitzen und Trefferöffnung darf keinen VM-Zyklus erzeugen.

## Entscheidung

`SearchViewModel` besitzt Query, Ergebnisse, ausgewählten Treffer, Status und `SearchCommand`. `SearchView` bindet Query und Aktion; `SearchResultsView` bindet Auswahl und Ergebnisliste. Beide sind native Avalonia-Views. Core `SearchDocuments` bleibt der fachliche Suchpfad. `WorkspaceViewModel` enthält keinen zweiten Suchzustand und erhält einen Treffer für die bestehende Öffnungsstrecke explizit als Command-Argument.

`MainWindow` komponiert Workspace- und Suchmodule. Pro Fenster werden `WorkspacePresentationContext`, `WorkspaceOperationLifecycle`, `SearchViewModel` und `WorkspaceViewModel` gemeinsam erstellt. Der Context hält genau eine zusammengehörige Session-/`IWorkspaceResources`-Owner-Referenz sowie Workspace-/Quellenepochen und eine lokale Sichtbarkeitsprojektion. Ein unveränderlicher, schreibgeschützter Quellen-Snapshot ist die gemeinsame Datenquelle der gebundenen `Sources`-Property und des Suchscope. `AdoptWorkspace` ersetzt Owner, Session, Epoch und diesen Snapshot als gesperrte Transition und liefert den verdrängten Owner zurück. Der Aufrufer markiert die Übernahme vor dem anschließenden `PropertyChanged` für die View. Wirft ein synchroner UI-Abonnent dabei, bleibt B als vollständiger Quellen-Snapshot aktiv und wird aktiviert; der `finally`-Pfad gibt den alten Owner genau einmal frei. Die bereits publizierte Owner-Transition wird nicht zurückgerollt. Import und Widerruf ersetzen denselben Snapshot und publizieren erst danach die Propertyänderung außerhalb des Gates. Autoritative Grants verbleiben in Core und den bestehenden Stores. Der Lifecycle hält Busy, Aktivierung, Cancellation und Operation-Session genau einmal für die Fensteroperationen und Suche.

Die Richtung bleibt `MainWindow → WorkspaceViewModel/SearchViewModel`; Search erhält nur den gemeinsamen Context, Lifecycle, Dispatcher und Core-Use-Case. Das Workspace-Modul hält das Suchmodul für widerrufsbedingtes Leeren, nicht umgekehrt. Capture und UI-Commit verwenden denselben Fenster-Owner und prüfen Workspace-, Ressourcen-, Quellen- und Lifecyclezustand erneut am bestehenden Dispatcherübergang. Suchstatus, erwartete/unerwartete Fehlerkategorie und Ergebniszahl werden vom Suchmodul besessen und in der immer sichtbaren Such-View angezeigt. Status wird erst nach erfolgreichem Admission der gemeinsamen Operation zurückgesetzt; verworfene parallele Befehle ändern keine vorherige Meldung. Keine globale Registrierung, kein Event-Bus und kein eigener Scheduler.

## Alternativen

- **Quellverwaltung zuerst:** verworfen, weil Import/Reindex/Widerruf mehrere bestehende Commit- und Ressourcenpfade umfassen; die bereits vorhandene Core-Suchgrenze erlaubt eine kleinere kohärente Scheibe.
- **Suchzustand im Workspace-ViewModel belassen und Controls auslagern:** verworfen, weil dies die Zuständigkeit nicht vertikal trennt.
- **VM-Zyklus für Trefferöffnung oder Such-Events:** verworfen; ein expliziter Trefferwert an der Shell-/Workspace-Grenze genügt.
- **Getrennte Busy-/Cancellation-Owner:** verworfen; Aktivierung und Cancellation bleiben einmalig fenstergebunden.

## Übergang und offene Grenzen

Dies ist die erste kleine Scheibe, keine vollständige Modularchitektur. `WorkspaceViewModel` bleibt vorübergehend Owner für Picker, Quellenaktionen, Dokumentvorschau und Workspacewechsel. Nächste getrennte Scheiben sind Workspacewechsel/-shell, danach Quellenverwaltung und Dokumentauswahl/-vorschau. Shutdown (#47) bleibt separat; Typ-/Port-Paketgrenzen (#48/#49), Vorschau (#50) und das Architektur-Gate #34 werden nicht vorweggenommen. Die Suchgrenzen ändern weder Filter vor/nach `LIMIT`, Grant-/Revisionsbindung, Quellen- oder Workspace-Epochen, Widerruf, Reaktivierung, Pending, Late-Result- und Fehlerzustände noch bestehende Commitreihenfolge. Der lokale Owner-Snapshot verspricht keine prozessübergreifende Atomarität.

## Belege

`SearchViewModelTests` prüft Erfolg, fehlenden Workspace ohne Indexzugriff, lokalisierte unerwartete Adapterfehler und einen am Fake-Dispatcher verspäteten Suchabschluss nach Workspace-/Lifecyclewechsel ohne Überschreiben. `WorkspaceViewModelUnitTests` lässt beim tatsächlichen A→B-Workspacewechsel einen synchron werfenden `Sources`-PropertyObserver einmal auslösen und prüft danach den vollständigen B-Snapshot (ohne A-ID), B als Suchscope, Aktivierung und genau einmalige Freigabe von A. Headless lädt die echte View und prüft, dass die Sources-Liste nach normalem Import den neuen Snapshot und nach Widerruf die leere Liste bindet. Die bestehende Workspace-/SQLite-/Headless-Regression bleibt für fachliche Grants, Commitgrenzen, Picker und Ressourcenowner maßgeblich. Abnahmestand und Einschränkungen werden in `docs/teststrategie.md` für den exakten Commit nachgetragen.
