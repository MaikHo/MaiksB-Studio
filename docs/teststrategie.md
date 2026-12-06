# Teststrategie

- **Unit:** Pfad- und Eingabevalidierung, Workspace-Auswahl, ViewModel-Zustände, DE/EN und Abbruch.
- **Integration:** reale SQLite-Dateien, Neustart, Zugriffskonkurrenz, FTS5, zwei getrennte Workspace-Ablagen, unerreichbare Quellen, unvollständiger Scan, widerrufene Lesefreigabe. Synthetische Fixtures; öffentliche Test-Repos nur bewusst und optional.
- **UI:** Avalonia Headless für Bindings und Interaktion. Native Desktop-Starts und visuelle Bedienung separat pro Plattform mit Befund dokumentieren.
- **Provider/MCP:** lokale Stubs für Verträge und Fehler; Live-Integrationen separat und ohne Modellkosten. MCP-Berechtigungen positiv und negativ testen. Keine Private-Daten-Fixtures.
- **CI:** GitHub-Standardrunner für Linux, macOS und Windows, minimale `contents: read`-Berechtigung, Actions auf vollständigen Commit-SHAs, Locked Restore. Build, Unit-Tests, Headless-Smoke und native Runs getrennt berichten; Distribution inkl. Paket-/Lizenzprüfung und SBOM.

## Issue #2 Nachweis (Cloud, Debian 13, linux-x64)

| Prüfschritt | Befehl | Ergebnis |
|---|---|---|
| SDK | `.NET SDK 10.0.404`, Runtime 10.0.15 | Vorhanden; im temporären Benutzerbereich installiert |
| Locked Restore | `dotnet restore MaiksB.Studio.sln --locked-mode` | Exit 0; Lockfiles für `linux-x64`, `osx-x64`, `osx-arm64` und `win-x64` |
| Release-Build | `dotnet build MaiksB.Studio.sln --configuration Release --no-restore` | Exit 0; 0 Warnungen, 0 Fehler |
| Unit | `dotnet test ... --filter "Suite=Unit"` | 1 bestanden, 0 fehlgeschlagen |
| Avalonia Headless | `dotnet test ... --filter "Suite=Headless"` | 1 bestanden, 0 fehlgeschlagen; XAML-Fenster und deutscher Leerzustand geprüft |
| Paket-Audit | `dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable` | Exit 0; aktuell keine anfälligen Pakete |
| SBOM | `python3 tools/create-sbom.py --packages /tmp/nuget-cache --output artifacts/maiksb-studio.spdx.json` | Exit 0; SPDX 2.3, 46 NuGet-Pakete, deterministischer SHA-256 `508b339adc9a4d927bff7e037f12155dcff5d06194d2bf3a89d34b8bfe2eea94` |
| Plattformmatrix | GitHub Actions `ubuntu-latest`, `macos-latest`, `windows-latest` | Push-Run [`47532803373`](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47532803373) auf Commit `d698b7c`; alle drei Build-/Unit-Jobs erfolgreich |
| CI-Headless | Avalonia-Smoke-Job auf `ubuntu-latest` | Im selben Push-Run erfolgreich |
| Native GUI | Normaler `dotnet run` in nativer Sitzung | Nicht nachgewiesen: der separate Cloud-Desktop-Terminalcontainer hat kein `dotnet`; kein GUI-Start wurde behauptet |

Die lokalen Build- und Testbefunde gelten ausschließlich für Linux x64. GitHub CI bestätigt Build und Unit-Tests auf Linux, macOS und Windows, zusätzlich den Headless-Smoke auf Linux. Ein Headless-Smoke ist kein nativer Start. Native Starts auf jeder Plattform bleiben bis zu den jeweiligen Desktop-Läufen offen. `artifacts/maiksb-studio.spdx.json` ist der reproduzierbare gelockte NuGet-Graph, kein Scan eines noch nicht veröffentlichten RID-Artefakts.

## ReactiveUI-Lebenszyklus (Review #13/#15)

Die verwendete `Avalonia.ReactiveUI`-Version ist 11.3.9. Ihr Nuspec pinnt `ReactiveUI` 20.1.1; die Paketquelle weist den Avalonia-Commit `4e302560fc9f84de1fe64360e29165574cf2ea65` aus. In dieser Version ruft [`ReactiveWindow<TViewModel>`](https://github.com/AvaloniaUI/Avalonia/blob/4e302560fc9f84de1fe64360e29165574cf2ea65/src/Avalonia.ReactiveUI/ReactiveWindow.cs) im Konstruktor selbst `this.WhenActivated(...)` auf. [`AvaloniaActivationForViewFetcher`](https://github.com/AvaloniaUI/Avalonia/blob/4e302560fc9f84de1fe64360e29165574cf2ea65/src/Avalonia.ReactiveUI/AvaloniaActivationForViewFetcher.cs) verwendet für `Control` `Loaded`/`Unloaded` und `DistinctUntilChanged`; das Upstream-Window-Testmuster zeigt `Show()` als Aktivierung und `Close()` als Deaktivierung ([Test](https://github.com/AvaloniaUI/Avalonia/blob/4e302560fc9f84de1fe64360e29165574cf2ea65/tests/Avalonia.ReactiveUI.UnitTests/AvaloniaActivationForViewFetcherTest.cs)). `Opened`/`Closed`-Handler in `MainWindow` waren somit ein zweiter Aktivierungseigentümer. Sie wurden entfernt; Avalonia/ReactiveUI verwaltet nun allein den Lebenszyklus.

Die aufgelöste `ReactiveUI`-Version 20.1.1 entspricht Commit `b5149620adef1abc99816bc3a9798bd39f8195fe`. [`ViewForMixins`](https://github.com/reactiveui/ReactiveUI/blob/b5149620adef1abc99816bc3a9798bd39f8195fe/src/ReactiveUI/Activation/ViewForMixins.cs) ruft `Activator.Activate()` für das ViewModel beim Aktivierungsereignis auf und entsorgt den Aktivierungstoken bei Deaktivierung. [`ViewModelActivator`](https://github.com/reactiveui/ReactiveUI/blob/b5149620adef1abc99816bc3a9798bd39f8195fe/src/ReactiveUI/Activation/ViewModelActivator.cs) verwendet einen Referenzzähler; registrierte `WhenActivated`-Disposables werden beim Übergang auf inaktiv entsorgt und bei erneuter Aktivierung neu angelegt. Die Lifecycle-Ereignisse melden Übergänge 0→1/1→0, nicht jeden internen Referenzzähler-Aufruf. Die einzelne Zuständigkeit folgt daher aus Quellcode und dem entfernten zweiten Aufruf; die Tests prüfen die sichtbaren Aktivierungs-, Freigabe- und Subscription-Effekte.

Ausgeführte Regressionstests auf Linux x64 mit .NET SDK 10.0.404:

| Befehl | Ergebnis |
|---|---|
| `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --filter "Suite=Unit" --no-restore` | Exit 0; 2 bestanden. Prüft einmalige Copy-Benachrichtigungen, keine Aktualisierung nach Deaktivierung, Synchronisierung des aktuellen Zustands bei Reaktivierung und exakt eine Lieferung pro Aktivierungs-Subscription. |
| `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --filter "Suite=Headless" --no-restore` | Exit 0; 1 bestanden. Prüft das echte Fenster mit `Show`/`Close`, Aktivierungs-/Deaktivierungsübergänge und aktuellen UI-Text in einem erneut erstellten Fenster nach Zustandsänderung während Inaktivität. |

## Issue #12: Lokalisierungsressourcen

Verifiziert am 2026-12-05 auf Linux x64 mit .NET SDK 10.0.404 (Cache und SDK in `/tmp`):

| Befehl | Ergebnis |
|---|---|
| `dotnet restore MaiksB.Studio.sln --locked-mode` | Exit 0; beide Projekte wiederhergestellt, Lockfiles unverändert. |
| `dotnet build MaiksB.Studio.sln --configuration Release --no-restore` | Exit 0; 0 Warnungen, 0 Fehler. |
| `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Unit"` | Exit 0; 7 bestanden, 0 fehlgeschlagen, 0 übersprungen. Inklusive deutscher und englischer Ressourcen, neutralem Kultur-Fallback und fehlenden Schlüsseln. |
| `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Headless"` | Exit 0; 1 bestanden, 0 fehlgeschlagen, 0 übersprungen. |

Der Testhost meldet nach den erfolgreichen Läufen, dass `VSTEST_ARTIFACTS_DIRECTORY` nicht gesetzt ist und daher ein privates temporäres Verzeichnis verwendet wird. Das ändert den Exitcode oder Testerfolg nicht. Es wurden keine Paketversionen und keine Lockfiles geändert. Ein nativer GUI-Start sowie Builds auf macOS und Windows wurden in dieser Umgebung nicht ausgeführt.

Der Unit-Test trennt den `ViewModelActivator`-Zyklus vom Headless-Window-Lifecycle, weil ersterer direkt durch den Activator gesteuert wird und letzterer über den Avalonia-Control-Fetcher läuft. Der Probe-Test zählt die ausgelieferten Werte bewusst vor einem idempotenten UI-Setter; eine nicht entsorgte oder doppelt registrierte Subscription lässt diese Zählung fehlschlagen.

Fehlermutation geprüft: vorübergehend wurde im Subscription-Probe-ViewModel ein zweiter identischer `WhenActivated`-Block registriert. Der isolierte Probe-Test schlug erwartungsgemäß fehl (Exit 1, erwartet 1 Wert, tatsächlich 2); die Mutation wurde vor dem finalen grünen Lauf entfernt.

## Issue #3: lokale Workspace-Persistenz

Verifiziert am 2026-12-05 in der Cloud-Umgebung Debian 13, Linux x64, .NET SDK 10.0.404, Runtime 10.0.15. Persistenztests verwenden ausschließlich synthetische Werte in temporären SQLite-Dateien.

| Prüfschritt | Befehl | Ergebnis |
|---|---|---|
| Locked Restore | `dotnet restore MaiksB.Studio.sln --locked-mode` | Exit 0; Paketgraphen in den Lockfiles |
| Release-Build | `dotnet build MaiksB.Studio.sln --configuration Release --no-restore` | Exit 0; 0 Warnungen, 0 Fehler |
| Gesamte Testsuite | `dotnet test MaiksB.Studio.sln --configuration Release --no-build --no-restore` | Exit 0; 22 bestanden |
| PR-CI-Filter Unit + Integration | `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --no-restore --filter "Suite=Unit\|Suite=Integration"` | Exit 0; 21 bestanden. Der gleiche Filter steht in der Plattformmatrix des PR-Workflows. |
| Headless-CI-Filter | `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --no-restore --filter "Suite=Headless"` | Exit 0; 1 bestanden |
| Persistenzintegration | `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --filter "Suite=Integration" --no-restore` | Exit 0; 14 bestanden: getrennte Workspaces/Reopen, Index-Lebenszyklus, Rollback, Busy-Grenze, unabhängige Verbindungen, Rollen-/Identitätsprüfung, fremde/defekte Dateien in beiden Gegenstück-Richtungen, beide unbekannten Schemata, v1-Migration und echter Kindprozess-Neustart |
| Vulnerability-Audit | `dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable` | Exit 0; keine anfälligen Pakete in Desktop- und Testgraph |
| SBOM | `python3 tools/create-sbom.py --packages /workspace/.maiksb-tools/.nuget/packages --output artifacts/maiksb-studio.spdx.json` | Exit 0; SPDX 2.3, 52 NuGet-Pakete, SHA-256 `0b1bce49400ad3ad89cce2a43a682724940c5b13763e10f4086e96c48188a10e` |
| SBOM-Generator | `python3 -m unittest tools/test_create_sbom.py` | Exit 0; 1 bestanden |

Die Erweiterungen prüfen zusätzlich vertauschte `workspace.sqlite`/`index.sqlite`-Rollen derselben ID mit unveränderten Datei-Bytes, eine fremde SQLite-Datei mit `user_version=0` und eigenen Tabellen, ungültige SQLite-Bytes sowie ungültige Rollenmetadaten; die Ablehnungsfälle vergleichen Inhalte vor/nach dem Öffnen und prüfen, dass kein fehlendes Gegenstück angelegt wird. Ein bekanntes Version-1-Workspace-Schema wird gezielt migriert und sein Wert nachgewiesen. Ein Test startet `dotnet test` in einem separaten Kindprozess mit derselben Workspace-ID und liest dort den im Elternprozess gespeicherten Wert. Der Testhost verwendet mangels `VSTEST_ARTIFACTS_DIRECTORY` ein privates temporäres Verzeichnis. Native GUI-Starts und vollständige statische Analysen der SQLite-RID-Binärdateien wurden nicht ausgeführt. Hosted CI bestätigte Build-/Tests auf Linux und macOS; der Windows-Fehler und seine Nachprüfung sind unten protokolliert.

### Windows-CI-Dateihandles

Windows-Job aus PR-CI Run `47542341051`, Job `145743226664` (Commit `721268e`): Restore und Release-Build waren erfolgreich. 14 der 21 gefilterten Unit-/Integrationstests bestanden; 7 Tests meldeten `IOException` aus `Directory.Delete` im jeweiligen `finally`, weil `.sqlite`-Dateien noch geöffnet waren. Da diese Cleanup-Ausnahme einen etwaigen früheren Testfehler überdecken kann, gilt das Log allein nicht als Beleg, dass die Assertions in diesen Fällen erfolgreich waren. Linux und macOS waren in demselben Run grün.

Die Fixtures verwenden nun durchgängig `SqliteTestConnectionFactory` mit `SqliteConnectionStringBuilder` und `Pooling=false`. Jede Fixture-Verbindung wird in ihrem vorgesehenen `using`-Scope entsorgt; es gibt keine Pool-Leerung, Cleanup-Wiederholung oder abgeschwächte Assertions. Nach der Korrektur ist PR-CI Run `47542820832` erfolgreich: Windows-Job `145744695721` meldet Release-Build mit 0 Warnungen/0 Fehlern, 21/21 Unit-/Integrationstests und erfolgreichen SBOM-Graphtest. Linux- und macOS-Matrixjobs sowie Headless-Smoke waren im selben Run ebenfalls erfolgreich. Der Linux-Lauf des Unit-/Integration-Filters ist lokal ebenfalls 21/21 grün.

## Issue #4: lesender Markdown-Quellenimport

Der Scanner hat getrennte Statuswerte für `Complete` (einschließlich tatsächlich leer), `Excluded` (Quelle nicht traversiert), `Incomplete` (Limit), `Unreachable`, `Failed` und `Cancelled`. `MarkdownReconciliation.RemovalsFor` verlangt einen vollständigen Scan derselben ordinal verglichenen absoluten Quelle. Das ViewModel behält den letzten vollständigen Scan bei Fehler und Abbruch. Tests verwenden nur temporäre synthetische Dateien und prüfen Allowlist/Ausschlüsse, Fehler versus leer, alle inspizierten Einträge im Mengenlimit, Größenlimit, Abbruch nach Eintritt in den laufenden Scan, Wechsel eines zuvor regulären Verzeichnisses zu Link/fehlend, Datei-/Verzeichnislinks, explizite `.git`-Wurzel, case-variant Quellen, UTF-8-Pfad-Marshalling und plattformspezifische Spezialdateien. Die Temp-Wurzeln lösen vorhandene Alias-/Symlink-Komponenten auf (unter macOS etwa `/var` → `/private/var`) und werden danach auf dem tatsächlich getesteten Pfad geprüft.

Auf Linux x64 und macOS x64/arm64 wird für beobachtete Einträge zusätzlich `lstat` mit explizitem UTF-8-Argument-Marshalling und ABI-spezifischen `st_mode`-Offsets genutzt; unbekannte Unix-Systeme/Architekturen werden beim Scan abgelehnt. Windows verwendet native .NET-Dateiattribute. Der Linux-FIFO-Test wird auf Windows und macOS ausdrücklich übersprungen. Link-/Reparse-Tests laufen nur auf Plattformen, auf denen der Testjob sie wirklich ausführt. Keine dieser Prüfungen ist handlebasierte Isolation gegen gleichzeitige lokale Manipulation; Wechsel zwischen den Prüfungen und Dateioperationen bleiben eine dokumentierte Plattformgrenze.

## Issue #5: Offline-Explorer und FTS5

Die neuen Integrationstests verwenden ausschließlich synthetische Markdown-Dateien und temporäre Datenbanken. Sie prüfen getrennte Treffer für gleiche Dateinamen in zwei Workspaces, Revisionswechsel nach Inhaltserneuerung, Query-/Trefferlimits, Widerruf mit vor der Indexbereinigung abgebrochenem Lauf plus Wiederöffnung, doppelte Ereignishinweise, manuellen Catch-up bei simuliert verlorenem Hinweis, sowie dass ein unvollständiger Scan den bisherigen Index nicht entfernt. `RebuildIndexAsync` leert nur den Index; ein autoritativer Workspace-Wert bleibt erhalten. Headless prüft Markdown in nativen Textcontrols und dass Links, Bilder, HTML und Mermaid nicht ausgeführt werden.

Die Plattformmatrix testet FTS5 über das gelockte `SQLitePCLRaw.bundle_e_sqlite3` auf `ubuntu-latest` (linux-x64), `macos-15-intel` (osx-x64), `macos-latest` (arm64) und `windows-latest` (win-x64). Lokal ausgeführt auf Debian 13/linux-x64 mit .NET SDK 10.0.404:

| Prüfschritt | Befehl | Ergebnis |
|---|---|---|
| Locked Restore | `dotnet restore MaiksB.Studio.sln --locked-mode` | Exit 0; beide Projekte |
| Release-Build | `dotnet build MaiksB.Studio.sln --configuration Release --no-restore` | Exit 0; 0 Warnungen, 0 Fehler |
| Gesamte Testsuite | `dotnet test MaiksB.Studio.sln --configuration Release --no-build --no-restore` | Exit 0; 43 bestanden einschließlich Review-Nachlauf |
| Paketaudit | `dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable` | Keine anfälligen Pakete gemeldet |
| SBOM | `python3 tools/create-sbom.py --packages /workspace/.maiksb-tools/.nuget/packages --output artifacts/maiksb-studio.spdx.json` | SPDX 2.3, 53 Pakete, SHA-256 `7a6d54f4a57b931c3d55a51ed6520159c164cc4e466973ba2f36de2b03758c2a` |

Native GUI, macOS und Windows wurden in diesem Lauf nicht gestartet. Die gemeinsame lokale Dateisystemgrenze bleibt wie in ADR 0003 beschrieben ohne handlebasierte TOCTOU-Abwehr.

### Review-Nachlauf: Widerrufs- und Suchgrenzen

Die Headless-Regressionen verzögern Suche und Dokumentöffnung deterministisch mit `TaskCompletionSource`, widerrufen währenddessen die Quelle und geben die alten Ergebnisse erst danach frei. Die Cleanup-Injektion bricht nach der autoritativen Deaktivierung ab und prüft zuerst, dass Quellenliste, Treffer, ausgewählter Treffer, Dokument und Markdown-Controls bereits leer sind. Ein zusätzlicher FTS-Test lässt 30 nicht bereinigte Treffer einer gesperrten Quelle stehen und verlangt bei Limit 1 trotzdem den erlaubten Treffer. Ein Headless-Fall öffnet außerdem ein Workspace mit einem gespeicherten, nicht erreichbaren Quellenpfad samt veralteten Indexdaten und einer erlaubten Quelle; das Fenster und die zweite Quelle bleiben nutzbar. Er prüft auch, dass ein Workspace-Root-Link abgelehnt wird, der Workspace-Ordner nicht als Markdown-Quelle importiert werden kann und ein gespeicherter überlappender Grant beim Öffnen deaktiviert und aus dem Such-Scope ausgeschlossen wird.

Such-Scope-Parameter sind gebunden und vor SQL-`LIMIT` auf aktive, nicht widerrufene Quellen eingeschränkt. Pro Workspace sind höchstens 512 Quellen gleichzeitig aktiv, damit die parametergebundene Scope-Abfrage begrenzt bleibt. Ergebnisse werden nach der Indexabfrage erneut gegen autoritative Grants und vor UI-Übergabe gegen Workspace-/Quellen-Generationen geprüft. Widerruf deaktiviert zuerst im Workspace-Store, leert unmittelbar danach UI-Inhalte dieser Quelle und startet die Indexbereinigung unabhängig davon. Bei einem Bereinigungsfehler können abgeleitete FTS-Zeilen physisch zurückbleiben; sie bleiben außerhalb des aktiven Such-Scopes und werden von Öffnen/Anzeige erneut gegen die Freigabe geprüft. Handlebasierte TOCTOU-Isolation ist weiterhin nicht Bestandteil des Prototyps.

## Issue #20: Core-Grenze und Architekturgate

Verifiziert am 2026-12-05 in der Cloud-Umgebung Debian 13, Linux x64, .NET SDK 10.0.404. Das Core-Testprojekt referenziert nur `MaiksB.Studio.Core`; seine wiederhergestellten Assets und die gebaute Testassembly enthalten weder Avalonia- noch SQLite-Referenzen oder deren Paketfamilien. Zwei Use-Case-Tests rufen den Suchport mit einem Fake auf und prüfen Query, Limit, Grant-Scope und Cancellation. Das Architektur-Gate verlangt vorhandene Restore-Assets und prüft echte Projekt-/Paketgraphen, Core-Target-/Framework- und Assemblygrenzen sowie synthetische MSBuild-/Asset-Fixtures mit transitiver `Avalonia.Base`-Abhängigkeit, expliziter AssemblyReference und fehlenden Assets.

| Prüfschritt | Befehl | Ergebnis |
|---|---|---|
| Locked Restore | `dotnet restore MaiksB.Studio.sln --locked-mode` | Exit 0; fünf SDK-Projekte, Lockfiles vorhanden, keine neue Paketversion |
| Release-Build | `dotnet build MaiksB.Studio.sln --configuration Release --no-restore` | Exit 0; 0 Warnungen, 0 Fehler |
| Core + Architektur-Gate | `dotnet test tests/MaiksB.Studio.Core.Tests/MaiksB.Studio.Core.Tests.csproj --configuration Release --no-build` | 5 bestanden: 2 Fake-Port-Tests, reale Referenzgraphprüfung, direkte Fixture und transitive Asset-/Assembly-/fehlende-Assets-Negativfälle |
| Bestehende Unit-/Integration-Suite | `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Unit\|Suite=Integration"` | 40 bestanden; einschließlich FTS-Scope vor `LIMIT`, Widerruf, verspäteter Suche und Reconciliation |
| Avalonia Headless | `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Headless"` | 3 bestanden; sichere Markdown-Inertheit und UI-Lebenszyklus-/Widerrufsregressionen |
| Gesamte Suite | `dotnet test MaiksB.Studio.sln --configuration Release --no-build --no-restore` | 48 bestanden, 0 fehlgeschlagen |
| SBOM-Generator-Test | `python3 -m unittest tools/test_create_sbom.py` | 1 bestanden; target-genaue Projekt-/Paketkanten |
| SPDX SBOM | `python3 tools/create-sbom.py --packages /workspace/.maiksb-tools/.nuget/packages --output /tmp/maiksb-studio-architecture-gate.spdx.json` | Exit 0; 53 NuGet-Pakete, 5 Projekte, SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e` |
| Paket-Audit | `dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable` | Keine anfälligen Pakete in allen fünf Projekten gemeldet |

Die Source- und Search-Workflows wurden nicht neu orchestriert. Die Tests belegen Regressionserhalt im berührten Pfad, aber nicht die künftige Extraktion der Workspace-Epochen oder Widerrufskoordination. Lokale Prüfungen gelten für Linux x64; macOS x64/arm64 und Windows laufen über die erweiterte CI-Matrix. Ein nativer Desktopstart wurde nicht ausgeführt.

## Issue #21: Reactive Commands und Operationslebenszyklus

Geprüfter Implementierungs-Head für Review #31: Commit `3b75ce83bed5009999c0c79034285bb9b2e13844` auf `feature/21-reactive-commands`; diese Dokumentationsaktualisierung hält den vollständigen lokalen Prüflauf für diesen Code- und Teststand fest. `MainWindow.axaml` bindet die Nutzeraktionen an ReactiveCommands des `WorkspaceViewModel`. `MainWindow.axaml.cs` registriert nur die typed Picker-Interaction und den Fensterlebenszyklus; das ViewModel hält Präsentationszustand und Operationskoordination. ReactiveUI 20.1.1 ist transitiv über Avalonia.ReactiveUI gelockt und in `src/MaiksB.Studio/packages.lock.json` belegt. Es wurden keine Pakete oder Projektgrenzen geändert.

Jede Aktivierung besitzt eine OperationSession. Aktivierung, Deaktivierung, Busy-Wechsel und CTS-Besitz werden UI-serialisiert. Die Lifetime-CTS bleibt bis zum Ende aller Operationen bestehen; falls eine Cancellation synchron einen Operations-Finally ausführt, wird das Dispose der verknüpften CTS bis nach Rückkehr aus `Cancel()` aufgeschoben. Fehler beim Ausführen synchron registrierter Cancellation-Callbacks werden abgefangen, es wird nur ein sicherer unerwarteter Fehlerzustand angezeigt, und die Cleanup-Schritte laufen trotzdem. Headless prüft sowohl Cancel-Command als auch Fenster-Deaktivierung mit einem Fake, dessen Cancellation-Callback absichtlich wirft.

Die Picker-Interaction liefert dem ViewModel sofort die tatsächliche Picker-Task als Output; der View wartet damit nicht mehr auf ein separates Completion-Signal. Fehlt ein Interaction-Handler oder scheitert er vor Übergabe der Task, endet der Command unmittelbar mit sicherer Fehlermeldung und Idle-Zustand; ein Headless-VM-Test belegt den anschließenden Retry mit registriertem Handler. Nach Übergabe hält Cancel im selben aktiven Fenster Busy und die gemeinsame `CanExecute`-Sperre aufrecht, bis die Picker-Task tatsächlich abgeschlossen ist. Import und Workspace-Öffnen können dann keinen zweiten Picker starten. Das spätere Ergebnis eines abgebrochenen Pickers wird verworfen. Bei Deaktivierung beendet das Aktivierungstoken das Warten; verspätete Resultate und Fehler werden ausschließlich beobachtet und nicht angewendet. Auch beim kombinierten Ablauf Cancel → Deaktivierung wartet ein deterministischer Test auf den Observer, lässt die alte Picker-Task anschließend fehlschlagen und prüft, dass Scan, Quellen und Fehlerzustand der neuen Aktivierung unverändert bleiben. Der Observer besitzt dabei nur die Verantwortung, die ursprüngliche Task bis zum Ende zu beobachten; keine neue Lifecycle-Abstraktion oder CTS wird dafür angelegt. Der Test belegt den Observerpfad und Zustandsisolation; Exception-Catch/Beobachtung wird zusätzlich per Codepfad geprüft, nicht über GC oder `UnobservedTaskException`. Eine neue Fensteraktivierung ist unabhängig; die Reaktivierungsregression bleibt aktiv. Ein nativer Dialogschluss wird nicht zugesichert.

Workspace-Öffnung trennt die Vorbereitungsversuche von der aktuellen Workspace-Epoche. Vorbereitete neue Watcher werden bei Abbruch oder veraltetem Öffnungsversuch entsorgt; die alten Watcher und ihre gültige Epoche bleiben bis zum UI-Commit erhalten. Der Commit serialisiert Versuchsgeneration und Workspace-Übernahme. Such-, Import-, Treffer-, Fehler- und Busy-Ergebnisse prüfen die OperationSession innerhalb ihrer UI-Dispatcher-Aktion; Picker-Antworten nach Deaktivierung werden verworfen. Vorhandene Workspace-/Source-Epochen, autoritative Widerrufsreihenfolge, Inertheit und sichere DE/EN-Fehlermeldungen bleiben bestehen.

Die Headless-Tests führen die tatsächlichen XAML-Commands aus und decken ab: gemeinsame Operationssperre, Cancel/Idle/Retry, sichere Callbackfehler, wiederholte Fensteraktivierung, nicht-kooperative alte Suche mit verspätetem Erfolg/Fehler, bereits eingereihte Such- und Cancel-Callbacks, Picker-Cancel bei weiterhin laufender Adapter-Task, blockierte Import- und Workspace-Picker, verworfene späte Auswahl, Retry nach Picker-Ende, sofortiges Fail-fast ohne Picker-Handler mit sicherem Fehler/Idle/Retry, Cancel → Deaktivierung → verspäteter Pickerfehler mit Observernachweis und Zustandsschutz der neuen Aktivierung sowie Abbruch während Workspace-Watcher-Vorbereitung. Die neue kombinierte Picker-Regressionsprüfung bestand fünf aufeinanderfolgende Läufe. Die Negativmutation, die ausschließlich den gemeinsamen Observer-Aufruf nach `pending.WaitAsync(session.Token)` entfernte, ließ genau diese Regression reproduzierbar am Observer-Signal timeouten; die Änderung wurde zurückgesetzt und derselbe Test bestand erneut. Die Negativmutation des zentralen Operation-Result-Schutzes ließ die alten Suchresultat-/Fehlerregressionen erwartungsgemäß scheitern. Das Entfernen des Wartens auf Picker-Task-Beendigung ließ den Einzelflug-Test erwartungsgemäß scheitern: der Cancel-Import wurde vor Abschluss des Pickers fertig. Das Ersetzen des erfassten Cancel-Ziels durch das zu diesem Zeitpunkt aktuelle CTS ließ den queued-Cancel-Test scheitern. Alle Mutationen wurden zurückgesetzt, bevor die abschließenden Prüfungen liefen.

Abnahme lokal auf Debian 13 / Linux x64 / .NET SDK 10.0.404. Verwendeter SDK- und NuGet-Cache lag unter `/workspace/.maiksb-tools`; Lockfiles wurden nicht verändert.

```sh
export DOTNET_ROOT=/workspace/.maiksb-tools/dotnet/10.0.404 DOTNET_CLI_HOME=/tmp/.dotnet NUGET_PACKAGES=/workspace/.maiksb-tools/.nuget/packages DOTNET_CLI_TELEMETRY_OPTOUT=1
/workspace/.maiksb-tools/dotnet/10.0.404/dotnet restore MaiksB.Studio.sln --locked-mode
/workspace/.maiksb-tools/dotnet/10.0.404/dotnet build MaiksB.Studio.sln --configuration Release --no-restore
/workspace/.maiksb-tools/dotnet/10.0.404/dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --no-restore --filter 'Suite=Headless'
/workspace/.maiksb-tools/dotnet/10.0.404/dotnet test tests/MaiksB.Studio.Core.Tests/MaiksB.Studio.Core.Tests.csproj --configuration Release --no-build --no-restore
/workspace/.maiksb-tools/dotnet/10.0.404/dotnet test MaiksB.Studio.sln --configuration Release --no-build --no-restore
python3 -m unittest tools/test_create_sbom.py
python3 tools/create-sbom.py --packages /workspace/.maiksb-tools/.nuget/packages --output /tmp/maiksb-studio-issue21-review31.spdx.json
/workspace/.maiksb-tools/dotnet/10.0.404/dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable
git diff --check
```

| Prüfschritt | Ergebnis |
|---|---|
| Locked Restore | Exit 0, Lockfiles unverändert |
| Release-Build | Exit 0, 0 Warnungen, 0 Fehler |
| Avalonia Headless | 14 bestanden; XAML-Commands, Picker-Exklusivität, Fail-fast/Retry, verspäteter Pickerfehler nach Deaktivierung und Lebenszyklusfälle wie oben |
| Core + Architektur-Gate | 5 bestanden |
| Gesamte Lösung | 59 bestanden (5 Core, 54 Desktop) |
| SBOM-Generator | 1 bestanden; SPDX 2.3 mit 53 NuGet-Paketen und 5 Projekten |
| Vulnerability-Audit | In allen fünf Projekten keine anfälligen Pakete gemeldet |
| Diff-Prüfung | `git diff --check` sauber |

Headless belegt Command-Binding und deterministische Zustands-/Lebenszyklusfälle. Es belegt keine plattformspezifischen Dialogeigenschaften. Das Release-/Installer-Profil und der Produktumfang wurden nicht geändert; kein natives Release wurde erstellt.

## Issue #22/#23: expliziter Quellenimport und getrennte Grant-/Indexgrenzen

Abnahme des ersten Import-Schnitts lokal auf Debian 13 / Linux x64 / .NET SDK 10.0.404 mit dem vorhandenen SDK- und NuGet-Cache unter `/workspace/.maiksb-tools`. Restore lief locked; keine Lockfiles oder Paketversionen änderten sich.

| Prüfschritt | Befehl | Ergebnis |
|---|---|---|
| Locked Restore | `dotnet restore MaiksB.Studio.sln --locked-mode` | Exit 0; alle Projekte aktuell |
| Strict Release-Build | `dotnet build MaiksB.Studio.sln --configuration Release --no-restore -warnaserror` | Exit 0; 0 Warnungen, 0 Fehler |
| Plattformmatrix-Filter | `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter 'Suite=Unit|Suite=Integration'` | Exit 0; 42 bestanden, 0 übersprungen |
| Core-/Architektur-Gate | `dotnet test tests/MaiksB.Studio.Core.Tests/MaiksB.Studio.Core.Tests.csproj --configuration Release --no-build` | Exit 0; 47 bestanden |
| CI-SBOM-Graphgate | `python3 -m unittest tools/test_create_sbom.py` | Exit 0; 1 bestanden |
| Avalonia Headless | `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter 'Suite=Headless'` | Exit 0; 19 bestanden |
| Gesamtsuite | `dotnet test MaiksB.Studio.sln --configuration Release --no-build --no-restore` | Exit 0; 47 Core- plus 61 Desktoptests bestanden (108 gesamt) |
| SPDX SBOM | `python3 tools/create-sbom.py --packages /workspace/.maiksb-tools/.nuget/packages --output /tmp/maiksb-studio-source-import.spdx.json` | Exit 0; SPDX 2.3, 53 NuGet-Pakete, 5 Projekte; SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e` |
| Vulnerability-Audit | `dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable` | Exit 0; keine anfälligen Pakete in den fünf Projekten |

Die UI-freien Fakes prüfen Grant-/Scan-/Index-Reihenfolge, Workspace- und aktive Quellenüberschneidung vor Enumeration, geänderte Grants nach Scan, vollständigen/unvollständigen Scan, fehlende/fremde Wurzelbindung auch in der Vorschau, ignorierte Cancellation, Vor-Commit-Abbruch, erwartete Indexspeicherprobleme und unerwartete Defekte getrennt. Pfadtests halten exakte Ordinal-Bindung getrennt von der Ausschlussregel: Windows/macOS vergleichen Scope-Schreibweisen konservativ ohne Beweis physischer Identität, Linux ordinal; Segmentpräfixe ohne Verzeichnisgrenze bleiben ausgeschlossen. Workspace- und aktive Quellenfälle prüfen explizit, dass ausgeschlossene Roots nicht gescannt werden. Die SQLite-Integration belegt getrennte Commit-Grenzen, Grant ohne Index nach Fehler, Neustart und erfolgreichen vollständigen Wiederimport; bestehende Widerrufs-, Scope- und Suchisolationstests bleiben aktiv. Headless deckt den echten Ablauf Workspace A → blockierter nicht-kooperativer Scan → Workspace B → verspätetes `Complete` ab und prüft nach erneutem Öffnen von A den fehlenden Grant/Indexeffekt sowie unverändertes B. Ein Headless-Test verzögert nach echtem SQLite-Indexcommit die Rückmeldung, cancelt über den aktiven Command und bestätigt, dass der Index bestehen bleibt, aber Scan, Vorschau und `LastCompleteScan` unverändert bleiben; Busy endet und ein lokalisierter Status meldet den tatsächlichen Persistenzstand ohne Dokumentpayload. Ein weiterer Headless-Test bestätigt nach Grant und Indexabbruch den ausstehenden Teilzustand und bewahrt den vorigen vollständigen Scan. Picker-/Scan-Cancellation-Assertions prüfen den letzten vollständigen Stand und einen zweiten Versuch. Der verknüpfte Workspace-/Import-Cancellation-Token wird nach Ende des letzten Picker-/Import-Captures entsorgt; der Import-Capture besitzt dabei seine eigene CTS-Lebensdauer.

**Plattform-CI für den vorherigen Head `613b5a8e69922992e21489aa545481c1dc8dbdca`:** [Desktop CI Run 47594140836](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47594140836) war 5/5 erfolgreich. Die Unit-/Integrationstests liefen auf `ubuntu-latest`, `macos-15-intel`, `macos-latest` (arm64) und `windows-latest`; Avalonia Headless lief auf Ubuntu. Die Plattformmatrix des abschließenden Heads wird im PR-Nachweis geführt.

**Separater Windows-SQLite-Kontentionsbefund:** `WorkspaceStoreTests.IndependentConnectionsSerializeWritesWithoutLosingValues` parallelisiert 32 Schreibaufgaben über zwei unabhängige Store-Instanzen. Der Test lief auch im Windows-Job des abschließenden PR-Heads erfolgreich. Der Timeout blieb 2 Sekunden und der Test wurde nicht gelockert. Es gab keinen nativen GUI-Start.

## Workspace-Öffnungsschnitt #22/#23

Der Core-Use-Case `OpenWorkspace` wird mit UI-freien Ports/Fakes auf explizite Root-/ID-Bindung, Sessionbindung, Verhalten bei Cancellation und einmalige Übergabe bzw. Freigabe vorbereiteter Ressourcen geprüft. Die reale Datei-/SQLite-Integration prüft konkurrierende Erstmarker, Neustart mit stabiler Workspace-ID, fehlenden Marker neben bereits existierenden Storedateien, beschädigten Marker sowie eine fremd gebundene Workspace-Datei ohne Adoption, fehlendes Gegenstück oder Dateiänderung. Bestehende Importscope-, Widerrufs-, Suchisolations- und SQLite-Tests werden unverändert mitausgeführt.

Der Core-Widerrufs-Use-Case wird mit UI-freien Fakes auf Workspace-/Quellenbindung, Reihenfolge Grant → UI-Ausblendung → Drain → Cleanup, fehlende Cleanup-Aufrufe nach unbestätigtem/unklarem Commit und getrennte erwartete/unerwartete Fehler geprüft. Ein Cancel nach bestätigtem Grant lässt Cleanup aus und meldet ausstehende Bereinigung. SQLite-Integration prüft Neustart mit sofortigem Suchausschluss, idempotente Wiederaufnahme und Isolation einer anderen Quelle/eines anderen Workspace; zusätzlich schützt der Adapter einen reaktivierten Grant vor Löschung seiner neuen Indexdaten. Headless bindet einen echten laufenden Scan an eine Drain-Barriere: Inhalte verschwinden vor Drain, der Scan wird vor Freigabe des Drains beendet, verspätete UI-Ergebnisse bleiben ausgeschlossen und Cleanup erfolgt danach. Diese Grenzen decken keine Atomarität zwischen `workspace.sqlite`, `index.sqlite` und UI sowie keine prozessübergreifende gemeinsame Transaktion ab.

Der Workspace-Ressourcenbesitzer nimmt beim Aktivieren und Reaktivieren eine neue `Directory.Exists`-Momentaufnahme vor und liefert den aktuellen nicht verfügbaren Quellscope an den Host. UI-freie Integration entfernt eine Quelle nach passiver Preparation und prüft, dass sie nicht aktiviert oder gescannt wird. Der Headless-/SQLite-Test entfernt eine zuvor indizierte Quelle in `WorkspaceOpenPreparedOverride` und belegt, dass ein vorhandener gecachter Treffer beim Suchen mit einer anderen weiterhin erlaubten Quelle nicht sichtbar wird. Autoritativer Grant und Index bleiben gespeichert; spätere Dateisystemänderungen nach dem Verfügbarkeitscheck sind nicht abgedeckt.

Avalonia Headless enthält gezielt verzögerte Öffnungen: während A noch vorbereitet wird, wird eine andere gültige Öffnung bestätigt; danach muss das verspätete A verworfen und dessen Owner entsorgt sein, während das aktive Workspace samt Ressourcen nutzbar bleibt. Ein Callbackfehler vor dem Publish prüft dieselbe Eigentumsgrenze. Das belegt Präsentationslebensdauer und Bindungsweg, ersetzt keinen nativen GUI-Start.

**Lauf im Cloud-Workspace auf Branch `feature/22-workspace-open`, Basis `965d93af6a1ae95d41e62274c44143d44b9a0f94`:** `dotnet restore MaiksB.Studio.sln --locked-mode` erfolgreich; `dotnet build MaiksB.Studio.sln --configuration Release --no-restore -warnaserror` erfolgreich mit 0 Warnungen/Fehlern. Coretests: 55/55; Desktop-Integration: 37/37; Avalonia Headless: 21/21; vollständige Lösung: 55 Core- und 69 Desktoptests, 124/124. Vulnerability-Audit meldete keine anfälligen Pakete. SBOM-Generator-Test: 1/1; SPDX 2.3 mit 53 NuGet-Paketen und 5 Projekten, SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e`. Die Tests verwenden nur synthetische temporäre Dateien/Datenbanken. Native GUI wurde nicht gestartet. Hosted CI des abschließenden Heads wird im Draft-PR-Nachweis protokolliert.

**Verfügbarkeitskorrektur, Cloud-Linux x64, 2026-12-06:** Locked Restore ohne Lockfileänderung, Strict Release-Build `-warnaserror` (0 Warnungen/Fehler), Core 55/55, Integration 38/38, Headless 21/21 und Gesamtsuite 125/125 bestanden. Die gezielte Linux-Reproduktion entfernte den Root nach Preparation; der UI-freie Owner startete keinen Scanner und markierte den Root nicht verfügbar, der SQLite-/Headless-Fall filterte den gecachten Treffer bei weiterhin sichtbarer anderer Quelle. Paket-Audit: keine anfälligen Pakete in allen fünf Projekten. SBOM-Generator 1/1; SPDX 2.3 mit 53 NuGet-Paketen und 5 Projekten, SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e`. Keine native GUI gestartet; die Plattformmatrix wird durch PR-CI bestätigt.

Die Review-Regressionen prüfen zusätzlich: unerfolgreiche Deaktivierung hält Index-Cleanup zurück, unerwartete Exceptions bleiben unterscheidbar, der Ressourcenowner muss referenzgleich an die validierte Session gebunden sein, und ein inkonsistenter Owner wird einmalig entsorgt. Vor Aktivierung bleiben reale FileSystemWatcher-/Timer-Reconciler passiv; nach Publish aktiviert der Host sie idempotent. Ein blockierter Scan belegt, dass Stop-Watcher und das nachfolgende Dispose denselben Drain abwarten. Marker-Verzeichnis und übergroße Markerdatei werden vor Lock-/Store-Initialisierung ohne Mutation abgelehnt; gültiger CR/LF-Marker bleibt lesbar.

**Widerrufsschnitt, Cloud-Linux x64, 2026-12-06:** Locked Restore und Vulnerability-Audit ohne gemeldete verwundbare Pakete; Release-Build mit `-warnaserror` ohne Warnungen/Fehler; Core 63/63; Desktop gesamt 73/73, davon Unit/Integration 40/40 und Avalonia Headless 22/22; SBOM-Graphtest 1/1. SPDX 2.3 enthält 53 NuGet-Pakete und 5 Projekte; SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e`. Die GitHub-Matrix (Ubuntu, macOS Intel, macOS ARM, Windows plus Ubuntu Headless) wird separat am exakten PR-Commit ausgewiesen. Native GUI-Starts werden nicht behauptet.

**Widerrufskorrektur PR #39, Cloud-Linux x64, 2026-12-06:** Die unabhängigen Review-Regressionsfälle sind nach der Korrektur erneut ausgeführt. Core 65/65, Desktop-Integration 42/42, Avalonia Headless 23/23 und Gesamtsuite 141/141 bestanden. Der reale `WorkspaceResources`-Owner wird mit einem Reconciler geprüft, dessen asynchrones Dispose zunächst fehlschlägt: bestätigter Grant bleibt bestehen, Indexzeilen bleiben unverändert, derselbe Quell-Drain bleibt unbestätigt und wiederholbar; ein anderer Quellen-Drain gelingt unabhängig. Ein echter SQLite-/Headless-Wiederöffnungsfall belegt, dass erfolgreich beseitigte Indexzeilen kein Phantom-Pending erzeugen und dass bei mehreren Kandidaten ein nicht erledigbarer erster Eintrag weitere Kandidaten nicht blockiert. Die Wiederöffnung weist nur tatsächliche Restzeilen als Kandidaten aus; bei erwartbarem Fehler des Index-Reads wird der Zustand ausdrücklich als unbekannt angezeigt und sicher erneut versucht. Ein Integrationstest führt die Reautorisierung gezielt zwischen Core-Vorprüfung und letzter Adapterentscheidung aus: die typisierte Adapterantwort wird als `SkippedAfterReauthorization` bewahrt und die neuen Indexzeilen bleiben erhalten.

Locked Restore und Audit: `dotnet restore MaiksB.Studio.sln --locked-mode` sowie `dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable` erfolgreich; keine verwundbaren Pakete gemeldet und keine Lockfile-/Paketänderung. Strict Release-Build `dotnet build MaiksB.Studio.sln --configuration Release --no-restore -warnaserror`: 0 Warnungen/Fehler. SBOM-Generator 1/1; SPDX 2.3 mit 53 NuGet-Paketen und 5 Projekten, SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e`. Keine native GUI gestartet. Die exakte Plattform-CI des finalen Commits wird im Draft dokumentiert.

## Reconciliation-Schnitt #22/#23

Der Core-Use-Case `ReconcileSource` ist UI-frei und wird von demselben bestehenden `MarkdownSourceReconciler` sowohl für manuelles Reindexieren als auch für FileSystemWatcher-, Overflow- und `PeriodicTimer`-Hinweise aufgerufen. Der Owner-Semaphore bleibt unverändert gemeinsame Serialisierungs- und Draingrenze. Core-Fakes prüfen falsche Workspace-/Sessionbindung, fehlende/deaktivierte/falsch gewurzelte Grants ohne Scanner, fremde Scanwurzeln, unvollständige Resultate, kooperative und ignorierte Cancellation, während des Scans deaktivierte oder umgebundene Grants, genau einen Indexaufruf bei vollständiger gebundener Quelle sowie getrennte Grantlese-, erwartete Index- und unerwartete Defektzustände.

Die reale SQLite-/Watcher-Integration prüft vollständiges Reindex, wiederholte Signale, vollständige Revision und Erhalt voriger Zeilen nach einem unvollständigen Scan. Ein deterministischer Adapter im selben Reconciler deaktiviert den realen SQLite-Grant unmittelbar nach vollständigem Scan; der zweite Core-Grantread blockiert danach Indexierung, vorhandene Indexzeilen bleiben erhalten. Avalonia Headless prüft, dass ein unvollständiges manuelles Reindex `Scan`, `LastCompleteScan`, Suchtreffer und Index nicht leert oder ersetzt. Eine weitere Headless-Barrier blockiert einen nicht kooperativen vollständigen Scan, publiziert danach Workspace B, gibt den Scan noch vor dem Abschluss der alten Owner-Drain frei und prüft, dass A's Index unverändert blieb sowie kein alter Scan/Treffer auf B erschien. Die vorhandenen #38/#39 Headless-Läufe für Widerrufsausblendung vor Drain, Owner-Quieszenz, verspätete Treffer und Wiederaufnahme bleiben Teil der Gesamtsuite. Dies sind keine prozessübergreifenden Atomaritäts- oder physischen Dateisystemidentitätsnachweise.

**Reconciliation-Schnitt, Cloud-Linux x64, 2026-12-06:** Locked Restore erfolgreich; Lockfiles und Paketversionen unverändert. Strict Release-Build `dotnet build MaiksB.Studio.sln --configuration Release --no-restore -warnaserror`: 0 Warnungen/Fehler. Core 75/75; Desktop Unit/Integration 54/54; Avalonia Headless 25/25; Gesamtsuite 154/154. Vulnerability-Audit: keine verwundbaren Pakete in fünf Projekten. SBOM-Graphtest 1/1; SPDX 2.3 mit 53 NuGet-Paketen und 5 Projekten; SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e`. Keine native GUI gestartet; Plattform-CI des abschließenden Heads folgt im Draft-Nachweis.

**Reviewkorrektur PR #40, Cloud-Linux x64, 2026-12-06:** Der Status `ScanUnreachable` darf für die weiterhin ausgewählte Quelle angezeigt werden, wenn nur die aktuelle Owner-Verfügbarkeitsaufnahme sie lokal aussperrt; Policy-Ausschluss, Widerruf, Quellenepoche, Session und Workspacebindung bleiben Sperren. Ein dünner Übersetzer unterscheidet `Failed`, `Incomplete`, `Unreachable` und `Excluded`; Cancellation und leere vollständige Scans werden nicht als Fehlerstatus umgedeutet. Beim stale Hit setzt ausschließlich ein erfolgreiches `Indexed` desselben Owners den positiven Status `IndexRefreshed`; abgelehnte Reconciliation erhält den bisherigen vollständigen Scan, Treffer, Vorschau und Index.

Der gezielte Filter für nicht erreichbare Quelle, `Failed` gegenüber `Incomplete` und stale Hit mit unvollständigem Reindex lief 4/4. Ein zusätzlicher Kompatibilitätsfilter mit dem positiven `IndexRefreshed`-Pfad und den #38/#39 Widerrufs-, Workspacewechsel-, Cancellation- und Retry-Headlessfällen lief 11/11. Headless gesamt 27/27, Core 75/75, Desktop Unit/Integration 54/54, Gesamtsuite 156/156. Locked Restore und Vulnerability-Audit erfolgreich, keine verwundbaren Pakete; Strict Release-Build `-warnaserror` mit 0 Warnungen/Fehlern; SBOM-Graphtest 1/1; SPDX 2.3 mit 53 NuGet-Paketen und 5 Projekten, SHA-256 `e4deabf9f94ca9b2222d49d387bbee56f12b6bf28762e14820ec420077f68e5e`. Keine native GUI gestartet; der exakte plattformübergreifende CI-Run wird nach Veröffentlichung im PR ergänzt.
