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
| Desktop | Microsoft.Data.Sqlite | 10.0.15 | MIT |
| Desktop | Markdig | 1.6.0 | BSD-2-Clause |
| Desktop | Tmds.DBus.Protocol | 0.21.3 | MIT |
| Tests | Avalonia.Headless.XUnit | 11.3.9 | MIT |
| Tests | Microsoft.NET.Test.Sdk | 18.0.1 | MIT |
| Tests | xunit | 2.9.3 | Apache-2.0 |
| Tests | xunit.runner.visualstudio | 3.1.5 | Apache-2.0 |

`Tmds.DBus.Protocol` ist als direkte Abhängigkeitsüberschreibung gepinnt, weil Avalonia 11.3.9 sonst die anfällige Version 0.21.2 einzieht. Version 0.21.3 ist der vom Upstream veröffentlichte Rückport der Sicherheitskorrektur für GHSA-xrw6-gwf8-vvr9. Markdig 1.6.0 wurde anhand seines konkreten NuGet-Stands (BSD-2-Clause, keine zusätzlichen Dependencies für net10.0) und des Upstream-Repositories geprüft. Die Pipeline verwendet Markdigs AST, `DisableHtml` und ausschließlich die gezielte `UsePipeTables`-Erweiterung; keine HTML-Ausgabe, Diagrammverarbeitung oder Linkaktivierung.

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
| Microsoft.Data.Sqlite.Core | 10.0.15 | MIT |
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
| SQLitePCLRaw.bundle_e_sqlite3 | 2.1.13 | Apache-2.0 |
| SQLitePCLRaw.core | 2.1.13 | Apache-2.0 |
| SQLitePCLRaw.lib.e_sqlite3 | 2.1.13 | Apache-2.0; native SQLite builds |
| SQLitePCLRaw.provider.e_sqlite3 | 2.1.13 | Apache-2.0 |
| System.ComponentModel.Annotations | 5.0.0 | MIT |
| System.Reactive | 6.0.1 | MIT |
| xunit.abstractions | 2.0.3 | Apache-2.0 |
| xunit.analyzers | 1.18.0 | Apache-2.0 |
| xunit.assert | 2.9.3 | Apache-2.0 |
| xunit.core | 2.9.3 | Apache-2.0 |
| xunit.extensibility.core | 2.9.3 | Apache-2.0 |
| xunit.extensibility.execution | 2.9.3 | Apache-2.0 |

## Native Komponenten

Microsoft.Data.Sqlite 10.0.15 deklariert MIT und zieht laut konkretem NuGet-Nuspec Microsoft.Data.Sqlite.Core 10.0.15 sowie SQLitePCLRaw 2.1.13 ein. Der Bundle-/Provider-Code und die nativen NuGet-Pakete deklarieren Apache-2.0; `SQLitePCLRaw.lib.e_sqlite3` enthält native SQLite-Builds. Die konkreten gelockten Dateien für die Projekt-RIDs sind `runtimes/linux-x64/native/libe_sqlite3.so`, `runtimes/osx-x64/native/libe_sqlite3.dylib`, `runtimes/osx-arm64/native/libe_sqlite3.dylib` und `runtimes/win-x64/native/e_sqlite3.dll`. Der vorherige Paketstand 2.1.11 ist von [GHSA-2m69-gcr7-jv3q](https://github.com/advisories/GHSA-2m69-gcr7-jv3q) betroffen; NuGet kennzeichnet ihn als verwundbar. Der behobene Paketstand beginnt bei 2.1.12; der konkrete Restore fixiert 2.1.13 über Microsoft.Data.Sqlite 10.0.15. Im mitgelieferten Paket sind keine separaten SQLite-Quelltexte enthalten. SQLite selbst ist gemeinfrei; Upstream-Hinweise: [SQLite Copyright](https://sqlite.org/copyright.html). Die gelockten nativen Dateien wurden in diesem Ticket nicht vollständig binär-/buildgraph-analysiert. Kein Release-Binärsatz wurde erzeugt.

RID-spezifische Runtime-Assets kommen aus den gelockten Paketen. Die veröffentlichten Plattformpakete verwenden je nach Ziel unter anderem `libSkiaSharp.so` und `libHarfBuzzSharp.so` (Linux), `libSkiaSharp.dylib` und `libHarfBuzzSharp.dylib` (macOS) sowie `libSkiaSharp.dll`, `libHarfBuzzSharp.dll` und `av_libglesv2.dll` (Windows). Die Pakete und Plattformdateien bleiben im SBOM über die NuGet-Paket-IDs auffindbar. Das WebAssembly-Paket ist im gemeinsamen Lockgraph vorhanden, gehört aber nicht zu einem Desktop-RID.

Die für diese Paketversionen mitgelieferten Upstream-Hinweistexte sind Sammelhinweise und nennen LGPL-2.1 für `libmicrohttpd` sowie einen MPL/GPL/LGPL-trilizenzierten GIF-Codeabschnitt (der geprüfte Text bezeichnet ihn nicht als `mozconf.h`). Die Inhalte der betroffenen Quelldateien sind nicht als eigene Dateien im Linux-NuGet-Paket enthalten. Die geprüfte [Upstream-Builddatei für SkiaSharp 2.88.9](https://github.com/mono/SkiaSharp/blob/v2.88.9/native/linux/build.cake) konfiguriert Linux mit eingebetteten statt Systemversionen von Expat, FreeType, libjpeg-turbo, libpng, libwebp und zlib; der [Linux-NoDependencies-Build](https://github.com/mono/SkiaSharp/blob/v2.88.9/native/linuxnodeps/build.cake) schaltet Fontconfig ab. Das belegt keine Abwesenheit der genannten Komponenten in sämtlichen ausgelieferten Binärdateien. Die [NuGet-Packdefinition](https://github.com/mono/SkiaSharp/blob/v2.88.9/nuget/SkiaSharp.NativeAssets.Linux.nuspec) enthält Native Assets für mehrere RIDs; die aktuelle Prüfung hat weder alle konkreten RID-Binärdateien statisch aufgelöst noch deren Build-Abhängigkeitsgraph vollständig ausgewertet. `ldd` und fehlende Quelldateien/Symbole wären dafür allein kein Abwesenheitsnachweis. Die Hinweise bleiben deshalb enthalten und die Anwendbarkeit für konkrete RID-Binaries ist offen. Es wurde kein Release-Artefakt erstellt; eine Freigabe benötigt weiterhin eine Prüfung der konkreten Dateien und der Lizenzpflichten.

Für das momentan frameworkabhängige Projekt wird kein .NET-Runtime-Bundle eingebettet. Ein späterer self-contained Publish muss die mitgelieferte .NET-Runtime, den konkreten RID-Dateibaum sowie dessen Lizenzhinweise zusätzlich in ein Artefakt-SBOM aufnehmen.

## Maschinenlesbarer Nachweis

`tools/create-sbom.py` erstellt deterministisch `artifacts/maiksb-studio.spdx.json` (SPDX 2.3) aus den Lockfiles, den durch Locked Restore erzeugten `project.assets.json`-Dateien und dem NuGet-Cache. Die exakten Paketknoten stammen aus der Lockfile-Auflösung je TFM/RID; Kanten kommen aus dem jeweiligen Assets-Zielgraphen. Der TFM-Lockeintrag wird gemäß NuGet-Format um RID-spezifische Deltas ergänzt. Fehlende Paketauflösungen brechen die Erzeugung ab. Direkte Projektkanten werden aus den Framework-Abhängigkeiten abgeleitet. Das Dokument enthält Paketversionen, SHA-512 aus dem Lockfile, Package URLs, deklarierte Lizenzen und Kanten. Es inventarisiert den NuGet-Abhängigkeitsgraphen, behauptet keine vollständige native Dateianalyse und ist kein SBOM eines Release-Artefakts.

```sh
python3 tools/create-sbom.py --packages "$HOME/.nuget/packages" --output artifacts/maiksb-studio.spdx.json
```

Vor der Generierung ist `dotnet restore MaiksB.Studio.sln --locked-mode` erforderlich, damit die `obj/project.assets.json`-Zielgraphen vorhanden sind. Der Graph-Invariantentest läuft mit `python3 -m unittest tools/test_create_sbom.py`.

Akzeptanzbedingung für neue Einträge: Lizenz anhand der konkreten Paketversion und nativer Lieferbestandteile prüfen, erforderliche Hinweise in `THIRD-PARTY-NOTICES.md`/`licenses/` aufnehmen und Lockfile sowie SBOM aktualisieren. Unbekannte Lizenzen sind ein Stopper. LGPL/MPL sind gesondert zu beurteilen; GPL/AGPL, proprietäre oder kostenpflichtige Pakete bleiben ohne ausdrückliche Genehmigung ausgeschlossen.
