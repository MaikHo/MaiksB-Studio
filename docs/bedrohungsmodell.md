# Bedrohungsmodell

| Grenze | Risiko | Abnahme vor Freigabe |
|---|---|---|
| Ordner → Scanner | Escape über Links oder Traversal, Geheimnisse, unbeschränkte Dateien | Nur freigegebene Ordner; Ausschlüsse für .git und ausgewählte Geheimnisdateien; Testdaten mit Link, Namenspräfix, Übergröße, Abbruch und nicht erreichbarer Quelle. Ausschlussregeln sind keine Secret-zuverlässige Klassifikation. |
| Dokument → UI | HTML, Remote-Tracking, unerwünschtes Öffnen externer Ziele | Bösartiges Markdown bleibt inert; Linkaktivierung ausdrücklich; Offline-Nachweis ohne ausgehende Verbindung. |
| Workspace → Suche/MCP | Daten aus anderen Bereichen, veraltete Berechtigungen | Gleichnamige Dateien in zwei Workspaces; kein Fremdtreffer oder Snippet auch nach Widerruf, Neustart und Fehlerfall. |
| Retrieval → Provider | Prompt Injection oder Datenabfluss | Modelltext kann Berechtigungen nicht ändern. Kein Versand ohne passende Freigabe; Tests zunächst mit lokalem Stub, danach getrennte Live-Anbieterprüfung. |
| Build → Distribution | Lieferkette, Lizenzen, Plattformannahmen | Gesperrte Paketauflösung, Actions auf SHAs, minimales CI-Token, SBOM für die ausgelieferten Artefakte. Builds, Headless-Tests und native Starts getrennt protokollieren. |

`SECURITY.md` nennt Meldeweg; Secret-freie Fixtures, keine CRA-Konformitätsbehauptung. [CRA-Originaltext](https://eur-lex.europa.eu/eli/reg/2024/2847/oj), [Avalonia Headless](https://docs.avaloniaui.net/docs/testing/setting-up-the-headless-platform).

Grenzen sind Teil der Anwendungslogik, nicht des Prompts. Näheres in den [ADRs](architektur.md). Betriebssystemseitige Isolation und forensisches Löschen werden nicht zugesichert.
