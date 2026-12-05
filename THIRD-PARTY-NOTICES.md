# Drittanbieterhinweise

Diese Anwendung nutzt die direkten und transitiven Pakete in [`DEPENDENCIES.md`](DEPENDENCIES.md). Die gelockten Laufzeit- und Testpakete sind MIT oder Apache-2.0, mit einer BSD-3-Clause-Lizenz für ANGLE. Es werden keine Modelle, Icons, Fonts oder Inhalte gebündelt.

## Lizenztexte

- MIT: [`licenses/MIT.txt`](licenses/MIT.txt)
- Apache-2.0: [`licenses/Apache-2.0.txt`](licenses/Apache-2.0.txt)
- BSD-3-Clause: [`licenses/BSD-3-Clause.txt`](licenses/BSD-3-Clause.txt)
- ANGLE-Lizenzdatei aus dem gelockten Windows-Paket: [`licenses/ANGLE-License.txt`](licenses/ANGLE-License.txt)
- Unveränderte native Drittanbieterhinweise aus dem SkiaSharp-/HarfBuzzSharp-Paket: [`licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt`](licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt)

Die ANGLE-Binärdateien und die Skia-/HarfBuzz-Native-Assets führen zusätzliche BSD-, MIT- und andere Hinweise mit. Für diese Komponenten gelten die vollständigen Upstream-Hinweise in der oben verlinkten 139.775-Byte-Datei; sie darf für Distributionen nicht weggelassen oder lokalisiert werden. Die gelockten NuGet-Pakete deklarieren MIT für HarfBuzzSharp 8.3.1.1 und SkiaSharp 2.88.9.

Der unveränderte Upstream-Hinweis nennt außerdem LGPL-2.1 für `libmicrohttpd` und einen MPL/GPL/LGPL-trilizenzierten Header `mozconf.h`. Diese Einträge sind nicht als NuGet-Pakete aufgelöst. Die Linux-NuGet-Dateiliste enthält weder die genannte Quelldatei noch eine separate `libmicrohttpd`-Bibliothek, und `ldd` zeigte keine dynamische Verknüpfung. Ein statischer Komponenten-Scan wurde nicht vorgenommen. Das ist ein offener Lizenznachweis für spätere native Release-Artefakte; vor einer Distribution muss der Maintainer klären, ob diese Komponenten tatsächlich enthalten sind und ob zusätzliche Lizenzpflichten greifen.

xunit.abstractions 2.0.3 weist im Nuspec auf die Apache-2.0-Lizenzdatei des xUnit-Projekts. Die Zuordnung ist geprüft und als Apache-2.0 im SBOM hinterlegt. Die restlichen NuGet-Lizenzen werden aus den versionierten Nuspec-Ausdrücken gelesen.

Bei einer Distribution sind `LICENSE`, `THIRD-PARTY-NOTICES.md`, `licenses/` und die zu genau diesem RID gehörenden Hinweise mitzuliefern. Dieses Repository enthält noch keine Installer oder veröffentlichte Binärdateien.
