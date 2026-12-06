# ADR 0014: Desktop-Präsentation an echten Übergaben trennen

**Status:** Angenommen für die Präsentationsgrenzen aus #22/#33

**Datum:** 2026-12-06

## Kontext

`WorkspaceViewModel` hielt neben ReactiveUI-Zustand auch ein Avalonia-Control für die Markdown-Vorschau. Sechs interne Test-Overrides ersetzten nicht vorhandene Produktgrenzen: Indexer-/Suchdelegation, vorbereitete Workspace-Ressourcen, Pickerabschluss und die UI-Übergabe. Außerdem prüfte die Präsentation nach erfolgreicher Indexierung erneut den autoritativen Grant. Der bestehende Core-Use-Case `ReconcileSource` besitzt bereits den Scan-/Indexablauf für manuelles Reindexieren, Watchers und stale Treffer.

## Entscheidung

Das ViewModel exponiert ausschließlich `SelectedDocument`. Ein kleiner Avalonia-`ContentControl`-Adapter bindet diesen Wert und übergibt den Text an den View-Renderer; dessen konkrete native AST-Darstellung ist in [ADR 0015](0015-native-markdown-presentation.md) festgelegt. Das ViewModel parst kein Markdown und erzeugt keine Controls. Rendererumfang, Format und Navigation bleiben außerhalb dieses Schnitts.

Die UI-Übergabe wird über `IUiDispatcher` beschrieben und in Produktion durch Avalonias nativen `Dispatcher.UIThread` implementiert. Diese Grenze ist auf tatsächliche Dispatcherübergaben beschränkt; Microsoft DI, Avalonia-Dispatcher und ReactiveUI bleiben die Produktionsmechanismen für Komposition, UI-Thread und Commands/Lifecycle. Tests steuern Session-/Ressourcen-Factory, vorhandene Such-/Indexerports, Scanner, Picker und den echten Dispatcher-Handoff. Es gibt keine parallelen benannten Produkt-Hooks, keinen Locator und keinen eigenen Scheduler.

`ReconcileSource` liefert `Indexed` erst nach erneutem Grant-/Rootread direkt nach erfolgreicher Indexierung. Damit ist die bestätigte Freigabe auch für manuelles Reindexieren und stale Suchtreffer dieselbe Core-Entscheidung. Die lokalen UI-Prüfungen auf Session, Owner, Auswahl, Sichtbarkeit, Quellenepoche und Operation bleiben unmittelbar vor der Dispatcherübergabe bestehen. Filterreihenfolge, Workspace-/Grant-/Revisionsbindung, Cancellation und Commitgrenzen bleiben unverändert.

## Alternativen

- **Control im ViewModel behalten:** verworfen, weil bindbarer Zustand keine Avalonia-Controls benötigt und eine Unit-Prüfung ohne UI-Host verhindern würde.
- **Test-Overrides mit anderen Namen fortführen:** verworfen; sie würden die tatsächlichen Ports und Übergaben umgehen.
- **Generischen UI-Scheduler oder Lifecycle-Container einführen:** verworfen; vorhandener Avalonia-Dispatcher, ReactiveUI und Workspace-Owner decken die realen Grenzen ab.
- **Revalidierung im ViewModel lassen oder doppelt prüfen:** verworfen; der bereits gemeinsam verwendete `ReconcileSource`-Pfad soll die fachliche Zusage tragen.

## Folgen und Grenzen

Die unveränderte Presenter-Grenze rendert nun eine begrenzte native Teilmenge; aktive Links und externe Bilder bleiben außerhalb des Schnitts, Details stehen in ADR 0015. Die Dispatcher-Schnittstelle macht den realen Übergabepunkt fälschbar, behauptet jedoch keine transaktionale Beziehung zwischen Index und Grant. Cancellation nach SQL-Start oder fremde Prozesse werden nicht atomar zurückgerollt. Headless-Regressionen bleiben für Fensterbindungen und Lifecycle erforderlich; ergänzend prüft ein VM-Unit-Test bindbaren Dokumentzustand ohne SQLite oder Avalonia-Host.
