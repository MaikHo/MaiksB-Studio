# Headless-Dispatcher: Vorplattform-Bindung (#267)

## Befund am ursprünglichen Editor-Head

Der lokale Vollprüflauf auf `ae210918` brach 1105/1106 mit `PlatformNotSupportedException` in `Avalonia.Threading.Dispatcher.PushFrame` / `Avalonia.Headless.HeadlessUnitTestSession.DispatchCore` ab; der isolierte Shell-Test bestand. Ein separater lokaler Headless-Lauf reproduzierte den Abbruch (343/344). Die exakte GitHub-CI 51802897975 hatte dagegen alle fünf Jobs grün, darunter 344/344 Headless. Es ist kein belegter Produktfehler im Markdown-Editor aus diesem Stack abzuleiten.

## Reproduzierter Mechanismus

Avalonia 11.3.9 (gelockt):

- [`Dispatcher.UIThread`](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Base/Threading/Dispatcher.cs) cached den ersten Dispatcher auch dann, wenn noch keine Plattform den kontrollierten Loop registriert hat (`NullDispatcherImpl`); `SupportsRunLoops` ist dann false.
- [`HeadlessUnitTestSession.EnsureIsolatedApplication`](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Headless/Avalonia.Headless/HeadlessUnitTestSession.cs) setzt den Cache vor `SetupUnsafe` zurück; die Dienste werden erst anschließend registriert. [`AppBuilder.SetupUnsafe`](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Controls/AppBuilder.cs) ersetzt einen in dieser Lücke bereits angeforderten Dispatcher nicht. [`PushFrame`](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Base/Threading/Dispatcher.MainLoop.cs) wirft bei fehlendem kontrolliertem Loop.
- Eine isolierte Konsolenprobe bestätigte exakt: Zugriff vor Setup → `SupportsRunLoops=false` vor und nach Setup, identischer Dispatcher, `PushFrame` wirft. Normaler Zugriff erst nach Setup → `SupportsRunLoops=true`, `PushFrame` läuft. Der konkrete historische Aufrufer, der den Dispatcher im lokalen Vollsuite-Lauf vorzeitig gelesen hat, ist nicht nachgewiesen. Ein instrumentierter Lauf ohne Korrektur bestand 344/344 und lieferte keinen erneuten Vorplattform-Befund; daher keine Zuordnung zu einem Produkt-Callback behaupten.

## Test-only Korrektur

An der öffentlichen `AfterPlatformServicesSetup`-Grenze der Test-App, vor der App-Instanz und vor ReactiveUI-Einrichtung, wird ein fehlender kontrollierter Loop mittels derselben internen, für die gelockte Avalonia-Version belegten [`ResetBeforeUnitTests`](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Base/Threading/Dispatcher.Queue.cs)-Methode neu gebunden. Ein bereits gültiger Dispatcher wird nicht zurückgesetzt. Fehlende Reset-API, fehlender kontrollierter Loop nach dem Rebind oder falscher Thread brechen die Tests ab. Kein automatischer Retry eines fehlgeschlagenen Tests, keine veränderte Produkt-UI, keine gelockerten Assertions und kein Versionswechsel. Bei Avalonia-Upgrade muss der Regressionstest die private API erneut bestätigen.

Der neue Test `HeadlessDispatcherBindingTests.PlatformSetupRebindsOnlyThePrematureFallbackAndActuallyPumpsTheAsyncTest` erzwingt die verfrühte Dispatcher-Anfrage vor der nativen Headless-Plattforminitialisierung in zwei sequenziellen Sessions. Negativ: die unveränderte Upstream-Initialisierung wirft beim tatsächlichen asynchronen Pump. Positiv: korrigierte Test-App, kontrollierter Loop, Task-Fortsetzung über `Dispatcher.Post` am tatsächlichen Testthread, gesundes Dispatcherobjekt bleibt unverändert. Die erwartete Negativprobe kann First-Chance-Zeilen für `PlatformNotSupportedException` schreiben; diese sind kein fehlgeschlagener Test. Der normale Testlauf muss weiterhin alle fachlichen Assertions tatsächlich ausführen. Die Session-Bereinigung läuft ausdrücklich getrennt vom Dispatch-Worker, weil dessen CompletionSource Inline-Fortsetzungen erlaubt und Dispose den Worker synchron joined; so wird ein Self-Join ausgeschlossen.

## Lokales Ergebnis

Linux x64 / .NET SDK 10.0.404: gelockter Restore und Release-Build erfolgreich (bekannte AVLN3001), die Vorversion des neuen Regressionstests bestand 1/1 und die vollständige Solution 1107/1107 (800 Desktop, 307 Core), einschließlich des zuvor fehlgeschlagenen `RealDocumentButtonOpensWritableDraftAndRequiresExplicitDiscard`. Nach unabhängigem Review wurde die Session-Bereinigung separat abgesichert; der finale Prüfstand wird im PR ausgewiesen. Der separate Headless-Lauf und CI am neuen Head werden separat nachgewiesen. Keine native Sichtprüfung oder Release-Freigabe. Eigentümerentscheidung zur Integration bleibt erforderlich.
