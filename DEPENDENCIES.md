# Abhängigkeiten und Lieferkettennachweis

Die Projektlizenz ist MIT. Paketversionen stehen zentral in `Directory.Packages.props`; `packages.lock.json` bindet die vollständigen NuGet-Auflösungen für `linux-x64`, `osx-x64`, `osx-arm64` und `win-x64`. CI muss mit `dotnet restore MaiksB.Studio.sln --locked-mode` auflösen. Neue Abhängigkeiten benötigen eine konkrete Versions- und Lizenzprüfung vor dem Eintrag.

## Direkte NuGet-Abhängigkeiten

| Projekt | Paket | Version | Lizenz |
|---|---|---:|---|
| Desktop | Avalonia | 11.3.9 | MIT |
| Desktop | Avalonia.Desktop | 11.3.9 | MIT |
| Desktop | Avalonia.ReactiveUI | 11.3.9 | MIT |
| Desktop | Avalonia.Themes.Fluent | 11.3.9 | MIT |
| Desktop | Microsoft.Extensions.DependencyInjection | 10.0.2 | MIT |
| Desktop | Tmds.DBus.Protocol | 0.21.3 | MIT |
| Tests | Avalonia.Headless.XUnit | 11.3.9 | MIT |
| Tests | Microsoft.NET.Test.Sdk | 18.0.1 | MIT |
| Tests | xunit | 2.9.3 | Apache-2.0 |
| Tests | xunit.runner.visualstudio | 3.1.5 | Apache-2.0 |

`Tmds.DBus.Protocol` ist als direkte Abhängigkeitsüberschreibung gepinnt, weil Avalonia 11.3.9 sonst die anfällige Version 0.21.2 einzieht. Version 0.21.3 ist der vom Upstream veröffentlichte Rückport der Sicherheitskorrektur für GHSA-xrw6-gwf8-vvr9.

## Transitive Abhängigkeiten

Diese Liste vereinigt die gelockten Desktop- und Testgraphen; die Testabhängigkeiten sind nicht Teil des Desktop-Projekts. Die versionsbezogenen Lizenzangaben stammen aus den NuGet-Nuspec-Metadaten oder den im NuGet-Paket enthaltenen Lizenzdateien.

| Paket | Version | Lizenz |
|---|---:|---|
| Avalonia.Angle.Windows.Natives | 2.1.25547.20250602 | BSD-3-Clause |
| Avalonia.BuildServices | 11.3.2 | MIT |
| Avalonia.FreeDesktop | 11.3.9 | MIT |
| Avalonia.Headless | 11.3.9 | MIT |
| Avalonia.Native | 11.3.9 | MIT |
| Avalonia.Remote.Protocol | 11.3.9 | MIT |
| Avalonia.Skia | 11.3.9 | MIT |
| Avalonia.Win32 | 11.3.9 | MIT |
| Avalonia.X11 | 11.3.9 | MIT |
| DynamicData | 8.4.1 | MIT |
| HarfBuzzSharp | 8.3.1.1 | MIT |
| HarfBuzzSharp.NativeAssets.Linux | 8.3.1.1 | MIT |
| HarfBuzzSharp.NativeAssets.macOS | 8.3.1.1 | MIT |
| HarfBuzzSharp.NativeAssets.WebAssembly | 8.3.1.1 | MIT |
| HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.1 | MIT |
| MicroCom.Runtime | 0.11.0 | MIT |
| Microsoft.CodeCoverage | 18.0.1 | MIT |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.2 | MIT |
| Microsoft.TestPlatform.ObjectModel | 18.0.1 | MIT |
| Microsoft.TestPlatform.TestHost | 18.0.1 | MIT |
| Newtonsoft.Json | 13.0.3 | MIT |
| ReactiveUI | 20.1.1 | MIT |
| SkiaSharp | 2.88.9 | MIT |
| SkiaSharp.NativeAssets.Linux | 2.88.9 | MIT |
| SkiaSharp.NativeAssets.macOS | 2.88.9 | MIT |
| SkiaSharp.NativeAssets.WebAssembly | 2.88.9 | MIT |
| SkiaSharp.NativeAssets.Win32 | 2.88.9 | MIT |
| Splat | 15.1.1 | MIT |
| System.ComponentModel.Annotations | 5.0.0 | MIT |
| System.Reactive | 6.0.1 | MIT |
| xunit.abstractions | 2.0.3 | Apache-2.0 |
| xunit.analyzers | 1.18.0 | Apache-2.0 |
| xunit.assert | 2.9.3 | Apache-2.0 |
| xunit.core | 2.9.3 | Apache-2.0 |
| xunit.extensibility.core | 2.9.3 | Apache-2.0 |
| xunit.extensibility.execution | 2.9.3 | Apache-2.0 |

## Native Komponenten

RID-spezifische Runtime-Assets kommen aus den gelockten Paketen. Die veröffentlichten Plattformpakete verwenden je nach Ziel unter anderem `libSkiaSharp.so` und `libHarfBuzzSharp.so` (Linux), `libSkiaSharp.dylib` und `libHarfBuzzSharp.dylib` (macOS) sowie `libSkiaSharp.dll`, `libHarfBuzzSharp.dll` und `av_libglesv2.dll` (Windows). Die Pakete und Plattformdateien bleiben im SBOM über die NuGet-Paket-IDs auffindbar. Das WebAssembly-Paket ist im gemeinsamen Lockgraph vorhanden, gehört aber nicht zu einem Desktop-RID.

Der zusammen mit SkiaSharp/HarfBuzzSharp ausgelieferte Upstream-Hinweistext enthält auch Einträge für LGPL-2.1 (`libmicrohttpd`) und einen MPL/GPL/LGPL-trilizenzierten Header (`mozconf.h`). Diese Einträge sind keine NuGet-Pakete im gelockten Graph. Der Linux-NuGet-Paketinhalt enthält keine dieser Quelldateien; `ldd` am dortigen `libSkiaSharp.so` zeigte keine dynamische `libmicrohttpd`-Abhängigkeit. Eine statische Artefaktprüfung pro RID wurde nicht ausgeführt. Der Upstream-Hinweis wird vollständig aufbewahrt; vor Veröffentlichung muss die genaue Binärdatei auf diese Komponenten geprüft und deren Lizenzpflicht geklärt werden. Bei tatsächlich enthaltenem GPL/AGPL-Code ist ohne ausdrückliche Genehmigung keine Distribution freigegeben.

Für das momentan frameworkabhängige Projekt wird kein .NET-Runtime-Bundle eingebettet. Ein späterer self-contained Publish muss die mitgelieferte .NET-Runtime, den konkreten RID-Dateibaum sowie dessen Lizenzhinweise zusätzlich in ein Artefakt-SBOM aufnehmen.

## Maschinenlesbarer Nachweis

`tools/create-sbom.py` erstellt deterministisch `artifacts/maiksb-studio.spdx.json` (SPDX 2.3) aus den Lockfiles und dem NuGet-Cache. Das Dokument enthält Paketversionen, SHA-512 aus dem Lockfile, Package URLs, deklarierte Lizenzen und Abhängigkeitsbeziehungen. Die gelockte Paketliste und das SPDX-Dokument sind Quellnachweise; ein SBOM über tatsächlich veröffentlichte, pro RID erzeugte Binärdateien ist erst nach einem solchen Publish möglich.

```sh
python3 tools/create-sbom.py --packages "$HOME/.nuget/packages" --output artifacts/maiksb-studio.spdx.json
```

Akzeptanzbedingung für neue Einträge: Lizenz anhand der konkreten Paketversion und nativer Lieferbestandteile prüfen, erforderliche Hinweise in `THIRD-PARTY-NOTICES.md`/`licenses/` aufnehmen und Lockfile sowie SBOM aktualisieren. Unbekannte Lizenzen sind ein Stopper. LGPL/MPL sind gesondert zu beurteilen; GPL/AGPL, proprietäre oder kostenpflichtige Pakete bleiben ohne ausdrückliche Genehmigung ausgeschlossen.
