# Auswirkungen einer Markdown-Datei oder eines Ordners prüfen

In einer ausdrücklich schreibberechtigten Quelle die Datei öffnen und **Markdown-Entwurf öffnen → Auswirkungen prüfen…** wählen. Für eine Umbenennung oder Verschiebung den neuen relativen Markdown-Pfad innerhalb derselben Quelle eingeben. Für eine hypothetische Löschung die zweite Option auswählen. Erst **Vorschau berechnen** startet die Analyse. Schließen bricht eine laufende Prüfung ab. Es gibt keine Ausführung der vorgeschlagenen Änderung.

Die Vorschau verwendet den gespeicherten Stand. Ein Hinweis kennzeichnet ungespeicherte Änderungen im Entwurf. Links stehen mit ihrer Ursprungsdatei links vom Trennpunkt und dem aufgelösten Ziel rechts davon. Pfeile zeigen vorher und nachher, ein Strich steht für eine entfallene Datei oder ein nicht aufgelöstes Ziel. Die Anzahl der Lesezeichen betrifft den ausgewählten Pfad im aktuellen Workspace und in derselben Quelle, auch bei älteren Revisionen. Bei Kürzung werden je Kategorie höchstens 128 Treffer berücksichtigt.

## Gespeicherte Notizreferenzen

Für Datei und Ordner zählt jede verknüpfte Notiz einmal. Die Liste zeigt den gespeicherten Pfad und die Revision, wenn Workspace, Quelle, betroffener Markdown-Pfad und Textrevision mit dem Scan übereinstimmen. Fehlende oder ungeprüfte Pfade und abweichende Revisionen im betroffenen Bereich erscheinen nur als getrennte Anzahl. Die Prüfung liest ausschließlich die vier Referenzspalten der Notizen über den bestehenden Notizspeicher. Bei mehr als 128 Notizen im Workspace (auch unverknüpften), unlesbaren Daten oder fehlender Lesefunktion bleibt diese Kategorie unbekannt. Notizen und Quellscan sind getrennte Momentaufnahmen.

Lernpfade und Rechercheexperimente speichern wörtliche Zitate, Gespräche speichern Nachrichtentext. Diese Texte werden nicht als Dokumentidentitäten interpretiert.

## Grenzen der Momentaufnahme

Die Vorschau erfasst explizite unterstützte Markdown-Links im vollständigen Scan dieser Quelle. Sie ist keine Live-Überwachung. Andere Quellen, sonstige Quellenreferenzen und ungespeicherte Linkänderungen sind nicht enthalten. Bekannte Pfadkollisionen stoppen die Auswertung. Auch bei null Treffern können etwa andere Dateitypen oder Verzeichnisse im Weg sein. Native Exklusivität ist nicht nachgewiesen. Originalspeicherung bleibt gesperrt. Keine Referenz wird repariert oder umgeleitet.

Der Dialog nutzt den bestehenden Entwurfsbesitzer. Vor und nach der Auswertung prüft OpenMarkdownEditSnapshot die aktuelle Berechtigung und Dateirevision, einschließlich nativer Identität, soweit verfügbar. OpenSearchHit bindet den Scan an die geöffnete Textrevision. BookmarkOperations liefert die Workspace-Liste. Die Projektion arbeitet im Speicher ohne zweiten Index. Bei fehlender Bestätigung das Dokument neu öffnen. Es gelten [ADR 0030](adr/0030-aktive-wissenspflege.md) und das [Bedrohungsmodell](bedrohungsmodell.md). Die Abnahme von [#262](https://github.com/MaikHo/MaiksB-Studio/issues/262) bleibt offen.

## Ordner als Hypothese auswählen

**Gesamten Ordner prüfen** wählt ausdrücklich den angezeigten Elternordner der geöffneten Datei einschließlich Unterordnern. Direkt im Quellstamm fehlt diese Option. Für `notes/a.md` den vollständigen neuen Ordnerpfad wie `archiv/neu` angeben. Die Vorschau zeigt `notes/a.md → archiv/neu/a.md`. `notes2` bleibt an seinem Ort. Bei Löschung entfällt der Zielpfad. Die Liste zeigt auch Markdown-Dateien ohne Links und für Lesezeichen jeweils den ursprünglichen Pfad und die gespeicherte Revision. Eingehende Links sind die Rückverweise der betroffenen Ziele.

Der Vergleich berücksichtigt Groß- und Kleinschreibung ordinal. Mehrdeutige Schreibweisen von Verzeichnissen, bekannte Kollisionen auch ohne Beachtung der Großschreibung, geschützte Pfade und Ziele im eigenen Teilbaum verhindern die Vorschau. Nicht-Markdown-Einträge, leere Verzeichnisse, Symlinks und Reparse Points sind nicht vollständig erfasst. Die Analyse kann weder die tatsächliche Ordnerzugehörigkeit noch den Umfang einer realen Löschung bestätigen.

## English quick guide

Open **Preview impact…** in the Markdown draft and explicitly select **Preview entire folder** to include the displayed parent and its descendants. The source root is unavailable. For a rename or move, enter the full new source-relative folder path. For deletion, choose **Deletion**. **Calculate preview** shows hypothetical path changes, incoming and outgoing links, original bookmark revisions and current note references. Notes must match the workspace, source, affected Markdown path and scanned revision. Unverified bindings are counted separately. With more than 128 workspace notes or unavailable data, note coverage is unknown. No files or references change. Unsaved edits, other sources and other stored reference types are excluded. Results are limited to 128 items per category. Non-Markdown entries, empty folders, symlinks and reparse points may be missing. This snapshot cannot prove native containment or exclusive access.
