# Issue #11: lokales Windows-x64-Publish-Inventar

Dieser begrenzte Nachweis ergänzt das bestehende strenge Werkzeug [`tools/publish_inventory.py`](../tools/publish_inventory.py) um den ausdrücklich unterstützten RID `win-x64`. Ohne `--rid` bleibt `linux-x64` der Standard; die einzige weitere zulässige Auswahl ist `win-x64`. Andere RIDs werden durch argparse beziehungsweise die API abgelehnt. Der bisherige Linux-Ausgabevertrag und sein Schema v2 bleiben unverändert.

## Tatsächlicher Lauf

Auf Linux x64 mit .NET SDK 10.0.404 wurde aus dem frisch ausgecheckten Projektstand `529ff2d99e293f443e164a9b2943398b81cd40af` zunächst der Inventarcode ergänzt; der für den Lauf verwendete Code-/Werkzeugstand ist `677949284490aca1f03ff6fc0d332c3357dd4362`. Restore und Publish liefen getrennt:

```sh
dotnet restore MaiksB.Studio.sln --locked-mode \
  -p:NuGetAudit=true -p:NuGetAuditMode=all
publish_dir="$(mktemp -d /tmp/maiksb-issue11-win-x64.XXXXXX)"
dotnet publish src/MaiksB.Studio/MaiksB.Studio.csproj \
  -c Release -r win-x64 --self-contained false --no-restore \
  -p:UseAppHost=false -p:ContinuousIntegrationBuild=true \
  -m:1 -nr:false -o "$publish_dir"
```

Der Locked Restore mit explizitem NuGet-Audit war erfolgreich. Der frameworkabhängige Cross-Publish endete mit Exitcode 0 und einer bereits dokumentierten Warnung AVLN3001 für `MainWindow.axaml`. Das ist kein strikter XAML-Warnungs-Gate-Lauf. Der Cross-Publish führt keine Windows-Binärdatei aus.

Danach wurde der tatsächliche Ausgabebaum samt genau dessen `.deps.json` durch den vorhandenen CLI-Einstiegspunkt inventarisiert:

```sh
python3 tools/publish_inventory.py create --rid win-x64 \
  --publish-dir "$publish_dir" \
  --deps "$publish_dir/MaiksB.Studio.deps.json" \
  --lock src/MaiksB.Studio/packages.lock.json \
  --lock src/MaiksB.Studio.Core/packages.lock.json \
  --lock src/MaiksB.Studio.Infrastructure/packages.lock.json \
  --packages-root "$HOME/.nuget/packages" \
  --source-revision 677949284490aca1f03ff6fc0d332c3357dd4362 \
  --inventory-tool-revision 677949284490aca1f03ff6fc0d332c3357dd4362 \
  --dotnet-sdk-version 10.0.404 \
  --output docs/evidence/issue-11-win-x64-publish-inventory.json
python3 tools/publish_inventory.py verify \
  --publish-dir "$publish_dir" \
  --inventory docs/evidence/issue-11-win-x64-publish-inventory.json
```

Der versionierte Datensatz ist 42.891 Bytes groß und enthält 52 relative Dateieinträge, insgesamt 30.722.150 Bytes: 40 ausgewählte Paketassets und zwölf explizit erlaubte Projekt-/Hostausgaben. `.deps.json` wählte `.NETCoreApp,Version=v10.0/win-x64`; die 40 Assets stammen aus 29 gelockten Paketen. Eine sortierte Liste `sha256<TAB>sizeBytes<TAB>path<LF>` über alle 52 Einträge hat SHA-256 `6bd687677a7ef5cdbb892960268c9fa0a9f7930ec6c0d579dcede04c0b0f6ac4`.

Der CLI-`verify`-Lauf auf denselben realen Ausgabedateien war erfolgreich. Ein erneuter CLI-`create`-Aufruf mit `--rid linux-x64` gegen dieselbe Windows-`.deps.json` wurde mit Exitcode 1 und `Expected the exact linux-x64 RID target` abgelehnt; er erzeugte kein Inventar.

Die Inventarrevisionen im JSON bezeichnen absichtlich den Codecommit `6779492…`, von dem der Projekt-Publish und der Werkzeuglauf erstellt wurden. Dieser Dokumentations- und Evidenzcommit verändert weder Projekt- noch Werkzeugcode. Der Lauf ist ein einzelner lokaler Cross-Publish an einem temporären Buildpfad; er behauptet keine Pfad- oder Umgebungs-übergreifende Reproduzierbarkeit. Die früheren Linux-Läufe sind kein Test dieses Windows-Einstiegspunkts.

## Auswahl- und Hashgrenzen

`create` verwendet standardmäßig `linux-x64`; `win-x64` muss ausdrücklich gewählt werden. Es akzeptiert ausschließlich den vollständigen `runtimeTarget` `.NETCoreApp,Version=v10.0/<RID>` im direkt übergebenen `.deps.json`, einschließlich der gewählten RID. Der Aufruf setzt voraus, dass der Operator gerade einen frischen Publish aus einem vertrauenswürdigen Projekt-/Werkzeugstand erzeugt hat und genau dessen eigene `.deps.json` übergibt. Das Werkzeug kann diese Herkunft oder Frische nicht selbst nachweisen.

Die ausgewählten Paketkoordinaten und Assetpfade werden mit den drei vorhandenen Lockfiles abgeglichen. Der NuGet-Reader des gepinnten .NET SDK berechnet den NuGet-Content-Hash aus dem `.nupkg` und vergleicht ihn mit dem Lockfile; der Cachewert aus `.nupkg.metadata` wird separat damit verglichen. Zusätzlich wird der vollständige rohe Paketarchiv-SHA-512 gegen den `.nupkg.sha512`-Sidecar geprüft. Für jedes ausgewählte Paketasset muss die Publish-Datei bytegleich zu genau demselben Eintrag im gelockten Paketarchiv sein; geänderte bekannte Projekt-/Hostausgaben können dagegen als Snapshot inventarisiert werden. Fehlende erwartete Pfade, unbekannte Pfade und geänderte Paketassets scheitern.

Projekt- und Hostausgaben (einschließlich Assemblies, Symbole, Dokumentation und Laufzeitmetadaten) werden als Dateien des übergebenen Publish-Snapshots inventarisiert. `create` belegt dafür weder ihre Herkunft aus dem angegebenen Quellcommit noch einen sauberen Build. Eine geänderte Projektdatei kann somit in ein neu erstelltes Inventar aufgenommen werden. `verify` hat einen anderen Vertrag: Es vergleicht einen Ausgabebaum mit einem bereits zuvor erzeugten Inventar und weist Abweichungen davon zurück. Auch `verify` attestiert nicht, wer oder wie den Baum erstellt hat.

Lockfile-Koordinate/Content-Hash, ausgewähltes Paketasset und vollständiger Paketarchivhash sind verschiedene Belege. Das Werkzeug prüft keine kryptografische NuGet-Paketsignatur oder Signatur-Vertrauenskette; Sidecar-Abgleich ist kein Signaturbeweis. `wholeArchiveSha256` bleibt `null`, weil dieser Schritt kein Archiv des Publish-Verzeichnisses erzeugt. Das Inventar ersetzt weder eine artefaktbezogene SBOM noch Lizenz- oder Releasefreigabe.

Gezielte synthetische Tests prüfen gültiges Windows-Target samt Windows-Native-Asset, falsches RID, falsches .NET-Framework bei passender Windows-RID, nicht unterstützte RID, fehlendes/geändertes Windows-Asset sowie den unveränderten Linux-Standardfall. Am ursprünglichen Werkzeugstand bestanden 13/13 Tests; nach der Reviewkorrektur bestanden 14/14 (`python3 -m unittest tools.test_publish_inventory -v`). Die Fixtures sind synthetisch; Paket- und Projektdateien werden in den Tests nicht verändert. Der historische Cross-Publish oben wurde nicht erneut gestartet; es gibt keinen neuen Publish-Nachweis am Reviewkorrektur-Head.

Keine Produkt-, Paket- oder Lizenzdatei wurde geändert. Die einzige Workflowänderung ist das globale `AVALONIA_TELEMETRY_OPTOUT: '1'` in `.github/workflows/desktop-ci.yml`; Trigger, Tests und Berechtigungen blieben unverändert. Es wurde keine Binärdatei veröffentlicht oder geteilt. Die native Ausführung auf Windows, vollständige SBOM, Paket-Signaturprüfung, statische Native-Provenienz und vollständige Lizenzpflichten bleiben offen; Issue #11 bleibt offen.
