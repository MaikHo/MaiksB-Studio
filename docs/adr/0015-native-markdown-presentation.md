# ADR 0015: Begrenzte native Markdown-Darstellung

**Status:** Vorgeschlagen für Issue #24

**Datum:** 2026-12-06

## Kontext

`MarkdownDocument` hält UI-neutralen Text. `MarkdownDocumentPresenter` ist die vorhandene Avalonia-Übergabe; bisher erzeugte `SafeMarkdownView` nur flache Textblöcke, verlor Inline-Formatierung und ließ unbekannte Blocktypen still verschwinden. #24 verlangt eine nützlichere lokale Darstellung ohne aktive Links, externe Loads, HTML-Ausführung oder Framework-/Paketwechsel.

## Entscheidung

Der Parser bleibt Markdig 1.6.0. Die Pipeline schaltet HTML ab und aktiviert gezielt nur `UsePipeTables`; weitere Erweiterungspakete werden nicht verwendet. `MarkdownDocumentRenderer` liegt in `Views` und projiziert den Markdig-AST ausschließlich in native Avalonia-Text-, Border-, Grid- und Layoutcontrols. Das ViewModel behält nur `SelectedDocument`; lokalisierte Fallbacktexte werden über den Presenter gebunden.

Absätze und Überschriften unterstützen Bold, Italic, Inline-Code und explizite Zeilenumbrüche. Fenced/indented Code wird als wörtlicher, nicht umbrochener Monospace-Text angezeigt. Verschachtelte Listen erhalten Marker und Startnummern. Pipe-Tabellen werden als echte Grids mit pro-Spalte ausgerichtetem Zelltext dargestellt. Links bleiben Labeltext, Bilder erhalten einen lokalen Platzhalter; HTML bleibt deaktiviert/literal und Mermaid bleibt Code. Es gibt keine Hyperlink-, Image-, Button-, Process- oder URI-Öffnung im Markdown-Baum.

Die Ausgabe ist vorsorglich begrenzt: höchstens 512 Block-/Listenelemente, 8 Verschachtelungsebenen, 256 Inline-Knoten pro Dokument und 128 Tabellenzellen. Überschreitungen zeigen einen lokalisierten Hinweis, unbekannte AST-Knoten eine sichtbare Meldung plus höchstens 240 Zeichen Quellfragment. Diese Grenzen schützen die Control-Erzeugung; sie sind keine Renderer-Vollständigkeitszusage. Nach Parser-Erweiterungen oder neuen AST-Typen ist die Fallback-Abdeckung erneut zu prüfen.

## Alternativen

- **Markdown.Avalonia.Tight 11.0.3:** MIT, kompatibel mit Avalonia 11; zusätzlich nötig wären ColorDocument.Avalonia und ColorTextBlock.Avalonia. Das bringt weitere Rendering-/Syntaxdarstellungsabhängigkeiten, obwohl das vorhandene Markdig und native Avalonia-Controls den geforderten Umfang abdecken. Kein Paket wurde ergänzt. [NuGet](https://www.nuget.org/packages/Markdown.Avalonia.Tight/11.0.3)
- **MarkView.Avalonia 12.4.1:** MIT, benötigt Avalonia ab 12.1.4 und Markdig; das Projekt verwendet Avalonia 11.3.9. Die Abhängigkeit würde einen Frameworkwechsel sowie einen größeren Funktionsumfang (unter anderem aktive Rendererfeatures) voraussetzen. Beides liegt außerhalb von #24. [NuGet](https://www.nuget.org/packages/MarkView.Avalonia/12.4.1)
- **Eigenes Markdown-Parsing:** verworfen. Markdigs AST liefert die notwendige Struktur; ein weiterer Parser würde Grammatik und Sicherheitsfläche duplizieren.

## Folgen und Grenzen

Es gibt keine Paket-, Schema- oder Frameworkänderung. Der Renderer lädt keine externen Links oder Bilder und führt weder HTML noch Skripte oder Mermaid aus. Die Tests prüfen synthetische AST-/Textfixtures, native Controltypen, sichtbare Inhalte, Begrenzungen und das vorhandene Headless-Binding. Ein Headless-Test beweist keine native GUI-Darstellung auf jedem Betriebssystem. Interne Navigation über einen expliziten Klick bleibt ein gesondertes Arbeitspaket und ist hier nicht implementiert.
