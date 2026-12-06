# ADR 0022: Begrenzte native Markdown-Darstellung

**Status:** Vorgeschlagen für Issue #24

**Datum:** 2026-12-06

## Kontext

`MarkdownDocument` hält UI-neutralen Text. `MarkdownDocumentPresenter` ist die vorhandene Avalonia-Übergabe; bisher erzeugte `SafeMarkdownView` nur flache Textblöcke, verlor Inline-Formatierung und ließ unbekannte Blocktypen still verschwinden. #24 verlangt eine nützlichere lokale Darstellung ohne aktive Links, externe Loads, HTML-Ausführung oder Framework-/Paketwechsel.

## Entscheidung

Der vorhandene Parser Markdig 1.6.0 (BSD-2-Clause laut [DEPENDENCIES.md](../../DEPENDENCIES.md) und [NuGet-Galerie](https://www.nuget.org/packages/Markdig/1.6.0)) bleibt bestehen. Die Pipeline schaltet HTML ab und aktiviert gezielt nur `UsePipeTables`; weitere Erweiterungspakete werden nicht verwendet. `MarkdownDocumentRenderer` liegt in `Views` und projiziert den Markdig-AST ausschließlich in native Avalonia-Text-, Border-, Grid- und Layoutcontrols. Das ViewModel behält nur `SelectedDocument`; lokalisierte Fallbacktexte werden über den Presenter gebunden.

Absätze und Überschriften unterstützen Bold, Italic, Inline-Code und explizite Zeilenumbrüche. Fenced/indented Code wird als wörtlicher, nicht umbrochener Monospace-Text angezeigt. Verschachtelte Listen erhalten Marker und Startnummern. Pipe-Tabellen werden als echte Grids mit pro-Spalte ausgerichtetem Zelltext dargestellt. Links bleiben Labeltext, Bilder erhalten einen lokalen Platzhalter; HTML bleibt deaktiviert/literal und Mermaid bleibt Code. Es gibt keine Hyperlink-, Image-, Button-, Process- oder URI-Öffnung im Markdown-Baum.

Codeflächen und Tabellenkopf setzen keine festen Farben. Sie erben die Vordergrund-/Flächenfarben des aktuell aufgelösten Fluent-Themes; Tabellenköpfe sind zusätzlich semibold. Dadurch bleibt die normale Textfarbe auf der jeweiligen Theme-Fläche kontrastreich, auch im Dark-Theme. Ein Avalonia-Fluent-Headless-Test zeigt das tatsächliche Control-Tree in Light und Dark und misst die effektiven Text-/Flächenfarben für Inline-Code, Codeblock und Tabellenkopf gegen 4,5:1. Das ist ein Regression-Richtwert für normale Schrift, keine WCAG-Konformitätsaussage und kein nativer Desktopnachweis.

Die Ausgabe hat ein gemeinsames Budget von 512 Markdig-AST-Knoten pro Dokument. Gezählt werden Blöcke, Listeneinträge und deren direkte Kinder, Tabellenzeilen und -zellen sowie Inline-Knoten; die Kosten verschachtelter Inhalte laufen gegen dasselbe Budget. Eine einzelne Tabelle darf zusätzlich höchstens 128 Zellen enthalten. Die Traversierung ist auf 8 Verschachtelungsebenen begrenzt. Wird eine Grenze erreicht, erscheint ein lokalisierter Hinweis und die weitere Darstellung stoppt; eine zu große Tabelle erhält einen sichtbaren Fallback mit höchstens 240 Zeichen Quellfragment. So kann weder ein großes Listenelement noch eine Folge kleiner Tabellen die Layout-Erzeugung durch Umgehen eines Teilbudgets unbegrenzt fortsetzen. Diese Grenzen schützen die Control-Erzeugung; sie sind keine Renderer-Vollständigkeitszusage. Der Markdig-Parse verarbeitet weiterhin das bereits durch den Scanner begrenzte Dokument (maximal 1 MB); ein Parser- oder Dateisystem-Sandboxversprechen wird nicht behauptet.

## Alternativen

- **Markdown.Avalonia.Tight 11.0.3:** Die NuGet-Galerie kennzeichnet das Paket als MIT-lizenziert und listet für sein `net6.0`-Asset Avalonia >=11.0.0 sowie ColorDocument.Avalonia >=11.0.3 und ColorTextBlock.Avalonia >=11.0.3. Die beiden Zusatzpakete werden ebenfalls als MIT geführt ([Tight 11.0.3](https://www.nuget.org/packages/Markdown.Avalonia.Tight/11.0.3), [ColorDocument.Avalonia](https://www.nuget.org/packages/ColorDocument.Avalonia/11.0.3), [ColorTextBlock.Avalonia](https://www.nuget.org/packages/ColorTextBlock.Avalonia/11.0.3)). Das wäre mit der Avalonia-11-Familie vereinbar, brächte aber zwei weitere transitive Renderingpakete und deren Renderingverhalten in die Inertheits-/Lizenzprüfung. Eine geöffnete [Upstream-Implementierung des Standard-Hyperlink-Commands](https://raw.githubusercontent.com/whistyun/Markdown.Avalonia/b7ed9d2cef64c93384bb5de4635da7f725caf62b/Markdown.Avalonia.Tight/Utils/DefaultHyperlinkCommand.cs) startet einen registrierten Plattformhandler (`Process.Start`); dieser Commit wird nicht als Beleg für das gebaute 11.0.3-Paket behandelt, zeigt aber, warum für die Inertheit eine exakte Paket-/Handlerprüfung oder explizite Deaktivierung nötig wäre. Das vorhandene Markdig und native Avalonia-Controls decken den gewählten Umfang ohne diese zusätzliche Abhängigkeits- und Handlergrenze ab; kein Paket wurde ergänzt.
- **MarkView.Avalonia 12.4.1:** Die NuGet-Galerie kennzeichnet es als MIT und listet `net10.0` mit Avalonia >=12.1.4 und Markdig >=1.4.1. MaiksB-Studio verwendet weiterhin Avalonia 11.3.9; damit ist diese Version inkompatibel ohne Frameworkwechsel. Der beschriebene Funktionsumfang umfasst unter anderem HTML-Teilmenge, Links, Bilder, Mermaid und weitere Erweiterungen, die diesen inerten Slice überschreiten ([NuGet 12.4.1](https://www.nuget.org/packages/MarkView.Avalonia/12.4.1)). Kein Paket wurde ergänzt.
- **Eigenes Markdown-Parsing:** verworfen. Markdigs AST liefert die notwendige Struktur; ein weiterer Parser würde Grammatik und Sicherheitsfläche duplizieren.

## Folgen und Grenzen

Es gibt keine Paket-, Schema- oder Frameworkänderung. Der Renderer lädt keine externen Links oder Bilder und führt weder HTML noch Skripte oder Mermaid aus. Die Tests prüfen synthetische AST-/Textfixtures, native Controltypen, sichtbare Inhalte, Begrenzungen, Light-/Dark-Theme-Kontrast und das echte DocumentView-Headless-Binding. Ein Headless-Test beweist keine native GUI-Darstellung auf jedem Betriebssystem. Interne Navigation über einen expliziten Klick bleibt ein gesondertes Arbeitspaket und ist hier nicht implementiert; dieser PR schließt Issue #24 daher nicht vollständig.

## IDE-Previewer und manuelle Prüfung

Im aktuellen Cloud-Workspace ist keine Avalonia-fähige IDE bzw. Previewer-Extension installiert; ein IDE-Previewer-Lauf wurde daher nicht behauptet. Avalonias [offizielle Preview-Dokumentation](https://docs.avaloniaui.net/docs/app-development/xaml-preview-and-design-settings) beschreibt Rider mit AvaloniaRider, Visual Studio mit der Avalonia-Extension und VS Code mit der Avalonia-Erweiterung; der Previewer benötigt ein eigenständiges Desktop-Executable.

Reproduzierbare manuelle Abnahme in einer solchen IDE:

1. Das Repository öffnen, `MaiksB.Studio` als Desktop-Executable wählen und `dotnet restore MaiksB.Studio.sln --locked-mode` sowie `dotnet build src/MaiksB.Studio/MaiksB.Studio.csproj --configuration Release --no-restore` ausführen.
2. `src/MaiksB.Studio/Views/DocumentView.axaml` im XAML-Editor öffnen. In Rider **Editor and Preview**, in Visual Studio **Split View** bzw. in VS Code **Avalonia: Show preview** aktivieren und erneut bauen.
3. Prüfen, dass DocumentView und der native Presenter ohne XAML-/Konstruktionsfehler angezeigt werden. Da das Projekt absichtlich keine Design-Time-Document-VM oder gerenderte Beispieldaten registriert, darf die Dokumentfläche im IDE-Preview leer sein; das ist kein Inhaltstest. Es wurde kein Parameterlos-/Preview-Fallback im Produktionscode ergänzt.
4. Für die tatsächliche Darstellung das Desktop-Executable mit einem lokalen synthetischen Markdown-Dokument im ausdrücklich ausgewählten Testworkspace starten. Überschriften, Inlineformatierung, Listen, Tabelle und Code müssen sichtbar sein; Links sind nicht aktiv, Bilder bleiben Platzhalter, HTML und Mermaid werden nicht ausgeführt. Keine externen URLs öffnen oder abrufen.

Der IDE-Previewer prüft hier XAML-Konstruktion und Layout, nicht die Markdig-Outputsemantik. Die AST-/Inertheits-Assertions und das Avalonia-Headless-Binding sind separate automatisierte Nachweise; keines davon wird als IDE-Previewer-Lauf ausgegeben.
