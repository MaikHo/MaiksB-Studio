# Desktop-Oberfläche: ein zusammenhängender Arbeitsbereich (#290)

Teil 1 von [#290](https://github.com/MaikHo/MaiksB-Studio/issues/290). Die visuelle Bedienabnahme ist **noch nicht abgeschlossen**. Ziel ist eine konsistente Wissenswerkbank, kein Sammelsurium von Bedienelementen. Die bestehenden Commands, Zugriffsgrenzen, Editor- und Persistenzregeln bleiben maßgeblich.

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
  dotnet test tests/MaiksB.Studio.Tests -c Release --filter Suite=Visual
```

`VisualLayoutProbe` lädt die Produktionskomposition, öffnet den Einrichtungsdialog über Tastatur, prüft sichtbaren Start und Vorschauwechsel, importiert zwei synthetische Quellen, wählt eine aus, öffnet ein echtes Dokument, führt die Suche aus und rendert die Fenster. Der Test erzeugt PNGs und prüft tatsächliche Bildgrößen. Für die Ausgabe ist ein eigener, leerer Ordner zu verwenden. Die gewohnte Headless-Testkonfiguration bleibt unverändert. Ohne echte Schrift/Skia-Aufnahme oder visuelle Inspektion darf aus einem Test-Pass keine Lesbarkeitszusage abgeleitet werden.

**Offen:** Die reale Aufnahme bei der bisherigen Mindestgröße von 560 × 400 DIP zeigt weiterhin zu wenig Arbeitsfläche, wie das folgende Bild belegt. Bei 900 × 620 DIP bleiben Navigation und Quellenverwaltung noch zu dicht. In der nächsten Etappe müssen Explorer und Quellen zusammengerückt und ein kompakter/einklappbarer Modus insbesondere für kleine Fenster umgesetzt werden. Weitere Module, Dialoge, Editor/Split View, lange Namen, Suchfilter-Popup, Fehler, HiDPI 125/150/200 %, Fokusreihenfolge, Screenreader und Kontrast sind gesondert sichtbar zu prüfen. Native Windows-, macOS- und Linux-Bedienabnahmen führt der Eigentümer selbst durch; Plattform-CI ersetzt sie nicht.

![Offener Restpunkt: Arbeitsfläche bei 560 × 400 DIP, englisch/dunkel](assets/issue-290/06-minimum-restpunkt.png)
