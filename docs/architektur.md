# Architektur

Entschiedene Ausgangsarchitektur. Umsetzung und noch offene Plattformnachweise stehen in den folgenden Dokumenten.

Der lokale SQLite-Persistenzadapter ist in [Lokale Workspace-Persistenz](persistenz.md) beschrieben.

Die Projektgrenzen und der erste getestete, UI-unabhängige Such-Use-Case stehen in [ADR 0006](adr/0006.md). UI und Composition Root liegen im Desktop; Core enthält Verträge und Werte; Infrastructure enthält SQLite sowie Dateisystemscanner und Watcheradapter. Die Workspace-Such-/Widerrufskoordination verbleibt für diesen ersten Schnitt im bestehenden ViewModel.

Der explizite Markdown-Quellenimport liegt in `Sources/MarkdownSourceScanner`. Die Avalonia-Ordnerauswahl übergibt genau einen Pfad an diese testbare Scan-API. Ergebniszustand verbleibt im zugehörigen Workspace-ViewModel; es gibt keinen globalen Quellen-Fallback. Nur ein vollständiger Scan ist für spätere Reconciliation zum Ableiten entfernter Dateien geeignet.

Markdown wird mit Markdig 1.6.0 und deaktiviertem HTML in AST geparst und als native Avalonia-Textcontrols angezeigt. Die erste Darstellung unterstützt Überschriften, Absätze, Listen und Codeblöcke; nicht unterstützte Blocktypen werden ausgelassen. Links, Bilder, HTML und Mermaid bleiben inert. FTS5 liegt in `index.sqlite`; Quellenfreigaben sind autoritativ in `workspace.sqlite`. Der Dateiwatcher löst ausschließlich denselben begrenzten Vollabgleich aus; Fehler und unvollständige Scans schreiben keinen neuen Indexstand.

- [ADR 0001: Ein modularer Monolith mit zwei Hosts](adr/0001.md)
- [ADR 0002: Workspace-Grenzen und getrennte Datenlebenszyklen](adr/0002.md)
- [ADR 0003: Quellen sind read-only, der Watcher ist ein Hinweis](adr/0003.md)
- [ADR 0004: Volltext vor semantischer Suche](adr/0004.md)
- [ADR 0005: Freigabe liegt im Host, nicht im Modell](adr/0005.md)
- [ADR 0006: Drei Produktionsprojekte und ein überprüfbares Such-Gate](adr/0006.md)

Entscheidungen werden versioniert revidiert. Ungeprüfte Plattform- und Paketannahmen bleiben als solche kenntlich.
