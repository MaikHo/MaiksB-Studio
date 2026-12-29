# Abhängigkeiten und Lieferkettennachweis

Die Projektlizenz ist MIT. Paketversionen stehen zentral in `Directory.Packages.props`; `packages.lock.json` bindet die vollständigen NuGet-Auflösungen für `linux-x64`, `osx-x64`, `osx-arm64` und `win-x64`. CI muss mit `dotnet restore MaiksB.Studio.sln --locked-mode` auflösen. Neue Abhängigkeiten benötigen eine konkrete Versions- und Lizenzprüfung vor dem Eintrag.

## Direkte NuGet-Abhängigkeiten

| Projekt | Paket | Version | Lizenz |
|---|---|---:|---|
| Desktop | Avalonia | 11.3.9 | MIT |
| Desktop | Avalonia.AvaloniaEdit | 11.3.0 | MIT (Port und SharpDevelop-Ursprungsanteile) |
| Desktop | Avalonia.Desktop | 11.3.9 | MIT |
| Desktop | Avalonia.ReactiveUI | 11.3.9 | MIT |
| Desktop | Avalonia.Themes.Fluent | 11.3.9 | MIT |
| Desktop | Microsoft.Extensions.DependencyInjection | 10.0.2 | MIT |
| Desktop | Microsoft.Data.Sqlite | 10.0.15 | MIT |
| Desktop | Markdig | 1.6.0 | BSD-2-Clause |
| Desktop | Tmds.DBus.Protocol | 0.21.3 | MIT |
| MCP | Microsoft.Extensions.DependencyInjection | 10.0.2 | MIT |
| MCP | ModelContextProtocol | 2.4.1 | Apache-2.0; Legacy-MIT-Beiträge gemäß Tag-LICENSE |
| Tests | Avalonia.Headless.XUnit | 11.3.9 | MIT |
| Tests | Microsoft.NET.Test.Sdk | 18.0.1 | MIT |
| Tests | xunit | 2.9.3 | Apache-2.0 |
| Tests | xunit.runner.visualstudio | 3.1.5 | Apache-2.0 |

`Tmds.DBus.Protocol` ist als direkte Abhängigkeitsüberschreibung gepinnt, weil Avalonia 11.3.9 sonst die anfällige Version 0.21.2 einzieht. Version 0.21.3 ist der vom Upstream veröffentlichte Rückport der Sicherheitskorrektur für GHSA-xrw6-gwf8-vvr9. Markdig 1.6.0 wurde anhand seines konkreten NuGet-Stands (BSD-2-Clause, keine zusätzlichen Dependencies für net10.0) und des Upstream-Repositories geprüft. Die Pipeline verwendet Markdigs AST, `DisableHtml` und ausschließlich die gezielte `UsePipeTables`-Erweiterung; keine HTML-Ausgabe, Diagrammverarbeitung oder Linkaktivierung.

Avalonia.AvaloniaEdit 11.3.0 wird ausschließlich im Desktop-Editor eingesetzt; die net6.0-Paketassets sind mit net10.0 kompatibel, Nuspec: MIT und direkte Avalonia-Abhängigkeit ab 11.0.0, im gelockten Graphen weiterhin 11.3.9. Das Paket enthält keinen separaten LICENSE-/NOTICE-Text. Upstream-Tag [11.3.0](https://github.com/AvaloniaUI/AvaloniaEdit/tree/583f2f8279cf50830eb7fd79c73dec554a232abf) enthält die MIT-Portlizenz von Eli Arbel und MIT-Quellheader von AlphaSierraPapa für das SharpDevelop-Team (2010–2013/2014); beide Hinweise werden unter `licenses/` beigelegt. Keine TextMate-, Browser- oder weitere Editor-Abhängigkeit.

Für den isolierten MCP-Host wurde der offizielle C#-SDK-Release v2.4.1 vom 2026-12-04 geprüft. Die tatsächlich verwendeten Pakete sind `ModelContextProtocol` 2.4.1 direkt und `ModelContextProtocol.Core` 2.4.1 transitiv; `Microsoft.Extensions.DependencyInjection` 10.0.2 ist für den kleinen .NET-DI-Composition-Root nötig. Beide konkreten MCP-Nugets deklarieren im Nuspec `Apache-2.0`. Die inspizierten Nupkg-Archive enthalten weder `LICENSE` noch `NOTICE`/`THIRD-PARTY-NOTICES`; ihr README benennt Apache-2.0, ist aber nicht der Paketlizenznachweis. Das gleichversionierte Upstream-Tag [v2.4.1](https://github.com/modelcontextprotocol/csharp-sdk/tree/v2.4.1) enthält ein `LICENSE` mit der ausdrücklichen Lizenzübergangsregel: neue und umgelizenzierte Beiträge sind Apache-2.0, Beiträge ohne Zustimmung zur Umlizenzierung bleiben MIT. Das Tag enthält außerdem `THIRD-PARTY-NOTICES.txt`, unter anderem mit MIT-Hinweisen für mcpdotnet und Polyfills. Diese beiden Dateien wurden unverändert unter `licenses/ModelContextProtocol-2.4.1-*` übernommen. Daher dokumentiert dieses Projekt die SDK-Lieferung als Apache-2.0 **mit fortgeltenden Legacy-MIT-Beiträgen**, nicht als ausschließlich Apache-2.0. SPDX-`licenseDeclared` folgt weiterhin der Nuspec-Expression und wird durch diesen konkreten Tag-/Lieferinhalt-Nachweis ergänzt.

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
| Microsoft.Extensions.AI.Abstractions | 10.11.0 | MIT |
| Microsoft.Extensions.Caching.Abstractions | 10.0.14 | MIT |
| Microsoft.Extensions.Configuration.Abstractions | 10.0.14 | MIT |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.14 | MIT |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.2 | MIT |
| Microsoft.Extensions.Diagnostics.Abstractions | 10.0.14 | MIT |
| Microsoft.Extensions.FileProviders.Abstractions | 10.0.14 | MIT |
| Microsoft.Extensions.Hosting.Abstractions | 10.0.14 | MIT |
| Microsoft.Extensions.Logging.Abstractions | 10.0.14 | MIT |
| Microsoft.Extensions.Options | 10.0.14 | MIT |
| Microsoft.Extensions.Primitives | 10.0.14 | MIT |
| Microsoft.TestPlatform.ObjectModel | 18.0.1 | MIT |
| Microsoft.TestPlatform.TestHost | 18.0.1 | MIT |
| ModelContextProtocol.Core | 2.4.1 | Apache-2.0; Legacy-MIT-Beiträge gemäß Tag-LICENSE |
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

### Begrenzter positiver macOS-Symbolbefund und WebP-Hinweisvergleich

Für die anhand ihrer Universal-Datei-SHA-256 identifizierten macOS-Paketdateien `SkiaSharp.NativeAssets.macOS` 2.88.9 (`169e3c792cd1d364e518c9d693d74580659569dff8bafb4719c7576a556bccc3`) und `HarfBuzzSharp.NativeAssets.macOS` 8.3.1.1 (`bdfb4e1001ae1b24cff6e1ebe740e0bbf88e5bd2678aa8409cadfac960f09037`) wurde zunächst die Paket-/Cache-Zuordnung und Mach-O-Metadaten geprüft ([Teilnachweis vom 2026-12-08](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7532689643)). Eine weitere lesende Prüfung fand in beiden Slices der SkiaSharp-Datei die definierten WebP-Symbole `_WebPGetInfo` und `_WebPDecodeRGBA` in `__TEXT,__text`; in HarfBuzzSharp wurden `_hb_version_string` und `_hb_buffer_create` ebenfalls als definierte Symbole in beiden Slices beobachtet ([Symbolteilnachweis vom 2026-12-08](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7534076246)). Das stützt die Einbindung dieser Funktionen in die untersuchten macOS-Dateien. Es belegt weder eine vollständige Linkmap noch die exakte Producer-Quellrevision oder die Abwesenheit weiterer statischer beziehungsweise dynamisch geladener Komponenten. Symbolnamen können durch Strippen, Umbenennung und Linkeroptimierung beeinflusst werden; ihr Fehlen wäre kein Abwesenheitsnachweis. Die Prüfung war keine native macOS-Ausführung und keine Supportzusage.

Der Beilagenvergleich wurde unabhängig am Basisstand `ba7e0169c4d8baa15332fb11636a517f9c452001` gegen den vollständigen, damals durch `tools/publish_attachments.py` definierten Satz von 14 macOS-/Desktop-Pflichtpfaden vorgenommen; alle 14 waren reguläre, lesbare Dateien. Als Quellen dienten das gepinnte [`COPYING`](https://github.com/webmproject/libwebp/blob/ca332209cb5567c9b249c86788cb2dbf8847e760/COPYING) und [`PATENTS`](https://github.com/webmproject/libwebp/blob/ca332209cb5567c9b249c86788cb2dbf8847e760/PATENTS) aus `webmproject/libwebp` Commit `ca332209cb5567c9b249c86788cb2dbf8847e760`. Die abgerufene `COPYING`-Datei umfasst 1.496 Bytes (SHA-256 `5aec868f669e384a22372a4e8a1a6cd7d44c64cd451f960ca69cc170d1e13acf`) und stimmt mit Git-Blob-ID `7a6f99547d4d6b4c5e6d5321acfaeba313e08de3` überein; `PATENTS` umfasst 1.436 Bytes (SHA-256 `cc3273e0694ea5896145e0677699b53471b03ea43021ddc50e7923fbb9f5023c`) und stimmt mit Git-Blob-ID `caedf607e95ae4c3dc84d057fddcc301cd0e4863` überein. Die Prüfung der versionierten Pflichtbeilagen ergab:

- **`COPYING`:** kein bytegleiches vollständiges Beilagenfile und kein unveränderter, zusammenhängender Byteausschnitt. Nach UTF-8-Dekodierung und Ersetzen jeder Folge von Leerraum durch ein einzelnes ASCII-Leerzeichen ist der vollständige Quelltext im vorhandenen `licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt` enthalten.
- **`PATENTS`:** weder ein bytegleiches vollständiges Beilagenfile noch ein unveränderter Byteausschnitt; auch der vollständige Text ist nach derselben Leerraum-Normalisierung in keinem der 14 erforderlichen Pfade enthalten. Einzelne Patentformulierungen in anderen Hinweisen sind keine Übereinstimmung mit dieser vollständigen gepinnten Datei.

Dies ist ein begrenzter Dateitextvergleich gegen den versionierten Pflichtsatz dieses Stands. Er bestimmt nicht, ob `COPYING` oder `PATENTS` für eine konkrete Verteilung rechtlich beizulegen sind, ob die vorhandenen Hinweise alle Lizenzpflichten erfüllen oder welche Patent-/Urheberrechte gelten. Diese rechtliche und vollständige Lieferumfangsbewertung bleibt offen. Der Dateibefund ändert keine Beilage oder Buildkonfiguration und ist kein Release-Nachweis.

**Nachtrag zum bestehenden Teilbefund (#11):** Der gepinnte Skia-Quellstand [`4bed689`/DEPS](https://github.com/mono/skia/blob/4bed689c9c9eb77a120c6a9d54af6a572c85d1c2/DEPS) verweist weiterhin auf WebP `ca332209cb5567c9b249c86788cb2dbf8847e760`. Die dortige unveränderte separate `PATENTS`-Datei (1.436 Bytes, SHA-256 `cc3273e0694ea5896145e0677699b53471b03ea43021ddc50e7923fbb9f5023c`, Git-Blob `caedf607e95ae4c3dc84d057fddcc301cd0e4863`) ist jetzt unter [`licenses/libwebp-ca332209-PATENTS.txt`](licenses/libwebp-ca332209-PATENTS.txt) als ergänzende Pflichtbeilage im aktuellen Staging-Vertrag enthalten. Fehlende oder veränderte Beilage wird abgewiesen; der bisherige Sammelhinweis und historische Lieferbelege bleiben unverändert. Damit ist die konkrete Lücke im Beilagenbestand behoben, nicht die offene vollständige Zuordnung statischer Komponenten, rechtliche Bewertung oder Release-/Native-Abnahme.

**Ergänzung zum GIF-Quellpfad (#11, 29.12.2026):** Der gepinnte Skia-Stand [`4bed689`/DEPS](https://github.com/mono/skia/blob/4bed689c9c9eb77a120c6a9d54af6a572c85d1c2/DEPS#L27) verweist auf `libgifcodec` `d06d2a6d42baf6c0c91cacc28df2542a911d05fe`. Die [Quell-Lizenzdatei](https://skia.googlesource.com/libgifcodec/+/d06d2a6d42baf6c0c91cacc28df2542a911d05fe/LICENSE.md) wurde zweimal separat abgerufen; 4.996 Bytes, SHA-256 `d56bafdaeaa793331a29e9766b7efe66524c98533da798a57201e291863ef625`, Git-Blob `d1f576354a56cdcdac39a87a72c5b4cf4f378738`. Im vollständigen bisherigen 17-Datei-Pflichtsatz von Main `e487bf805312b5225df2fd9b608f4be7fd076468` war die Gesamtdatei weder bytegleich noch nach Leerraum-Normalisierung vorhanden. Der Sammelhinweis enthält den Mozilla-Lizenzblock; die Zuordnung zu den beiden Reader-Quelldateien sowie die konkreten BSD-Urheberrechtszeilen Google 2019 und Apple 2006 fehlen nach demselben Textvergleich. Die unveränderte Quell-Lizenz liegt vorsorglich als [`licenses/libgifcodec-d06d2a6d-LICENSE.txt`](licenses/libgifcodec-d06d2a6d-LICENSE.txt) im Beilagenvertrag; fehlende oder abweichende Bytes werden abgewiesen. Dies belegt die konkrete Textlücke und Beilagenkorrektur, nicht die tatsächlichen GN-/Linkargumente der paketierten Binärdateien, eine Auswahl der MPL/GPL/LGPL-Lizenz, die vollständige Erfüllung rechtlicher Pflichten oder eine Release-Freigabe. Die bisherige Sammelnotiz bleibt unverändert.

Für das momentan frameworkabhängige Projekt wird kein .NET-Runtime-Bundle eingebettet. Ein späterer self-contained Publish muss die mitgelieferte .NET-Runtime, den konkreten RID-Dateibaum sowie dessen Lizenzhinweise zusätzlich in ein Artefakt-SBOM aufnehmen.

## Maschinenlesbarer Nachweis

`tools/create-sbom.py` erstellt deterministisch `artifacts/maiksb-studio.spdx.json` (SPDX 2.3) aus den Lockfiles, den durch Locked Restore erzeugten `project.assets.json`-Dateien und dem NuGet-Cache. Die exakten Paketknoten stammen aus der Lockfile-Auflösung je TFM/RID; Kanten kommen aus dem jeweiligen Assets-Zielgraphen. Der TFM-Lockeintrag wird gemäß NuGet-Format um RID-spezifische Deltas ergänzt. Fehlende Paketauflösungen brechen die Erzeugung ab. Direkte Projektkanten werden aus den Framework-Abhängigkeiten abgeleitet. Das Dokument enthält Paketversionen, SHA-512 aus dem Lockfile, Package URLs, deklarierte Lizenzen und Kanten. Es inventarisiert den NuGet-Abhängigkeitsgraphen, behauptet keine vollständige native Dateianalyse und ist kein SBOM eines Release-Artefakts.

```sh
python3 tools/create-sbom.py --packages "$HOME/.nuget/packages" --output artifacts/maiksb-studio.spdx.json
```

Vor der Generierung ist `dotnet restore MaiksB.Studio.sln --locked-mode` erforderlich, damit die `obj/project.assets.json`-Zielgraphen vorhanden sind. Der Graph-Invariantentest läuft mit `python3 -m unittest tools/test_create_sbom.py`.

Akzeptanzbedingung für neue Einträge: Lizenz anhand der konkreten Paketversion und nativer Lieferbestandteile prüfen, erforderliche Hinweise in `THIRD-PARTY-NOTICES.md`/`licenses/` aufnehmen und Lockfile sowie SBOM aktualisieren. Unbekannte Lizenzen sind ein Stopper. LGPL/MPL sind gesondert zu beurteilen; GPL/AGPL, proprietäre oder kostenpflichtige Pakete bleiben ohne ausdrückliche Genehmigung ausgeschlossen.
