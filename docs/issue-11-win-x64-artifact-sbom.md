# Begrenzter Windows-x64-Dateinachweis für Issue #11

Dieser Nachweis gilt für genau einen unter Linux frisch erzeugten, frameworkabhängigen `win-x64`-Publish mit .NET SDK `10.0.404` sowie den separat geprüften, bestehenden Satz von 14 Beilagen. Er ergänzt das rohe Publish-Inventar um eine SPDX-2.3-Dateiliste für die geprüfte Liefermenge. Er belegt weder die Ausführung unter Windows noch ein Release, eine vollständige native Komponentenprovenienz oder eine Lizenzfreigabe. Issue #11 bleibt offen.

## Verwendeter Vertrag

Der Generator `tools/create_linux_artifact_sbom.py` verwendet nun ein enges RID-Profil. Der bestehende Linux-Aufruf ohne `--rid` bleibt unverändert und wählt weiter `linux-x64`. Für diesen Nachweis wird `--rid win-x64` explizit angegeben; es werden ausschließlich `linux-x64` und `win-x64` akzeptiert. Der Generator vertraut nicht dem RID im Inventar zur Profilauswahl, sondern verlangt, dass Inventar-RID, exakter `.NETCoreApp,Version=v10.0/win-x64`-Runtime-Target, `framework-dependent`-Modus und vorhandene Projektidentität zum ausgewählten Profil passen.

Das vorhandene `publish_inventory.py` prüft die direkte `.deps.json`-Datei des frischen Publish gegen die versionierten Lockfiles, liest nur die im ausgewählten Windows-Target aufgeführten Runtime-/Native-/Ressourcenassets und verlangt bytegleiche Mitglieder aus den gelockten NuGet-Archiven. Außerdem prüft es tatsächliche Publish-Dateien und SDK-berechnete NuGet-Content-Hashes. Der SPDX-Generator prüft danach die Dateien erneut, bindet die ausgewählten Paketmitglieder durch `COPY_OF` an die gelieferten Dateien und prüft die 14 Beilagen am exakten relativen Pfad gegen den Checkout. Projekt- und Hostdateien werden separat nach ihrer Inventarklassifikation ausgewiesen. Quellen-Mitglieder bleiben getrennte SPDX-Dateien und werden nicht als Lieferdateien gezählt.

Jeder SPDX-Dateieintrag hat genau eine SHA1-Prüfsumme gemäß SPDX 2.3.1 und zusätzlich SHA256. Der Paketdatensatz enthält die SHA256 des vollständigen `.nupkg`-Archivs; das ist weder dessen NuGet-Content-Hash noch der Dateihash eines extrahierten Members. `NOASSERTION` bleibt bei Lizenzfeldern. Die gelockten ausgewählten Mitglieder belegen keine vollständige Prüfung des Paketinhalts, statischer nativer Komponenten oder deren Lizenzpflichten. Der Nachweis ist keine OS-native Windows-Ausführung oder plattformübergreifende Freigabe.

## Lokale Reproduktion

Die versionierten Dateien unter `docs/evidence/` dokumentieren einen tatsächlichen lokalen Cross-Publish-Lauf am angegebenen Quell-Commit. Die Publish-Ausgabe, die temporäre Lieferkopie und die JSON-Arbeitsausgaben wurden lokal getrennt angelegt; es wurden keine Binärdateien, Archive oder Actions-Artefakte hochgeladen. Vor allen .NET-Prozessen müssen Avalonia- und .NET-CLI-Telemetrie deaktiviert werden. Locked Restore, NuGet-Audit und serielle MSBuild-Ausführung bleiben aktiv.

Im vorhandenen Linux-Reproduktionsablauf `docs/issue-11-linux-artifact-sbom.md` sind die gemeinsamen Variablen, temporären Ordner, Checkout-Beilagenkopie und sicheren Ausgabepfade beschrieben. Für Windows-x64 werden derselbe Restore- und Staging-Vertrag verwendet; der Publish-RID und beide Werkzeugprofile müssen explizit `win-x64` angeben:

```sh
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet restore MaiksB.Studio.sln --locked-mode --disable-parallel -m:1 -nr:false -p:NuGetAudit=true
dotnet publish src/MaiksB.Studio/MaiksB.Studio.csproj \
  --configuration Release --framework net10.0 --runtime win-x64 \
  --self-contained false --no-restore -m:1 -nr:false \
  -p:UseAppHost=false -p:ContinuousIntegrationBuild=true \
  --output "$PUBLISH_DIR"
python3 -m tools.publish_inventory create \
  --publish-dir "$PUBLISH_DIR" \
  --deps "$PUBLISH_DIR/MaiksB.Studio.deps.json" \
  --lock src/MaiksB.Studio/packages.lock.json \
  --lock src/MaiksB.Studio.Core/packages.lock.json \
  --lock src/MaiksB.Studio.Infrastructure/packages.lock.json \
  --packages-root "$NUGET_PACKAGES" --source-revision "$SOURCE_REV" \
  --inventory-tool-revision "$INVENTORY_TOOL_REV" \
  --dotnet-sdk-version 10.0.404 --rid win-x64 --output "$INVENTORY_PATH"
python3 -m tools.publish_inventory verify \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH"
python3 -m tools.publish_attachments \
  --source-root "$ROOT" --staging-dir "$ATTACHMENTS_DIR"
python3 -m tools.create_linux_artifact_sbom \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH" \
  --source-root "$ROOT" --attachments-dir "$ATTACHMENTS_DIR" \
  --delivery-dir "$DELIVERY_DIR" --packages-root "$NUGET_PACKAGES" \
  --artifact-sbom-tool-revision "$ARTIFACT_SBOM_TOOL_REV" \
  --rid win-x64 --created "$CREATED_UTC" --output "$SPDX_PATH"
```

`PUBLISH_DIR`, `ATTACHMENTS_DIR`, `DELIVERY_DIR`, `INVENTORY_PATH` and `SPDX_PATH` must be new, separate paths outside the checkout; the JSON output and delivery directory must not overlap inputs. Copy each path in `REQUIRED_ATTACHMENTS` from the checkout to the separate staging directory before its verification. The existing full Linux instructions remain the canonical source for the shared setup and the separate Linux-only ZIP probe. No ZIP probe is claimed for Windows-x64 here.

## Tatsächlicher Lauf

The current run and exact counts, source/tool revisions, selected packages, and per-file hashes are recorded in `docs/evidence/issue-11-win-x64-publish-inventory.json` and `docs/evidence/issue-11-win-x64-artifact.spdx.json`. These machine-readable files describe the local generated output and do not include binaries or private workspace paths. Review the `files` entries in the inventory for the complete actual set of package-mapped runtime/native assets; the SPDX file separately enumerates delivered files and source-side archive members.
