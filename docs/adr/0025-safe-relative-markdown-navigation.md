# ADR 0025: Sichere relative Markdown-Navigation

- Status: vorgeschlagen für unabhängige Abnahme
- Datum: 2026-12-07
- Scope: Issue #24, relative interne Links und Zurück im vorhandenen BrowseSourceDocuments-Pfad

## Entscheidung

Die vorhandene Markdig-Pipeline rendert weiterhin inert und behält Tabellen, Listen, Inlineformatierung und Code. Ein Link wird nur dann als Button dargestellt, wenn `BrowseSourceDocuments.ResolveRelativeTarget` seinen einfachen relativen Zieltext vom Verzeichnis des ausdrücklich geöffneten Ursprungskandidaten zu genau einem Kandidaten aus der aktuellen begrenzten Liste auflöst. Die Core-Funktion normalisiert `.` und `..` deterministisch, verwirft Wurzelüberschreitung, absolute Pfade, Separatorvarianten, Prozentkodierung, URI-Schemata, Query und Fragment und gibt nur die bereits gelistete Kandidatenreferenz zurück. Sie öffnet keine Datei. Mehrdeutige doppelte Kandidatenpfade ergeben keinen Link.

`PresentedDocumentLinkContext` ist eine unveränderliche Kandidatenmomentaufnahme mit Source-ID, Workspace-/Source-Epoche, Ursprungspfad und eigener monotoner Darstellungsgeneration. Sie wird nur nach einem erfolgreichen expliziten Browse-Open veröffentlicht. Der Presenter erhält diesen Kontext zusammen mit dem Dokument; Markdig erzeugt einen `MarkdownLinkProposal`, der die Kontextidentität und konkrete Kandidatenreferenz trägt. Bei Aktivierung prüft die Browser-VM die Kontextidentität, aktuelle Workspace-/Source-Epochen, ausgewählte Quelle, aktuellen Ursprungspfad und Kandidatenmitgliedschaft erneut, bevor sie denselben `BrowseSourceDocuments.OpenAsync`-Pfad nutzt. Kontextwechsel, neue Listen, manuelle/unscoped Vorschau, Suchtreffer, Widerruf, Workspace-Adoption und Deaktivierung invalidieren ihn. Ein altes Proposal bleibt daher auch bei gleichem Namen oder A→B→A inaktiv.

Zurück speichert eine begrenzte Referenz aus Source-ID, Epochen und relativem Kandidatenpfad. Es löst sie nur in der aktuellen Kandidatenliste erneut auf und öffnet den Kandidaten über Core, das Grant und Listenmitgliedschaft erneut prüft. Es wird keine Datei über einen freien Pfad geöffnet. Core und Presenter führen keine URI- oder OS-Aktion aus; Fragmente und Querystrings bleiben sichtbar nicht navigierbarer Text. Die Darstellung selbst verleiht keine Berechtigung.

## Betriebsweg

Nach einem Neustart ist kein Index oder Importlauf nötig: Workspace öffnen, eine weiterhin aktiv freigegebene Quelle auswählen, die begrenzte Dokumentliste abwarten und einen Kandidaten ausdrücklich öffnen. Relative Links und Zurück funktionieren nur innerhalb dieser aktuellen Quellenfreigabe und nur zu Kandidaten dieser Liste. Ohne Workspacefreigabe bleibt eine importierte Scanvorschau reine inert dargestellte Vorschau.

## Grenzen und Tests

Die Grant-/Kandidatenprüfung liegt an der bestehenden BrowseSourceDocuments-Grenze; Datei-Enumeration und tatsächliches Lesen bleiben getrennte Vorgänge des vorhandenen Adapters. UI-Epochen verhindern, dass veraltete Antworten in die aktuelle Darstellung committen. Diese Arbeit behauptet keine atomare Sicht über Dateisystemoperationen, keine native GUI-Abdeckung und keine Abwehr gegen konkurrierende fremde lokale Prozesse.

Core-Tests prüfen gleiche Namen in Root und Unterordner, `.`/`..`, Wurzelüberschreitung, externe/absolute/query-/fragment-Ziele und die Rückgabe genau eines Kandidaten. Headless-Tests prüfen den sichtbaren Button samt Navigation und Zurück, inert bleibende unscoped/stale Darstellung, fehlende oder entzogene Ziele sowie verspätete Rückgaben. SQLite-/Dateisystem-Revalidierung und bestehenden Revision-/Widerrufspfad prüfen die vorhandenen Browse-Integrationstests.
