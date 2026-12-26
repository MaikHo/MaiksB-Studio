# Produktvision

B-Studio ist eine lokale Wissenswerkbank, keine App zur Synchronisierung und kein Chat mit angehängtem Explorer. Schon heute kannst du einen Workspace erstellen, einen lokalen Markdown-Ordner lesend einbinden, nach Text suchen und das gefundene Dokument aus seiner Quelle öffnen. Dafür brauchst du weder ein Konto noch ein LLM oder Netzwerk. Die Oberfläche gibt es auf Deutsch und Englisch. Linux und macOS haben Vorrang, Windows wird mitgeprüft. Zur Produktvision gehören Source Manager, Knowledge Explorer, Knowledge Search, Knowledge Chat, Knowledge Intelligence, Learning Studio, Research Lab, Notes & Bookmarks und ein optionaler MCP-Server.

## Ausbau, ohne Cloud-Pflicht

- **Source Manager / Explorer:** eigene lokale Ordner, auch lokal geklonte private Repositories; keine Git- oder Konto-Integration. Markdown, interne Links, Navigation/Metadaten und später weitere Dokumentformate. Vorhandener Stand: lesende Quellen. Geplante aktive Pflege nur in ausdrücklich schreibberechtigten Quellen.
- **Markdown-Wissenspflege (teilweise umgesetzt):** Der echte Quelltexteditor mit sichtbaren Markdown-Zeichen, Quelltext/Vorschau/Split View, Syntax-Highlighting, Zeilennummern, Undo/Redo und Suchen/Ersetzen ist als Entwurfseditor integriert. Der Quelltext ist allein autoritativ; die Vorschau ist abgeleitet und inert. Read-only bleibt Standard. Direkter Original-Save bleibt ohne nachgewiesene sichere Exklusivität gesperrt; eine neue Kopie außerhalb Workspace und Quellen ist auf geeigneten Linux-/macOS-Volumes möglich, unter Windows nicht. Vollständiges sicheres Speichern, Dokumentverwaltung und deren Reconciliation/Index-Lifecycle bleiben Ausbauziele. Keine Git-Verwaltung oder automatischen Modell-/MCP-Schreibrechte. [Auftrag #258](https://github.com/MaikHo/MaiksB-Studio/issues/258), [Entwurfs-ADR 0030](adr/0030-aktive-wissenspflege.md), [Teilabnahme und offene Grenzen](issue-264-active-knowledge-acceptance.md).
- **Search / Chat:** FTS vor optionalen lokalen Embeddings, semantischer und hybrider Suche. Spätere lokale oder ausdrücklich konfigurierte Cloud-Modelle; nachprüfbare Fundstellen, Streaming und Abbruch.
- **Knowledge Intelligence:** Backlinks und Quellenherkunft zuerst; später Graph, Aktualität, Duplikate, Lücken und Widerspruchskandidaten. Explizite Links, Ähnlichkeit, KI-Vermutung und überprüfte Erkenntnis trennen.
- **Learning Studio:** manuelle und optional KI-gestützte Lernpfade, Übungen, Karteikarten, Fortschritt, Wiederholungen und Quellen. Nicht auf Programmierung beschränkt.
- **Research Lab:** manuelle Experimente ohne LLM, reproduzierbarer Aufbau, Versionen, Rohdaten und Messgrößen. Beispiel/Simulation/Messung unterscheiden, Export Markdown/JSON/CSV.
- **Notes & Bookmarks:** separate Benutzerdaten, stabile Fundstellen, Markdown-Export.
- **MCP:** optionaler lesender lokaler Host, explizite Quellenfreigaben, dieselbe Engine. Kein externer Listener in der ersten Stufe.

UI: System-, Hell- und Dunkelthema, Tastaturnavigation, HiDPI, lokalisierte Fehler, Abbruch, Einrichtungsdialog und zugängliche Navigation. Einzelne Features werden erst nach Akzeptanztests als verfügbar dokumentiert.
