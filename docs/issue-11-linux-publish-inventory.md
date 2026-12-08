# Issue #11: lokales Linux-Publish-Inventar

Dieser begrenzte Test erstellt ein maschinenlesbares Inventar für den frameworkabhängigen lokalen Publish `linux-x64`. `create` bestimmt zuerst die erwarteten Dateien aus dem exakten linux-x64-Target in `.deps.json`, den ausgewählten NuGet-Assets und einer engen, projektspezifischen Aufzählung. Die Projektassets sind `MaiksB.Studio.dll`, `MaiksB.Studio.Core.dll`, `MaiksB.Studio.Infrastructure.dll` und `en/MaiksB.Studio.resources.dll`. Hinzu kommen PDB/XML für jede dieser drei Assemblies außer der Ressourcenassembly sowie `MaiksB.Studio.deps.json` und `MaiksB.Studio.runtimeconfig.json`. Andere Ausgaben werden als unbekannt abgewiesen. Fehlende Paketassets, fehlende Projektdateien, unbekannte Ausgaben und Paketdateien, deren Bytes nicht mit allen zugeordneten Archivassets übereinstimmen, schlagen die Erstellung fehl. Eine manipulierte Paketdatei kann so nicht als Projektausgabe einsortiert werden. `verify` bleibt ein eigener Mengen-/Hashvergleich gegen ein zuvor erstelltes sauberes Inventar. Das Inventar ersetzt keine artefaktbezogene SBOM.

**Vertrauensgrenze:** `create` ist für einen frischen lokalen Build bestimmt, den der Betreiber aus dem vertrauten Checkout nach Locked Restore selbst ausführt. Das direkt dazugehörige `.deps.json` ist die Eingabe für die Paketasset-Auswahl. Der dokumentierte Ablauf erstellt den Publish unmittelbar vor `create` und übergibt dessen `.deps.json`. Das Werkzeug prüft diese Ausgabe gegen die gelockten Paketarchive, aber es beweist weder, dass ein beliebig übernommenes Verzeichnis frisch oder unverändert ist, noch attestiert es ein extern geliefertes oder anderweitig ungeprüftes Artefakt. `verify` vergleicht nur mit einem zuvor erzeugten Inventar und verleiht der Inventarquelle selbst kein Vertrauen.

Der Lauf erzeugt weder ein NuGet-Paket noch ein Release-Archiv. Die Hashbegriffe sind getrennt:

- `sha256` in jedem Dateieintrag bezeichnet exakt die Bytes dieser ausgelieferten Publish-Datei.
- `computedNuGetContentHashSha512Base64` ist der von `NuGet.Packaging.PackageArchiveReader` aus dem installierten .NET SDK 10.0.404 direkt für das `.nupkg` berechnete Content-Hash. Der Test vergleicht diesen separat mit `packages.lock.json`.
- `cacheMetadataContentHashSha512Base64` ist der gelesene Wert aus NuGets `.nupkg.metadata`; er wird zusätzlich gegen den berechneten Wert abgeglichen. Der Metadatenabgleich wird nicht als berechneter Archivhash ausgegeben.
- `completePackageArchiveSha256` ist SHA-256 über sämtliche Bytes des vollständigen `.nupkg`-ZIP-Archivs einschließlich Signaturdaten, falls vorhanden.
- `completePackageArchiveSha512Base64` ist SHA-512 über dieselben vollständigen Archivbytes. Der Cache-Sidecar `.nupkg.sha512` wird separat gegen diese Berechnung geprüft.
- `wholeArchiveSha256` bleibt `null`: dieser Prüfschritt erstellt kein Archiv des Publish-Verzeichnisses. Er darf nicht als Hash eines solchen Archivs oder des NuGet-Pakets gelesen werden.

Der Content-Hash wird absichtlich nicht mit SHA-512 der rohen Archivbytes verwechselt. Der gepinnte SDK-NuGet-Reader berechnet den Content-Hash; `.nupkg.metadata` und Lockfile werden separat als Werte abgeglichen. Der Sidecar `.nupkg.sha512` muss dem berechneten SHA-512 über die vollständigen Archivbytes entsprechen. NuGet-Content-Hash und vollständiger Archivhash sind verschieden. Die Paketzuordnung stützt sich auf die für `linux-x64` im RID-`.deps.json` ausgewählten Assetpfade und einen Bytevergleich mit demselben Eintrag im gelockten Paketarchiv; nicht übereinstimmende Assets blockieren die Erstellung.

## Separate synthetische Beilagenprobe

`tools/publish_attachments.py` prüft einen eigenen, nur für Beilagen vorgesehenen lokalen Staging-Teilbaum (nicht das rohe Publish-Verzeichnis) gegen diese feste Positivliste aus versionierten Dateien: `LICENSE`, `THIRD-PARTY-NOTICES.md`, `DEPENDENCIES.md`, sowie `licenses/ANGLE-License.txt`, `licenses/Apache-2.0.txt`, `licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt`, `licenses/BSD-2-Clause.txt`, `licenses/BSD-3-Clause.txt`, `licenses/MIT.txt`, `licenses/ModelContextProtocol-2.4.1-LICENSE.txt`, `licenses/ModelContextProtocol-2.4.1-THIRD-PARTY-NOTICES.txt`, `licenses/SQLite-Copyright.txt`, `licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt` und `licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt`. Jede muss am exakt gleichen relativen Pfad und byteidentisch zum angegebenen vertrauenswürdigen Checkout liegen. Die Prüfliste ist absichtlich explizit statt aus beliebigen Staging-Dateien dynamisch abgeleitet. Dateien mit einem Pflichtnamen an einem anderen Pfad werden als falsch platziert abgelehnt.

Die zusätzliche Avalonia-Beilage kopiert unverändert [`licence.md` aus AvaloniaUI/Avalonia am Commit `4e302560fc9f84de1fe64360e29165574cf2ea65`](https://github.com/AvaloniaUI/Avalonia/blob/4e302560fc9f84de1fe64360e29165574cf2ea65/licence.md). Die Rohdatei und die versionierte Beilage haben jeweils 1.096 Bytes, SHA-256 `213814d306090074d234d760239ff0f67eb9b8d20eefb4d5631bb39dbe0b769b` und denselben Git-Blob-SHA `41951805ac6a5cdb91373db7725fbaa9c004d912`, der mit dem Blob-SHA der GitHub-API für diesen Pfad und Commit übereinstimmt. Der unveränderte Text enthält `Copyright (c) AvaloniaUI OÜ` und `All Rights Reserved`. Das belegt die Textquelle dieser separaten Beilage, keine vollständige Lizenzbewertung oder die Anwendbarkeit weiterer Lizenzen.

Für genau diese Datei setzt `.gitattributes` `-text`, damit Git bei `core.autocrlf=true` keine Zeilenenden umwandelt. Die frische Materialisierung der zuvor entfernten Datei aus dem Index mit `git -c core.autocrlf=true checkout-index -f -- licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt` wurde geprüft: 1.096 Bytes und derselbe SHA-256 wie oben.

Die macOS-Beilage `licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt` wurde unabhängig direkt aus dem `LICENSE.txt`-Mitglied beider gelockter Archive gelesen: `SkiaSharp.NativeAssets.macOS` 2.88.9 und `HarfBuzzSharp.NativeAssets.macOS` 8.3.1.1. Beide Mitglieder sind bytegleich und haben 1.129 Bytes, 19 CRLF-Zeilen, SHA-256 `89101e35a8c66fd4d6dffc1763259161d35cb564c169714ec227a768c89f2938` und Git-Blob-SHA `3e3678bf3095ca875f714d968b361be8eb2b834b`. Sie führen `Copyright (c) 2015-2016 Xamarin, Inc.` und `Copyright (c) 2017-2018 Microsoft Corporation.` auf. `.gitattributes` setzt für genau diese Datei `-text`, damit die Originalzeilenenden auch bei `core.autocrlf=true` erhalten bleiben. Das belegt diese gemeinsame Archivbeilage, keine vollständige Lizenzbewertung oder Lizenzanwendbarkeit.

Der CLI-Aufruf löst Quell- und Staging-Wurzel zuerst auf kanonische Verzeichnispfade auf und weist identische Ziele auch bei Symlink-Aliasen zurück. Ein Staging-Ordner unter dem Checkout ist zulässig, wenn er ein separates echtes Verzeichnis ist. Links innerhalb dieses Staging-Baums werden zurückgewiesen; Pflichtdateien müssen reguläre Dateien unter echten Verzeichnis-Eltern sein. Das sind statische lokale Integritätsprüfungen für dieses Fixture-Werkzeug, keine TOCTOU- oder Angreifer-Sicherheitsgarantie.

Die Probe bleibt außerhalb von Produktcode, Publish-Inventar, CI und Release-Workflows. Ein Aufruf mit temporärer Kopie der versionierten Beilagen lautet:

```sh
attachment_stage="$(mktemp -d)"
trap 'rm -rf -- "$attachment_stage"' EXIT
while IFS= read -r relative_path; do
  mkdir -p "$attachment_stage/$(dirname "$relative_path")"
  cp -- "$relative_path" "$attachment_stage/$relative_path"
done <<'EOF'
LICENSE
THIRD-PARTY-NOTICES.md
DEPENDENCIES.md
licenses/ANGLE-License.txt
licenses/Apache-2.0.txt
licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt
licenses/BSD-2-Clause.txt
licenses/BSD-3-Clause.txt
licenses/MIT.txt
licenses/ModelContextProtocol-2.4.1-LICENSE.txt
licenses/ModelContextProtocol-2.4.1-THIRD-PARTY-NOTICES.txt
licenses/SQLite-Copyright.txt
licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt
licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt
EOF
python3 tools/publish_attachments.py \
  --source-root "$PWD" \
  --staging-dir "$attachment_stage"
```

Der Einstiegspunkt gibt bei Erfolg nur eine knappe Anzahl-/Statusmeldung aus; er schreibt weder vollständige Lizenztexte noch Dateihashes oder ein Lizenzmanifest. Gezielte synthetische Tests prüfen den unveränderten Copy-Positivfall, den CLI-Positivfall unter einem echten Staging-Verzeichnis innerhalb des Checkouts, identische Quell-/Staging-Wurzeln einschließlich Aliasen, eine verlinkte `staging/licenses`-Position ohne kopierte Beilagen, fehlende `LICENSE`, veränderte Bytes von `licenses/MIT.txt`, eine an den falschen relativen Pfad verschobene `licenses/SQLite-Copyright.txt`, für die Avalonia-Beilage den gepinnten Bytehash und Copyrightvermerk sowie fehlende, veränderte und falsch platzierte Staging-Kopien und für die gemeinsame SkiaSharp-/HarfBuzz-macOS-Beilage den Archivbytehash, ursprüngliche CRLF-Endungen und dieselben drei Ablehnungsfälle. Die versionierte Positivliste und begrenzte CLI-Ausgabe bleiben geprüft:

```sh
python3 -m unittest tools.test_publish_attachments -v
```

Am Ausgangsstand bestanden 17 gezielte Tests. Für diesen Teilfix war die Rot-Probe an der tatsächlichen CLI vor der Positivlistenänderung reproduzierbar: Der CLI-Positivlauf gab Erfolg zurück, obwohl das relative `DEPENDENCIES.md`-Ziel im Staging fehlte; der CLI-Aufruf mit explizit fehlendem Ziel endete ebenfalls fälschlich mit Exitcode `0` (beide gezielten Tests rot). Nach Aufnahme von `DEPENDENCIES.md` in die feste Liste bestehen beide gezielten Tests. Der grüne Fall ruft die CLI auf, prüft den exakten relativen Link im gestagten `THIRD-PARTY-NOTICES.md`, bestätigt, dass das Ziel innerhalb des Staging-Verzeichnisses liegt und vergleicht dessen Bytes mit dem Checkout; nach Entfernen des Ziels weist die CLI es mit Exitcode `1` zurück. Insgesamt bestanden danach 19/19 Tests (`python3 -m unittest -v tools.test_publish_attachments`). Die drei Alias-Wurzelkontrollen, Linkbaumablehnung und bisherigen Negativkontrollen für fehlende, geänderte und falsch platzierte Dateien bleiben erhalten. Keine Staging-Datei wurde hochgeladen oder als Release-Artefakt archiviert.

Diese Beilagenprobe bestätigt nur das Vorhandensein der festgelegten aktuellen Dateien und deren Bytes gegenüber dem Quellcheckout. Sie erstellt oder behauptet keinen vollständigen Lizenznachweis, entscheidet keine Lizenzanwendbarkeit und leitet aus Notices weder eine Lizenzrelevanz noch das Vorhandensein oder Fehlen statischer Bestandteile eines Upstream-Native-Builds ab. Das bestehende Publish-Inventar bleibt auf die rohe Publish-Ausgabe und ihre bisherigen `.deps.json`-/Paketasset-Verträge beschränkt.

## Wiederholung

Voraussetzung ist .NET SDK 10.0.404 und der bestehende NuGet-Cache. Der Restore erfolgt ohne RID-Override, weil ein eingeschränkter Restore mit nur `linux-x64` den vorhandenen Lock-Graphen verändert. In einem festen Checkout-Verzeichnis:

```sh
dotnet restore MaiksB.Studio.sln --locked-mode
dotnet publish src/MaiksB.Studio/MaiksB.Studio.csproj \
  -c Release -r linux-x64 --self-contained false --no-restore \
  -p:ContinuousIntegrationBuild=true -p:UseAppHost=false \
  -o /tmp/maiksb-issue11-publish
python3 tools/publish_inventory.py create \
  --publish-dir /tmp/maiksb-issue11-publish \
  --deps /tmp/maiksb-issue11-publish/MaiksB.Studio.deps.json \
  --lock src/MaiksB.Studio/packages.lock.json \
  --lock src/MaiksB.Studio.Core/packages.lock.json \
  --lock src/MaiksB.Studio.Infrastructure/packages.lock.json \
  --packages-root "$HOME/.nuget/packages" \
  --source-revision "$(git rev-parse HEAD)" \
  --inventory-tool-revision "$(git rev-parse HEAD)" \
  --dotnet-sdk-version "$(dotnet --version)" \
  --output /tmp/maiksb-issue11-inventory.json
python3 tools/publish_inventory.py verify \
  --publish-dir /tmp/maiksb-issue11-publish \
  --inventory /tmp/maiksb-issue11-inventory.json
```

`create` ruft den kleinen `tools/nuget-content-hash`-Helfer mit `NuGet.Packaging.PackageArchiveReader` aus genau diesem SDK auf. Der Helfer hat keine `PackageReference` und ändert keine Runtime-Abhängigkeit. Der unter [evidence](evidence/issue-11-linux-x64-publish-inventory.json) versionierte Laufdatensatz enthält die relative Zuordnung aller Dateien und die Quellrevision. Er ist ein Prüfbeleg für genau diesen Lauf, keine veröffentlichte App oder Paketdatei. `python3 -m unittest tools/test_publish_inventory.py -v` prüft für `create` den korrekten Fall, abweichende Content-Hash-/Metadatenwerte, veränderte und fehlende Paketassets, zusätzliche unbekannte Dateien und getrennt für `verify` eine manipulierte Datei. Die Fixtures sind synthetisch; Publish-Ausgaben und NuGet-Paketdateien werden durch die Tests nicht verändert.

## Reproduzierbarkeits- und Freigabegrenzen

Der aktuell versionierte Nachweis bezieht sich auf Checkout-/Projektstand `aa8cd13d4b2eaacd49a6176d3fee6e53db7a41b7` und Werkzeugstand `33003beb8042cb1ff408380466dd85a53c43cec1`; der Desktop- und Werkzeugcode ist zwischen diesen Revisionen unverändert. Auf Linux x64 mit .NET SDK 10.0.404 wurden am Checkout-Stand `aa8cd13` zweimal getrennte Release-Publishes ausgeführt, jeweils nach `dotnet clean`. Beide enthielten byteidentisch dieselben 51 Dateien: 39 Paketassets (36 verwaltete DLLs und drei native Bibliotheken) sowie zwölf explizit erlaubte Projekt-/Publish-Ausgaben. Das aus dem ersten Publish erzeugte Inventar verifizierte den zweiten Publish. Beide Builds zeigten die schon dokumentierte Avalonia-Warnung AVLN3001 für `MainWindow.axaml` und endeten erfolgreich. Der SDK-NuGet-Reader berechnete die Content-Hashes der 28 im ausgewählten `linux-x64`-Assetgraph verwendeten Pakete; diese stimmten jeweils mit dem Lockfile und, separat, den Cache-Metadaten überein. Reale Create-Kontrollen wiesen ein geändertes und ein fehlendes Paketasset sowie `unknown.bin` zurück. Das JSON nennt Projekt-/Checkout- und Werkzeugrevision getrennt.

Das Orakel belegt die vollständige und unveränderte Dateimenge dieser lokalen Publishes sowie die Paketasset-Zuordnung, keine allgemeine Reproduzierbarkeit über beliebige Quellpfade, SDK-Patches, Umgebungen oder RIDs. Die unabhängig dokumentierte Kontrolle zu #11 zeigt insbesondere pfadabhängige DLL-/PDB-Abweichungen bei verschiedenen Checkout-Wurzeln und 51/51 Übereinstimmung bei zwei frischen Checkouts unter demselben kanonischen Pfad. Diese Prüfung setzt weder XAML-Kompilierung noch Symbole ab.

Die Zuordnung ist kein vollständiger nativer Build-Provenienznachweis. Sie beweist nicht die Lizenzanwendbarkeit, erfüllt keine Notice-Pflicht und beurteilt keine statisch eingebundenen Bestandteile, dynamischen Systemabhängigkeiten, Signaturvertrauensketten, native Ausführung oder andere Plattformen. Es findet keine Veröffentlichung statt; Issue #11 und sein Binär-Release-Gate bleiben offen.
