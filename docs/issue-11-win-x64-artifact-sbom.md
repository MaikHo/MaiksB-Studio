# Begrenzter Windows-x64-Dateinachweis für Issue #11

Dieser Nachweis gilt für genau einen unter Linux frisch erzeugten, frameworkabhängigen `win-x64`-Publish mit .NET SDK `10.0.404` sowie den separat geprüften, bestehenden Satz von 14 Beilagen. Er ergänzt das rohe Publish-Inventar um eine SPDX-2.3-Dateiliste für die geprüfte Liefermenge. Er belegt weder die Ausführung unter Windows noch ein Release, eine vollständige native Komponentenprovenienz oder eine Lizenzfreigabe. Issue #11 bleibt offen.

## Verwendeter Vertrag

Der Generator `tools/create_linux_artifact_sbom.py` verwendet nun ein enges RID-Profil. Der bestehende Linux-Aufruf ohne `--rid` bleibt unverändert und wählt weiter `linux-x64`. Für diesen Nachweis wird `--rid win-x64` explizit angegeben; es werden ausschließlich `linux-x64` und `win-x64` akzeptiert. Der Generator vertraut nicht dem RID im Inventar zur Profilauswahl, sondern verlangt, dass Inventar-RID, exakter `.NETCoreApp,Version=v10.0/win-x64`-Runtime-Target, `framework-dependent`-Modus und vorhandene Projektidentität zum ausgewählten Profil passen.

Das vorhandene `publish_inventory.py` prüft die direkte `.deps.json`-Datei des frischen Publish gegen die versionierten Lockfiles, liest nur die im ausgewählten Windows-Target aufgeführten Runtime-/Native-/Ressourcenassets und verlangt bytegleiche Mitglieder aus den gelockten NuGet-Archiven. Außerdem prüft es tatsächliche Publish-Dateien und SDK-berechnete NuGet-Content-Hashes. Der SPDX-Generator prüft danach die Dateien erneut, bindet die ausgewählten Paketmitglieder durch `COPY_OF` an die gelieferten Dateien und prüft die 14 Beilagen am exakten relativen Pfad gegen den Checkout. Projekt- und Hostdateien werden separat nach ihrer Inventarklassifikation ausgewiesen. Quellen-Mitglieder bleiben getrennte SPDX-Dateien und werden nicht als Lieferdateien gezählt. Nur im `win-x64`-Profil prüft er die gesamte Liefermenge zusätzlich auf schreibungsunabhängige Dateinamen-Kollisionen und auf Dateien, die unter Windows Verzeichnispfad-Präfixe blockieren würden; das geschieht vor dem Anlegen von Lieferbaum oder JSON. Die konservative komponentenweise Unicode-`casefold`-Prüfung verhindert unter anderem Kollisionen wie `license`/`LICENSE`, berücksichtigt aber nicht alle NTFS-Namensregeln, Normalisierungen oder Aliasformen und behauptet keine vollständige NTFS-Äquivalenz. Das Linux-Profil behält die bisherige ordinale, schreibungsgetreue Regel bei.

Jeder SPDX-Dateieintrag hat genau eine SHA1-Prüfsumme gemäß SPDX 2.3.1 und zusätzlich SHA256. Der Paketdatensatz enthält die SHA256 des vollständigen `.nupkg`-Archivs; das ist weder dessen NuGet-Content-Hash noch der Dateihash eines extrahierten Members. `NOASSERTION` bleibt bei Lizenzfeldern. Die gelockten ausgewählten Mitglieder belegen keine vollständige Prüfung des Paketinhalts, statischer nativer Komponenten oder deren Lizenzpflichten. Der Nachweis ist keine OS-native Windows-Ausführung oder plattformübergreifende Freigabe.

## Lokale Reproduktion

Die versionierten Dateien unter `docs/evidence/` dokumentieren einen tatsächlichen lokalen Cross-Publish-Lauf am angegebenen Quell-Commit. Die Publish-Ausgabe, die temporäre Lieferkopie und die JSON-Arbeitsausgaben wurden lokal getrennt angelegt; es wurden keine Binärdateien, Archive oder Actions-Artefakte hochgeladen. Vor allen .NET-Prozessen müssen Avalonia- und .NET-CLI-Telemetrie deaktiviert werden. Locked Restore, NuGet-Audit und serielle MSBuild-Ausführung bleiben aktiv.

Für Windows-x64 werden dieselben getrennten temporären Ausgabepfade und dieselbe Beilagenkopie wie im Linux-Nachweis verwendet. Restore läuft bewusst ohne `-r`: das App-Projekt deklariert die gelockten RIDs bereits; ein globales `-r win-x64` würde auch RID-los gelockte Projektbibliotheken umstellen. Erst Publish, Inventar- und SPDX-Prüfung wählen explizit `win-x64`:

```sh
set -euo pipefail
ROOT="$(git rev-parse --show-toplevel)"
SOURCE_REV="$(git rev-parse HEAD)"
INVENTORY_TOOL_REV="$(git log -1 --format=%H -- tools/publish_inventory.py)"
ARTIFACT_SBOM_TOOL_REV="$(git log -1 --format=%H -- tools/create_linux_artifact_sbom.py)"
NUGET_PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-win-x64.XXXXXX")"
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
cd "$ROOT"
test "$(dotnet --version)" = 10.0.404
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
  --rid win-x64 --created "$(date -u +%Y-%m-%dT%H:%M:%SZ)" --output "$SPDX_PATH"
```

`PUBLISH_DIR`, `ATTACHMENTS_DIR`, `DELIVERY_DIR`, `INVENTORY_PATH` und `SPDX_PATH` müssen neue, getrennte Pfade außerhalb des Checkouts sein; JSON-Ausgabe und Lieferverzeichnis dürfen sich nicht mit Eingaben überschneiden. Kopiere die Dateien unter den in `REQUIRED_ATTACHMENTS` aufgeführten Pfaden aus dem Checkout in das separate Staging-Verzeichnis, bevor du sie prüfst. Die vollständige Linux-Anleitung bleibt die maßgebliche Quelle für die gemeinsame Einrichtung und die separate ZIP-Prüfung, die nur für Linux gilt. Für Windows-x64 wird hier keine ZIP-Prüfung beansprucht.

## Tatsächlicher Lauf

Der tatsächliche, unter Linux ausgeführte Cross-Publish verwendete .NET SDK `10.0.404`, Locked Restore mit NuGet-Audit, `-m:1`, `-nr:false`, `AVALONIA_TELEMETRY_OPTOUT=1` und `DOTNET_CLI_TELEMETRY_OPTOUT=1`. Es wurden 52 Publish-Dateien gezählt: 40 paketgemappte Dateien und 12 Projekt-/Hostausgaben; danach bestanden Inventar-Verifikation und 14-Datei-Beilagenprüfung. Die zusammengestellte Liefermenge hat 66 Dateien. Der SPDX-Beleg enthält 106 `File`-Einträge (66 Lieferdateien und 40 getrennte Quellmitglieder) sowie 30 `Package`-Einträge (das Lieferpaket und 29 gelockte NuGet-Pakete).

Die 40 konkreten gelieferten Paketassets, ihre SHA256-Werte, Paketidentität/Version, Archivmember, vollständigen Archivprüfsummen und berechneten/gespeicherten NuGet-Content-Hashes stehen einzeln in `docs/evidence/issue-11-win-x64-publish-inventory.json`. Die vier ausgewählten Windows-Native-Assets sind `av_libglesv2.dll` aus `Avalonia.Angle.Windows.Natives 2.1.25547.20250602`, `e_sqlite3.dll` aus `SQLitePCLRaw.lib.e_sqlite3 2.1.13`, `libHarfBuzzSharp.dll` aus `HarfBuzzSharp.NativeAssets.Win32 8.3.1.1` und `libSkiaSharp.dll` aus `SkiaSharp.NativeAssets.Win32 2.88.9`. Alle 29 gelockten Paketidentitäten und Versionen werden durch die `matches` in derselben maschinenlesbaren Datei exakt aufgeführt; der SPDX-Beleg enthält die bytegeprüften Member separat.

Die gezielten Regressionen laufen über den bestehenden CI-Einstieg `python3 -m unittest tools/test_create_sbom.py -v` und bestanden lokal mit 26/26. Sie verwerfen im Windows-Profil das synthetische `license`/`LICENSE`-Paar vor Lieferbaum und JSON und prüfen beide Datei-/Verzeichnis-Präfixrichtungen. Auf einem case-sensitive temporären Dateisystem materialisiert der Test die case-distinkten Namen und Präfixe über den unveränderten CLI-Pfad; auf einem case-insensitive Dateisystem prüft er die Linux-Vorprüfung ohne Materialisierung dort kollidierender Schreibweisen. Der separate Artefakt-Testschnitt bestand mit 25/25.

Die Nachweisdateien binden Quell- und Werkzeugrevision an `ef3118fdd45e291f65b9b198ad5bee236321fa68` und den Inventory-Werkzeugstand an `784834784c814beee7fb35a0795ba773a59de4c6`. Beide versionierten JSON-Dateien enthalten keine absoluten Workspace-, temporären oder Home-Pfade und keine Binärbytes. Sie dokumentieren die lokale Ausgabemenge; der SPDX-Beleg ist keine vollständige Abhängigkeits-, Lizenz- oder Releasefreigabe. Der Build erzeugte die bestehende Avalonia-Warnung `AVLN3001` zu `MainWindow.axaml`; dies ist kein Nachweis einer nativen Windows-Ausführung.
