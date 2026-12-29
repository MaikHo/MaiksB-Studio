# Drittanbieterhinweise

Diese Anwendung nutzt die direkten und transitiven Pakete in [`DEPENDENCIES.md`](DEPENDENCIES.md). Die gelockten Pakete sind MIT, Apache-2.0, BSD-2-Clause (Markdig) oder BSD-3-Clause (ANGLE). Es werden keine Modelle, Icons, Fonts oder Inhalte gebündelt.

## Lizenztexte

- MIT: [`licenses/MIT.txt`](licenses/MIT.txt)
- Markdig 1.6.0: BSD-2-Clause; [`licenses/BSD-2-Clause.txt`](licenses/BSD-2-Clause.txt)
- Apache-2.0: [`licenses/Apache-2.0.txt`](licenses/Apache-2.0.txt)
- SQLitePCLRaw 2.1.13 (einschließlich nativer e_sqlite3-Pakete): Apache-2.0; SQLite selbst ist gemeinfrei, siehe [`licenses/SQLite-Copyright.txt`](licenses/SQLite-Copyright.txt)
- BSD-3-Clause: [`licenses/BSD-3-Clause.txt`](licenses/BSD-3-Clause.txt)
- ANGLE-Lizenzdatei aus dem gelockten Windows-Paket: [`licenses/ANGLE-License.txt`](licenses/ANGLE-License.txt)
- Unveränderte native Drittanbieterhinweise aus dem SkiaSharp-/HarfBuzzSharp-Paket: [`licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt`](licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt)
- Ergänzende unveränderte WebP-Patentnotiz aus dem im Skia-Quellstand referenzierten [Upstream-Commit `ca332209`](https://github.com/webmproject/libwebp/blob/ca332209cb5567c9b249c86788cb2dbf8847e760/PATENTS): [`licenses/libwebp-ca332209-PATENTS.txt`](licenses/libwebp-ca332209-PATENTS.txt). Die Aufnahme ergänzt die bisherige Sammelnotiz vorsorglich; sie ist weder eine abschließende Aussage zur rechtlichen Anwendbarkeit noch ein vollständiger Nachweis der nativen Linkbestandteile.
- Ergänzende unveränderte Lizenz-/Urheberrechtshinweise des im gepinnten Skia-Quellstand referenzierten [GIF-Codecs `d06d2a6d`](https://skia.googlesource.com/libgifcodec/+/d06d2a6d42baf6c0c91cacc28df2542a911d05fe/LICENSE.md): [`licenses/libgifcodec-d06d2a6d-LICENSE.txt`](licenses/libgifcodec-d06d2a6d-LICENSE.txt). Ergänzt die allgemeine GIF-Sammelnotiz um die konkreten Dateizuordnungen und BSD-Hinweise. Keine Auswahl einer Tri-Lizenzoption und kein Nachweis der tatsächlichen Einbindung in jede Binärdatei.
- MCP C# SDK 2.4.1 Lizenzübergang/Lizenztext (Apache-2.0 mit Legacy-MIT-Beiträgen) und unveränderte SDK-Drittanbieterhinweise aus dem gleichversionierten Tag: [`licenses/ModelContextProtocol-2.4.1-LICENSE.txt`](licenses/ModelContextProtocol-2.4.1-LICENSE.txt), [`licenses/ModelContextProtocol-2.4.1-THIRD-PARTY-NOTICES.txt`](licenses/ModelContextProtocol-2.4.1-THIRD-PARTY-NOTICES.txt)
- AvaloniaEdit 11.3.0: [MIT-Portlizenz](licenses/AvaloniaEdit-11.3.0-LICENSE.txt) und [MIT-Ursprungsheader der AvalonEdit-/SharpDevelop-Anteile](licenses/AvaloniaEdit-11.3.0-THIRD-PARTY-NOTICES.txt), aus dem [exakten Upstream-Tag](https://github.com/AvaloniaUI/AvaloniaEdit/tree/583f2f8279cf50830eb7fd79c73dec554a232abf).
- Avalonia.Native 11.3.9: unveränderte [`licence.md` aus AvaloniaUI/Avalonia, Commit `4e302560fc9f84de1fe64360e29165574cf2ea65`](licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt) ([Upstream-Quelle](https://github.com/AvaloniaUI/Avalonia/blob/4e302560fc9f84de1fe64360e29165574cf2ea65/licence.md))
- Gemeinsamer unveränderter `LICENSE.txt` aus den gelockten macOS-NuGet-Archiven SkiaSharp.NativeAssets.macOS 2.88.9 und HarfBuzzSharp.NativeAssets.macOS 8.3.1.1 ([Paketquelle SkiaSharp](https://www.nuget.org/packages/SkiaSharp.NativeAssets.macOS/2.88.9), [Paketquelle HarfBuzzSharp](https://www.nuget.org/packages/HarfBuzzSharp.NativeAssets.macOS/8.3.1.1)): [`licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt`](licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt)

Die ANGLE-Binärdateien und die Skia-/HarfBuzz-Native-Assets führen zusätzliche BSD-, MIT- und andere Hinweise mit. Für diese Komponenten gelten die vollständigen Upstream-Hinweise in der oben verlinkten 139.775-Byte-Datei; sie darf für Distributionen nicht weggelassen oder lokalisiert werden. Die gelockten NuGet-Pakete deklarieren MIT für HarfBuzzSharp 8.3.1.1 und SkiaSharp 2.88.9.

Microsoft.Data.Sqlite 10.0.15 deklariert MIT. Seine SQLitePCLRaw-Abhängigkeiten sind auf 2.1.13 gelockt und deklarieren Apache-2.0. Das native Paket enthält RID-spezifische SQLite-Binärdateien; der konkrete RID-Bestand ist in `DEPENDENCIES.md` genannt. Der vorherige Stand 2.1.11 war laut GHSA-2m69-gcr7-jv3q betroffen; die hier gelockte Version 2.1.13 liegt oberhalb des Upstream-Fixstands 2.1.12. SQLite selbst ist gemeinfrei. Die konkreten Binärdateien wurden nicht unabhängig statisch untersucht.

Der unveränderte Sammelhinweis nennt außerdem LGPL-2.1 für `libmicrohttpd` und einen MPL/GPL/LGPL-trilizenzierten GIF-Codeabschnitt (nicht `mozconf.h`). Die konkreten Quelldateien sind nicht als Dateien im Linux-NuGet-Paket enthalten. Upstream-Konfiguration für SkiaSharp 2.88.9 belegt für Linux die gebündelten Builds bestimmter Grafikbibliotheken und der NoDependencies-Variante das Abschalten von Fontconfig; sie belegt nicht vollständig, ob die beiden genannten Notices für alle ausgelieferten RID-Binärdateien anwendbar sind. Weder dynamische Abhängigkeitslisten noch fehlende Quelldateien oder Symbole beweisen vollständige Abwesenheit. Ein komponentengenauer Scan/Buildgraph-Nachweis der konkreten Native Assets ist offen. Die Notices bleiben daher unverändert enthalten; es wurde kein Release erstellt.

xunit.abstractions 2.0.3 weist im Nuspec auf die Apache-2.0-Lizenzdatei des xUnit-Projekts. Die Zuordnung ist geprüft und als Apache-2.0 im SBOM hinterlegt. Die restlichen NuGet-Lizenzen werden aus den versionierten Nuspec-Ausdrücken gelesen.

Bei einer Distribution sind `LICENSE`, `THIRD-PARTY-NOTICES.md`, `licenses/` und die zu genau diesem RID gehörenden Hinweise mitzuliefern. Dieses Repository enthält noch keine Installer oder veröffentlichte Binärdateien.
