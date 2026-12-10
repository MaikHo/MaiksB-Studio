# ADR 0019: Gemeinsame Fenster-Operations- und Picker-Lebensdauer

**Status:** Vorgeschlagen für Issue #46

**Datum:** 2026-12-06

## Kontext

Workspace-, Quellen-, Such- und Dokumentmodule teilen pro Fenster bereits eine `WorkspaceOperationLifecycle`-Instanz. Sie serialisiert Aktivierung, Busy/CanExecute, Cancellation und die `WorkspaceOperationSession`; Core bleibt für Grants, Workspace-Scope und Dokumentrevisionen autoritativ. ReactiveCommand stellt den Zustand eines einzelnen Commands bereit, aber keine Exklusivität zwischen verschiedenen Modulcommands. `WhenActivated` entsorgt UI-Subscriptions; es besitzt oder beendet keine laufenden Tasks.

Avalonias `OpenFolderPickerAsync` und `SaveFilePickerAsync` bieten keinen CancellationToken, mit dem ein offener nativer Dialog zuverlässig beendet werden kann. `.NET Task.WaitAsync(token)` beendet das Warten des Aufrufers, nicht die Picker-Task. Bei Deaktivierung wird daher der alte Command abgebrochen und darf kein Ergebnis mehr anwenden, während die native Picker-Task noch offen sein kann. Vor dieser Korrektur konnte eine neue Aktivierung bereits einen zweiten Picker starten.

## Entscheidung

Die vorhandene fenstergebundene `WorkspaceOperationLifecycle` besitzt genau einen Picker-Slot als `Task`-Abschlussbarriere. Workspace-, Quellen- und Notizenmodule starten ihre Folder- beziehungsweise Save-File-Picker über dieselbe Reservierungslogik. Die Save-File-Operation spezialisiert den vorhandenen Pfad-Lebensdauerwrapper, sodass kein zweiter Slot und kein weiterer Shell-Lifecycle nötig wird. Die Logik reserviert den Slot am UI-Dispatcher, startet dort die jeweilige ReactiveUI-Interaction und hält den Slot über die gesamte Picker-Task hinweg.

`NativePathPickerOperation.AwaitSelectionAsync` ist die gemeinsame Beobachtungsgrenze der Folder- und Save-File-Picker. Bei normaler Auswahl oder normalem Fehler wird ihr Abschluss erst nach beendetem `await` signalisiert. Wenn Cancellation den Aufrufer vom noch offenen nativen Dialog löst, wird die spätere Auswahl verworfen und eine Fortsetzung konsumiert die späte Task-Exception, bevor dieselbe Abschlussbarriere signalisiert wird. Der Lifecycle gibt den Slot erst an diesem beobachtbaren Abschluss frei. Eine neue Aktivierung kann damit keinen konkurrierenden Picker starten, bevor der alte Dialog tatsächlich beendet und sein Ergebnis beobachtet wurde.

Der Slot enthält keine Workspace-, Grant-, Source-, Epoch- oder Fehlerdaten. Die Operation bleibt während normalen Benutzer-Cancels in der aktiven Session Busy; nach Deaktivierung wird Busy wie bisher zurückgesetzt. Eine neue Picker-Operation wird während des alten Dialogs als normale Fensteroperation admitted und hält deren gemeinsames Busy, während sie auf den Slot wartet. Andere Modulcommands können nicht gleichzeitig eine zweite Operation anfangen. Pickerstart und Tokenprüfung werden auf dem vorhandenen `IUiDispatcher` ausgeführt. Die bestehenden getypten Fehlerpfade und Session-/Epochprüfungen bleiben für Ergebnisse zuständig.

Deaktivierung entfernt die alte Session und deren aktives CTS vor Präsentationscallbacks. Für einen Busy-Übergang wird `PropertyChanging` in seiner normalen Vorher-Reihenfolge ausgelöst; ein synchroner Observerfehler wird erfasst, statt den irreversiblen Übergang abzubrechen. Der Busy-Backing-State wird gespeichert, die alte Lifetime-Cancellation samt bestehendem Deferred-Dispose ausgeführt und `PropertyChanged` ausgelöst. Observer-/Cleanupfehler werden erst danach wieder sichtbar geworfen. Eine reentrante Session-Aktivierung während dieser Deaktivierung wird abgewiesen, damit alte Cleanuparbeit keine neue Operation beeinflusst. Es gibt keine stillschweigende Erfolgsumwandlung.

## Geprüfte Alternativen

- **Nur ReactiveCommand `IsExecuting`/`CanExecute`:** nützlich innerhalb eines Commands, aber nicht fensterweit und nach Deaktivierung nicht mit der tatsächlichen nativen Task-Lebensdauer identisch.
- **`WhenActivated`/Rx-Subscription entsorgen:** verwaltet Beobachter und Bindungen, nicht den nativen Dialog oder dessen Task.
- **CancellationToken/`WaitAsync` als Dialogabbruch behandeln:** Avalonia nimmt den Token nicht an; `WaitAsync` bricht nur das Warten ab und darf die Picker-Task nicht unobserved zurücklassen.
- **Globaler Dialogbroker oder allgemeines Operationsframework:** würde Fenster- und Modulownership erweitern, ohne eine notwendige neue Anwendungsschnittstelle zu liefern.
- **Native Aufgabe beim Deaktivieren verdrängen:** könnte zwei native Picker gleichzeitig öffnen und wäre mit dem nicht kooperativen Dialogadapter unvereinbar.

## Grenzen und Folgeschritte

Der Adapter kann den offenen nativen Dialog nicht programmgesteuert schließen. Der Lifecycle kann nur konkurrierende Pickers bis zum tatsächlichen Abschluss blockieren und späteren Erfolg/Fehler ohne UI-Auswirkung beobachten. Das ist weder ein OS-weiter Dialogmutex über getrennte Fensterprozesse noch eine Shutdown-Frist. Zeitbegrenzter App-Shutdown, Drain/Dispose des Ressourcenbesitzers und Hostbeendigung gehören ausschließlich zu #47 und werden hier nicht verändert. Fachliche Zulassungs- und Revisionsprüfungen bleiben in Core; Workspace-/Quellenepochen, Widerrufsreihenfolge, Watcher und Ownertransfers bleiben unverändert.

## Nachweis

`WorkspaceOperationLifecycleTests` prüft ohne SQLite oder Avalonia-Host mit `TaskCompletionSource`: Picker-Slot über Deaktivierung und beobachteten Spätfehler; Cancellation einer laufenden Operation trotz werfendem `PropertyChanged`- oder `PropertyChanging`-Observer; und Ablehnung reentranten Aktivierens bis alte CTS-/Sessionbereinigung abgeschlossen ist. Die Operation wird sicher freigegeben und die alte Session muss genau in ihrem bestehenden Idle-Pfad entsorgt sein. Die Headless-Regression prüft zusätzlich den Notes-Export über den sichtbaren Button mit synthetisch ausgewähltem, abgebrochenem und bereits vorhandenem Ziel. Das Entfernen des produktiven späten Beobachtungspfads muss den Abschlussguard fehlschlagen lassen. Bestehende Tests für Cancel im aktiven Fenster, Busy/CanExecute, Cancellation-Callbackfehler, Late-Result-Schutz, Reaktivierung, Window-Epoch und Widerruf bleiben Bestandteil der Abnahme.
