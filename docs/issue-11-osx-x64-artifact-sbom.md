# Begrenzter osx-x64-Dateinachweis für Issue #11

Dieser Prüfschnitt ergänzt den bestehenden lokalen Artefakt-Dateinachweis um das explizite RID `osx-x64`. Das ist ein frameworkabhängiger Linux-Cross-Publish mit .NET SDK `10.0.404`, kein nativer macOS-Lauf, kein Release und keine Lizenzfreigabe. Issue #11 bleibt als Release-Gate offen. Es gibt keine Produkt-, Paket- oder CI-Workflowänderung.

## Profil und Grenzen

`tools/publish_inventory.py` akzeptiert `osx-x64` nur als explizit ausgewähltes Profil und verlangt exakt `.NETCoreApp,Version=v10.0/osx-x64` in der Publish-`.deps.json`. Wie bei den bestehenden Profilen werden die Dateien unter dem frischen Publish-Baum gegen den direkten `.deps.json`-Target und die drei gelockten Projekt-Lockfiles geprüft. Ausgewählte Paketassets werden anhand der tatsächlichen `.nupkg`-Mitglieder und des berechneten NuGet-Content-Hashes geprüft; Projekt- und Hostdateien bleiben die bereits festgelegte explizite Liste. Der vollständige Archivhash, der NuGet-Content-Hash und der Lockgraph sind unterschiedliche Belege.

`tools/create_linux_artifact_sbom.py --rid osx-x64` bindet die SPDX-2.3-Dateiliste an dieses Inventar und an die separat verifizierten 14 Beilagen. Paketquellmitglieder sind getrennte SPDX-Dateieinträge und nicht Teil der Liefermenge. `COPY_OF` entsteht nur, wenn eine ausgewählte Paketdatei bytegleich mit der Lieferdatei ist. Die SPDX-Prüfsummen enthalten die nach Format geforderte SHA1 und zusätzlich SHA256. `NOASSERTION` bedeutet keine Lizenzbewertung.

Für `osx-x64` verwendet der bestehende macOS-Pfadvergleich dieselbe konservative Komponentenprüfung wie `osx-arm64`: Unicode-NFD-Normalisierung und `casefold`, einschließlich Datei-/Verzeichnispräfixen, über der gesamten Publish- und Beilagenmenge. Die Linux-Regeln, die Windows-Regeln und der `osx-arm64`-Vertrag werden nicht geändert. Diese portable Zielpfadprüfung ist keine vollständige APFS- oder Volume-Semantik; sie belegt insbesondere keine native Dateisystemprüfung. Siehe auch [den bestehenden osx-arm64-Nachweis](issue-11-osx-arm64-artifact-sbom.md).

## Versionierter Lauf

Die versionierten Dateien [Publish-Inventar](evidence/issue-11-osx-x64-publish-inventory.json) und [SPDX-Dateiliste](evidence/issue-11-osx-x64-artifact.spdx.json) halten einen tatsächlichen Cross-Publish vom Projektstand `f8f62e3ae61f5cf124b4400b8bf35f24a7a2109b` fest. Die Inventar- und SPDX-Werkzeugrevision ist `cfa0eeb5a276b57f3f9f3a0c7526f88231c75110`. Somit wird der Produkt-/Publish-Quellstand nicht mit der späteren Werkzeugrevision vermischt.

Der Publish hatte den exakten Runtime-Target `.NETCoreApp,Version=v10.0/osx-x64` und 52 Dateien: 40 durch gelockte Pakete belegte Dateien sowie zwölf zuvor festgelegte Projekt-/Hostdateien. Das Inventar ordnet 28 Paketidentitäten zu. Vier tatsächliche native Ausgabedateien wurden durch den ausgewählten Paketasset-Pfad und Bytevergleich geprüft:

| Gelieferte Datei | Paket / Version | ausgewähltes Archivmitglied |
|---|---|---|
| `libAvaloniaNative.dylib` | `Avalonia.Native` 11.3.9 | `runtimes/osx/native/libAvaloniaNative.dylib` |
| `libHarfBuzzSharp.dylib` | `HarfBuzzSharp.NativeAssets.macOS` 8.3.1.1 | `runtimes/osx/native/libHarfBuzzSharp.dylib` |
| `libSkiaSharp.dylib` | `SkiaSharp.NativeAssets.macOS` 2.88.9 | `runtimes/osx/native/libSkiaSharp.dylib` |
| `libe_sqlite3.dylib` | `SQLitePCLRaw.lib.e_sqlite3` 2.1.13 | `runtimes/osx-x64/native/libe_sqlite3.dylib` |

Die getrennte lokale Liefermenge enthält 66 Dateien (52 Publishdateien und 14 geprüfte Beilagen). Das SPDX-Dokument enthält 106 Datei-Einträge: die 66 gelieferten Dateien und 40 separat aufgeführte Paketquellmitglieder. Die 29 SPDX-Pakete bestehen aus dem synthetischen Liefermengen-Datensatz und 28 zugeordneten Paketidentitäten. Die versionierten JSON-Dateien enthalten keine absoluten Arbeitsverzeichnisse oder Binärbytes; sie enthalten relative Pfade und Prüfsummen.

## Reproduktion

Der folgende Ablauf verwendet den tatsächlichen .NET-Host über `DOTNET`; auf jedem Rechner ist `DOTNET` vorab auf den verwendeten .NET-10-SDK-Host zu setzen. Beide Telemetrie-Opt-outs gelten vor jedem .NET-Prozess. Neue temporäre Arbeitsverzeichnisse halten Publish, Staging, Lieferkopie und JSON-Ausgaben voneinander getrennt.

```sh
set -euo pipefail
ROOT="$(git rev-parse --show-toplevel)"
: "${DOTNET:?Set DOTNET to the .NET 10 SDK host executable}"
DOTNET_ROOT="$(dirname "$(readlink -f "$DOTNET")")"
DOTNET_CLI_HOME="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-dotnet-home.XXXXXX")"
WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-osx-x64.XXXXXX")"
case "$WORK_DIR/" in "$ROOT/"*) exit 2 ;; esac
trap 'rm -rf -- "$WORK_DIR" "$DOTNET_CLI_HOME"' EXIT
export DOTNET DOTNET_ROOT DOTNET_CLI_HOME
export DOTNET_CLI_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1
export NUGET_PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
test "$("$DOTNET" --version)" = 10.0.404
PUBLISH_DIR="$WORK_DIR/publish"
ATTACHMENTS_DIR="$WORK_DIR/attachments"
DELIVERY_DIR="$WORK_DIR/delivery"
INVENTORY_PATH="$WORK_DIR/publish-inventory.json"
SPDX_PATH="$WORK_DIR/artifact.spdx.json"
mkdir -p "$ATTACHMENTS_DIR"
python3 - "$ROOT" "$ATTACHMENTS_DIR" <<'PY'
import shutil, sys
from pathlib import Path
from tools.publish_attachments import REQUIRED_ATTACHMENTS
root, staging = map(Path, sys.argv[1:])
for relative in REQUIRED_ATTACHMENTS:
    source, target = root / relative, staging / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
PY
python3 -m tools.publish_attachments --source-root "$ROOT" --staging-dir "$ATTACHMENTS_DIR"
"$DOTNET" restore MaiksB.Studio.sln --locked-mode --disable-parallel -m:1 -nr:false -p:NuGetAudit=true
"$DOTNET" publish src/MaiksB.Studio/MaiksB.Studio.csproj \
  --configuration Release --framework net10.0 --runtime osx-x64 \
  --self-contained false --no-restore -m:1 -nr:false \
  -p:UseAppHost=false -p:ContinuousIntegrationBuild=true --output "$PUBLISH_DIR"
SOURCE_REV="$(git rev-parse HEAD)"
INVENTORY_TOOL_REV="$(git log -1 --format=%H -- tools/publish_inventory.py)"
ARTIFACT_SBOM_TOOL_REV="$(git log -1 --format=%H -- tools/create_linux_artifact_sbom.py)"
python3 -m tools.publish_inventory create \
  --publish-dir "$PUBLISH_DIR" --deps "$PUBLISH_DIR/MaiksB.Studio.deps.json" \
  --lock src/MaiksB.Studio/packages.lock.json \
  --lock src/MaiksB.Studio.Core/packages.lock.json \
  --lock src/MaiksB.Studio.Infrastructure/packages.lock.json \
  --packages-root "$NUGET_PACKAGES" --source-revision "$SOURCE_REV" \
  --inventory-tool-revision "$INVENTORY_TOOL_REV" \
  --dotnet-sdk-version 10.0.404 --rid osx-x64 --output "$INVENTORY_PATH"
python3 -m tools.publish_inventory verify \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH"
python3 -m tools.create_linux_artifact_sbom \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH" \
  --source-root "$ROOT" --attachments-dir "$ATTACHMENTS_DIR" \
  --delivery-dir "$DELIVERY_DIR" --packages-root "$NUGET_PACKAGES" \
  --artifact-sbom-tool-revision "$ARTIFACT_SBOM_TOOL_REV" --rid osx-x64 \
  --created "$(date -u +%Y-%m-%dT%H:%M:%SZ)" --output "$SPDX_PATH"
```

## Prüfergebnisse und offene Punkte

Am Projektstand `f8f62e3…` wurden .NET SDK `10.0.404`, `restore --locked-mode --disable-parallel -m:1 -nr:false -p:NuGetAudit=true` und ein Release-Cross-Publish mit `--runtime osx-x64 --self-contained false --no-restore -p:UseAppHost=false -p:ContinuousIntegrationBuild=true` erfolgreich ausgeführt. `AVALONIA_TELEMETRY_OPTOUT=1` und `DOTNET_CLI_TELEMETRY_OPTOUT=1` waren vor den Prozessen gesetzt. Publish meldete die bereits bekannte `AVLN3001`-XAML-Warnung zu `MainWindow.axaml`; der Publish-Prozess endete erfolgreich. Die Beilagenprüfung, echtes Inventar-`create` und `verify` sowie der SPDX-CLI-Einstieg bestanden. Der SPDX-Einstieg schrieb die Lieferkopie mit exakt 66 Dateien.

Die gezielten Tests (`python3 -m unittest tools.test_publish_inventory tools.test_create_linux_artifact_sbom -v`) bestanden mit 58/58; die gesamte Werkzeugtestsuite (`python3 -m unittest discover -s tools -p 'test*.py' -q`) bestand mit 119/119. Darin sind ein positiver synthetischer `osx-x64`-Assetpfad, falsches RID/Framework, fehlendes und verändertes natives Asset sowie echte CLI-Negativfälle für Unicode-Normalisierungs- und Datei-/Verzeichnispräfixkollisionen. Die CLI-Kollisionstests prüfen außerdem, dass vor Ablehnung weder Lieferkopie noch JSON-Ausgabe entstehen. Bestehende Linux-, Windows- und `osx-arm64`-Tests liefen mit.

Dies beweist weder, dass die ausgelieferten nativen Bibliotheken auf macOS gestartet werden können, noch APFS-Verhalten, vollständige native/statische Abhängigkeitsprovenienz oder Lizenzpflichten. Es gab keinen macOS-Lauf, kein Release und keinen Upload von Archiv- oder Binärdateien. Issue #11 bleibt offen.
