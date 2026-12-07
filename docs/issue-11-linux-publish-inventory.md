# Issue #11: lokales Linux-Publish-Inventar

Dieser begrenzte Test erstellt ein maschinenlesbares Inventar für den frameworkabhängigen lokalen Publish `linux-x64`. Er prüft die Dateien des tatsächlichen Publish-Verzeichnisses gegen ihre Dateigröße und SHA-256, ordnet übereinstimmende Runtime-/Native-Assets den im `.deps.json` ausgewählten NuGet-Paketdateien zu und belegt deren Paketversion mit den Lockfiles. Eigene Buildausgaben, für die kein ausgewähltes Paketasset bytegleich ist, sind ausdrücklich als `project-publish-output` markiert. Das Inventar umfasst alle Dateien; es ersetzt keine artefaktbezogene SBOM.

Der Lauf erzeugt weder ein NuGet-Paket noch ein Release-Archiv. Die Hashbegriffe sind getrennt:

- `sha256` in jedem Dateieintrag bezeichnet exakt die Bytes dieser ausgelieferten Publish-Datei.
- `nugetContentHashSha512Base64` bezeichnet den von NuGet berechneten Paket-Content-Hash aus `packages.lock.json` und `.nupkg.metadata`.
- `completePackageArchiveSha256` ist SHA-256 über sämtliche Bytes des vollständigen `.nupkg`-ZIP-Archivs einschließlich Signaturdaten, falls vorhanden.
- `completePackageArchiveSha512Base64` ist SHA-512 über dieselben vollständigen Archivbytes. Der Cache-Sidecar `.nupkg.sha512` wird separat gegen diese Berechnung geprüft.
- `wholeArchiveSha256` bleibt `null`: dieser Prüfschritt erstellt kein Archiv des Publish-Verzeichnisses. Er darf nicht als Hash eines solchen Archivs oder des NuGet-Pakets gelesen werden.

Der Content-Hash wird absichtlich nicht mit SHA-512 der rohen Archivbytes verwechselt. Die NuGet-Cache-Metadaten müssen den Lock-Content-Hash bestätigen; der Sidecar `.nupkg.sha512` muss dagegen dem berechneten SHA-512 über die vollständigen Archivbytes entsprechen. NuGet-Content-Hash und vollständiger Archivhash sind verschiedene Werte und dürfen nicht gleichgesetzt werden. Die Paketzuordnung stützt sich auf die für `linux-x64` im RID-`.deps.json` ausgewählten Assetpfade und einen Bytevergleich mit demselben Eintrag im gelockten Paketarchiv; gleiche passende Dateien bleiben als mehrere Kandidaten sichtbar.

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
  --dotnet-sdk-version "$(dotnet --version)" \
  --output /tmp/maiksb-issue11-inventory.json
python3 tools/publish_inventory.py verify \
  --publish-dir /tmp/maiksb-issue11-publish \
  --inventory /tmp/maiksb-issue11-inventory.json
```

Der unter [evidence](evidence/issue-11-linux-x64-publish-inventory.json) versionierte Laufdatensatz enthält die relative Zuordnung aller 51 Dateien und die Quellrevision. Er ist ein Prüfbeleg für genau diesen Lauf, keine veröffentlichte App oder Paketdatei. `tests` für das Orakel: `python3 -m unittest tools/test_publish_inventory.py -v`. Das Negativorakel prüft getrennt eine manipulierte erwartete Datei und eine zusätzliche unbekannte Datei. Es arbeitet nur mit einem synthetischen Verzeichnis; Publish-Ausgaben und NuGet-Paketdateien werden nicht verändert.

## Reproduzierbarkeits- und Freigabegrenzen

Auf dem versionierten Quellstand `d5b3ddd2699e2d2bd218d02bd7028eef8a55bee0`, Linux x64, SDK 10.0.404 wurden nach `dotnet clean` zwei getrennte Release-Publishes ausgeführt. Beide enthielten byteidentisch dieselben 51 Dateien: 39 Paketassets (36 verwaltete DLLs und drei native Bibliotheken) sowie zwölf Projekt-/Publish-Ausgaben. Der zweite Publish wurde gegen das aus dem ersten erzeugte Inventar geprüft. Der Build zeigte die schon dokumentierte Avalonia-Warnung AVLN3001 für `MainWindow.axaml`; der Publish endete erfolgreich. Die Maschinenlesbare Zuordnung ist in [issue-11-linux-x64-publish-inventory.json](evidence/issue-11-linux-x64-publish-inventory.json) enthalten. Getrennte Negativkontrollen wiesen ein angehängtes Byte in `libe_sqlite3.so` und `unknown.bin` zurück.

Das Orakel belegt die vollständige und unveränderte Dateimenge dieser lokalen Publishes sowie die Paketasset-Zuordnung, keine allgemeine Reproduzierbarkeit über beliebige Quellpfade, SDK-Patches, Umgebungen oder RIDs. Die unabhängig dokumentierte Kontrolle zu #11 zeigt insbesondere pfadabhängige DLL-/PDB-Abweichungen bei verschiedenen Checkout-Wurzeln und 51/51 Übereinstimmung bei zwei frischen Checkouts unter demselben kanonischen Pfad. Diese Prüfung setzt weder XAML-Kompilierung noch Symbole ab.

Die Zuordnung ist kein vollständiger nativer Build-Provenienznachweis. Sie beweist nicht die Lizenzanwendbarkeit, erfüllt keine Notice-Pflicht und beurteilt keine statisch eingebundenen Bestandteile, dynamischen Systemabhängigkeiten, Signaturvertrauensketten, native Ausführung oder andere Plattformen. Es findet keine Veröffentlichung statt; Issue #11 und sein Binär-Release-Gate bleiben offen.
