# Issue #121: Grenze des ersten Linkschnitts

Stand: `main` bei `91c15d66fc6a94d58b099c4bd159e633a3fd6b1a` (14.12.2026).
Diese Notiz grenzt einen überprüfbaren Folgeschritt für explizite Markdown-Links
und Quellenherkunft ab. Sie führt keine Produktfunktion ein.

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

## Noch nicht vorhandene Backlinks und Provenienz

Der vorhandene Pfad erstellt keine eingehende Linkliste und keine dauerhaften
Kanten. Der Renderer parst nur das gerade präsentierte Dokument; die Browse-
Kandidaten enthalten Pfade und Metadaten, nicht die Inhalte aller Dokumente.
Der Linkkontext trägt keine Herkunftsrevision. Die vom Suchpfad gehaltene
`LastCompleteScan`-Probe wird nicht mit Markdig-Links zu autorisierten,
revisionsgebundenen Kanten verknüpft. FTS ist ein abgeleiteter Suchindex und
keine Autorität für Zugriffsrechte oder aktuelle Linkziele.

Damit erfüllt die sichere Vorwärtsnavigation noch nicht die #121-Kriterien für
Backlinks aus autorisierten Quellen, Quellenherkunft/Revision, Kennzeichnung
fehlender oder mehrdeutiger Ziele, Rekonstruktion nach Reindex, Workspace-
Isolation und Navigation zurück zum Ursprung. Es gibt derzeit keinen sicheren
Produktionsaufrufer, der explizite Links aus einem vollständigen, grant-
geprüften Quellbestand extrahiert und als revisionsgebundene Beziehungen
bereitstellt. Ein isolierter Extractor oder Graph-Service hätte keinen
Nutzerpfad und würde diesen fehlenden Datenfluss nur verdecken.

## Kleinster nächster Produktschnitt

Vor einer Backlink-Oberfläche ist ein Anwendungspfad erforderlich, der genau
einen autorisierten Workspace-/Source-Scope vollständig und erfolgreich
auflistet und dessen Dokumente unter aktuellen Grants öffnet. Er kann dann
Markdig-`LinkInline`-Ziele aus den erfolgreich geöffneten Markdown-Inhalten
auswerten und jeden Ursprung mit seiner exakten geöffneten Revision binden.
Auflösung muss ausschließlich gegen die Kandidaten desselben Scans und
Workspace-/Source-Scopes erfolgen. Nur ein eindeutiger, zulässiger relativer
Treffer darf als Ziel erscheinen. Fehlend, mehrdeutig, unzulässig,
unvollständige Auflistung, Widerruf oder Revisionswechsel dürfen weder ein
Dokument öffnen noch eine alte Kante als aktuell ausgeben. Kein Pfad aus Linktext
allein darf gelesen werden. Bestehende Navigations- und Grant-Prüfungen bleiben
die Öffnungsautorität; ein Index kann sie nicht ersetzen.

Der dafür erforderliche nächste Testvertrag sollte synthetische Fixtures für
Folgendes enthalten:

- eindeutigen relativen Link mit Ursprungspfad und exakter Ursprungsrevision;
- fehlendes und mehrdeutiges Ziel sowie absolute/URI-Ziele, Query/Fragment,
  Escapes und Scope-Übertritt gemäß Resolververtrag;
- widerrufenen Grant und Workspace-fremde Kandidaten, mit Nachweis, dass kein
  Zielinhalt geöffnet wird;
- veraltete Ursprung- oder Zielrevision sowie unvollständigen Scan, ohne
  automatische Kantenaktualisierung;
- Rekonstruktion nach Reindex und Isolation zwischen Workspaces.

Die spätere Nutzeranzeige muss Quelle, relativen Pfad und Revision der
eingehenden Kante erkennbar machen. Reindex-/Invalidierungsregeln und ein
verlässlicher Provenienzspeicher sind offen. Diese Notiz behauptet keine
Lösung dieser offenen Punkte und ändert weder Persistenz noch Provider,
Restore, Grant-Vertrag oder UI.

## Abnahme dieser Notiz

Dieser Commit dokumentiert nur die vorhandenen Codepfade und die Grenze zum
Backlink-Anwendungsfall. Es wurden keine Produktdateien, Tests, Pakete,
Persistenzformen oder Netzwerkpfade geändert. Die vorhandenen Synthetic-Tests
belegen den Vorwärtsnavigationsvertrag; sie belegen keine Backlink-
Rekonstruktion oder Provenienzfunktion. Ein Build und die Tests konnten in der
aktuellen Umgebung mangels .NET SDK nicht ausgeführt werden. Das SDK wurde
gemäß Aufgabenrahmen nicht installiert.
