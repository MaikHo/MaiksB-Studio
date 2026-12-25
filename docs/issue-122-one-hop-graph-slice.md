# #122: deterministische Ein-Hop-Projektion expliziter Links

## Historischer Teilstand: isolierte Projektion (#229)

Dieser kleine Schnitt ergänzt eine reine, flüchtige Projektion für ein ausdrücklich ausgewähltes Dokument. `MarkdownExplicitLinkGraphFinder` akzeptiert nur einen vollständigen Scan, einen aktiv markierten Grant für dieselbe Root, die identische Workspace-/Source-Identität und genau einen kanonischen Treffer mit der geöffneten SHA-256-Revision. Alle Linkziele müssen eindeutig in diesem Scan auflösbar sein. Es gibt keine transitive oder Ähnlichkeitskante, keine Datei-I/O und keine UI- oder Navigationsintegration.

Die Linkknoten werden mit der bestehenden Markdig-Pipeline und `BrowseSourceDocuments.ResolveRelativeTarget` verarbeitet. Bilder, Codeblöcke, URI-/absolute/unsichere Ziele und mehrdeutige Kandidaten werden verworfen. Mehrfachvorkommen desselben Links werden als `LinkCount` einer eindeutigen gerichteten Kante ausgegeben. Kanten und Knoten sind ordinal sortiert; maximal 128 Knoten und 256 Kanten. `IsComplete` ist separat und wird bei unvollständigem Scan, Identitätsfehlern, Mehrdeutigkeit oder abgeschnittenem Ergebnis `false`.

**Sicherheitsgrenze:** Der Aufrufer muss den gegenwärtigen Grantwert und den vollständigen autorisierten Scan übergeben. Diese synchrone Projektion kann eine aktive Workspace-Sitzung nicht selbst erneut abfragen; ihr Ergebnis erteilt oder konserviert keine Grant-Autorität. Main besitzt keinen Session-/Browse-Anwendungskontrakt, der Graphprojektion und erneute Live-Grantprüfung verbindet. Daher wird dieser technische Typ nicht als produktive Autorisierung oder als integrierte Graphansicht ausgegeben. Der vorhandene `OpenSearchHit`-Pfad bleibt die Grant-/Scan-Autorität.

Es werden keine Kanten persistiert. Revisionen bezeichnen Inhalte des gelieferten Scans und garantieren keine atomare Dateisystemsicht nach dem Scan. Ein späterer Anwendungsschnitt muss vor Anzeige oder Nutzung einen aktuellen Browse-/Session-Vertrag verwenden. #121 und #122 bleiben offen.

## Architektur und Prüfung

Die Änderung bleibt im Desktop-Linkfinder, der Markdig bereits referenziert; Core, Infrastructure, Persistenz, Grants, Schema, UI, Backlink-UI-Ressourcen und #171-Dateien bleiben unverändert. Regressionen laufen über den vorhandenen Backlink-Integrationstest und ergänzen ein synthetisches wechselseitiges Linkpaar, Duplikatzählung, Incomplete-/Workspace-/Grant-/Revisions-/Mehrdeutigkeitsfälle sowie Bild, Codeblock und externes Ziel.

Cloud Linux x64, SDK 10.0.404:

- `dotnet restore MaiksB.Studio.sln --locked-mode`: erfolgreich.
- `dotnet build MaiksB.Studio.sln --configuration Release --no-restore`: erfolgreich, 0 Fehler; die bestehende `MainWindow.axaml`-Warnung AVLN3001 bleibt.
- `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --no-restore --filter FullyQualifiedName~SearchHitOpenProducesBacklinksOnlyFromItsCurrentCompleteRevisionAndWorkspace`: 1/1 bestanden. Das ist zugleich die Regression des bestehenden Backlink-Finders.
- `git diff --check`: bestanden.

Plattform-CI und native Desktopabnahme sind für diesen lokalen Stand nicht ausgeführt.

## Reviewkorrektur für mehrdeutige Ursprungspfade

Eine Regression mit zwei verschiedenen Inhalten unter `notes/origin.md` reproduzierte vor der Korrektur eine Kante `notes/origin.md → guide/target.md` mit `LinkCount=4`, obwohl der mehrdeutige Ursprung nicht als Node ausgegeben wurde. Die Projektion schließt nun mehrdeutige Ursprünge vor dem Parsen/Akkumulieren aus und behält beide Einträge weiterhin in der Resolver-Kandidatenliste. Dadurch bleiben Linkziele auf den ambigen Pfad unaufgelöst, gültige Nachbarkanten und der Selbstlink des ausgewählten Dokuments bleiben erhalten, und jede ausgegebene Kante verweist auf eindeutige ausgegebene Nodes. `IsComplete` bleibt bei Mehrdeutigkeit `false`.

Nach der Korrektur bestand `SearchHitOpenProducesBacklinksOnlyFromItsCurrentCompleteRevisionAndWorkspace` (1/1); der Test prüft die ausgeschlossene ambige Kante, den erhaltenen eindeutigen Nachbarn und die Node-Referenzintegrität.


## Sichtbarer Graph beim explizit geöffneten Suchtreffer

Die Dokumentansicht ergänzt die vorhandenen Backlinks um eine standardmäßig eingeklappte, lokalisierte Ein-Hop-Graphansicht. Sie zeigt gerichtete Kanten als lineare Pfeil-Darstellung von Ursprung zu Ziel einschließlich Häufigkeit; darunter stehen alle enthaltenen relativen Knotenpfade und SHA-256-Textrevisionen. Die Angabe „vollständig“ bezieht sich nur auf die begrenzte Projektion (128 Knoten, 256 Kanten), nicht auf die komplette Wissensbasis. Die Darstellung enthält keine Ähnlichkeitskante, keine KI-Hypothese und keine editierbare oder automatisch navigierbare Beziehung.

Der bestehende `OpenSearchHit`-Anwendungspfad trägt den vollständigen autorisierten Scan, die aktive Freigabe und die geöffnete Revision. Der Desktop berechnet die bereits vorhandene Projektion außerhalb des UI-Threads und publiziert sie zusammen mit dem Suchtreffer nur bei gültiger Request-Generation, Workspace-/Source-Epoch, unverändertem Grant und weiterhin aktueller Auswahl. Das vorhandene Outgoing-Link- und Backlink-Verhalten bleibt unverändert. Eine andere Dokumentöffnung, Widerruf, Workspace-/Quellenwechsel und ein neuer Quellscan entfernen die Graphprojektion; die Ansicht ist weder ein persistenter Index noch eine Live-Zusage für Dateisystemänderungen. Die autorisierende Core-Operation kennt keine UI-Typen. Die Projektion erzeugt weder neue Grants noch eine neue Dateilese-, Provider- oder Persistenzoperation. Der Graph wird nur für die explizite Öffnung eines Suchtreffers gezeigt, nicht für die reine Dateivorschau oder andere Öffnungswege.

Die lineare Darstellung ist absichtlich rein textbasiert und benötigt keine neue Visualisierungsbibliothek oder aktiven Markdown-Inhalte. Die tatsächliche MainWindow-Headless-Fixture prüft Kanten- und Knoten-Evidenz, Sprachwechsel, Sichtbarkeit sowie das Entfernen bei neuer Dokumentöffnung, Reindex, Widerruf und Workspacewechsel. Damit ist nur die integrierbare Graphansicht abgedeckt; Aktualitäts-, Duplikat-, Wissenslücken-/Widerspruchs-UI sowie optionaler Modellnachweis bleiben getrennte Anforderungen aus #122. Native Bedienung ist nicht Bestandteil des lokalen Headless-Nachweises.

Lokaler Prüflauf (25.12.2026, Linux x64, SDK 10.0.404): Locked Restore aller sieben Projekte, Release-Build mit 0 Fehlern und der bestehenden AVLN3001-Warnung, 7/7 gezielte Headless-Tests. Der vollständige Regressionstest: 756/756 Desktop/Integration und 293/293 Core/Architektur. Kein nativer Plattform- oder Modelltest.

### Reviewkorrektur: laufende erste Projektion beim Quellscan

Der unabhängige Quellenreview zeigte einen Randfall: Ein bereits angefangener Suchtreffer-Scan konnte nach einer neueren Reindex-Publikation noch die alte Graphansicht einsetzen, wenn vorher kein Graph angezeigt wurde. Der neue Headless-Test öffnet zunächst ein Dokument über den Backlink, startet dann einen verzögerten Scan für den Suchtreffer und veröffentlicht vor dessen Rückgabe einen neuen Reindex derselben Quelle. Vor Korrektur gab der alte Öffnungsauftrag unerwartet Erfolg zurück. Die Request-Generation wird jetzt auch ohne vorhandenen Graph bei einem neu publizierten Scan der betreffenden Quelle entwertet; andere Quellen werden nicht einbezogen. Danach blieb das zuvor geöffnete Dokument erhalten, die verspätete Graphprojektion wurde verworfen. Final 8/8 gezielte Headless-Tests, 757/757 Desktop/Integration und 293/293 Core/Architektur; Linux-Build 0 Fehler, bekannte AVLN3001. Keine Native-/Modellabnahme.
