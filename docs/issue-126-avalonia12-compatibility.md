# Issue #126: Avalonia 12-Kandidatenprüfung

Status: **isolierter Vorprüfungsbefund, keine Upgrade-Freigabe**. Dieser Bericht beschreibt eine temporäre Kandidatenänderung im Worktree; er ändert weder den produktiven Paketgraphen noch das Lockfile. Basis war `main` `58e7b524b984ffe52f319d91587c695d5c7428aa` (10.12.2026). Branch: `test/126-avalonia12-compatibility`.

## Vorgehen und Ergebnis

Der unveränderte Basisstand wurde mit .NET SDK 10.0.404 unter Linux geprüft. Mit `DOTNET_CLI_TELEMETRY_OPTOUT=1` und `AVALONIA_TELEMETRY_OPTOUT=1` liefen:

- `dotnet restore MaiksB.Studio.sln --locked-mode -p:NuGetAudit=true -m:1 -nr:false` — erfolgreich;
- `dotnet build MaiksB.Studio.sln -c Release --no-restore -m:1 -nr:false` — erfolgreich, eine bestehende AVLN3001-Warnung, keine Fehler;
- `dotnet test MaiksB.Studio.sln -c Release --no-build -m:1 -nr:false` — 362/362 bestanden (242 Desktop, 120 Core).

Danach wurde ausschließlich im isolierten Kandidatenworktree versuchsweise auf Avalonia 12.2.1 / `ReactiveUI.Avalonia.Reactive` 12.1.7 und xUnit v3 3.2.2 umgestellt. Ein Restore mit Audit gelang und erzeugte experimentelle Lockfiles; ein anschließender Locked-Mode-Restore gegen diese temporären Locks wurde nicht belegt. Der aufgelöste Kandidatengraph enthielt Avalonia 12.2.1, ReactiveUI 27.0.0, ReactiveUI.Avalonia 12.1.7, Splat 22.0.1, System.Reactive 7.0.0, Tmds.DBus.Protocol 0.95.2, xUnit v3 3.2.2 und VS runner 3.1.5. Avalonia lieferte weiterhin SkiaSharp und native Skia-Assets 3.119.4 sowie HarfBuzzSharp/NativeAssets 8.3.1.3.

Der Kandidaten-Release-Build **scheiterte**. Die erste Migration erfordert mehr als Paketversionswechsel: ReactiveUI 27 verschiebt Avalonia-spezifische Typen/Namespaces und ReactiveUI-Primitive-APIs; die v3-Analyzerprüfung verlangt in vielen bestehenden Tests explizite Weitergabe von `TestContext.Current.CancellationToken`. Der protokollierte Versuch endete mit XAML-Typauflösung (ReactiveUserControl), 40 CS1061, 2 CS7036 sowie 202 xUnit1051-Fehlern. Es wurde nicht versucht, diese breite Migration durch Warnungsunterdrückung oder gelockerte Tests zu überdecken. Daher wurden sämtliche experimentellen Paket-, Source- und Lockfile-Änderungen verworfen; der Kandidatenbranch enthält diese absichtlich nicht.

## Paket- und Supportabwägung

Avalonia 12 verlangt mindestens .NET 8 und empfiehlt .NET 10; das Projekt zielt bereits auf .NET 10. Die offizielle Avalonia-12-Migrationsdokumentation nennt Änderungen an ReactiveUI, Compiled Bindings, `TopLevel`, Fokusverhalten und Headless-Tests. ReactiveUI.Avalonia 12.1.7 zieht ReactiveUI 27 sowie die ReactiveUI-Primitives/Binding-Generation 10 nach sich; das ist eine gekoppelte Migration, nicht ein Avalonia-Pakettausch.

Der Standardgraph von Avalonia 12.2.1 löste SkiaSharp 3.119.4 auf. SkiaSharp-Upstream kennzeichnet 3.119.x als außerhalb des Supports; 2.88.x ist ebenfalls nicht gewartet. Das motiviert eine getrennte Prüfung des kohärenten SkiaSharp/NativeAssets 4.158.x-Zweigs, belegt aber keine Kompatibilität. HarfBuzzSharp 8.3.1.3 blieb im Standardgraph. Ein möglicher Override muss managed und native Assets konsistent und für alle vorhandenen Desktop-RIDs auflösen und dieselben Build-/Test-/Audit-Gates bestehen. Dieser Versuch hat **keinen** solchen Override geprüft.

Avalonia 12.2.1s Linux-Paket erfordert Tmds.DBus.Protocol mindestens 0.94.1; der vorhandene direkte Pin 0.21.3 verursachte beim ersten Restore NU1605. Im erfolgreichen Kandidatenrestore wurde im temporären Projektstand 0.95.2 verwendet. Die lokal gecachten Nuspec-Metadaten für Avalonia 12.2.1, ReactiveUI.Avalonia.Reactive 12.1.7, ReactiveUI.Reactive 27.0.0, SkiaSharp 3.119.4, HarfBuzzSharp 8.3.1.3 und Tmds.DBus.Protocol 0.95.2 nannten MIT; xunit.v3 3.2.2 nannte Apache-2.0. Das ist nur Metadatenprüfung dieser direkten Kandidatenpakete, kein vollständiges Inventar des transitiven Graphen und keine Prüfung der ausgelieferten Lizenzdateien. Ein dauerhaftes Update muss Versionsherkunft, Sicherheitskorrekturen und das vollständige Lizenz-/Lockinventar eigenständig nachweisen.

## Grenzen und nächste Abnahme

Es gab keine native GUI-, Wayland-, Windows- oder macOS-Ausführung, keine Installation und keine Veröffentlichung. Der erfolgreiche Baseline-Testlauf ist kein Kandidatentest. Der Kandidaten-Restore ist kein Beleg für einen baubaren oder freigabefähigen Graphen. Paketmetadaten und Supportseiten ersetzen weder die Prüfung des konkreten ausgelieferten Asset-Satzes noch das bestehende Lizenz-Gate aus `DEPENDENCIES.md`.

Für einen nächsten Kandidaten braucht es eine eigene, reviewbare API-/XAML-Migration einschließlich xUnit-v3-Aufrufkontext, anschließend Locked Restore/Audit, Release-Build, komplette Tests und Paket-/Lizenzinventar. Erst danach ist ein separater, kohärenter SkiaSharp-4.x-Override sinnvoll zu bewerten. Kein Upgrade auf `main` oder Release folgt aus dieser Vorprüfung.

## Quellen

- [Avalonia 12 breaking changes](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes)
- [ReactiveUI.Avalonia Releases](https://github.com/reactiveui/ReactiveUI.Avalonia/releases)
- [xUnit v3 migration guide](https://xunit.net/docs/getting-started/v3/migration)
- [SkiaSharp support status](https://mono.github.io/SkiaSharp/docs/releases/index.html)
- [Issue #126](https://github.com/MaikHo/MaiksB-Studio/issues/126)
