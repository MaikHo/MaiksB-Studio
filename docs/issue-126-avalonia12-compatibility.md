# Issue #126: Avalonia 12-Kandidatenprüfung

Status: **isolierter Kandidaten-Zwischenstand, keine Upgrade-Freigabe**. Die Paketprobe ist im separaten Branch `test/126-avalonia12-compatibility` versioniert; sie ändert nicht `main`. Basis: `58e7b524b984ffe52f319d91587c695d5c7428aa` (10.12.2026).

## Vorgehen und Ergebnis

Der unveränderte Basisstand wurde mit .NET SDK 10.0.404 unter Linux geprüft. Mit `DOTNET_CLI_TELEMETRY_OPTOUT=1` und `AVALONIA_TELEMETRY_OPTOUT=1` liefen:

- `dotnet restore MaiksB.Studio.sln --locked-mode -p:NuGetAudit=true -m:1 -nr:false` — erfolgreich;
- `dotnet build MaiksB.Studio.sln -c Release --no-restore -m:1 -nr:false` — erfolgreich, eine bestehende AVLN3001-Warnung, keine Fehler;
- `dotnet test MaiksB.Studio.sln -c Release --no-build -m:1 -nr:false` — 362/362 bestanden (242 Desktop, 120 Core).

Im isolierten Kandidatenbranch wurde der Paketgraph auf Avalonia 12.2.1 / `ReactiveUI.Avalonia.Reactive` 12.1.7 und xUnit v3 3.2.2 umgestellt (Commit `ac8e373`). Restore zur Erzeugung der Lockfiles und der anschließende Restore mit `--locked-mode -p:NuGetAudit=true` gelangen beide. Der Core-Testschnitt ergänzt die erforderlichen xUnit-v3-Testtokens in 9 Core-Testdateien (Commit `9be810a`). Der aufgelöste Kandidatengraph enthielt Avalonia 12.2.1, ReactiveUI 27.0.0, ReactiveUI.Avalonia 12.1.7, Splat 22.0.1, System.Reactive 7.0.0, Tmds.DBus.Protocol 0.95.2, xUnit v3 3.2.2 und VS runner 3.1.5. Avalonia lieferte weiterhin SkiaSharp und native Skia-Assets 3.119.4 sowie HarfBuzzSharp/NativeAssets 8.3.1.3.

Der erste Release-Build unmittelbar nach dem Paketwechsel ist ein historischer Befund: `dotnet build MaiksB.Studio.sln -c Release --no-restore -m:1 -nr:false` meldete 64 Fehler (9 CS0234, 55 CS0246) zu den alten ReactiveUI-/Avalonia-Namespaces und fehlenden generischen XAML-Typargumenten.

Der Desktop-/XAML-Port ist inzwischen im Kandidatenbranch versioniert. Die C#-Imports verwenden `ReactiveUI.Reactive` und `ReactiveUI.Avalonia.Reactive`; die ReactiveWindow-/ReactiveUserControl-XAML-Wurzeln deklarieren ihre `x:TypeArguments`; das Avalonia-12-Textfeld verwendet `PlaceholderText`. Weitere Anpassungen halten die Desktop-Activation-/Disposable-/LINQ- und `UseReactiveUI`-Aufrufmuster bei den neuen APIs.

Am exakten Head `b1b6e4a5e18d3e9587d3c54533c2c2bee461fdbb` bestand der Locked Restore in CI-Run [48461211184](https://github.com/MaikHo/MaiksB-Studio/actions/runs/48461211184) in allen fünf Jobs. Der strikte Release-Build fand keine verbleibenden Produktions-/XAML-Compilerfehler, scheiterte aber bei der Kompilierung des Desktop-Testprojekts: **1.068 xUnit1051**-Befunde für nicht weitergereichte Test-Cancellation-Tokens und **2 xUnit3003**-Befunde am benutzerdefinierten Fact-Attribut. Die CI endete deshalb mit **5/5 fehlgeschlagenen Jobs**; der Headless-, Unit- und Integrationstestschritt wurde nicht ausgeführt. Die 120/120 Core-Tests von Commit `9be810a` sind ein früherer, unabhängiger Kandidatenlauf und kein Testresultat dieses Heads.

Ein eigener lokaler Locked Restore mit Audit und serialisiertem MSBuild wurde in dieser Cloud-Umgebung vor Abschluss mit Exit 137 beendet; der cgroup-Speicher lag nahe seinem 8-GiB-Limit. Der anschließende `--no-restore`-Build war wegen fehlender Assets (`NETSDK1004`) ungültig und ist kein Compile-Nachweis. Die erfolgreichen CI-Restores sind hiervon getrennt zu betrachten.
## Paket- und Supportabwägung

Avalonia 12 verlangt mindestens .NET 8 und empfiehlt .NET 10; das Projekt zielt bereits auf .NET 10. Die offizielle Avalonia-12-Migrationsdokumentation nennt Änderungen an ReactiveUI, Compiled Bindings, `TopLevel`, Fokusverhalten und Headless-Tests. ReactiveUI.Avalonia 12.1.7 zieht ReactiveUI 27 sowie die ReactiveUI-Primitives/Binding-Generation 10 nach sich; das ist eine gekoppelte Migration, nicht ein Avalonia-Pakettausch.

Der Standardgraph von Avalonia 12.2.1 löste SkiaSharp 3.119.4 auf. SkiaSharp-Upstream kennzeichnet 3.119.x als außerhalb des Supports; 2.88.x ist ebenfalls nicht gewartet. Das motiviert eine getrennte Prüfung des kohärenten SkiaSharp/NativeAssets 4.158.x-Zweigs, belegt aber keine Kompatibilität. HarfBuzzSharp 8.3.1.3 blieb im Standardgraph. Ein möglicher Override muss managed und native Assets konsistent und für alle vorhandenen Desktop-RIDs auflösen und dieselben Build-/Test-/Audit-Gates bestehen. Dieser Versuch hat **keinen** solchen Override geprüft.

Avalonia 12.2.1s Linux-Paket erfordert Tmds.DBus.Protocol mindestens 0.94.1; der vorhandene direkte Pin 0.21.3 verursachte beim ersten Restore NU1605. Im erfolgreichen Kandidatenrestore wurde im temporären Projektstand 0.95.2 verwendet. Die lokal gecachten Nuspec-Metadaten für Avalonia 12.2.1, ReactiveUI.Avalonia.Reactive 12.1.7, ReactiveUI.Reactive 27.0.0, SkiaSharp 3.119.4, HarfBuzzSharp 8.3.1.3 und Tmds.DBus.Protocol 0.95.2 nannten MIT; xunit.v3 3.2.2 nannte Apache-2.0. Das ist nur Metadatenprüfung dieser direkten Kandidatenpakete, kein vollständiges Inventar des transitiven Graphen und keine Prüfung der ausgelieferten Lizenzdateien. Ein dauerhaftes Update muss Versionsherkunft, Sicherheitskorrekturen und das vollständige Lizenz-/Lockinventar eigenständig nachweisen.

## Grenzen und nächste Abnahme

Es gab keine native GUI-, Wayland-, Windows- oder macOS-Ausführung, keine Installation und keine Veröffentlichung. Der Baseline-Testlauf 362/362 bezieht sich nur auf den alten Paketgraphen. Der Kandidaten-Locked-Restore und die früheren 120 Core-Tests belegen keine vollständige Testsuite. Am dokumentierten Head bauten Produktionscode und XAML im strikten Lösungsbuild ohne gemeldete Fehler; die Testprojektkompilierung ist wegen der oben aufgeführten xUnit-v3-Migration noch blockiert. Headless-, Unit- und Integrationstests wurden an diesem Head nicht ausgeführt. Paketmetadaten und Supportseiten ersetzen weder die Prüfung des konkreten ausgelieferten Asset-Satzes noch das bestehende Lizenz-Gate aus `DEPENDENCIES.md`.

Nächster Schnitt: die separate xUnit-v3-Migration des Desktop-Testharness umsetzen. Dabei alle 1.068 CancellationToken-Aufrufe gemäß xUnit v3 mit `TestContext.Current.CancellationToken` versorgen und beide benutzerdefinierten Fact-Attribute mit dem erforderlichen öffentlichen Konstruktor portieren, ohne Tests oder Assertions zu entfernen. Danach Locked Restore/Audit, strikten Release-Build, Headless-, Unit- und Integrationstests sowie Paket-/Lizenzinventar erneut ausführen. Erst nach diesen Gates ist ein separater, kohärenter SkiaSharp-4.x-Override zu bewerten. Kein Upgrade auf `main` oder Release folgt aus dieser Vorprüfung.

## Quellen

- [Avalonia 12 breaking changes](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes)
- [ReactiveUI.Avalonia Releases](https://github.com/reactiveui/ReactiveUI.Avalonia/releases)
- [xUnit v3 migration guide](https://xunit.net/docs/getting-started/v3/migration)
- [SkiaSharp support status](https://mono.github.io/SkiaSharp/docs/releases/index.html)
- [Issue #126](https://github.com/MaikHo/MaiksB-Studio/issues/126)
