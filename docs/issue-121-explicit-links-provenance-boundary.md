# Issue #121: Grenze des ersten Linkschnitts

Ausgangsstand: `main` bei `01dd02ec75f4b711dc9e43fd91b54bd5147bc82a` (14.12.2026).
Diese Notiz grenzt einen überprüfbaren Schnitt für explizite Markdown-Links
und Quellenherkunft ab und dokumentiert die folgende Anwendungserweiterung.

## Bereits vorhandene sichere Navigation

Der Renderer `MarkdownDocumentRenderer` verarbeitet mit Markdig die expliziten
`LinkInline`-Knoten des aktuell dargestellten Markdown-Dokuments. Er reicht das
relative Ziel an `BrowseSourceDocuments.ResolveRelativeTarget` weiter. Dieser
Resolver bezieht `./` und `../` auf das Verzeichnis des Quelldokuments und
akzeptiert nur einen eindeutigen Treffer in der übergebenen Kandidatenliste.
Absolute und URI-artige Ziele, Query/Fragment, Prozentzeichen, Backslashes,
Steuerzeichen sowie Pfade außerhalb des Ursprungs werden abgelehnt. Ein nicht
auflösbares Ziel bleibt in der Darstellung inaktiv.

Die Klickaktion trägt Workspace-/Source-Identität, Epochen, Ursprungspfad,
Darstellungsgeneration und Kandidatensnapshot. `SourceBrowserViewModel` prüft
diesen Kontext erneut und öffnet nur nach Nutzeraktion über den bestehenden
`BrowseSourceDocuments.OpenAsync`-Pfad. Dieser prüft die aktuelle Grant vor dem
Listing, verlangt den eindeutigen Kandidaten mit passender Metadatenlänge,
prüft Grant und Workspace-Scope erneut vor dem Öffnen und kontrolliert den Grant
danach nochmals. Die zurückgegebene `OpenedSourceDocumentIdentity` bindet den
tatsächlich gelesenen Inhalt über Workspace, Source, kanonischen relativen Pfad
und SHA-256-Revision. Diese Identität ist Herkunftsinformation, selbst keine
Berechtigung.

Die Regeln sind durch `BrowseSourceDocumentsTests` und
`SourceBrowsingHeadlessTests` abgesichert: relative Auflösung gegen gelistete
Kandidaten, fehlende/unsichere Ziele, veraltete Klickkontexte und Widerruf.
`MissingLinkTargetStaysUnavailableAndARealRevokeRemovesAuthority` belegt den
Widerrufsfall. Der sichere Öffnungspfad existiert also bereits für ausgehende
Links aus dem gerade geöffneten Dokument.

## Kleiner Anwendungsschnitt: Backlinks beim Öffnen eines Suchtreffers

Der tatsächliche Einstieg `DocumentViewModel.OpenSelectedHitAsync` ruft `OpenSearchHit` auf. Dieser Use Case liest den aktuellen Grant vor und nach dem vollständigen begrenzten Markdown-Scan erneut, verlangt den exakt gebundenen Quellpfad, prüft die Revision des angeklickten Treffers und gibt Scan sowie geöffnete Identität nur bei Erfolg zurück. Damit steht ein Runner mit konkretem Nutzeraufruf und einer revisionsgebundenen Zielidentität zur Verfügung.

`MarkdownBacklinkFinder` wertet in dieser erfolgreichen Präsentierungsübergabe Markdown-Linkknoten mit derselben Markdig-Pipeline aus und löst ihre Ziele ausschließlich über `BrowseSourceDocuments.ResolveRelativeTarget` gegen Kandidaten desselben vollständigen Scans auf. Die Anzeige enthält nur eindeutige eingehende Links und zeigt Ursprungspfad plus SHA-256-Revision des Ursprungsinhalts. Der `DocumentViewModel` verwirft die Liste beim Quellen-/Workspacewechsel und bei Widerruf; der Finder akzeptiert keine unvollständigen Scans, falsche Workspace-/Quellenbindung oder eine abweichende Zielrevision.

Dieser Schnitt erstellt keine dauerhaften Kanten, keinen rekonstruierbaren Backlink-Index, keine eigenständige Backlink-Suche und keine Navigation aus der Liste. Fehlende oder mehrdeutige Auflösungen werden nicht als Backlink ausgegeben. Ein späterer größerer Slice muss entscheiden, wie solche Links separat kenntlich gemacht werden und wie Reindex/Widerruf die Rekonstruktion behandeln. Es gibt weiterhin keine atomare Sicht auf konkurrierende Änderungen des lokalen Dateisystems.

## Weitere offene Backlink- und Provenienzgrenzen

Der vorhandene Browse-Pfad erstellt keine dauerhaften Kanten. Die Backlinkliste
ist nur eine flüchtige Ableitung beim Öffnen eines Suchtreffers; FTS bleibt ein
abgeleiteter Suchindex und keine Autorität für Zugriffsrechte oder aktuelle
Linkziele.

Der neue Anwendungsschnitt erfüllt noch nicht die #121-Kriterien für
Kennzeichnung fehlender oder mehrdeutiger Ziele, Rekonstruktion nach Reindex
und Navigation zurück zum Ursprung. Er behauptet keine persistente Beziehung
und ersetzt keine bestehende Berechtigungsprüfung.

## Nächster Produktschnitt: angezeigten Backlink öffnen

Der angezeigte eindeutige Backlink erhält eine explizite Schaltfläche und nutzt
den vorhandenen `BrowseSourceDocuments.OpenAsync`-Pfad. `PresentedDocumentLinkContext`
bindet die Darstellung an Workspace-ID, Workspace-/Source-Epoche, Source-ID,
kanonischen Ursprungspfad, exakte SHA-256-Revision und Kandidatenmomentaufnahme.
Vor dem Open werden der aktuelle Kontext und die konkrete Kandidatenreferenz
erneut geprüft. Core prüft Grant, vollständige aktuelle Auflistung und
eindeutigen Kandidaten; die zurückgegebene Revision muss vor der Projektion
exakt mit der angezeigten Backlink-Revision übereinstimmen. Fehlender oder
mehrdeutiger Kandidat, Grant-Widerruf, Revisionstausch oder verspätete Antwort
nach Workspace-/Quellen-/Dokumentwechsel projizieren nichts. Die Anzeige ist
keine Berechtigung. Externe Ziele und ein direkter Dateizugriff im ViewModel
bleiben ausgeschlossen.

Der synthetische Headless-Beleg führt den gebundenen Command der sichtbaren
Backlink-Schaltfläche aus. Ein separater Negativfall ändert die Quelldatei bei
gleicher Metadatenlänge und bestätigt, dass die alte Revision nicht angezeigt
wird. Diese Änderung baut weder einen dauerhaften Index noch Reindex- oder
Revoke-Sonderwege. Die übrigen #121-Kriterien bleiben offen.

## Kleinster nächster Produktschnitt

Der nächste Schnitt kann eine getrennte Darstellung unaufgelöster lokaler
Links ergänzen. Dafür müssen fehlend und mehrdeutig als unterschiedliche
Ergebnisse geprüft werden; unzulässige Ziele, unvollständige Auflistung,
Widerruf oder Revisionswechsel dürfen weder ein Dokument öffnen noch eine alte
Kante als aktuell ausgeben. Kein Pfad aus Linktext allein darf gelesen werden.
Bestehende Navigations- und Grant-Prüfungen bleiben die Öffnungsautorität; ein
Index kann sie nicht ersetzen.

Weitere Backlink-Schnitte benötigen synthetische Fixtures für Folgendes:

- eindeutigen relativen Link mit Ursprungspfad und exakter Ursprungsrevision;
- fehlendes und mehrdeutiges Ziel sowie absolute/URI-Ziele, Query/Fragment,
  Escapes und Scope-Übertritt gemäß Resolververtrag;
- widerrufenen Grant und Workspace-fremde Kandidaten, mit Nachweis, dass kein
  Zielinhalt geöffnet wird;
- veraltete Ursprung- oder Zielrevision sowie unvollständigen Scan, ohne
  automatische Kantenaktualisierung;
- Rekonstruktion nach Reindex und Isolation zwischen Workspaces.

Der aktuelle flüchtige Anwendungsschnitt zeigt relativen Ursprungspfad und
Revision. Reindex-/Invalidierungsregeln und ein verlässlicher Provenienzspeicher
sind offen. Der Schnitt ändert weder Persistenz noch Provider, Restore oder
Grant-Vertrag.

## Nachweis und Grenzen dieses Schnitts

Der Schnitt ergänzt eine flüchtige Backlink-Projektion am vorhandenen
Suchtreffer-Einstieg und synthetische SQLite-Integrationstests. Es wurden keine
Pakete, Persistenzformen oder Netzwerkpfade geändert. Die Tests decken den
eindeutigen relativen Treffer samt Ursprungsrevision, fehlende und mehrdeutige
Resolverziele, unvollständigen Scan, Widerruf und Workspace-Bindung ab. Der
Build und die Tests konnten in der aktuellen Umgebung mangels .NET SDK nicht
ausgeführt werden.


## Ergänzung: eindeutige Herkunft und Zielklassifikation

Der Resolver unterscheidet im bestehenden, unveränderlichen Kandidatensnapshot
`Invalid`, `NotListed`, `Ambiguous` und `Resolved`. Nur `Resolved` enthält eine
konkrete gelistete Kandidatenreferenz; der nachgelagerte Öffnungsweg bleibt
unverändert und prüft Grants, Workspace und Revision erneut. Die Anzeige nennt
kein fehlendes Dokument auf dem Dateisystem: „Ziel fehlt in der aktuellen
Quellenliste“ beschreibt ausschließlich den begrenzten Snapshot. Mehrdeutige
Ziele erhalten einen eigenständigen DE/EN-Hinweis und bleiben inaktiv. Ohne
gebundenen Kontext und bei unsicheren Zielen bleibt die allgemeine, inerte
Hinweisdarstellung. TXT-Inhalte bleiben Klartext.

Die Backlink-Projektion überspringt mehrdeutige kanonische Ursprungspfade;
doppelte Kandidaten verbleiben in der Resolverliste, damit auch Verweise auf
sie nicht als eindeutig gelten. Ein gültiger, eindeutiger Nachbar bleibt
sichtbar. Ein synthetischer Reindex mit geändertem Origin und neuem Nachbarn
prüft, dass beim erneuten Öffnen des Suchtreffers die vorherige Herkunft nicht
wiederverwendet wird; die neue Herkunft trägt ihre tatsächliche Revision.
Der bestehende Widerruf sowie der Workspace-Scope bleiben Prüfgrenzen. Es
entsteht kein persistenter Backlink-Index und keine neue Berechtigungsquelle.
Die separate Anforderung an einen eigenständigen rekonstruierbaren Kantenindex
und eine native Sichtprüfung verbleiben als offene Grenzen von #121.
