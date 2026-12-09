# Entscheidungsnotiz: SkiaSharp und HarfBuzz für Issue #11

**Status:** technische Entscheidungsgrundlage, keine Paket- oder Releasefreigabe. Issue [#11](https://github.com/MaikHo/MaiksB-Studio/issues/11) bleibt offen.

Diese Notiz bündelt die vorliegenden SkiaSharp-/HarfBuzz-Belege und benennt, was für eine spätere Stack-Entscheidung noch fehlt. Die Einzelinventare, SPDX-Dateibelege und Abnahmevorlage bleiben die maßgeblichen technischen Nachweise; hier werden ihre Rohdaten nicht wiederholt.

## Aktueller historischer Paketstand

Der Projekt-Lockgraph verwendet Avalonia 11.3.9 mit SkiaSharp 2.88.9 und HarfBuzzSharp 8.3.1. Die vier versionierten Inventar-/SPDX-Paare ordnen historische frameworkabhängige Publish-Dateien ihren konkreten RID-Dateisätzen zu ([Paarmanifest und Konsistenzregeln](issue-11-artifact-evidence-pairs.md), [native Abnahmevorlage](issue-11-native-acceptance-template.md)). Diese Daten sind keine pauschale Herkunftszusage für andere Builds oder ein Release-Attest.

**Wartungsstatus, geprüft am 2026-12-09:** Die [SkiaSharp-Upstream-Dokumentation](https://mono.github.io/SkiaSharp/docs/releases/index.html#obsolete-versions) führt SkiaSharp 2.x als „obsolete“ und „no longer maintained“; die [3.119.x-Linie](https://mono.github.io/SkiaSharp/docs/releases/index.html#out-of-support) steht bei „out of support“. Der isolierte Avalonia-12-Standardgraph löste SkiaSharp 3.119.4 auf. Ein Wechsel allein auf Avalonia 12 würde den Renderer damit nicht auf eine vom Upstream unterstützte Linie bringen. Diese Supportangabe ist zeitabhängig und keine Aussage über konkrete Schwachstellen oder die Kompatibilität eines anderen SkiaSharp-Patches.

| RID | Historischer Artefakt-/Dateibeleg | Zusätzlicher statischer Befund | Native B‑Studio-Ausführung |
|---|---|---|---|
| `linux-x64` | Versioniertes Inventar und SPDX-Dateibeleg; Linux-NuGet-Assets wurden in den verlinkten Teilprüfungen den konkreten Paketbytes zugeordnet. | Begrenzte ELF-/Paketprüfung; dynamische Imports und Symbole entscheiden nicht über statisch eingebauten Code. | Nicht als native Desktop-/GUI-Abnahme belegt. |
| `win-x64` | Versioniertes Inventar und SPDX-Dateibeleg; Windows-Dateien und Paketassets sind in den Teilprüfungen abgeglichen. | Begrenzte PE-Export-/Dateiprüfung; fehlende Exporte oder lokale Symbole belegen keine Abwesenheit. | Nicht belegt. |
| `osx-x64` | Versioniertes Inventar und SPDX-Dateibeleg für den historischen Publish. | In der identifizierten macOS-Universaldatei wurden ausgewählte Skia-WebP- und HarfBuzz-Symbole in diesem Slice definiert gefunden. | Nicht belegt. |
| `osx-arm64` | Versioniertes Inventar und SPDX-Dateibeleg für den historischen Publish. | Dieselbe Universaldatei enthält ausgewählte definierte Symbole in diesem Slice; dies ist kein vollständiger Komponenten- oder Linkmap-Nachweis. | Nicht belegt. |

Einzelheiten und Grenzen der Linux-/Windows-/macOS-Teilbefunde stehen in den [Issue-Nachweisen vom 8./9. Dezember](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7532689643), [macOS-Symbolprüfung](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7534076246), [RID-übergreifender ELF-/PE-Prüfung](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7535915741) sowie den [GIF-Quellpfad-](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7536574770), [macOS-Gegenprobe](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7537155176) und [Debugsymbol-Prüfungen](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7537727040). Die vorhandene [WebP-COPYING-/PATENTS-Notiz](../DEPENDENCIES.md#begrenzter-positiver-macos-symbolbefund-und-webp-hinweisvergleich) dokumentiert separat den Vergleich mit dem versionierten Beilagensatz.

Die positiven Mach-O-Symbole `_WebPGetInfo`, `_WebPDecodeRGBA`, `_hb_version_string` und `_hb_buffer_create` stützen nur die Anwesenheit dieser Funktionen in den untersuchten macOS-Dateien. Sie weisen weder einen vollständigen Producer-Linklauf noch den gesamten nativen Komponentenbestand nach. Ebenso beweisen fehlende Namen in Symboltabellen oder Importlisten keine Abwesenheit: Symbole können entfernt, umbenannt oder optimiert worden sein. Ein Markdown-Bildplatzhalter des Renderers sagt nichts darüber aus, ob die ausgelieferten nativen Bytes Decoder enthalten oder ob Lizenz-/Hinweispflichten bestehen.

Die historischen Quellen, generischen Sammelhinweise und veröffentlichten Bytes sind getrennte Belege:

- **Skia-/`libgifcodec`-Buildpfad:** Die gepinnte Skia-Quelle und die `libgifcodec`-Dateiliste beschreiben einen GIF-Reader-Pfad mit Mozilla-Lizenzoptionen. Geprüfte Buildrezepte überschreiben die betreffenden Schalter nicht, lassen aber zusätzliche GN-Argumente zu; die effektiven Argumente und der vollständige Ziel-/Linkgraph des jeweiligen Paketbuilds sind nicht belegt ([Quellpfadprüfung](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7536574770)).
- **`skiaserve`-Buildpfad:** `libmicrohttpd` wird in den geprüften Skia-Bäumen dem separaten Toolziel `skiaserve` zugeordnet, nicht als direkte Abhängigkeit des geprüften Paket-Targets. Ein Quellbaum kann mehrere Ziele enthalten; daraus folgt nicht, dass jedes Ziel in das Paket-Asset eingeht ([Linux-Quell-/Paketprüfung](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7486138101)).
- **Generische Sammelnotices:** Die Notices der geprüften NuGet-Pakete nennen sowohl `libmicrohttpd` als auch Mozilla-lizenzierte Teile. Das ist ein Hinweistext für das Paket, keine Zuordnung jedes Hinweises zu einem tatsächlich verlinkten Bestandteil der konkreten nativen Datei und keine vollständige Notice- oder Rechtsbewertung.
- **Historisch veröffentlichte Bytes:** Die Inventarprüfungen banden ausgewählte ausgelieferte Dateien an exakte NuGet-Archivmitglieder; auf diesen Bytes wurden begrenzte ELF-/PE-/Mach-O-Untersuchungen vorgenommen. Positive WebP- und HarfBuzz-Symbole belegen die betreffenden Funktionen in den geprüften macOS-Slices. Fehlende GIF- oder `libmicrohttpd`-Symbole, dynamische Imports oder eine fehlende vollständige Symboltabelle beweisen keine Abwesenheit. Eine vollständige Producer-Linkmap oder ein dem Asset zuordenbares effektives Buildprotokoll liegt nicht vor.

Deshalb ist für keinen dieser Hinweise aus dem generischen Notice allein abgeleitet, dass die betreffende Komponente sicher im ausgelieferten RID-Asset enthalten ist; ebenso wenig wird ihre Abwesenheit behauptet. Eine abschließende Lizenz-/Patentbewertung steht aus.

## Isolierter Avalonia-12-/SkiaSharp-Kandidat

Die Kandidatenproben sind bewusst von B‑Studio und dessen historischem Paketstand getrennt:

1. Ein isolierter `net10.0`-Minimalgraph mit Avalonia.Skia 12.2.1 wurde mit normalem und Locked Restore geprüft. Er löste SkiaSharp 3.119.4 samt RID-Paketknoten auf, aber keine HarfBuzzSharp-Paketknoten. Das belegt nur die Auflösung dieses Minimalprojekts. Es belegt weder, dass B‑Studio HarfBuzz nicht benötigt, noch einen B‑Studio-Build oder die Kompatibilität einer SkiaSharp-4-Version mit Avalonia 12 ([Restore-Teilprobe](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7538318443)).
2. Eine separate Linux-CPU-Headless-Probe mit Avalonia 12.2.1 zeichnete mit dem Standardpaar SkiaSharp/NativeAssets 3.119.4. Ein nur verwalteter Override auf SkiaSharp 4.158.0 bei nativen Assets 3.119.4 scheiterte an der nativen Versionsanforderung. Gezeichnet wurde ausschließlich mit dem zusammenpassenden Paar SkiaSharp und `SkiaSharp.NativeAssets.Linux` 4.158.0 sowie HarfBuzzSharp und `HarfBuzzSharp.NativeAssets.Linux` 8.3.1.3. Das ist ein enger Laufzeit-/Pixelnachweis für genau diese Headless-Konfiguration, kein B‑Studio-Kompatibilitäts-, GUI-, GPU- oder Plattformnachweis. Der aufgelöste WebAssembly-SkiaSharp-Knoten blieb bei 3.119.4 und wurde nicht ausgeführt; andere Patchstände wurden nicht getestet ([Headless-Teilprobe](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7538874706)).
3. Für SkiaSharp 4.158.0 wurde zusätzlich das Linux-Paketasset gegen sein NuGet-Archiv abgeglichen und der referenzierte Wuffs-/Skia-Quellpfad untersucht. Das Rezept und Skia-Defaults stützen einen möglichen Wuffs-GIF-Pfad, beweisen aber nicht die effektiven Buildflags des ausgelieferten Assets. Der generische Apache-Lizenztext im Sammelhinweis ließ sich textlich finden, jedoch ohne Wuffs-Namen und Copyright-Zeile; das ist keine spezifische Notice-Zuordnung und keine rechtliche Vollständigkeitsbewertung ([Quell- und Notice-Teilbefund](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-7539373595)).

Diese Befunde erlauben keine Upgrade-Entscheidung. Insbesondere ersetzt die sichtbare Ausgabe in einem Markdown-/Headless-Renderer weder den Nachweis des gesamten ausgelieferten Decoderbestands noch die Prüfung der dafür geltenden Lizenz- und Patenthinweise.

## Was für eine spätere Entscheidung noch nötig ist

Vor einem Kandidatenwechsel muss der Product Owner den gewünschten Avalonia-, SkiaSharp- und gegebenenfalls HarfBuzz-Stack ausdrücklich auswählen. Danach ist der Kandidat als zusammenhängender, gelockter B‑Studio-Graph zu prüfen, nicht als Einzelpaket:

- Kompatibler B‑Studio-Build und tatsächlicher Runtime-Graph für jeden unterstützten RID; insbesondere verwaltete und native Skia-Versionen sowie HarfBuzz-Auswahl gemeinsam festhalten.
- Frische, reproduzierbare Publishes und zugehörige Inventar-/SPDX-Dateibelege je RID; NuGet-Quellmitglied, ausgelieferte Datei und Paketarchivhash getrennt halten.
- Für relevante statische Komponenten belastbare, assetgebundene Producer-/Buildparameter und Objekt-, Modul- oder Linkmap-Belege. Fehlende Symbole, Imports oder Quelldateien reichen nicht als Negativnachweis.
- Vollständige Zuordnung der tatsächlich anwendbaren Lizenz-/Patenttexte und erforderlichen Beilagen zur konkreten Liefermenge mit unabhängiger rechtlicher Bewertung, wo nötig.
- Native Prozess- und GUI-Prüfung jeder vorgesehenen Primärplattform. Restore, Build, Cross-Publish, SPDX-/ZIP-Prüfung und Avalonia Headless bleiben getrennte Prüfstufen.

Bis diese Nachweise und die nötige Owner-Entscheidung vorliegen, bleibt der bisherige gelockte Stack dokumentierter Iststand; der isolierte Avalonia-12-/SkiaSharp-4-Versuch bleibt ein Kandidat. Keine Rechtsfreigabe, keine Änderung des Lockgraphs und keine Binärdistribution werden durch diese Notiz erteilt.
