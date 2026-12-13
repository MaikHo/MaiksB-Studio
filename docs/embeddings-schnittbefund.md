# Issue #117: Befund zum kleinsten testbaren Embedding-Schnitt

**Stand:** 13.12.2026, geprüft auf `main` bei `3877bb1` (enthält #114).

## Befund

Der bestehende lokale Modellvertrag `ITextModelProvider` bietet Verbindungsprüfung, Modellliste und Textstreaming. Er besitzt weder eine Embedding-Operation noch einen Vertrag für Vektordimensionen. Die registrierten Ollama- und LM-Studio-Adapter implementieren diesen Textvertrag. Der vorhandene Desktop-Aufrufer sendet nach expliziter Auswahl ausschließlich den fest eingebauten synthetischen Textprompt aus #116; er übergibt keine Dokumente.

Der bestehende Quellenpfad liefert vollständige, begrenzte Markdown-Scans für `ReconcileSource` und aktualisiert den abgeleiteten FTS-Index. Es gibt keinen Aufrufer, der Embeddings erzeugt oder konsumiert, keinen Embedding-Speicher und keine Modell-/Quellrevision, anhand derer ein Embedding-Ergebnis als aktuell oder widerrufen erkannt werden könnte. Die vorhandene Workspace-/Quellenfreigabe, Epoche und Cancellation sind sinnvolle Autoritätsgrenzen, aber ihre Verwendung durch einen neuen Vektorpfad wäre noch nicht implementiert oder geprüft.

Damit fehlt dem vorgeschlagenen ersten Slice ein realer, produktiver Aufrufer. Eine nur synthetische Probe mit fest eingebettetem Ergebnis würde Chunking und Metadaten zeigen, aber weder die lokale Modellgrenze noch Rebuild/Widerruf gegen einen tatsächlich genutzten Ergebnisbestand belegen. Eine neue Embedding-API oder Speicherung ohne .NET-Kompilierung und Tests durch ihren Aufrufer wäre hier ein unbestätigtes Produktgerüst.

## Abgrenzung des nächsten sinnvollen Schritts

Der aktuelle Stand trägt deshalb noch keine Embedding-Implementierung. Ein späterer Schnitt kann erneut klein gewählt werden, sobald ein konkret aufrufbarer lokaler Embedding-Adapter und dessen Modellkennung feststehen. Dann sollte ein UI-unabhängiger Use Case synthetische, explizit an Workspace und Source gebundene Eingaben verarbeiten und über den realen Aufruf getestet werden. Die Prüfung muss mindestens deterministische Segmentierung, Modell-/Versionskennung, Dimensionen und Quellrevision, Mengen-/Größenlimits, Cancellation sowie Verwerfen veralteter Ergebnisse nach Workspace-/Quellenwiderruf und Modellwechsel abdecken.

Ergebnisse gehören in einen rekonstruierbaren abgeleiteten Speicher, getrennt von autoritativen Nutzerdaten. Der bestehende FTS-Pfad bleibt dabei unverändert. Keine realen Benutzerdokumente, Cloud-/Netzwerkroute, neuen Pakete, Datenbankschema- oder UI-Änderungen sind Bestandteil dieses Befunds.

## Geprüfte Quellen

- [`ITextModelProvider`](../src/MaiksB.Studio.Core/Models/ITextModelProvider.cs): ausschließlich Chat-Textstream-Vertrag.
- [`DesktopServices`](../src/MaiksB.Studio/DesktopServices.cs) und lokale Provideradapter: Registrierung der Textprovider.
- [Architekturfreigabe](architektur-freigabe.md): bestätigt Schichtgrenzen und verlangt konkrete Use Cases statt vorsorglicher Schnittstellen.
- [Bedrohungsmodell](bedrohungsmodell.md): dokumentiert den synthetischen Prompt-/Datenfluss von #116 sowie die bestehenden Workspace-/Quellen-Widerrufsgrenzen.
- [Roadmap](roadmap.md): ordnet #117 vor semantischer Suche #118 ein; die Issue-Kriterien bleiben maßgeblich.
