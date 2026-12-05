# Teststrategie

- **Unit:** Pfad- und Eingabevalidierung, Workspace-Auswahl, ViewModel-Zustände, DE/EN und Abbruch.
- **Integration:** reale SQLite-Dateien, Neustart, Zugriffskonkurrenz, FTS5, zwei getrennte Workspace-Ablagen, unerreichbare Quellen, unvollständiger Scan, widerrufene Lesefreigabe. Synthetische Fixtures; öffentliche Test-Repos nur bewusst und optional.
- **UI:** Avalonia Headless für Bindings und Interaktion. Native Desktop-Starts und visuelle Bedienung separat pro Plattform mit Befund dokumentieren.
- **Provider/MCP:** lokale Stubs für Verträge und Fehler; Live-Integrationen separat und ohne Modellkosten. MCP-Berechtigungen positiv und negativ testen. Keine Private-Daten-Fixtures.
- **CI:** Standardrunner, minimale Rechte, gepinnte Actions, Locked Restore. Build, Headless-Tests und native Runs getrennt berichten; Distribution inkl. Paket-/Lizenzprüfung und SBOM.

Aktuell gibt es noch keine Anwendungstests. Für dieses Fundament werden lediglich Dateien, interne Links und der GitHub-Diff überprüft.
