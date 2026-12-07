# Nachprüfung Offline-Explorer · v1.0

**Geprüfter Produktstand:** [`82bd2170c2e76e366e05e60a063af936ba10b80a`](https://github.com/MaikHo/MaiksB-Studio/tree/82bd2170c2e76e366e05e60a063af936ba10b80a) (Produktcode von `271a47d…`). Ergänzung zum [Abnahmebericht v1.0](abnahme-offline-explorer-v1.md), keine neue Funktions-, Sicherheits- oder Releasefreigabe. Die [native Checkliste samt Fixture](offline-explorer-manuelle-abnahme.md) und die [Vorbereitung zu #64](lesezeichen-entscheidungsvorbereitung.md) sind getrennt.

## Linux-Headless: Warum kann `CanExecute` noch `false` sein?

Der einmalige Befund am [historischen PR-Stand `68f854b…`](https://github.com/MaikHo/MaiksB-Studio/blob/68f854b3e64361df86a94966ab325897e274ab93/tests/MaiksB.Studio.Tests/SourceBrowsingHeadlessTests.cs#L665-L688) war eine unmittelbare `CanExecute(second)`-Abfrage. Vor dieser Assertion war der tatsächliche Buttonparameter bereits `second`. Der alte Lauf erfasste aber weder die Auswahl im ViewModel noch den eigenen `IsExecuting`-Zustand des Commands. Daher lässt sich sein konkretes Interleaving nicht rückwirkend beweisen.

Die [Command-Verdrahtung](../src/MaiksB.Studio/ViewModels/SourceBrowserViewModel.cs#L55-L67) lässt einen Öffnungsvorschlag nur bei freiem Window-Lifecycle und ausgewähltem Kandidaten zu. [ReactiveUI 20.1.1](https://github.com/reactiveui/ReactiveUI/blob/20.1.1/src/ReactiveUI/ReactiveCommand/ReactiveCommand.cs#L725-L762) kombiniert das zusätzlich mit seinem eigenen `!IsExecuting`. Die [Ende-Meldung](https://github.com/reactiveui/ReactiveUI/blob/20.1.1/src/ReactiveUI/ReactiveCommand/ReactiveCommand.cs#L820-L845) wird getrennt von dem durch `ToTask` beobachteten Ergebnis übermittelt. Der [Avalonia-Scheduler 11.3.9](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.ReactiveUI/AvaloniaScheduler.cs#L36-L72) kann auf `Background` zustellen; `RunJobs(Loaded)` garantiert dieses niedrigere Prioritätsniveau nicht.

**Deterministisch gezeigt, ohne Sleeps oder Retry:**

1. Separate Avalonia-Headless-Probe hielt nur die Rx-Ausgabe zurück. `ToTask` lieferte das Ergebnis, der Anwendungszustand war frei, und eine Auswahl lag vor. `IsExecuting` blieb bis zur Zustellung wahr und `CanExecute` falsch. Eine zweite Probe bestätigt am echten Dispatcher: `RunJobs(Loaded)` verarbeitet einen `Background`-Job nicht.
2. Im ursprünglichen UI-Test wurde testweise dieselbe Ausgabeschranke beim Ende des ersten Öffnens gesetzt. Am zweiten Dokument: `SelectedCandidate == second`, `CommandParameter == second`, `Operations.IsBusy == false`, `Command.IsExecuting == true`, `ICommand.CanExecute(second) == false`. Nur die Scheduler-Zustellung freigegeben: `IsExecuting == false`, `CanExecute == true`; anschließend öffnete das zweite Dokument und wurde gerendert. Dieses kontrollierte Ergebnis bestand am integrierten und am historischen Stand.
3. Mit derselben Schranke und der ursprünglichen, sofortigen `Assert.True(CanExecute)` schlug der Test erwartungsgemäß an dieser Stelle fehl. Nach Rücknahme der Negativänderung bestanden die drei fokussierten Diagnosen. Auf dem **unveränderten** Produkt-/Teststand liefen 258/258 Tests (104 Core, 154 Desktop) separat grün. Linux x64, SDK 10.0.404; das ist weder native GUI-Abnahme noch ein Beweis, welches Scheduling der einmalige historische Lauf tatsächlich hatte.

**Bewertung:** Plausible und reproduzierte Test-Race-Klasse, kein nachgewiesener fachlicher Hänger. Der Test sollte künftig die nächste beobachtete Command-Bereitschaft abwarten, nicht nur den Lifecycle-Idle-Zustand. Kein zusätzlicher Sleep, pauschaler Retry oder erzwungenes globales Dispatcher-Draining als Ersatz. Im Diagnose-PR bleibt der reguläre Test unverändert; die Probe liegt als [Testdatei](fixtures/CommandReadinessDiagnosticTests.cs) und [Patch](fixtures/headless-gated-reproduction.patch) bei. Der getrennte macOS-Presenter-Binding-Befund aus #24 ist nicht dieselbe Ursache.

## Browse-Pfad: Zeit und Speicher

Linux x64 / ext4, .NET SDK 10.0.404. Zwei Serien, je Größe ein eigener Prozess mit vier Aufwärm- und 25 gemessenen Wiederholungen pro Schritt. Synthetische Quelle: kurze Link-/Zieldateien plus Markdown-Dateien um 1.000 Byte in Unterordnern. Erzeugung und Workspace-Setup nicht in den Zeiten. Realer SQLite-Grant, realer Scanner und derselbe Core-Use-Case wie in der App. Cache warm, kein Avalonia-Layout, Renderer, native Interaktion, Netzlaufwerk oder gleichzeitige Last gemessen. Keine Hardware- oder Plattformprognose.

| Markdown-Dateien | Schritt | Median ms (Spanne) | p95 ms (Spanne) | Median Managed-Allokation MiB (Spanne) |
| ---: | --- | ---: | ---: | ---: |
| 100 | Auswahl | 1,3–1,4 | 2,1–2,7 | 0,22–0,22 |
| 100 | Öffnen | 1,9–1,9 | 2,7–3,9 | 0,26–0,26 |
| 100 | Link | 1,7–1,7 | 2,9–3,5 | 0,26–0,26 |
| 100 | Zurück | 1,7–1,8 | 2,6–3,4 | 0,26–0,26 |
| 1.000 | Auswahl | 11,3–12,4 | 15,2–15,3 | 1,84–1,84 |
| 1.000 | Öffnen | 12,3–12,3 | 17,0–20,2 | 1,88–1,88 |
| 1.000 | Link | 11,8–13,0 | 19,0–20,9 | 1,88–1,88 |
| 1.000 | Zurück | 12,0–12,0 | 17,8–23,9 | 1,88–1,88 |
| 10.000 | Auswahl | 58,2–59,3 | 71,4–90,1 | 18,11–18,11 |
| 10.000 | Öffnen | 60,2–61,4 | 78,5–81,3 | 18,15–18,15 |
| 10.000 | Link | 61,6–63,5 | 74,2–90,3 | 18,15–18,15 |
| 10.000 | Zurück | 59,7–62,6 | 79,0–94,6 | 18,15–18,15 |

`p95` ist der 24. geordnete von 25 Werten, nicht eine Aussage über Produktionslatenz. Speicher ist Prozess-allokiertes Managed-Volumen des einzelnen Vorgangs, nicht bleibender Heap; Peak-RSS der Gesamtprozesse lag je nach Quelle grob bei 45, 50 und 63 MiB. Linkmessung enthält relative Auflösung plus Öffnung (das echte UI löst relative Links schon bei der Projektion auf); Rückweg enthält die historische Kandidatensuche plus Öffnung. Auswahl misst den Core-Listenpfad, nicht das Scrollen oder Anklicken in Avalonia.

Pro Folge **Auswahl → Öffnen → Link → Zurück**: vier vollständige Quellenlisten und drei gezielte Markdown-Leseaufrufe, keine FTS-Schreibwirkung. Alle Kandidatenlisten waren vollständig, auch genau am 10.000-Dateien-Limit. [Core OpenAsync](../src/MaiksB.Studio.Core/Sources/BrowseSourceDocuments.cs#L101-L141) listet vor jeder Öffnung neu und prüft Grants mehrfach, um Kandidat und Freigabe aktuell zu halten. Der annähernd gleiche Allokationsanteil pro Phase bei 10.000 Dateien und die vier gezählten Listen erklären, warum auch Link und Zurück skalieren wie die erneute Auflistung. Die Laufzeit wächst im Versuch, aber nicht proportional in allen Größen. Mehr isolierte Profile wären für eine Kausalaufschlüsselung nötig.

**Entscheidung:** Noch nichts optimieren. Die gemessenen 59–64 ms Median für die drei Wege mit Textöffnung am oberen Limit sind Core-Zeiten; zuerst das Nutzergefühl mit der nativen Checkliste und gegebenenfalls einem großen, synthetischen Bestand auf dem Zielgerät prüfen. Falls dort ein konkretes Problem bestätigt wird, separate Messung von Dateisystemlauf, Listenkopie und Rendering. Eine spätere schnellere Kandidatenprüfung muss Scope, revalidierten Grant, Pfad-/Kandidatengrenzen, fehlende/uneindeutige Ziele und Race-/Widerrufsverhalten nachweisbar erhalten. Sie darf #26 nicht vorgreifen.

[Reproduktionsprojekt und Rohdaten](../tools/offline-explorer-benchmark/README.md).

## Verantwortung des SourceBrowserViewModels

615 Zeilen am Prüfstand. Das ViewModel hält bindbaren Quellen-/Kandidatenstatus, Command-Bereitschaft, Lade-/Öffnungsgeneration, Anzeigeepoche und den begrenzten Rückweg. Der Lifecycle koordiniert Fensteroperationen, Core überprüft Autorisierung und aktuelle Kandidaten, Infrastructure liest Metadaten/Datei, der Presenter rendert. Kein Anlass für eine weitere Zerlegung nur wegen der Zeilenzahl. Neue dauerhafte Aufgaben wie #64 dürfen jedoch weder SQLite noch Backup/Restore oder Quellenidentität als zweite Verantwortung in dieses ViewModel tragen; die fachliche Bookmark-Entscheidung ist noch nicht erteilt.

## Abgrenzung

Keine Produktdatei oder Laufzeitabhängigkeit geändert, keine Optimierung. Das Skript zur Test-Wissensbasis wurde unter Linux syntax- und inhaltsgeprüft, die Anwendung für diese Checkliste noch nicht nativ auf macOS oder Linux angeklickt. #25, #26, #11, IDE-Previewer und formelle Produktfreigabe bleiben unberührt.
