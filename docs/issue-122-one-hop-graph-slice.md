# #122: deterministische Ein-Hop-Projektion expliziter Links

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
