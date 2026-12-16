# Issue #120: eigenständiges lokales Chat-Panel

Dieser Slice ergänzt ein direkt instanziierbares Avalonia-Control mit ReactiveUI-ViewModel für genau eine ausdrücklich abgesendete Eingabe. Provider- und Modellwahl verwenden den bestehenden `TextModelProviderCatalog`; Modellabfrage und Send werden jeweils erst durch den zugehörigen Button ausgelöst. Der Send-Command ruft ausschließlich den vorhandenen `StreamTextModelRequest` auf. Ausgabe bleibt Klartext in einem read-only Textfeld.

Das Panel besitzt keine Shell-Route und keinen Produktions-Composition-Eintrag. Ein Host kann es mit bereits gebundenem Providerkatalog, `StreamTextModelRequest` und UI-Dispatcher instanziieren. Auswahl oder Anzeigen des Controls sendet keine Promptanfrage. Der Hinweistext sagt aus, dass erst der Send-Klick den Prompt an den ausgewählten lokalen Provider übergibt; ein Localhost-Endpunkt belegt weder den tatsächlichen Inferenzprozess noch dessen Serverprotokolle.

Der ViewModel-Epochenzähler verwirft Ergebnisse nach Abbruch, Providerwechsel oder Paneldeaktivierung. Fragments und Status werden am Dispatcher publiziert. Fehler zeigen ausschließlich lokalisierte sichere Kategorien. Das Control verarbeitet Markdown, HTML oder Links nicht aktiv.

Abgrenzung: kein Verlauf, RAG, Quellen-/Dateizugriff, Cloud/Fallback, persistente Speicherung, Shell-Einbindung oder Release. Die Headless-Probe verwendet ausschließlich einen synthetischen Provider und prüft das echte eigenständige Control, explizite Eingabeübergabe, DE/EN-Labels und Klartextausgabe.
