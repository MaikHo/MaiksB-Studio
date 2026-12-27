# Desktop-Oberfläche: ein zusammenhängender Arbeitsbereich (#290)

Nachweise zu [#290](https://github.com/MaikHo/MaiksB-Studio/issues/290). Der technische Layout-Auftrag ist nach tatsächlichen Rendering-, Interaktions- und Plattformprüfungen abgeschlossen. Die **native Bedienabnahme** auf den Geräten des Eigentümers bleibt offen und ist ausdrücklich keine Voraussetzung für die technische Schließung von #290. Ziel ist eine konsistente Wissenswerkbank, kein Sammelsurium von Bedienelementen. Die bestehenden Commands, Zugriffsgrenzen, Editor- und Persistenzregeln bleiben maßgeblich.

## Istzustand und Zielbild

Im echten Startbild des Ausgangsstands `15e7b563ee9528d43c41496c31d73c187e40627d` sieht man abgeschnittene Beschriftungen, deaktivierte Aktionen, immer offenen Quellenfilter und eine beinahe leere Dokumentfläche. Das ist trotz grüner CI nicht ausreichend.

![Vorher: tatsächlich gerenderter Start bei 1280 × 720 DIP](assets/issue-290/01-start-vorher.png)

Der Entwurf für den **weiteren** Ausbau:

```text
┌──────────────────────────────────────────────────────────┐
│ B-Studio  Arbeitsbereich   Suche + Filter   DE/EN  Menü   │
├───────────────┬─────────────────────┬────────────────────┤
│ Navigation    │ Dokument / Editor   │ Optional           │
│ Wissen        │                     │ Details            │
│ Suche         │ Quelltext / Preview │ Backlinks          │
│ Notizen       │ / Split             │ Chat               │
│ Lernen        │                     │                    │
│ Forschung     │                     │                    │
│ Explorer      │                     │                    │
├───────────────┴─────────────────────┴────────────────────┤
│ Kontext / Status / Theme                 offene Vorgänge │
└──────────────────────────────────────────────────────────┘
```

- Eine bewusst einzurichtende Arbeitsumgebung als Startzustand; Vorschau ohne Workspace bleibt ausdrücklich erreichbar.
- Eine konsistente Navigation mit einer verstellbaren/einklappbaren Seitenleiste; die Arbeitsfläche erhält Vorrang.
- Sekundäre Aktionen nur im passenden Kontext, sichtbare Freigabe- und Fehlermeldungen, kompakte Suche mit bei Bedarf geöffnetem Quellenfilter.
- Fluent-Theme-Ressourcen, keine neue UI-Bibliothek. Schriftgrößen, Abstände und Fokus für DE/EN, hell und dunkel, System, unterschiedliche Fenstergrößen und HiDPI überprüfen.

## Teil 1: tatsächlich umgesetzt und gerendert

![Nachher: Start ohne Workspace, deutsch/hell](assets/issue-290/02-start-nachher.png)

![Nachher: englisch/dunkel](assets/issue-290/03-start-en-dark.png)

Der Einstiegsbereich zeigt einen klaren Einrichtungsweg. Bestehende Öffnen-, Backup- und Offline-Vorschauaktionen sind erhalten; die Vorschau ohne Workspace muss sichtbar ausgewählt werden. Die Auswahl an sich importiert keine Daten. Der Workspace-Kopf zeigt jüngste Auswahleinträge erst bei Alternativen zur gerade geöffneten Arbeitsumgebung. Die Suche beansprucht eine Zeile und hat einen separaten Quellenfilter. Die Quellenpane ist verstellbar, Aktionen passen ihre Beschriftungen an, und die falsche Leerzustandsüberschrift bleibt nicht über einem geöffneten Dokument stehen.

![Tatsächlich gerenderte Arbeitsfläche, zwei synthetische Quellen, ausgewähltes Dokument](assets/issue-290/04-workspace.png)

Bei der Sichtprüfung wurde ein weiterer konkreter Fehler gefunden: Der Einrichtungsdialog hatte mit dem bisherigen Theme-Brush keinen deckenden Hintergrund. Dadurch überlagerten sich die Texte. Der Dialog und die vorhandenen Shell-Panels benutzen nun die deckende, themenabhängige Fluent-Farbe. Ebenfalls korrigiert: Die Notizen-Schaltfläche muss auch bei geschlossenem Notizenpanel mit der gemeinsamen Sprache umschalten.

![Einrichtungsdialog: korrigierter deckender Hintergrund und sichtbarer Tastaturfokus](assets/issue-290/05-setup.png)

## Reproduzierbarkeit und Prüfgrenzen

Die Screenshots sind echte Avalonia-/Skia-Framebuffer-Aufnahmen aus einer isolierten Linux-Testumgebung, keine Entwurfsbilder und keine Aufnahmen eines Eigentümerrechners. Für die Textdarstellung wurde die dort installierte Schrift DejaVu Sans explizit gewählt. Die Testquellen liegen in erzeugten temporären Ordnern und enthalten ausschließlich synthetische Markdown-Beispiele. Die Ausgangsaufnahme wurde separat mit demselben Renderverfahren am angegebenen Main-Commit erstellt.

```bash
# Separater Testprozess, nicht mit den Mock-Headless-Tests mischen:
B_STUDIO_VISUAL_CAPTURE_DIR=/tmp/b-studio-visual-proof \
  dotnet test tests/MaiksB.Studio.Tests -c Release --filter FullyQualifiedName~VisualLayoutProbe
```

`VisualLayoutProbe` lädt die Produktionskomposition, öffnet den Einrichtungsdialog über Tastatur, prüft sichtbaren Start und Vorschauwechsel, importiert zwei synthetische Quellen, wählt eine aus, öffnet ein echtes Dokument, führt die Suche aus und rendert die Fenster. Der Test erzeugt PNGs und prüft tatsächliche Bildgrößen. Für die Ausgabe ist ein eigener, leerer Ordner zu verwenden. Die gewohnte Headless-Testkonfiguration bleibt unverändert. Ohne echte Schrift/Skia-Aufnahme oder visuelle Inspektion darf aus einem Test-Pass keine Lesbarkeitszusage abgeleitet werden.

**Offen:** Die reale Aufnahme bei der bisherigen Mindestgröße von 560 × 400 DIP zeigt weiterhin zu wenig Arbeitsfläche, wie das folgende Bild belegt. Bei 900 × 620 DIP bleiben Navigation und Quellenverwaltung noch zu dicht. In der nächsten Etappe müssen Explorer und Quellen zusammengerückt und ein kompakter/einklappbarer Modus insbesondere für kleine Fenster umgesetzt werden. Weitere Module, Dialoge, Editor/Split View, lange Namen, Suchfilter-Popup, Fehler, HiDPI 125/150/200 %, Fokusreihenfolge, Screenreader und Kontrast sind gesondert sichtbar zu prüfen. Native Windows-, macOS- und Linux-Bedienabnahmen führt der Eigentümer selbst durch; Plattform-CI ersetzt sie nicht.

![Offener Restpunkt: Arbeitsfläche bei 560 × 400 DIP, englisch/dunkel](assets/issue-290/06-minimum-restpunkt.png)

## Teil 2: gemeinsame Navigation, kompaktes Fenster und konsistente Flächen

Ausgehend von integriertem Main `e9003bae690afaf7010ccafde0a19bc018720803` wurde der zuvor sichtbare Engpass bearbeitet:

- Eine verstellbare, vollständig einklappbare Navigation statt zweier konkurrierender Seitenleisten. **Quellen** und **Dokumente** öffnen dieselbe linke Fläche. Explorer, Suchtreffer und Lesezeichen nutzen innerhalb der Dokumentnavigation die vorhandenen Tabs. Es gibt keine zweite Quellenverwaltung.
- Unter 680 DIP verfügbarer Arbeitsflächenbreite zeigt die Navigation alternativ zur Dokumentfläche die ganze Breite. Bei explizit geöffnetem Dokument wird in diesem Modus die Dokumentansicht gezeigt. Ein Hintergrund-Update allein darf die Quellen-/Dokumentnavigation nicht umschalten.
- Die Suchtreffer bleiben auf Wunsch über den expliziten **Suchtreffer**-Einstieg erreichbar; ein Suchlauf selbst ändert nicht automatisch den aktuell gewählten Tab. Der Status und der Snapshot-Hinweis bleiben erhalten.
- Der Fensterrahmen enthält den Anwendungsnamen bereits; in der kompakten Shell (unter 760 DIP) entfällt deshalb die doppelte große Titelbeschriftung. Die vollständige Workspace-Bezeichnung ist weiterhin im Tooltip und im Accessibility-Namen verfügbar. Forschung und Lernen haben kompakte, lokalisierte Beschriftungen mit vollständigen zugänglichen Namen.
- Gemeinsame helle/dunkle Canvas-, Pane-, Divider- und Dialogfarben, getrennt von den vorhandenen Fluent-Steuerelementen. Die Standard-Theme-Auswahl und alle vorhandenen Befehle bleiben bestehen.

![Eine gemeinsame Navigation mit Dokumentfläche, deutsch/hell](assets/issue-290/07-nav-documents.png)

![Quellenverwaltung belegt dieselbe Seitenleiste; langer synthetischer Quellenname](assets/issue-290/08-nav-sources.png)

![900 × 620 DIP, englisch/dunkel, mit Navigation](assets/issue-290/09-compact-900-dark.png)

![Eingeklappte Navigation, Dokumenttext belegt die ganze Arbeitsfläche](assets/issue-290/10-nav-collapsed.png)

### Mindestgröße: tatsächlich getestete Bedienwege

Bei 560 × 400 DIP wird die Dokumentfläche nicht mehr zwischen zwei schmalen Seitenleisten gequetscht. Die bestehende Mindestgröße bleibt unverändert. Im kompakten Modus sind Navigation und Dokumentfläche alternative Ansichten. Der Platz ist nach wie vor knapp; Inhalte und lange Einträge sind deshalb scrollbar. Ein langer Workspace-Name kann in der Kopfzeile mit Auslassungspunkten dargestellt werden, sein vollständiger Name bleibt erreichbar.

![Kleinstes Fenster: Dokumentbreite vollständig genutzt](assets/issue-290/11-minimum-document.png)

![Kleinstes Fenster: reale Mausrad-Interaktion scrollt bis zum unteren Dokumentinhalt](assets/issue-290/12-minimum-scroll.png)

![Kleinstes Fenster: reale Quellenliste nach BringIntoView; vollständige lange synthetische Pfade](assets/issue-290/13-minimum-sources.png)

Die reproduzierbare Visual-Probe nutzt den echten Anwendungsbaum und dieselbe synthetische Workspace-/Quelleninstanz. Sie öffnet die beiden Navigationsmodi per Enter, öffnet Suchtreffer ohne erneute Suche, verschiebt den GridSplitter per Pfeiltaste und prüft beim Wiederöffnen die gemerkte Breite. Sie prüft ausgewähltes Dokument unverändert, kompakte Navigation/Dokument wechselseitig sichtbar, Scroll-Offset nach Mausrad und Quellenliste nach BringIntoView. Eine zusätzlich synthetisch zugewiesene Dokumentprojektion ohne explizites Öffnen darf die offene Navigation nicht schließen; das ist ein UI-Gegenversuch, kein neuer Watcher-Nachweis.

### Skalierung: Rasterprobe, keine native DPI-Abnahme

Bei 900 × 620 DIP wurden mit echtem Skia-Renderer Rasterbilder in 125 %, 150 % und 200 % Dichte erzeugt und die tatsächlichen Pixelgrößen geprüft (1125 × 775, 1350 × 930 und 1800 × 1240). Das prüft gerenderte Text-/Bildlesbarkeit bei höherer Rasterdichte, **nicht** das Verhalten eines physischen nativen Displays, dessen Skalierungsereignisse, native Schriftwahl, Fensterdekoration oder Screenreader. Die Probe erfordert vor der Rasteraufnahme keinen Tastaturfokus; Fokus ist in separaten Frame-Aufnahmen und Interaktionstests sichtbar.

![150-%-Rasterprobe, englisch/dunkel, 1350 × 930 Pixel](assets/issue-290/14-raster-150.png)

Aus den definierten opaken Grundflächen und kontrastierenden Schwarz-/Weiß-Textfarben ergibt sich rechnerisch ein Kontrastverhältnis von 18,54:1 bis 20,28:1 (helle Pane-/Canvasfläche), 12,16:1 bis 17,07:1 (dunkle Dialog-/Pane-/Canvasfläche). Das ist ausdrücklich keine Kontrastmessung aller Fluent-Controls, Zustände, Syntaxfarben oder Fokusindikatoren.

Weitere Modul- und Dialogsichtprüfungen (Notizen, Chat, Modelle, Lernstudio, Research Lab, Backup/Restore, Markdown-Editor und Split View), konkrete Fehlersituationen, Fokusreihenfolge und native HiDPI-/Accessibility-Bedienabnahme sind offen. Keine vollständige Produkt- oder Release-Freigabe. Die bestehenden Core-, Infrastructure-, Grant-, Datei-/Index- und Modellgrenzen wurden nicht geändert.


## Teil 3: Notizen, lokale Modelle und Chat in der Arbeitsfläche

Am Ausgangsstand von #292 (Main `b2dbc63f7cf166ccd96e04079e75afd2bc8e1dce`, gleicher Tree wie der getestete PR-Head) wurden die Module erstmals getrennt mit echter Avalonia-/Skia-Ausgabe aufgenommen. Der Ist-Befund: Notizen lagen als schwebender Kasten über der Suche und dem Dokument; zwei Quellenverweis-Aktionen passten nicht in die starre horizontale Leiste. Der Chat belegte die ganze Fensterhöhe als Überlagerung.

![Vorher, Notizen verdecken Suche und Dokument und schneiden Aktionen ab](assets/issue-290/15-notes-overlay-before.png)

Die bisher getrennten schwebenden Module nutzen nun eine gemeinsame rechte Arbeitsfläche: ab 1120 DIP Fensterbreite neben dem vorhandenen Dokumentbereich, mit per Tastatur verstellbarer Trennlinie (360–560 DIP, abhängig von der Fensterbreite); darunter als vollständige Modulansicht im mittleren Bereich. Suche und Kopf-/Fußnavigation bleiben sichtbar. Die lokalisierte Schließen-Aktion besitzt einen eigenen, ständig sichtbaren Bereich außerhalb des scrollbaren Modulinhalts. Der vorhandene Modulwechsel läuft weiterhin über die bisherigen Commands und Guards; kein neues Datenmodell, kein zusätzlicher Verbindungsversuch und keine Änderung an Zugriffsrechten. Beim Schließen oder Wechsel der Breite erhält die Arbeitsfläche wieder die volle Breite, das bereits ausgewählte Dokument bleibt erhalten.

![Nachher, Notizen rechts in der zusammenhängenden Arbeitsfläche, Aktionen in zwei Zeilen](assets/issue-290/16-notes-docked.png)

Notizen: Aktionen umbrechen, Liste ist vertikal begrenzt, Eingabe- und Speicheraktionen sind bei kleinen Fenstern über Scrollen erreichbar. Beim Panelwechsel bleibt ein ungespeicherter Entwurf erhalten; bestehende Workspace-Wechsel-/Speichergrenzen wurden nicht geändert. Die Probe legt bei 560 × 400 DIP tatsächlich eine synthetische Notiz an, trägt Text ein, schließt und öffnet das Panel wieder, prüft den unveränderten Entwurf und speichert bewusst über die normale Notizenaktion. Das synthetische Quelldokument bleibt bytegetreu unverändert.

![Mindestgröße, Notizen bis zu den Speicheraktionen gescrollt](assets/issue-290/17-notes-min-save.png)

![Vorher, Chat überlagert die Suche und den Kopfbereich](assets/issue-290/18-chat-overlay-before.png)

![Nachher, angedockter Chat; Provider-Auswahl und Sicherheitsinformationen bleiben sichtbar](assets/issue-290/19-chat-docked.png)

Die Provider- und Modellfelder enthalten nun sprachabhängige Auswahlhinweise statt leerer Kästen. Der Chat verwendet dieselbe Dockfläche, dessen LAN-, Sende-, Kontext-, Speicher- und Sicherheitsaktionen bleiben unverändert. Die Probe löst keine Netzwerkanfrage und kein Modell aus; der bereits bestehende Chat-Bereich ist weiterhin scrollbar.

![Englisch/dunkel, 900 × 620 DIP, Modulauswahl nutzt die ganze Breite](assets/issue-290/20-models-compact.png)

### Prüfnachweis und bewusst noch offene Restpunkte

Separater echter Renderprozess (nicht zusammen mit dem Mock-Headless-Suite starten):

```bash
B_STUDIO_VISUAL_CAPTURE_DIR=/tmp/b-studio-module-proof \
  dotnet test tests/MaiksB.Studio.Tests -c Release --filter FullyQualifiedName~ModuleVisualProbe
```

Der Probe-Test öffnet über tatsächliche Tastatureingaben Notizen, Modelle, Chat, Research Lab und Lernstudio bei 1280 × 720, 900 × 620 und 560 × 400 DIP; er erfasst DE/hell und EN/dunkel. Er prüft Dock-/Primär-Geometrie, die per Pfeiltaste veränderte und nach Wiederöffnen gemerkte Breite, sichtbare Schließen-Aktionen, Scroll-Offset, Notizentwurf und Speicherung, unveränderte Dokumentauswahl und Quelldatei. Insgesamt 27 PNG-Aufnahmen (einschließlich Editor-Quelltext, Vorschau, Split und Mindestgröße sowie vier zusätzliche Notiz-Interaktionsbilder); ausgewählte Bildbelege sind hier enthalten. Die zusätzliche reguläre Headless-Regression prüft den Breitenwechsel und den unverändert erhaltenen Entwurf unabhängig von Skia.

Die Research-, Learning- und Editor-Bilder zeigen zugleich konkrete weitere Layoutprobleme: Research nutzt bei 560 × 400 DIP die verfügbare Breite nicht optimal; Lernstudio zeigt lange, gleichartige Listen und Formulare; im Editor-Split bleibt auf Mindestgröße nach den Werkzeugleisten zu wenig Lesebereich. Diese Module wurden in diesem Teilschnitt **nicht** funktional oder visuell abgenommen; sie bilden den nächsten Arbeitsschritt, nicht einen neuen Rechercheauftrag.

![Offener Restpunkt: Editor-Split bei Mindestgröße](assets/issue-290/21-editor-min-rest.png)

![Offener Restpunkt: Research bei Mindestgröße](assets/issue-290/22-research-min-rest.png)

![Offener Restpunkt: Lernstudio bei 1280 × 720 DIP](assets/issue-290/23-learning-rest.png)

Native Plattform-Bedienabnahme, vollständige Accessibility-/Fokusreihenfolge, System-Theme, alle Fehlersituationen und die erneute HiDPI-Prüfung der übrigen Module bleiben offen. Die ursprüngliche native Eigentümer-Rückmeldung wird weder ins Repository übernommen noch nachgestellt; alle Bilder hier sind synthetische eigene Aufnahmen.

## Teil 4: Lesbarer Markdown-Quelltexteditor

Der in Teil 3 gezeigte Restbefund ist am gleichen tatsächlichen 540 × 400-DIP-Editorfenster reproduziert worden: Such-/Ersetzfelder und leere Statuszeilen beanspruchten permanent Platz. Die eigentliche Split-Ansicht bot im Ausgangsstand nur wenige lesbare Zeilen.

- Die aktive Ansicht (Quelltext, Vorschau, Split) wird sichtbar hervorgehoben. Der neue per Tastatur verstellbare Trenner bewahrt die Breitenverteilung beim Wechsel zwischen Modi. Quelltext und Vorschau bleiben zwei Ansichten desselben Entwurfs.
- Suchen/Ersetzen ist über eine eigene sichtbare Aktion jederzeit aufrufbar; Ctrl/Cmd+F bzw. Ctrl/Cmd+H öffnen die vorhandenen Felder und fokussieren sie. Bei geschlossenem Suchbereich bleiben Undo/Redo erreichbar. Es gibt keine Änderung am Suchalgorithmus oder Dokument-Undo-Stack.
- Der explizite Hinweis zur gesperrten Originalspeicherung bleibt sichtbar. Leere Kopier-/Abgleichstatuszeilen verbrauchen keinen Platz; tatsächliche Meldungen werden weiterhin eingeblendet. Original-Speichern bleibt deaktiviert. Der Entwurf und seine explizite Kopierfunktion behalten die bisherigen Sicherheitsregeln.
- Lange Konflikt-/Abgleichhinweise bleiben sichtbar und sind als begrenzter, benannter Scrollbereich per Maus und Tastatur erreichbar. Home/End, PageUp/PageDown und Pfeiltasten bewegen nur diesen Hinweis, wenn er den Fokus besitzt. Die vollständige Meldung bleibt erhalten.
- Der Dialog nutzt die gleichen hellen/dunklen Studio-Ressourcen wie die Shell. Die Quelltextfläche ist optisch von der abgeleiteten Vorschau getrennt, ohne eine neue UI-Bibliothek.

![Nachher, 540 × 400 DIP: mehr lesbare Quelltext- und Vorschauzeilen, sichtbare aktive Ansicht](assets/issue-290/24-editor-min-after.png)

![Such- und Ersetzwerkzeuge bewusst geöffnet; echter Tastaturfokus](assets/issue-290/25-editor-find-min.png)

![Editor-Split EN/dunkel bei 900 × 620 DIP, echte Syntaxfarben und getrennte Arbeitsflächen](assets/issue-290/26-editor-en-dark.png)

![Konflikt-/Abgleichhinweis bei Mindestgröße; synthetisch zugewiesener Projektionszustand](assets/issue-290/27-editor-conflict-min.png)

![Ungespeicherte Änderung: explizite Verwerfen-/Weiterbearbeiten-Entscheidung ohne automatische Originalspeicherung](assets/issue-290/28-editor-dirty-close.png)

![Tatsächlich per Pfeiltaste veränderte Split-Breite](assets/issue-290/29-editor-resized.png)

Der separat ausgeführte `ModuleVisualProbe` erfasst nun 36 echte PNGs, einschließlich Quelltext, Vorschau, Split, realer GridSplitter-Tastaturinteraktion, Rückkehr zur vorherigen Split-Breite, Suchfeldöffnung und Literal-Suche am Mindestfenster. Eine vorhandene Warnprojektion wird für die Sichtprobe synthetisch übergeben (kein vorgetäuschter Watcher-Lauf); der lange Hinweis reagiert auf die End-Taste. Ein tatsächlicher ungespeicherter Testtext führt zur vorgeschriebenen Verwerfen-Abfrage, die bewusst bestätigt wird. Danach wird derselbe unveränderte synthetische Quelltext nochmals in einem englischen dunklen Dialog geöffnet. Die separate Headless-Editor-/Öffnungssuite belegt weiterhin den realen Watcher-, Undo-, Kopier- und Sperrvertrag. Keine neue Originalspeicherung, keine Änderung an Datei-/Grant-/Index- oder Netzwerkgrenzen.

Research/Lernstudio, übergreifende Dialog-/Fehlerzustände, vollständige Tastatur-/Accessibility- und native Plattformabnahmen bleiben bis zum jeweiligen Nachweis offen.

### Hypothetische Auswirkungen

Die zum Entwurf gehörende Auswirkungsprüfung übernimmt nun den Theme-Modus des Editors. Ihr Inhalt (inklusive eines langen Ordnerpfads, Abgrenzung und Ergebnissen) ist scrollbar; die Aktionen **Vorschau berechnen** und **Schließen** bleiben im Fußbereich erreichbar. Die reale Render-Probe öffnet den Dialog aus dem englischen dunklen Editor, setzt ihn auf 460 × 340 DIP, trägt einen rein synthetischen relativen Zielpfad ein und berechnet die bestehende read-only Vorschau. Die dokumentierte Ergebnisliste zeigt eine betroffene Datei und null Lesezeichen/Notizreferenzen/Links für diese Fixture. Es wurde keine Datei umbenannt oder verschoben. Damit erweitert sich die getrennte ModuleVisualProbe auf 38 echte PNGs.

![Auswirkungsprüfung in dunkler Mindestansicht](assets/issue-290/38-impact-min-dark.png)

![Tatsächlich berechnete hypothetische Auswirkungsprüfung mit dauerhaft sichtbaren Aktionen](assets/issue-290/39-impact-result-min-dark.png)

## Teil 5: Research Lab und Lernstudio

Die bereits im dritten Teilschnitt sichtbaren Restbefunde wurden gezielt bearbeitet. Bei Research Lab ließ die feste 280-DIP-Spalte im Mindestfenster fast die Hälfte der Breite ungenutzt. Das Lernstudio präsentierte eine lange Abfolge verschachtelter Rahmen ohne direkte Abschnittsnavigation.

Research Lab verwendet bei breitem Fenster getrennt scrollbare Übersicht/Details, bei weniger als 820 DIP verfügbarer Modulbreite eine einzelne volle, vertikal scrollbare Arbeitsfläche. Übersicht, Experiment anlegen und Details sind als ständig erreichbare Sprungaktionen vorhanden. Eine bewusst gewählte Aktion scrollt zum Abschnittsanfang; es wird kein Experiment automatisch angelegt, ausgewählt oder gespeichert.

![Mindestfenster, Research-Übersicht auf voller Breite](assets/issue-290/30-research-min-overview.png)

![Expliziter Sprung zum Anlegen, der Abschnitt beginnt oben im sichtbaren Bereich](assets/issue-290/31-research-min-create.png)

![Expliziter Sprung zu den Details des synthetischen Experiments](assets/issue-290/32-research-min-details.png)

![Breites Fenster, separater Übersichts- und Detailbereich, DE/hell](assets/issue-290/33-research-wide.png)

Bei der tatsächlichen Sprachumschaltung fiel zudem ein leerer Filter auf. Die lokalisierten Kind-, Filter- und Formatwahlobjekte bleiben jetzt identisch und aktualisieren nur ihre Beschriftung. Die bisherige Auswahl bzw. der nicht gespeicherte Entwurf bleibt dadurch beim Sprachwechsel erhalten; die Filter- und Exportsemantik wird nicht ausgeweitet.

Das Lernstudio hat nun eine eigene scrollbare Fläche mit Kopf-Sprungaktionen zu Pfaden, Lektionen, Übungen, Karteikarten und Quellen. Kurze Beschriftungen im Kleinfenster behalten die vollen Accessibility-Namen, statt eine weitere Zeile mit einem doppelten Titel zu belegen. Die Namenseingabe steht vor der Anlegen-Aktion; Listen sind begrenzt und lange Namen umbrechen. Thematische Trennlinien ersetzen die verschachtelten grauen Rahmen.

![Lernstudio bei Mindestgröße, fünf ständig sichtbare Abschnittsaktionen](assets/issue-290/34-learning-min-paths.png)

![Direkter Sprung zur Lektion](assets/issue-290/35-learning-min-lessons.png)

![Realer Anlegeweg über die normale Lektionserstellung](assets/issue-290/36-learning-min-lesson-create.png)

![Breites Lernstudio mit Lesebereich und einheitlichen Theme-Flächen](assets/issue-290/37-learning-wide-lesson.png)

Der separat mit Skia ausgeführte `ResearchLearningVisualProbe` lädt die echte Desktopkomposition in einem synthetischen temporären Workspace. Er bedient die Abschnittsaktionen über Enter, legt ein manuell erfasstes synthetisches Experiment sowie einen Lernpfad und eine Lektion über die bestehenden Buttons an und wechselt zurück. Die Testprobe erfasst 15 tatsächliche PNGs bei 560 × 400 und 1280 × 720 DIP, EN/dunkel und DE/hell, und prüft Breiten/Scrollposition, sichtbare Details sowie unveränderte gespeicherte Lernpfad-/Lektionsauswahl. Keine Modellanfrage, kein Produktivsystem, keine neuen Berechtigungen oder Änderungen an der Persistenz. Vollständige Accessibility-/Native-/Release-Abnahme bleibt separat offen.

## Teil 6: Suche, Lesezeichen, Setup und Backup-Flyout

Die erweiterte visuelle Probe verwendet die tatsächliche System-Theme-Einstellung; der isolierte Renderer wählt dabei sein Standard-Theme (keine native OS-Theme-Abnahme). Die geführte Einrichtung ist bei 560 × 400 DIP vollständig sichtbar und per Tastatur zu öffnen und zu schließen.

![System-Theme, leerer Start in Mindestgröße](assets/issue-290/40-system-empty-min.png)

![Einrichtungsdialog in Mindestgröße](assets/issue-290/41-setup-system-min.png)

Die Aktion „Treffer öffnen“ erscheint im Suchtab nur bei einer tatsächlich ausgewählten Fundstelle. Das vermeidet einen unnötigen deaktivierten Button bei null Treffern, ohne die bestehende Auswahl- und Öffnungslogik zu ändern. Suchtreffer-Pfade und Quellbezeichnungen umbrechen, lange Pfade behalten exakt ihren Tooltip und zugänglichen Namen.

![Echte Suche ohne Treffer, keine deaktivierte Öffnen-Aktion](assets/issue-290/42-search-nohits-min.png)

![Echter ausgewählter Suchtreffer, voller langer synthetischer Dateiname, Navigationsfläche gescrollt](assets/issue-290/43-search-long-hit-min.png)

![Echte Öffnen-Aktion nach gezieltem Scrollen, ohne abgeschnittene Beschriftung](assets/issue-290/44-search-open-hit-min.png)

Das bestehende Backup-/Restore-Flyout wurde wirklich geöffnet und wieder geschlossen. Es bleibt ein bewusst geöffnetes, scrollbares Flyout unter der Kopfaktion; die sichtbaren Backup- und Restore-Hinweise und Eingabefelder bleiben erhalten. Es wurde in dieser Visual-Probe kein echter Backup-/Restore-Picker ausgeführt.

![Backup-/Restore-Flyout vollständig lesbar, englisch/dunkel, 560 × 400 DIP](assets/issue-290/45-backup-popup-min.png)

Die Lesezeichen-Aktionen passen sich der verfügbaren Breite an; der Listenbereich ist begrenzt, und lange Namen/Quellkennungen bleiben über den vollständigen Text bzw. den Tooltip nachvollziehbar. Die Probe erfasst den ausgewählten synthetischen Treffer als echtes Workspace-Lesezeichen, navigiert zu den Öffnen-/Entfernen-Aktionen und überprüft das gespeicherte Lesezeichen bei 1920 × 1080 DIP. Das ursprüngliche Markdown bleibt unverändert.

![Mindestfenster, Lesezeichen-Aktionen nach tatsächlichem Scrollen](assets/issue-290/46-bookmark-open-min.png)

![1920 × 1080 DIP, deutsch/hell, gespeichertes Lesezeichen und Dokument](assets/issue-290/47-bookmark-wide.png)

`ShellDialogVisualProbe` wird wie die anderen Skia-Proben in einem separaten Testprozess gestartet; zehn PNGs aus realer Desktopkomposition. Die bisherige Headless-/Core-/Integrationstestkonfiguration, alle native Picker-, Release-, Sicherheits- und Datenfreigaberegeln bleiben bestehen.

## Gemeinsame Schlussprüfung des Layout-Kandidaten

Die Teilschnitte Editor/Auswirkungsprüfung, Research/Lernen und Suche/Lesezeichen/Setup/Backup wurden auf derselben geprüften Grundlage zusammengeführt, damit keine konkurrierenden Pull Requests entstehen. Reproduzierbar geprüft: Locked Restore 7/7, Release-Build (bekannte AVLN3001-Warnung), 319/319 Core, 500/500 Unit/Integration, 380/380 Headless (getrennte Filtersuites; Überschneidungen sind keine einzigartigen Testfälle), 49/49 SBOM-Tests. Vier getrennte echte Skia-Renderprozesse erfolgreich: `VisualLayoutProbe` 25 PNGs, `ModuleVisualProbe` 38 PNGs, `ResearchLearningVisualProbe` 15 PNGs, `ShellDialogVisualProbe` 10 PNGs, insgesamt **88 Aufnahmen**, einschließlich höherer Rasterdichten des Workspace. Die ausgewählten Bilder der neuen Teilschnitte stammen aus dem integrierten lokalen Kandidaten.

Quelltext-/Vorschaubereich, Suche, Notiztext und Lesezeichenliste tragen explizite barrierefreie Namen; die neuen Headless-/Skia-Proben prüfen beispielhaft DE/EN-Namenswerte und tatsächliche Tastatur-, Fokus-, Scroll- und Modusinteraktionen. Keine behauptete vollständige Screenreader- oder native DPI-Messung, keine native Picker-/Plattform-Bedienabnahme und keine Binärfreigabe. Die technische Integration setzt die vollständige exakte Plattform-CI voraus. Die drei ursprünglichen Teilprüfungen wurden nicht als voneinander unabhängige Fremdreviews ausgegeben.


## Abschlussstand und native Restprüfung (27.12.2026)

Die vier zusammenhängenden PRs [#291](https://github.com/MaikHo/MaiksB-Studio/pull/291), [#292](https://github.com/MaikHo/MaiksB-Studio/pull/292), [#293](https://github.com/MaikHo/MaiksB-Studio/pull/293) und [#294](https://github.com/MaikHo/MaiksB-Studio/pull/294) sind integriert. Der geprüfte Produktstand ist [Main 8924688d](https://github.com/MaikHo/MaiksB-Studio/commit/8924688db6657c498ba339ec57e6700829e21cc8), Tree `5a1c207b09d81c7874581e9d09ff5701e52fffca`. Die [exakte PR-CI](https://github.com/MaikHo/MaiksB-Studio/actions/runs/52144695042) und die [separate Main-CI](https://github.com/MaikHo/MaiksB-Studio/actions/runs/52145817955) sind mit allen fünf tatsächlich ausgeführten Pflichtjobs erfolgreich (macOS ARM/Intel, Linux, Windows, Headless). #290 ist technisch geschlossen; die oben dokumentierten Zwischenbefunde sind historisch, keine aktuelle Mängelliste.

Die [native Prüfanleitung](issue-264-active-knowledge-acceptance.md#zusatz-zur-nativen-bedienprüfung-nach-dem-layout-umbau) benennt jetzt die konkreten Bedienwege anhand dieses integrierten Standes. Die physischen Displays und ihre Skalierung, tatsächliche OS-Schrift-/Theme-Wahl, Screenreader-Gesamtfunktion, Kontrastzustände und native Picker bleiben zu prüfen. Dieses Dokument enthält ausschließlich eigene synthetische Renderbilder und keine Aufnahmen der Eigentümergeräte. Das Release-Gate #11 und die gesonderte native Prüfung #250 bleiben unverändert. Keine Freigabe zur Binärveröffentlichung.
