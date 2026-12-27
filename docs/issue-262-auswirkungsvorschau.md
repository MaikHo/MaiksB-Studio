# Auswirkungen einer einzelnen Markdown-Datei prüfen

In einer ausdrücklich schreibberechtigten Quelle die Datei öffnen und **Markdown-Entwurf öffnen → Auswirkungen prüfen…** wählen. Für eine Umbenennung oder Verschiebung den neuen relativen Markdown-Pfad innerhalb derselben Quelle eingeben. Für eine hypothetische Löschung die zweite Option auswählen. Erst **Vorschau berechnen** startet die Analyse. Schließen bricht eine laufende Prüfung ab. Es gibt keine Ausführung der vorgeschlagenen Änderung.

Die Vorschau verwendet den gespeicherten Stand. Ein Hinweis kennzeichnet ungespeicherte Änderungen im Entwurf. Links stehen mit ihrer Ursprungsdatei links vom Trennpunkt und dem aufgelösten Ziel rechts davon. Pfeile zeigen vorher und nachher, ein Strich steht für eine entfallene Datei oder ein nicht aufgelöstes Ziel. Die Anzahl der Lesezeichen betrifft den ausgewählten Pfad im aktuellen Workspace und in derselben Quelle, auch bei älteren Revisionen. Bei Kürzung werden je Kategorie höchstens 128 Treffer berücksichtigt.

## Grenzen der Momentaufnahme

Die Vorschau erfasst explizite unterstützte Markdown-Links im vollständigen Scan dieser Quelle. Sie ist keine Live-Überwachung. Andere Quellen, sonstige Quellenreferenzen und ungespeicherte Linkänderungen sind nicht enthalten. Bekannte Pfadkollisionen stoppen die Auswertung. Auch bei null Treffern können etwa andere Dateitypen oder Verzeichnisse im Weg sein. Native Exklusivität ist nicht nachgewiesen. Originalspeicherung bleibt gesperrt. Keine Referenz wird repariert oder umgeleitet.

Der Dialog nutzt den bestehenden Entwurfsbesitzer. Vor und nach der Auswertung prüft OpenMarkdownEditSnapshot die aktuelle Berechtigung und Dateirevision, einschließlich nativer Identität, soweit verfügbar. OpenSearchHit bindet den Scan an die geöffnete Textrevision. BookmarkOperations liefert die Workspace-Liste. Die Projektion arbeitet im Speicher ohne zweiten Index. Bei fehlender Bestätigung das Dokument neu öffnen. Es gelten [ADR 0030](adr/0030-aktive-wissenspflege.md) und das [Bedrohungsmodell](bedrohungsmodell.md). Die Abnahme von [#262](https://github.com/MaikHo/MaiksB-Studio/issues/262) bleibt offen.
