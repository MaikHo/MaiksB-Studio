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

## Desktop Composition Root und Fensterinstanzen

`DesktopServices.CreateProvider` ist der Composition Root des Desktop-Hosts. Er registriert den zustandslosen `MarkdownSourceScanner`, den zustandslosen Such-Use-Case `SearchDocuments` und `IWorkspaceStoreFactory` jeweils als Singleton. `WorkspaceViewModel` und `MainWindow` sind transient: jede aufgelöste Fensterinstanz erhält ein eigenes Präsentationsmodell mit eigener Operations-, Abbruch- und Watcher-Lebensdauer. `App` besitzt den Root-Provider und entsorgt ihn beim Desktop-Exit; dadurch endet die Lebensdauer der gemeinsam genutzten Services mit der Anwendung. `MainWindow` besitzt die Verbindung zum Fenster-ViewModel: beim Schließen werden aktive Operationen deaktiviert/abgebrochen und die quellgebundenen Reconciler zur Freigabe angewiesen. Avalonias `Closed`-Ereignis ist synchron; der vorhandene Handler startet deshalb die asynchrone Watcherfreigabe ohne sie abzuwarten. Der WorkspaceStore öffnet kurzlebige SQLite-Verbindungen je Operation und hält keine offene Datenbankverbindung.

Das Fenster hat nur einen öffentlichen Konstruktor mit explizitem `WorkspaceViewModel`; das ViewModel hat nur einen öffentlichen Konstruktor mit Scanner, Such-Use-Case und Workspace-Factory. Beide Auflösungen geschehen über den nativen Microsoft-DI-Provider. `AvaloniaXamlLoader.Load(this)` lädt in diesem Konstruktor die bereits von DI erstellte Fensterinstanz. Der anschließende explizite `ViewModel`- und `DataContext`-Wert ist dieselbe VM-Referenz. `x:DataType` in `MainWindow.axaml` typisiert kompilierte Bindings und ist keine Erzeugungsanweisung. Der Headless-Test löst den realen Provider auf, prüft Konstruktorgrenzen, Referenzidentität und ausgeführte Bindings mit Avalonia 11.3.9 / ReactiveUI 20.1.1.

Der native Ordnerdialog bleibt ein fenstergebundener `IMarkdownFolderPicker`-Adapter, weil Avalonia dessen Owner-Fenster benötigt. Die produktive Konstruktion erzeugt diesen schmalen Adapter erst nach dem Laden des Fensters. Ein interner Konstruktor lässt Headless-Tests einen kontrollierten Picker über genau diese bestehende Testgrenze injizieren; es gibt keinen globalen Locator oder einen alternativen Produktionspfad. Tests, die nur ViewModel-Verhalten prüfen, verwenden eine dedizierte Fixture mit sichtbarer Konstruktion aller Abhängigkeiten.

Parameterlose View-/ViewModel-Konstruktoren für IDE-Preview wurden nicht beibehalten: im Projekt wurde kein konkreter Preview-Bedarf festgestellt, und ein produktiver Default würde die Composition Root umgehen. `x:DataType` löst diesen Preview-Bedarf nicht. Die Previewer-Unterstützung ist daher nicht zugesichert; falls ein konkreter Bedarf entsteht, muss eine isolierte Design-Time-Lösung ohne produktiven Infrastruktur-Fallback separat begründet werden.

Eine mögliche Alternative wäre eine eigene Fenster-Factory oder ein UI-unabhängiger Anwendungsgraph. Beides wäre für den einzelnen Avalonia-Desktop-Host eine unnötige Parallelabstraktion: der bestehende Microsoft-DI-Provider kann das Fenster direkt auflösen und native Avalonia-Funktionen bleiben im View. Die Workspace-Abläufe und das ViewModel behalten derzeit noch fachliche Typkopplungen an `WorkspaceStore`, Scanner und Scanner-Ergebnisse. Deren Trennung gehört in #22/#23 und ist nicht Teil dieses Composition-Root-Schnitts.
