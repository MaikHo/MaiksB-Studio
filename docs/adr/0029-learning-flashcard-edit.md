# ADR 0029: Karteikartentext bearbeiten

**Status:** umgesetzt als unabhängiger Produktschnitt zu #123.

## Entscheidung

Eine gespeicherte Karte wird über ihren Workspace, ihre Lektion, ihre stabile ID und den erwarteten Front-/Back-Snapshot bearbeitet. Beide Texte werden gemeinsam validiert und in einer SQLite-Transaktion aktualisiert. Der gespeicherte JSON-Datensatz bleibt die Quelle; nur `Front` und `Back` werden ersetzt. ID, Lektion, Erstellungszeit und sonstige gespeicherte Felder bleiben erhalten.

Ungültige Unicode-Surrogatfolgen, leere Seiten und Texte über 4000 UTF-16-Codeeinheiten werden abgewiesen. Ein abweichender Snapshot ergibt `Stale`; fehlende oder falsch gebundene Ziele liefern getrennte Resultate. Beschädigtes oder mehrdeutiges JSON wird nicht repariert oder überschrieben. Gleicher Inhalt mit anderer ID ist ein unabhängiger Datensatz.

## Abwägung und Grenze

Der Compare-and-update-Snapshot entspricht dem bestehenden Übungsbearbeitungsvertrag und benötigt keine Schemaänderung. Er erkennt direkte Änderungen seit dem Snapshot, aber keine ABA-Sequenz (A→B→A); dafür wäre eine persistente monotone Revision nötig, die außerhalb dieses Schnitts liegt. Die Änderung führt keine Migration, Abhängigkeit oder neue Persistenzarchitektur ein.

Core definiert Vertrag und Textregeln; Infrastructure bindet WorkspaceStore an die vorhandene SQLite-Wertetabelle. Headless-Präsentation ist nicht Teil dieses Schnitts. Tests prüfen Roundtrip, Identität/Metadaten, Neben-Datensätze, Fehlerfälle und Abbruch.

## Prüfgrenze

Der vorhandene Headless-Fehler `LearningExercisesPanelHeadlessTests.MissingExerciseCapabilityDisablesOnlyExerciseActions` aus dem benachbarten #223-Arbeitsstand ist unabhängig: dokumentiert sind 189/190 im CI-Lauf, mit `PlatformNotSupportedException` in `Dispatcher.PushFrame`/`HeadlessUnitTestSession.DispatchCore`. Dieser Schnitt führt keinen Headless-Lauf aus und ändert weder Test noch Gate. Lokale UI- oder native UI-Abnahme wird nicht behauptet.
