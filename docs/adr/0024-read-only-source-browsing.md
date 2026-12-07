# ADR 0024: Read-only browser for granted Markdown sources

- Status: technisch abgenommen und integriert ([PR #66](https://github.com/MaikHo/MaiksB-Studio/pull/66#issuecomment-7467809605)); keine Produkt- oder Releasefreigabe
- Datum: 2026-12-06
- Scope: Issue #63; keine internen Markdown-Links aus #24

## Kontext

Nach dem erneuten Öffnen eines Workspaces sind seine Grants persistent. Bisher gibt es keinen Verzeichnisbrowser: `MarkdownSourceScanner.ScanAsync` ist für Import und Reconciliation bestimmt und liest bei einem vollständigen Scan sämtliche zulässigen Texte ein. Die FTS-Trefferliste ist kein Verzeichnisindex, kann unindizierte oder leere Dokumente nicht vollständig abbilden und soll durch #63 nicht verändert werden.

Gesucht ist ein lokaler Weg von einer aktiven freigegebenen Quelle über eine begrenzte Dateiliste zum explizit ausgewählten Dokument. Grants bleiben in `workspace.sqlite` autoritativ; `index.sqlite` bleibt eine getrennte, abgeleitete Suchprojektion.

Die Strecke arbeitet lokal und offline; sie benötigt weder Konto, Modellanbieter/LLM noch Netzwerkzugriff. Ein vorhandener Suchindex ist dafür keine Voraussetzung.

## Entscheidung

Core `BrowseSourceDocuments` koordiniert zwei lesende Vorgänge über den kleinen Port `IMarkdownSourceBrowser`. Er verlangt einen aktiven, workspacegebundenen Grant, die gleiche Source-ID/Root-Bindung im expliziten Hostscope und eine passende Workspace-ID. Vor und nach der Auflistung wird der Grant gelesen. Beim Öffnen wird er vor der Auflistung, unmittelbar vor dem Lesen und danach erneut gelesen.

Infrastructure `MarkdownSourceScanner` implementiert diesen Port zusätzlich zu `IMarkdownSourceScanner`. Damit bleibt für Import/Reindex der vorhandene Scannervertrag und seine Fakes unverändert; die Dateisystemimplementation teilt jedoch Extensions, Ausschlüsse, Traversierung, Typprüfung und Limits. `ListAsync` gibt nur relative Kandidaten und Byte-Längen zurück. Es liest keine Markdown-Texte. Erreicht die Auflistung ein konfiguriertes Limit, gibt sie den bisher gefundenen, begrenzten Kandidatensatz mit `Incomplete` und einem sicheren Fehlercode zurück. Ein Kandidat aus diesem Teilresultat kann geöffnet werden; der UI-Status kennzeichnet die unvollständige Liste.

`OpenAsync` akzeptiert ausschließlich einen von Core nach erneuter Auflistung bestätigten Kandidaten. Es prüft die relative Segmentform, den Root, Reparse-/Link- und Dateityp, Dateilänge und UTF-8 und liest nur den gewählten Text bis zum bestehenden Bytebudget. Traversal, kodierte Prozentsegmente, alternative Separatoren, Kontrollzeichen, ADS-Separator `:`, Windows-Gerätenamen sowie Windows-äquivalente nachgestellte Punkte/Leerzeichen werden abgelehnt. Unbekannte Unix-ABI-Layouts scheitern durch die bestehende `NativeUnixFileType`-Prüfung geschlossen.

`SourceBrowserViewModel` ist die lokale Präsentationsgrenze für Kandidatenliste, Kandidatenauswahl, Listing-/Öffnungsstatus und explizites Öffnen. Es beobachtet die Auswahl des bestehenden `SourceManagerViewModel`; `DocumentViewModel` behält allein die neutrale Dokument-/Scanprojektion und Preview. Eine Quellenauswahländerung löscht Kandidaten und geöffneten Inhalt sofort, bevor der neue Browse-Vorgang beginnt. Ein Wechsel des Dokumentkandidaten invalidiert nur die Öffnungsgeneration; er entwertet keinen bereits laufenden Listenrefresh. Source-ID/Root, Workspace-/Source-Epoche, Operations-Session sowie Browse-, Quellenauswahl- und Öffnungsgenerationen müssen beim jeweiligen UI-Commit aktuell sein. Auswahl A→B→A wird dadurch nicht nur anhand gleicher Source-ID unterschieden. Nicht kooperative verspätete Browserantworten werden durch Cancellation und die lokalen Generation-/Ownerprüfungen verworfen. Das `DocumentView` bindet den Browser-VM-Aktivator an seinen eigenen ReactiveUI-Aktivierungslebenszyklus; Deaktivierung cancelt und invalidiert laufende Browserarbeit, Reaktivierung mit unveränderter Auswahl startet keine neue Liste.

Die UI zeigt je nach aktiver Berechtigung nur eine auswählbare Dokumentliste. Bei einer freigegebenen Quelle bindet die `SourceBrowserView` Metadatenkandidaten; eine gleichartige Scan-Dokumentliste bleibt verborgen. Beim expliziten Import ohne Workspace kann die Ansicht stattdessen Dokumente des bereits vorhandenen vollständigen Scan-Snapshots zur reinen Vorschau auswählen. Diese Liste materialisiert oder öffnet keine Dateien erneut und verschwindet beim Workspace-Handoff. Der Import-/Reindex-Scan und sein Zusammenfassungs-/Fehlerstatus bleiben erhalten; ein erfolgreicher Scan kann weiterhin sein erstes Dokument automatisch als Vorschau übernehmen. Browse-Kandidaten erlauben die explizite Auswahl jedes Dokuments, ohne vollständige Texte vorab zu lesen. Eine bestätigte Browse-Öffnung wird nicht durch einen späteren vollständigen Reindex-Scan ersetzt. FTS-Suche, Grant-Schreiben, Indexer und Watcher besitzen diesen neuen Browse-Pfad nicht.

Die Statuspräsentation unterscheidet normale Abwahl (keine Quelle), bestätigten Grant-Widerruf, nicht erreichbare Quelle, leere/unvollständige Liste sowie Abbruch und Fehler beim Öffnen. Listing- und Öffnungsstatus sind getrennte Werte; Abbruch einer einzelnen Dokumentöffnung setzt den Status einer weiterhin gültigen Liste nicht zurück. Sprache wird aus der aktuellen `WorkspaceCopy` abgeleitet, nicht als lokalisierter String gespeichert.

## Alternativen

1. `ScanAsync` wiederverwenden und seine vollständigen `MarkdownDocument`-Texte in der Liste halten: abgelehnt, weil bereits die Anzeige alle Quelltexte materialisieren würde.
2. FTS als Dokumentliste verwenden: abgelehnt, weil der Index unvollständig oder ausstehend sein kann und nicht die Verzeichnisinhalte autoritativ beschreibt.
3. Plattformnative handle-relative Dateiöffnung ergänzen: für diese Scheibe abgelehnt. Linux/macOS/Windows haben unterschiedliche APIs; ein portabler, im Projekt vorhandener handlegebundener Vertrag wurde nicht gefunden. Ein paralleles Plattformframework würde die vorhandene Test-/Architekturgrenze vergrößern und eine plattformübergreifende Sicherheitszusage wäre ohne jeweilige native Abnahme unbelegt.
4. Generischer Dateisystembrowser oder UI-Registry: abgelehnt; der Scanner und die bestehenden Module sind die engere fachliche und technische Grenze.

## Sicherheits- und Betriebsgrenzen

Vorherige und erneute Prüfung begrenzen den Browsepfad, belegen aber keine handlegebundene Isolation: Enumeration/Attributprüfung und Dateiöffnung sind getrennte Vorgänge. Ein anderer lokaler Prozess kann eine Datei zwischen ihnen ersetzen. Auch die erneute Prüfung vor und nach `await` ist kein SQLite-/Dateisystem-Transaktionsvertrag. Es wird keine neue oder vollständige Abwehr gleichzeitiger feindlicher Änderungen desselben Benutzerkontexts behauptet. Issue #26 ist abgeschlossen; die v1-Nutzungsgrenze und das verbleibende Restrisiko sind in [ADR 0026](0026-quelldateien-vertrauensgrenze.md) dokumentiert. Der Browsepfad führt keinen URL-Decoder, keine freie Pfadeingabe, keine Linknavigation und keinen externen Abruf ein. Bei Widerruf oder Root-/Workspacewechsel werden Ergebnis, Liste und Vorschau lokal ausgeblendet bzw. verworfen. Ein bereits geöffneter Text bleibt eine lokale Momentaufnahme und wird nicht automatisch zum synchronisierten Editor.

Die Listengrenzen sind `MarkdownScanLimits`: Tiefe, Verzeichnisanzahl, Eintragsanzahl, Markdown-Dateien, Bytes je Datei und Gesamtbytes. Dateigrößen stammen bei der Liste aus Metadaten; beim Öffnen wird die echte gelesene Bytezahl zusätzlich begrenzt und mit Kandidatenlänge verglichen. Eine Änderung derselben Größe zwischen zwei Öffnungen ist dadurch nicht als physische Identität erkennbar.

## Nachweise

- `BrowseSourceDocumentsTests`: falscher Scope, Widerruf während Auflistung, erneute Kandidatenmitgliedschaft und Widerruf vor/nach dem Textlesen.
- `SourceBrowsingIntegrationTests`: echtes lokales Dateisystem und SQLite, Listenlimits, Linkausschluss, Traversal/kodierte Pfade und gleichnamige Dateien in Quellen/Workspaces; Grantwerte und Indexquellen-IDs bleiben beim Browse unverändert.
- `SourceBrowsingHeadlessTests`: persistenter Grant nach neuem Workspace-/Fensteraufbau, Auswahl über die echte Source-ListBox, sichtbarer Markdown-Presenter-Text, keine Indexzeilen durch Browse, Auswahl aus vollständigem Import-Snapshot ohne Workspace und dessen Entfernung beim Handoff, Reindex ersetzt keinen explizit geöffneten Text, A→B→A mit erst nach Rückwahl freigegebenem A1, Listenrefresh während Auswahl eines alten Eintrags, verspätete Öffnung nach echter Workspace-Adoption, serialisierter Widerruf während Open, widerrufene/unverfügbare/abgewählte Statusbindung, Deselektion einer blockierten Öffnung und verspätete nicht kooperative Öffnung nach View-Deaktivierung durch Window-Close; Sprachwechsel während Öffnung sowie echte DocumentView-Deaktivierung/Reaktivierung ohne neue Liste.
- Bestehende Scanner-, Grant-, Quellenepochen-, Widerrufs-, Picker-, Shutdown-, Such- und Reindexregressionen bleiben Teil der Suiten.

Alle Fixtures sind synthetisch. Headless prüft Avalonia-Bindings und den lokalen Dateisystem-/SQLitepfad, aber nicht native Dialoge, native GUI, fremde Prozessrennen oder IDE-Previewer. Diese Entscheidung schließt weder die technischen Restrisiken aus #26 noch #24 Navigation ab.
