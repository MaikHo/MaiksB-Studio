# Bedrohungsmodell

| Grenze | Risiko | Abnahme vor Freigabe |
|---|---|---|
| Ordner → Scanner | Escape über Links oder Traversal, Geheimnisse, unbeschränkte Dateien | Nur freigegebene Ordner; Ausschlüsse für .git und ausgewählte Geheimnisdateien; Testdaten mit Link, Namenspräfix, Übergröße, Abbruch und nicht erreichbarer Quelle. Ausschlussregeln sind keine Secret-zuverlässige Klassifikation. |
| Dokument → UI | HTML, Remote-Tracking, unerwünschtes Öffnen externer Ziele | Bösartiges Markdown bleibt inert; Linkaktivierung ausdrücklich; Offline-Nachweis ohne ausgehende Verbindung. |
| Workspace → Suche/MCP | Daten aus anderen Bereichen, veraltete Berechtigungen | Gleichnamige Dateien in zwei Workspaces; kein Fremdtreffer oder Snippet auch nach Widerruf, Neustart und Fehlerfall. |
| Retrieval → Provider | Prompt Injection oder Datenabfluss | Modelltext kann Berechtigungen nicht ändern. Kein Versand ohne passende Freigabe; Tests zunächst mit lokalem Stub, danach getrennte Live-Anbieterprüfung. |
| Build → Distribution | Lieferkette, Lizenzen, Plattformannahmen | Gesperrte Paketauflösung, Actions auf SHAs, minimales CI-Token, SBOM für die ausgelieferten Artefakte. Builds, Headless-Tests und native Starts getrennt protokollieren. |

Der gemeinsame Such-Use-Case schneidet den expliziten Host-Scope mit den aktiven Grants der ausgewählten Workspace-ID. Leerer Scope führt zu keinem Adapteraufruf. Core verwirft Antworten mit abweichender Workspace- oder Quellen-ID; der SQLite-Adapter prüft weiterhin vor `LIMIT` und nach der Abfrage. Die Trefferrevision bleibt bis zum Öffnen erhalten und wird dort erneut geprüft. Die zwei SQLite-Dateien bilden keine gemeinsame Transaktion; eine datenbankübergreifende Atomarität ist nicht zugesichert.

Der Markdown-Scanner akzeptiert ausschließlich `.md`, `.markdown` und `.mdown`, überspringt `.git`, ausgewählte Credential-Verzeichnisse/-Dateinamen und Reparse Points und begrenzt Tiefe, Verzeichnisse, alle inspizierten Einträge, Markdown-Dateien, Bytes je Datei und Gesamtbytes. Eine explizit ausgewählte, policy-ausgeschlossene Wurzel erhält `Excluded`, niemals `Complete`. Diese Namens-/Endungsregeln sind keine zuverlässige Geheimnis-Klassifikation. Linux x64 und macOS x64/arm64 verwenden `lstat` mit den explizit passenden ABI-Layouts und UTF-8-Marshalling; unbekannte Unix-ABIs werden fail-closed abgelehnt. Windows verwendet native .NET-Dateiattribute. Das sind Prüfungen vor dem Öffnen, keine handlebasierte Sandbox: Ein anderer lokaler Prozess kann Einträge zwischen Attributprüfung, Enumeration und Öffnen austauschen. Gleichzeitige feindliche Änderungen sind daher Einsatzgrenze; keine Isolation oder TOCTOU-Garantie wird behauptet. Native Dateisysteme unterscheiden sich und Netzwerk-/Wechselmedien sind nicht zuverlässig als lokal klassifizierbar. Bei jedem nicht vollständigen Ergebnis werden gelesene Teilresultate verworfen und keine Löschungen abgeleitet.

Avalonias nativer Ordnerdialog bietet keine CancellationToken-API. Ein Abbruch während der Dialoganzeige wird nach Schließen des nativen Dialogs berücksichtigt; die Anwendung hält den Import bis dahin als aktiv, damit kein zweiter Picker parallel startet. Das Verhalten eines nativen Dialogs beim Schließen seines Owner-Fensters ist plattformabhängig und wird nicht als universelle Garantie behauptet.

`SECURITY.md` nennt Meldeweg; Secret-freie Fixtures, keine CRA-Konformitätsbehauptung. [CRA-Originaltext](https://eur-lex.europa.eu/eli/reg/2024/2847/oj), [Avalonia Headless](https://docs.avaloniaui.net/docs/testing/setting-up-the-headless-platform).

Grenzen sind Teil der Anwendungslogik, nicht des Prompts. Näheres in den [ADRs](architektur.md). Betriebssystemseitige Isolation und forensisches Löschen werden nicht zugesichert.
