# #142 – Diagrammprüfung und ergänzte Flussdarstellungen

**Stand:** 25.12.2026, geprüfter Produktcode `baebc69b61b6976a89429034a1088950609ef5a3` (Main-CI [51761403064](https://github.com/MaikHo/MaiksB-Studio/actions/runs/51761403064), 5/5). Ausschließlich Dokumentation; kein Renderer, keine Abhängigkeit und keine Produktionsfunktion verändert.

## Auswahl und Abgrenzung

| Fundstelle | Entscheidung | Fachliche Grundlage |
| --- | --- | --- |
| [README](../README.md) | Kein zusätzliches Übersichtsdiagramm. Der Einstieg besitzt bereits das Banner und verlinkt Architektur/Persistenz. | Ein weiterer Überblick würde hier die Navigation und Erklärungen duplizieren. Veraltete Statusbegriffe und den Weg zur nativen Learning-Studio-Abnahme korrigiert: #123 sowie #117/#118 technisch geschlossen; #11 bleibt offen, #119 ist ein integrierter Teilschnitt mit ausstehender Realmodellprüfung. |
| [Architektur](architektur.md#ein-gespeichertes-lesezeichen-erneut-öffnen) | Bestehende drei statische Ablaufskizzen für Lesezeichen beibehalten. | [#154](https://github.com/MaikHo/MaiksB-Studio/pull/154) beschreibt einen eigenen Wiederöffnungsweg, nicht den Notiz- oder Suchpfad. |
| [Architektur – Reindex](architektur.md#reindexierung-entscheidungspfad-für-scan-commit-und-ui) | Neue Entscheidungsgrafik mit explizitem Fehlerzweig und Revalidierung nach Indexcommit; Textalternative daneben. | [ReconcileSource](../src/MaiksB.Studio.Core/Sources/ReconcileSource.cs), [WorkspaceStore](../src/MaiksB.Studio.Infrastructure/Persistence/WorkspaceStore.cs), [DerivedIndexStore](../src/MaiksB.Studio.Infrastructure/Persistence/Roles/DerivedIndexStore.cs). |
| [Persistenz](persistenz.md#zwei-datenrollen-zwei-lebenszyklen) | Neue Rollen-/Lebenszyklusgrafik: autoritative Daten, abgeleiteter Index mit separat aufgebautem Embedding-Cache, Backup und isolierter Restore. | [WorkspaceStore](../src/MaiksB.Studio.Infrastructure/Persistence/WorkspaceStore.cs), [Cache](issue-117-embedding-cache.md), [Restore](persistenz.md#issue-7-isolierter-restore-im-anwendungskern). |
| [Architekturabnahme v1](architektur-abnahme-v1.md), [Offline-Explorer-Abnahme](abnahme-offline-explorer-v1.md), [ADR 0006](adr/0006.md), [ADR 0023](adr/0023-reindex-owner-retirement.md) | Vorhandene fünf Mermaid-Blöcke als versionsbezogene historische Darstellungen beibehalten. Keine neue Gesamtarchitektur als aktuelle Vollständigkeitsbehauptung. | [#243](https://github.com/MaikHo/MaiksB-Studio/pull/243), frühere kontrollierte Parser-/Renderprüfung. |
| [Native Bediencheckliste](offline-explorer-manuelle-abnahme.md), [Bedrohungsmodell](bedrohungsmodell.md), [Release-Gate #11](https://github.com/MaikHo/MaiksB-Studio/issues/11) | Klar formulierte Prüfhandlungen, Grenzfälle und Abnahmekriterien statt zusätzlicher Grafiken. | Keine Grafik ersetzt eine konkrete native Bedienhandlung oder Sicherheitsabnahme. |

## Statische, wartbare Dateien

Die zwei neuen Grafiken sind PNGs mit UTF-8-Graphviz-Quellen; sie benötigen im Markdown-Renderer weder Mermaid noch JavaScript. Die bewusst hell hinterlegte Bildfläche gewährleistet auch im dunklen Umfeld sichtbare Texte. Die vollständigen Textalternativen stehen unmittelbar im Markdown.

Mit Graphviz 2.42.4, DejaVu Sans und 192 dpi aus dem Repository-Stamm generiert:

```sh
dot -Gdpi=192 -Tpng docs/diagrams/persistenz-rollen.dot -o docs/diagrams/persistenz-rollen.png
dot -Gdpi=192 -Tpng docs/diagrams/quellenabgleich.dot -o docs/diagrams/quellenabgleich.png
```

Graphviz ist nur zum erneuten Erzeugen der Quelldiagramme nötig, keine neue Anwendungs-/CI-Abhängigkeit.

## Prüfnachweis und offene Zielansichten

- Die vier dokumentierten Markdown-Dateien mit fünf Mermaid-Blöcken sind vom geprüften #243-Head `76364922cc98fa72eaca5a4395d67cbae281a561` bis zum Produkt-Main `baebc69b` blob-identisch; die Blöcke ebenfalls bytegleich. Die früheren **5/5 Parser- und 20/20 lokalen Chromium-Renderfälle mit Mermaid 12.4.1** bleiben historische Nachweise am identischen Text, keine neu ausgeführten Tests und keine aktuelle GitHub-Preview-Abnahme.
- Die zwei neuen PNG-Dateien wurden mit Graphviz erzeugt, mit Pillow 13.0.0 tatsächlich geöffnet und validiert. Acht lokale Bilddarstellungen der exakt ausgelieferten Grafik geprüft: beide PNGs auf hell/dunkel hinterlegten Ansichten mit 390 bzw. 1363 Pixeln Breite und 24 Pixel Rand. Alle Beschriftungen, Pfeile und Verzweigungen lesbar, nichts abgeschnitten. Bei 390 Pixeln verbleiben 342 Pixel Bildbreite. Breites Layout beschränkt die Grafik auf ihre intrinsische Breite bzw. 980 Pixel.
- Die Zielansicht für die neuen PNGs ist die öffentliche Repository-Dokumentation. Die aktuelle echte GitHub-Ansicht (inklusive vorhandener Mermaid-Blöcke) ist noch **nicht** erneut visuell geprüft. Keine vermeintliche Browser-/Hosting-Abnahme aus lokalen Bildprüfungen ableiten. Kein separates B-Studio-Pages-Angebot in diesem Auftrag zugesagt.
- B-Studio selbst lädt keine Bilder und führt weder JavaScript noch Mermaid aus. Dort sind die benachbarten Textalternativen maßgeblich; kein neuer lokaler Viewer-/Native-Test durchgeführt. Die #24-Grenze bleibt unverändert. Kein Release.
