# ADR 0023: Reindex-Commit-Admission beim Workspace-Handoff

- **Status:** Vorgeschlagen für #34, Draft zur unabhängigen Prüfung
- **Datum:** 2026-12-06
- **Ausgangsstand:** `2f7b7a14a5e07b261b2df4f9a5654b5355821b19`

## Befund und Aufrufkette

`WorkspaceViewModel.OpenWorkspaceCoreAsync` bereitet B passiv vor, übergibt im UI-Dispatcher an `WorkspacePresentationContext.AdoptWorkspace`, publiziert die B-Projektionen und aktiviert B. Erst wenn das Task von `InvokeAsync(Action)` zurückkehrt, entsorgt `finally` den verdrängten Ressourcen-Owner A. Ein Reconcile-Scan, der Cancellation ignoriert, kann während dieser Dispatcher-Lücke zurückkehren. Bis zur Freigabe von A bleibt dessen `MarkdownSourceReconciler` samt Session-Indexer benutzbar und kann den abgeleiteten SQLite-FTS-Stand ersetzen, obwohl B bereits sichtbar ist.

Manuelles Reindexieren und Dateisystem-, Overflow- sowie Periodiksignale führen weiter durch `MarkdownSourceReconciler` zu Core `ReconcileSource`. Der Use Case prüft dieselbe explizite Workspace-/Source-/Root-Bindung vor dem Scan, nach dem vollständigen Scan und nach dem Indexaufruf. Er schützt die fachliche Grant-Autorität; die Zeit nach dem Scan bis zur getrennten `index.sqlite`-Transaktion brauchte zusätzlich eine lokale Owner-Grenze. Die bestehende Cancellation war für diese Lücke kein ausreichender Ersatz: ein nicht kooperativer Scanner kann nach dem UI-Handoff weiterlaufen, solange `finally` den alten Owner noch nicht erreicht hat.

`CancellationTokenSource.CancelAsync` setzt `IsCancellationRequested` synchron; die registrierten Token-Callbacks werden asynchron ausgeführt. Der zurückgegebene Task wartet auf die Ausführung der registrierten Callbacks, nicht allgemein auf das Ende von Scanner- oder sonstiger Arbeit, sofern diese Arbeit nicht selbst als Callback registriert ist ([.NET 10 API](https://learn.microsoft.com/en-us/dotnet/api/system.threading.cancellationtokensource.cancelasync?view=net-10.0)). Auf diesen Task zu warten wäre für den UI-Handoff ungeeignet: es könnte den UI-Thread blockieren, und Callback-Abschluss ist keine transaktionale Grenze der SQLite-Datei. Die Korrektur verlässt sich deshalb weder auf Callback-Reihenfolge noch auf kooperative Scanner-Cancellation.

## Entscheidung

`WorkspacePresentationContext.AdoptWorkspace` ruft unter seinem Owner-Gate vor dem Austausch `Retire()` am bisherigen `IWorkspaceResources`-Owner auf. Diese schmale Ressourcenoperation darf weder warten noch fremde Callbacks auslösen. Der Owner schließt damit synchron und idempotent die Session-gebundene Admission für `IndexCompleteSource`- und Index-Rebuild-Transaktionen; er stoppt oder drainiert dort keine Watcher. Vorbereitung, abgebrochene Öffnungen und veraltete Resultate rufen die Operation nicht auf und verändern deshalb keinen aktuellen Owner.

Die Infrastructure-Sitzung besitzt `WorkspaceIndexWriteAdmission`. `DerivedIndexStore` ruft `AdmitTransaction` direkt nach dem Öffnen der Indexverbindung und unmittelbar vor `BeginTransaction` auf. Admission und Retirement werden unter demselben kurzen Gate geordnet. Eine nach Retirement eintreffende Indexierung erhält den typisierten `WorkspaceOwnerRetiredException`; Core `ReconcileSource` gibt `OwnerRetired` zurück. Ein Import, dessen Grant bereits autoritativ übernommen wurde, meldet in diesem Fall `GrantCommittedIndexPending`. Die Fehler-/Statusübersetzung enthält keine Store-Pfade oder SQL-Details.

Die Grenze bedeutet präzise: Beginnt der Adapter seine Transaktions-Admission zuerst, darf die dazugehörige komplette SQLite-Transaktion fertiglaufen, auch wenn kurz darauf A retired wird. Retirement wartet nicht auf eine bereits zugelassene Transaktion und behauptet weder Rollback noch Atomarität. Gewinnt Retirement zuerst, startet keine nachfolgende `IndexCompleteSource`- oder Rebuild-Transaktion aus A. Autoritative Grant-Deaktivierung und `CleanupRevokedSourceAsync` bleiben in ihrer bestehenden Revoke-Reihenfolge und werden durch diese indexerspezifische Admission nicht gesperrt. Der Scanner selbst darf noch fertiglaufen; seine verspätete Arbeit ändert den alten FTS-Stand nicht.

```mermaid
sequenceDiagram
    participant Host as WorkspaceViewModel / UI
    participant Context as WorkspacePresentationContext
    participant Owner as IWorkspaceResources A
    participant Core as ReconcileSource
    participant Scanner as MarkdownSourceReconciler / Scanner
    participant Store as WorkspaceStore
    participant Index as DerivedIndexStore / index.sqlite
    Host->>Core: Prepare B (ohne Retirement)
    Core-->>Host: passiver Owner B
    Host->>Context: AdoptWorkspace(B)
    Context->>Owner: Retire()
    Owner->>Store: Retirement-Gate schließen
    Context-->>Host: B-Owner / B-Epoche publiziert
    Host-->>Host: B-UI darf sichtbar werden
    Scanner-->>Core: alter vollständiger Scan A nach TCS-Freigabe
    Core->>Store: IndexCompleteSourceAsync(A)
    Store->>Index: AdmitTransaction direkt vor BeginTransaction
    Index-->>Store: OwnerRetired, keine DELETE/INSERT
    Host->>Owner: DisposeAsync nach Dispatcher-Await
```

## Cancellation, Scope und Datenintegrität

- Manueller Reindex und alle watcher-/periodik-/overflow-Hinweise behalten denselben Core-Use-Case und denselben Owner-Semaphore; eine Dateisystembenachrichtigung bleibt nur ein Hinweis. Tests warten auf tatsächlichen Scanner-Eintritt statt eine Eventzahl oder einen Zeitpunkt zu behaupten.
- Workspace- und Source-Epochen, Sichtbarkeitsprojektionen, Grants, Rootbindung, Parsergrenzen, Cancellation, Late-Result-Guards und der unveränderliche Quellen-Snapshot ändern sich nicht. B bleibt unabhängig vom Abschluss des Drain von A darstellbar.
- Die zwei Workspace-SQLite-Dateien bleiben getrennt. Ein bereits admissionsseitig zugelassener `index.sqlite`-Commit wird nicht zurückgedreht. Es gibt keine Aussage zu fremden Prozessen, Datenbankübergreifender Atomarität oder Transaktions-Rollback.
- Schema, FTS-Abfrage, Suchfilter und Row-Identität ändern sich nicht. Die Änderung sperrt ausschließlich weitere `IndexCompleteSource`-/Rebuild-Transaktionen über den retired Owner.

## Nachweise und Alternativen

`ManualReindexCannotCommitAfterOwnerHandoffBeforeDispatcherCompletion` hält den vollständigen Scan vor Rückgabe fest und verwendet für diesen direkten Reindex ein synthetisches Ergebnis, ohne die Quelldatei nach dem Import zu verändern. `WatcherReindexCannotCommitAfterOwnerHandoffBeforeDispatcherCompletion` löst ausschließlich durch eine echte Dateiänderung den `FileSystemWatcher`-Pfad aus und ruft keinen manuellen Reindex auf. Beide Tests warten auf den Scanner-TCS, lassen den echten B-UI-Commit durch den Avalonia-Dispatcher laufen, halten danach die Rückkehr seines `InvokeAsync(Action)`-Tasks an und geben erst dann den Scanner frei. Sie fragen beide Begriffe sowie die SQLite-Zeilenzahl für A ab. Vor dem Fix scheiterten beide Regressionen mit altem Treffer 0 und neuem Treffer 1; der korrigierte Head erhält alten Treffer 1, neuen Treffer 0 und eine Zeile. Zusätzlich werden B-UI-Projektionen, Ressourcen-Dispose und der typisierte Core-Ausgang geprüft. Das ist eine deterministische Headless-/SQLite-Prüfung, kein nativer Desktop- oder OS-Watcherplattformnachweis.

Alternative „nur Cancellation“ verworfen: Der alte Owner wurde vor der Lücke nicht zwingend gestoppt; nicht kooperative Scanner können erst nach dem Handoff weiterlaufen. Auf den Scanner oder Callback-Drain im UI-Thread zu warten würde die Fensterübergabe blockieren. Alternative „Core-Epochen in SQLite prüfen“ verworfen: Core bleibt UI-unabhängig und kennt kein Fenster oder Owner. Die Commit-Admission ist daher in Infrastructure angesiedelt und wird ausschließlich über den bestehenden Owner-Handoff geschlossen. Neue Pakete und Schemaänderungen sind nicht nötig.
