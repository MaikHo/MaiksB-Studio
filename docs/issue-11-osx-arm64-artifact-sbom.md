# Begrenzter osx-arm64-Dateinachweis für Issue #11

Dieser Nachweis gilt für genau einen unter Linux frisch erzeugten, frameworkabhängigen `osx-arm64`-Publish mit .NET SDK `10.0.404` und den separat geprüften 14 Beilagen. Er ergänzt das rohe Publish-Inventar um eine SPDX-2.3-Dateiliste für genau diese Liefermenge. Das Ergebnis ist ein lokaler Cross-Publish- und Datei-Nachweis; es belegt weder eine native macOS-Ausführung noch einen Release oder eine Lizenzfreigabe. Issue #11 bleibt offen.

## Begrenzter Profilvertrag

Der vorhandene `tools/publish_inventory.py`-Einstieg akzeptiert nun ausdrücklich `linux-x64`, `win-x64` und `osx-arm64`; für `osx-arm64` wird nicht automatisch ein anderer RID ausgewählt. Er verlangt exakt `.NETCoreApp,Version=v10.0/osx-arm64` und liest die für diesen Target in der Publish-`.deps.json` ausgewählten Runtime-, Native- und Ressourcenassets. Die bestehende explizite Dateiliste für Projekt- und Hostausgaben ist unverändert. Jedes ausgewählte Paketasset muss im passenden gelockten `.nupkg` vorhanden sein und bytegleich zur Publishdatei sein. Der SDK-`PackageArchiveReader` berechnet den NuGet-Content-Hash; Lockfile und Cache-Metadaten werden dagegen geprüft, und vollständige `.nupkg`-Archivhashes bleiben getrennte Werte. Der Inventar-`verify`-Befehl prüft später exakt Dateipfade, Längen und SHA-256 gegen das vorher erstellte Inventar.

`tools/create_linux_artifact_sbom.py --rid osx-arm64` verlangt dieses passende Inventar, prüft erneut Publish-Bytes, exakt 14 Staging-Beilagen am jeweiligen Checkout-Pfad und ausgewählte Paketmitglieder. Erst nach bestandenen Eingabeprüfungen wird die getrennte Lieferkopie aufgebaut und ein SPDX-2.3-Dokument ausgegeben. SPDX-Dateieinträge enthalten SHA1 gemäß Format sowie SHA256; `COPY_OF` wird nur für bytegleiche Paketmitglieder erzeugt. Paketmitglieder bleiben getrennt vom gelieferten Dateisatz. `NOASSERTION` ist keine Lizenzbewertung.

Für `win-x64` prüft der SPDX-Einstieg Komponentenpfade mit Unicode-`casefold`; für `osx-arm64` normalisiert der Vergleichsschlüssel zusätzlich jede Komponente kanonisch per NFD vor und nach `casefold`. So werden im macOS-Profil sowohl kanonisch äquivalente Dateinamen als auch Datei-/Verzeichnispräfixe konservativ erkannt. Diese reine Zielpfadmodellierung ist keine vollständige APFS-Semantik: insbesondere wird Apples native Hash-/Normalisierungsbehandlung nicht nachgebildet, und Aliasformen oder plattformspezifische Sondernamen werden nicht umfassend modelliert. Der als archiviert und zurückgezogen gekennzeichnete [APFS-Leitfaden von Apple](https://developer.apple.com/library/archive/documentation/FileManagement/Conceptual/APFS_Guide/FAQ/FAQ.html) beschreibt die dort behandelten APFS-Versionen als normalisierungsunempfindlich; daraus wird keine Aussage über alle aktuellen APFS-Versionen oder vollständige Dateisystemsemantik abgeleitet. Die Windows-Regel bleibt casefold-only. Das Linux-Profil und seine bisherige ordinale Pfadregel bleiben unverändert.

Der Follow-up-Fix aus Commit `e69a3b10491f0b15f6631c1df4324bdca7963023` wurde durch die Review-Repros motiviert: NFC/NFD-äquivalente Namen sowie ein NFC-Dateipfad gegenüber einem NFD-Verzeichnisprefix wurden im reinen Zielpfadmodell geprüft. Die Ergänzung gilt nur für `osx-arm64`; sie ändert weder die Dateimenge noch die Bytes des früheren Cross-Publish-Nachweises.

## Reproduktion

Die versionierten JSON-Dateien unter `docs/evidence/` stammen aus einem lokalen Linux-Lauf. Der folgende Befehl erzeugt Publish, Inventar, Beilagenstaging, Lieferkopie und SPDX-Datei in einem neuen temporären Arbeitsverzeichnis außerhalb des Checkouts. Er erstellt kein Archiv und lädt keine Binärdateien oder Build-Artefakte hoch. Die zwei Telemetrie-Opt-outs werden vor jedem .NET-Prozess gesetzt; Restore bleibt gelockt, auditiert und seriell.

```sh
set -euo pipefail
ROOT="$(git rev-parse --show-toplevel)"
SOURCE_REV="$(git rev-parse HEAD)"
INVENTORY_TOOL_REV="$(git log -1 --format=%H -- tools/publish_inventory.py)"
ARTIFACT_SBOM_TOOL_REV="$(git log -1 --format=%H -- tools/create_linux_artifact_sbom.py)"
NUGET_PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-osx-arm64.XXXXXX")"
case "$WORK_DIR/" in "$ROOT/"*) exit 2 ;; esac
trap 'rm -rf -- "$WORK_DIR"' EXIT
export AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 NUGET_PACKAGES
export DOTNET_CLI_HOME="$WORK_DIR/dotnet-cli-home"
mkdir -p "$DOTNET_CLI_HOME"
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
test "$(dotnet --version)" = 10.0.404
dotnet restore MaiksB.Studio.sln --locked-mode --disable-parallel -m:1 -nr:false -p:NuGetAudit=true
dotnet publish src/MaiksB.Studio/MaiksB.Studio.csproj \
  --configuration Release --framework net10.0 --runtime osx-arm64 \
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
  --dotnet-sdk-version 10.0.404 --rid osx-arm64 --output "$INVENTORY_PATH"
python3 -m tools.publish_inventory verify \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH"
python3 -m tools.publish_attachments \
  --source-root "$ROOT" --staging-dir "$ATTACHMENTS_DIR"
python3 -m tools.create_linux_artifact_sbom \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH" \
  --source-root "$ROOT" --attachments-dir "$ATTACHMENTS_DIR" \
  --delivery-dir "$DELIVERY_DIR" --packages-root "$NUGET_PACKAGES" \
  --artifact-sbom-tool-revision "$ARTIFACT_SBOM_TOOL_REV" \
  --rid osx-arm64 --created "$(date -u +%Y-%m-%dT%H:%M:%SZ)" --output "$SPDX_PATH"
```

## Tatsächlicher Lauf und Grenzen

Am Quell-/Werkzeugstand `883286848cc2996b8a9ba1e2460184b65cf2e642` bestätigte .NET SDK `10.0.404` den Locked Restore mit NuGet-Audit (`--locked-mode --disable-parallel -m:1 -nr:false -p:NuGetAudit=true`) und den frameworkabhängigen Release-Cross-Publish (`--runtime osx-arm64 --self-contained false -p:UseAppHost=false`) mit beiden Telemetrie-Opt-outs. Der Publish zeigte die bestehende Avalonia-XAML-Warnung `AVLN3001` für `MainWindow.axaml`; der Publish war dennoch erfolgreich. Die 14 versionierten Beilagen bestanden die separate Prüfung.

Der echte Publish enthielt 52 Dateien: 40 paketgemappte Assets und zwölf explizit klassifizierte Projekt-/Hostdateien. Das Inventar belegte 28 gelockte Paketidentitäten. Vier native Lieferdateien wurden bytegenau mit den ausgewählten Cache-Archivmitgliedern zugeordnet:

| Gelieferte Datei | Paket / Version | ausgewähltes Archivmitglied |
|---|---|---|
| `libAvaloniaNative.dylib` | `Avalonia.Native` 11.3.9 | `runtimes/osx/native/libAvaloniaNative.dylib` |
| `libHarfBuzzSharp.dylib` | `HarfBuzzSharp.NativeAssets.macOS` 8.3.1.1 | `runtimes/osx/native/libHarfBuzzSharp.dylib` |
| `libSkiaSharp.dylib` | `SkiaSharp.NativeAssets.macOS` 2.88.9 | `runtimes/osx/native/libSkiaSharp.dylib` |
| `libe_sqlite3.dylib` | `SQLitePCLRaw.lib.e_sqlite3` 2.1.13 | `runtimes/osx-arm64/native/libe_sqlite3.dylib` |

Die zusammengestellte lokale Liefermenge enthielt 66 Dateien (52 Publish-Dateien und 14 Beilagen). Der SPDX-Beleg enthält 106 `File`-Einträge: diese 66 Lieferdateien und 40 getrennte Quellmitglieder. Er enthält 29 `Package`-Einträge: den synthetischen Liefermengen-Datensatz und die 28 zugeordneten NuGet-Pakete. Das vollständige [Publish-Inventar](evidence/issue-11-osx-arm64-publish-inventory.json) und die [SPDX-Dateiliste](evidence/issue-11-osx-arm64-artifact.spdx.json) führen alle Pfade und Hashes auf; es wurden keine absoluten Build-/Home-Pfade oder Binärbytes aufgenommen.

`python3 -m unittest tools.test_create_linux_artifact_sbom tools.test_publish_inventory -v` bestand mit 51/51 Tests; die gesamte Python-Tooltestsuite `python3 -m unittest discover -s tools -p 'test*.py' -v` bestand mit 108/108. Portable String-Fixtures prüfen die beiden NFC/NFD-Konfliktformen direkt gegen dasselbe Zielpfadmodell, ohne Dateisystemunterstützung vorauszusetzen. Für die synthetischen CLI-Fixtures liefert ein Test-Doppel die Pfad-/Byte-Liste an `relative_files`; `verify_inventory` ist dabei gestubbt, um die Pfadkollisionsprüfung zu isolieren. Beide Formen laufen durch denselben `main()`-Einstieg und werden vor Lieferkopie und JSON-Ausgabe abgewiesen. Das vermeidet Abhängigkeit davon, ob das Hostdateisystem beide Normalisierungsformen getrennt speichern kann; die vorhandenen Tests prüfen separat den echten Inventar- und Datei-Bytevertrag. Gegen den Vorgänger `cc42818` ließen beide Tests die CLI noch Erfolg samt Outputs melden; mit der Korrektur werden sie abgewiesen. Eine weitere Kontrolle belegt, dass Windows bei diesen Namen seine bisherige casefold-only-Regel behält. Vorhandene Linux- und Windows-Profiltests liefen ebenfalls.

Der tatsächliche SPDX-CLI-Einstieg wurde danach mit dem bestehenden temporären Publish-/Inventar-/Beilagenstand erneut ausgeführt; der aktuelle Fix erzeugte separat eine Lieferkopie mit denselben 66 Pfaden wie das frühere SPDX-Dokument. Die versionierten JSON-Nachweise blieben unverändert: Inventar SHA-256 `80cbcf4d25f2b3397bc52e0cd8543c46e6359ebde45587f2c0f80bcf2de1e6b9`, SPDX SHA-256 `789cfa98df36758ed2b1380480887a95cfeea531b7ace8624471e80b9a40c15f`. Ihr ausgewiesener Source-/Tool-Stand bleibt der frühere Cross-Publish-Lauf; der Cross-Publish wurde für diese ausschließlich pfadbezogene Änderung nicht wiederholt.

Dies war ein Linux-Cross-Publish, keine Ausführung auf macOS und kein APFS-Test. Es wurden weder ein Releasearchiv noch Binärdateien veröffentlicht. Die Belege weisen keine vollständige native Komponentenprovenienz, statische Komponentenprüfung oder Lizenzanwendbarkeit nach; Issue #11 bleibt ein offenes Release-Gate.
