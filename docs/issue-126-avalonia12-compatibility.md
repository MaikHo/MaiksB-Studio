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

Am exakten damaligen Head `66918c961b9b826e1bd688601eb7ecb7fae6aa01` bestand der Locked Restore in CI-Run [48461606518](https://github.com/MaikHo/MaiksB-Studio/actions/runs/48461606518) in allen fünf Jobs. Der strikte Lösungsbuild fand keine Produktions-/XAML-Compilerfehler, scheiterte aber im Desktop-Testprojekt. Im unabhängigen Diagnose-Log standen **536 eindeutige Diagnosen**: **534 xUnit1051**, **1 xUnit3003** für `LinuxOnlyFactAttribute` und **1 RXUIBIND015** für `SubscriptionProbeViewModel`. Eine zweite Ausgabe derselben MSBuild-Diagnosen war keine zusätzliche Fehlerzahl. Die CI endete mit **5/5 fehlgeschlagenen Jobs**; Testschritte liefen an diesem Head nicht. Die 120/120 Core-Tests von Commit `9be810a` sind ein früherer, unabhängiger Kandidatenlauf.

Auf dem isolierten Linux-x64-Checkout des Heads `66918c961b9b826e1bd688601eb7ecb7fae6aa01` gelang mit .NET SDK 10.0.404, beiden Telemetrie-Opt-outs, Single-Node-MSBuild und `--locked-mode -p:NuGetAudit=true` der Restore. Die xUnit-v3-Portierung ergänzte `TestContext.Current.CancellationToken` an genau den 534 vom Compiler lokalisierten Aufrufen in 16 Desktop-Testdateien. Bereits explizit übergebene Feature-Tokens, kontrollierte Cancellation-Quellen, Timeoutwerte, Testmethoden und Assertions blieben bestehen. `LinuxOnlyFactAttribute` übergibt jetzt `CallerFilePath`/`CallerLineNumber` an den xUnit-v3-Basiskonstruktor; die ausschließlich für den Binding-Generator verwendete `SubscriptionProbeViewModel` ist intern sichtbar.

Der Avalonia-Testhost verwendet jetzt das dokumentierte Assembly-Bootstrap mit `AvaloniaTestApplication`, `AvaloniaFact` und der standardmäßigen Per-Test-Isolation. Die 64 bisherigen manuellen `SetupWithoutStarting`-Aufrufe wurden entfernt, damit der Test nicht zusätzlich zur vom Attribut verwalteten App einen globalen Headless-Host startet. Eine Probe mit Avalonia-Per-Assembly-Isolation verringerte zwar den Headless-Ausschnitt auf 3/71 Fehler, ließ im vollständigen Desktop-Lauf aber 71/242 Fehler entstehen; sie wurde verworfen, da sie Testzustand zwischen Fällen teilt.

Der strikte Release-Lösungsbuild nach diesen Änderungen (`--no-restore --warnaserror -m:1 -nr:false -p:UseSharedCompilation=false`) bestand lokal mit 0 Warnungen und 0 Fehlern; Produktions-DLL und Test-DLL wurden gebaut. Der vollständige xUnit-v3/VSTest-Aufruf entdeckte und ausführte alle **362** Testfälle: **234/242 Desktop** und **120/120 Core** bestanden; **8 Desktop-Headless-Fälle schlugen fehl**. Im separaten Headless-Lauf waren es **63/71 bestanden**. Die verbleibenden Fälle sind tatsächliche Kandidatenbefunde, nicht als grüne Testmigration auszugeben: Layoutgrenze `SourceTrustNoticeAndImportRemainReachableAtMinimumWindowSizeWithLongSourceList`, Command-/Präsentationsbereitschaft bei Bookmark- und Linktests (`SearchOpenedDocumentBookmarkSurvivesWorkspaceSessionAndCanBeReopenedAndRemoved`, `RelativeLinkButtonOpensResolvedCandidateAndBackRevalidatesOrigin`, `BrowserOpenedDocumentCanBeBookmarkedFromTheRealLocalizedView`, `BookmarkOpenFailureClearsPreviouslyOpenedContentForChangedMissingAndRevokedTargets`, `RejectedBookmarkSaveStatusRemainsTypedAcrossLanguageAndTabActivation`, `MissingLinkTargetStaysUnavailableAndARealRevokeRemovesAuthority`, `DeselectingBlockedCandidateDoesNotLeaveListingInLoadingAndNextCandidateOpensVisibly`). Es wurde kein Test entfernt, keine Assertion gelockert und kein Produktionscode geändert.

Der neue PR-Head wurde lokal noch nicht an GitHub veröffentlicht; daher gibt es dafür noch keinen neuen CI-Lauf. Die ältere CI `48461606518` ist ausschließlich ein Befund zum Head `66918c9…` und kein Ergebnis der Portierung.
## Paket- und Supportabwägung

Avalonia 12 verlangt mindestens .NET 8 und empfiehlt .NET 10; das Projekt zielt bereits auf .NET 10. Die offizielle Avalonia-12-Migrationsdokumentation nennt Änderungen an ReactiveUI, Compiled Bindings, `TopLevel`, Fokusverhalten und Headless-Tests. ReactiveUI.Avalonia 12.1.7 zieht ReactiveUI 27 sowie die ReactiveUI-Primitives/Binding-Generation 10 nach sich; das ist eine gekoppelte Migration, nicht ein Avalonia-Pakettausch.

Der Standardgraph von Avalonia 12.2.1 löste SkiaSharp 3.119.4 auf. SkiaSharp-Upstream kennzeichnet 3.119.x als außerhalb des Supports; 2.88.x ist ebenfalls nicht gewartet. Das motiviert eine getrennte Prüfung des kohärenten SkiaSharp/NativeAssets 4.158.x-Zweigs, belegt aber keine Kompatibilität. HarfBuzzSharp 8.3.1.3 blieb im Standardgraph. Ein möglicher Override muss managed und native Assets konsistent und für alle vorhandenen Desktop-RIDs auflösen und dieselben Build-/Test-/Audit-Gates bestehen. Dieser Versuch hat **keinen** solchen Override geprüft.

Avalonia 12.2.1s Linux-Paket erfordert Tmds.DBus.Protocol mindestens 0.94.1; der vorhandene direkte Pin 0.21.3 verursachte beim ersten Restore NU1605. Im erfolgreichen Kandidatenrestore wurde im temporären Projektstand 0.95.2 verwendet. Die lokal gecachten Nuspec-Metadaten für Avalonia 12.2.1, ReactiveUI.Avalonia.Reactive 12.1.7, ReactiveUI.Reactive 27.0.0, SkiaSharp 3.119.4, HarfBuzzSharp 8.3.1.3 und Tmds.DBus.Protocol 0.95.2 nannten MIT; xunit.v3 3.2.2 nannte Apache-2.0. Das ist nur Metadatenprüfung dieser direkten Kandidatenpakete, kein vollständiges Inventar des transitiven Graphen und keine Prüfung der ausgelieferten Lizenzdateien. Ein dauerhaftes Update muss Versionsherkunft, Sicherheitskorrekturen und das vollständige Lizenz-/Lockinventar eigenständig nachweisen.

## Grenzen und nächste Abnahme

Es gab keine native GUI-, Wayland-, Windows- oder macOS-Ausführung, keine Installation und keine Veröffentlichung. Der Baseline-Testlauf 362/362 bezieht sich nur auf den alten Paketgraphen. Der Kandidaten-Locked-Restore und die früheren 120 Core-Tests belegen keine vollständige Testsuite. Der bisher geprüfte Kandidatenstand baut Produktion und Tests im strikten Release-Lösungsbuild. Die komplette Testsuite wurde am isolierten Port ausgeführt, besteht jedoch noch nicht: acht Desktop-/Headless-Fälle bleiben rot. Dies blockiert eine vollständige Avalonia-12-Kompatibilitätsbewertung. Paketmetadaten und Supportseiten ersetzen weder die Prüfung des konkreten ausgelieferten Asset-Satzes noch das bestehende Lizenz-Gate aus `DEPENDENCIES.md`.

Nächster Schritt ist die gezielte Diagnose der acht fehlgeschlagenen Desktop-/Headless-Tests innerhalb Issue #126, ohne Produktionsänderung oder schwächere Orakel. Erst nach erfolgreichem vollständigem Testlauf und exakter CI sind getrennte Paket-/Lizenz- und SkiaSharp-/HarfBuzz-Kompatibilitätsprüfungen sinnvoll. Kein Upgrade auf `main` oder Release folgt aus dieser Vorprüfung.

## Quellen

- [Avalonia 12 breaking changes](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes)
- [Avalonia Headless mit xUnit](https://docs.avaloniaui.net/docs/testing/headless-xunit)
- [ReactiveUI.Avalonia Releases](https://github.com/reactiveui/ReactiveUI.Avalonia/releases)
- [xUnit v3 migration guide](https://xunit.net/docs/getting-started/v3/migration)
- [SkiaSharp support status](https://mono.github.io/SkiaSharp/docs/releases/index.html)
- [Issue #126](https://github.com/MaikHo/MaiksB-Studio/issues/126)
