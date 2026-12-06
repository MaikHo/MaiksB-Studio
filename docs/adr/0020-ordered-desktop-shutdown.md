# ADR 0020: Geordneter Desktop-Shutdown

- **Status:** Angenommen für #47
- **Datum:** 2026-12-06
- **Ausgangsstand:** `e1f3e34b1d8e0e4d2de78847971dd92d6eb0af07`

## Kontext und Aufrufkette

`App` erstellt den Microsoft-DI-Provider und setzte ihn bisher direkt am synchronen `Exit`-Event frei. `MainWindow.Closing` deaktivierte synchron `WorkspaceOperationLifecycle`; `Closed` startete danach `SourceManagerViewModel.DisposeWatchersAsync()` unbeobachtet. Damit gab es keinen nachweisbaren geordneten Übergang zwischen Fenster, aktiven Commands, native Picker-Tasks, Workspace-Ressourcen und Provider. Die Workspace-Session ist ein fachlicher Port ohne Dispose-Vertrag; die an sie gebundenen `IWorkspaceResources` besitzen Watcher und Reconciler. Der Owner wird weiterhin einmal durch `WorkspacePresentationContext` gehalten.

Avalonia **11.3.9** wurde anhand des gelockten NuGet-Quellcodes und der offiziellen Referenz geprüft. `IClassicDesktopStyleApplicationLifetime.ShutdownRequested` ist der erste abbrechbare Pfad für Plattform-/OS-Anfragen. `ClassicDesktopStyleApplicationLifetime.DoShutdown` löst `ShutdownRequested` bei `TryShutdown`, aber nicht bei erzwungenem programmgesteuertem `Shutdown()` aus; das erzwungene Schließen ignoriert Fenster-Cancel. Das automatische `HandleWindowClosed` fährt bei `OnExplicitShutdown` nicht herunter. `Window.ShouldCancelClose` liest `WindowClosingEventArgs.Cancel`; das normale programmatische `Window.Close()` respektiert es ebenfalls. Deshalb darf die Anwendung `Shutdown()` erst nach ausdrücklicher Freigabe des Fenster-Adapters und bestätigter Drain verwenden. Avalonia-Quellen: [Window 11.3.9](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Controls/Window.cs), [IClassicDesktopStyleApplicationLifetime 11.3.9](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Controls/ApplicationLifetimes/IClassicDesktopStyleApplicationLifetime.cs), [ClassicDesktopStyleApplicationLifetime 11.3.9](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Controls/ApplicationLifetimes/ClassicDesktopStyleApplicationLifetime.cs); offizielle [ShutdownRequested-Referenz](https://api-docs.avaloniaui.net/docs/E_Avalonia_Controls_ApplicationLifetimes_IClassicDesktopStyleApplicationLifetime_ShutdownRequested) und [Application lifetimes](https://docs.avaloniaui.net/docs/fundamentals/application-lifetimes).

## Entscheidung und Reihenfolge

Die Composition Root verdrahtet genau einen kleinen `DesktopShutdownCoordinator` für dieselbe pro Fenster geteilte `WorkspaceOperationLifecycle` und den unveränderten aktuellen Ressourcen-Owner. Die Shell erfindet keinen zweiten Lifecycle. `MainWindow` ist nur Event-Adapter; es bricht Close ab und meldet den Request an `App`. `App` behandelt zusätzlich `ShutdownRequested` und setzt `ShutdownMode.OnExplicitShutdown`, damit ein unkontrollierter letzter Window-Close die Prozesslebensdauer nicht vorzeitig beendet.

Der Coordinator führt pro Fenster jeweils höchstens einen laufenden Versuch aus; gleichzeitige Close-Anfragen teilen das gleiche Task-Ergebnis. In Reihenfolge:

1. Auf dem UI-Dispatcher den aktuellen Owner erfassen und `WorkspaceOperationLifecycle` deaktivieren. Das invalidiert sofort Session-/Apply-Guards und löst Cancellation aus.
2. Die tatsächliche alte Operation, den unveränderlichen native-Picker-Slot und `IWorkspaceResources.StopWatchersAsync()` drainieren. Ein abgebrochener Command bedeutet ausdrücklich nicht, dass der native Dialog beendet ist.
3. Erst nach bestätigtem Ende aller drei Pfade den Ressourcen-Owner mit `DisposeAsync()` final freigeben.
4. Danach autorisiert `App` das Fenster und ruft Avalonias erzwungenen `Shutdown()` auf. Der Provider wird genau einmal in `Exit` entsorgt.

Gesamtbudget für den asynchronen Drain und finalen Dispose: **10 Sekunden**. Läuft das Budget vor Beginn des finalen Owner-Dispose aus oder schlägt Stop/Drain fehl, bleibt das Fenster offen; der unverbrauchte Owner und die Operationen werden über die bestehenden Aktivierungswege wieder freigegeben. Ein alter Picker bleibt durch den gemeinsamen Picker-Slot gesperrt, bis dessen Task samt produktiver Fehlerbeobachtung wirklich endet. Ein weiterer bewusster Close-Request kann einen neuen Versuch starten. Die nicht abbrechbaren nativen Dialoge werden nicht künstlich geschlossen. Nach bereits bestätigtem Operations-, Picker- und Watcher-Drain ist ein Fehler/Timeout nur beim terminalen Owner-Dispose kein Grund zur Wiederaktivierung: es gibt dann keine aktiven Ressourcen-Kinder mehr; der Fehler bleibt beobachtet und wird generisch protokolliert, anschließend fährt die App fort.

Synchron werfende Präsentationsbeobachter werden durch `WorkspaceOperationLifecycle.Deactivate` bereits gesammelt und nach Invalidierung/Cancellation zurückgemeldet. Der Coordinator wartet trotzdem die Drain-Aufgaben ab; bei Fehlern vor finaler Ressourcenfreigabe bleiben Close und Provider-Disposal aus. Exceptions werden ohne Meldungstext protokolliert, damit keine Pfade oder Adapterdetails in Logs gelangen. Die Routine wartet niemals synchron auf eine Task und verwendet kein `async void`.

## Alternativen

- **`Closed` plus Fire-and-forget:** verworfen, da Provider/Prozess früher enden und Taskfehler unbeobachtet bleiben können.
- **`async void Closing` oder synchrones Warten:** verworfen, weil Avalonia ein synchrones Event hat und UI-Deadlocks/ungefangene Fehler entstehen können.
- **Nur `ShutdownRequested`:** unvollständig, weil der normale Fensterschließen-Pfad separat `Closing` auslöst.
- **Direktes `Shutdown()` ohne `OnExplicitShutdown`/Freigabe:** verworfen; 11.3.9 erzwingt dabei das Schließen und ignoriert Cancel.
- **Neue allgemeine Host-/Eventbus-Infrastruktur:** unnötig; Composition Root verbindet existierende Owner und Lifecycle direkt.

## Grenzen und Tests

`CancellationTokenSource.Cancel()` ruft registrierte Callbacks synchron auf. Callbacks im bestehenden Operation-Lifecycle müssen kurz und nicht blockierend sein; das Budget kann einen bereits synchron blockierten UI-Callback nicht präemptieren. `WaitAsync` blockiert den UI-Thread nicht, aber ein nicht antwortender UI-Dispatcher kann keine UI-Übergabe ausführen. Avalonia kann einen OS-/Session-Shutdown trotz seines ersten Cancel-Hooks schließlich erzwingen; Prozessabbruch und Stromverlust sind außerhalb der Garantie. Es gibt keine SQLite-Rollback- oder Transaktionszusage: ein bereits begonnener Commit kann abgeschlossen sein, auch wenn die UI nach Cancellation nichts mehr übernimmt.

`DesktopShutdownCoordinatorTests` prüft wiederholten Request, aktiven blockierenden Task, kontrolliertes Zeitprovider-Timeout ohne spät erfolgende UI-Übernahme, verzögertes und fehlerhaftes Watcher-Stoppen, terminalen Dispose-Fehler sowie einen nach Cancellation erst verspätet faultenden nativen Picker. Ein Avalonia-Headless-Test prüft den echten `Closing`-Adapter, wiederholte Close-Anfragen und die explizite Freigabe. Diese Tests beweisen keinen nativen Windows-, macOS- oder Linux-Dialog-/OS-Shutdown.
