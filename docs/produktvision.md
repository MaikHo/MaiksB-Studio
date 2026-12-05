# Produktvision

Eine lokale Wissenswerkbank, keine Synchro-App und kein Chat mit angehängtem Explorer. Der erste nutzbare Schnitt: einen Workspace erstellen, einen lokalen Markdown-Ordner lesend einbinden, ein Dokument durchsuchen und am ursprünglichen Fundort öffnen. Das funktioniert ohne Konto, LLM und Netzwerk. UI auf Deutsch und Englisch; Linux und macOS zuerst, Windows mitprüfen. Die vollständige Vision bleibt bestehen: Source Manager, Knowledge Explorer, Knowledge Search, Knowledge Chat, Knowledge Intelligence, Learning Studio, Research Lab, Notes & Bookmarks und optionaler MCP-Server.

## Ausbau, ohne Cloud-Pflicht

- **Source Manager / Explorer:** eigene lokale Ordner, auch lokal geklonte private Repositories; keine Git- oder Konto-Integration. Markdown, interne Links, Navigation/Metadaten und später weitere Dokumentformate.
- **Search / Chat:** FTS vor optionalen lokalen Embeddings, semantischer und hybrider Suche. Spätere lokale oder ausdrücklich konfigurierte Cloud-Modelle; nachprüfbare Fundstellen, Streaming und Abbruch.
- **Knowledge Intelligence:** Backlinks und Quellenherkunft zuerst; später Graph, Aktualität, Duplikate, Lücken und Widerspruchskandidaten. Explizite Links, Ähnlichkeit, KI-Vermutung und überprüfte Erkenntnis trennen.
- **Learning Studio:** manuelle und optional KI-gestützte Lernpfade, Übungen, Karteikarten, Fortschritt, Wiederholungen und Quellen. Nicht auf Programmierung beschränkt.
- **Research Lab:** manuelle Experimente ohne LLM, reproduzierbarer Aufbau, Versionen, Rohdaten und Messgrößen. Beispiel/Simulation/Messung unterscheiden, Export Markdown/JSON/CSV.
- **Notes & Bookmarks:** separate Benutzerdaten, stabile Fundstellen, Markdown-Export.
- **MCP:** optionaler lesender lokaler Host, explizite Quellenfreigaben, dieselbe Engine. Kein externer Listener in der ersten Stufe.

UI: System-, Hell- und Dunkelthema, Tastaturnavigation, HiDPI, lokalisierte Fehler, Abbruch, Einrichtungsdialog und zugängliche Navigation. Einzelne Features werden erst nach Akzeptanztests als verfügbar dokumentiert.
