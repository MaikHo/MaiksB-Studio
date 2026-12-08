# Begrenzter Linux-x64-Dateinachweis für Issue #11

Dieser Nachweis bezieht sich auf genau einen lokal frisch erzeugten, frameworkabhängigen `linux-x64`-Publish und auf den separat geprüften Beilagensatz. Er ergänzt das rohe Publish-Inventar um eine SPDX-2.3-Dateiliste für die zusammengestellte lokale Liefermenge. Er ist weder eine Veröffentlichung noch eine Lizenzfreigabe oder ein vollständiges Inventar aller statischen Bestandteile nativer Pakete.

Das Format folgt der [SPDX 2.3.1 File Information Specification](https://spdx.github.io/spdx-spec/v2.3.1/file-information/): pro Datei ist SHA1 erforderlich; SHA256 wird ergänzend für den Bytevergleich geführt. Beziehungen folgen der [SPDX Relationship Syntax](https://spdx.github.io/spdx-spec/v2.3.1/relationships-between-spdx-elements/).

## Vertrag und Grenzen

`tools/create_linux_artifact_sbom.py` verwendet die vorhandenen Prüfer aus `publish_inventory.py` und `publish_attachments.py`. Es verlangt das exakte .NET-10-`linux-x64`-Frameworkziel, `framework-dependent` und die vorhandene Projektidentität; prüft das rohe Publish gegen sein Inventar, die erforderlichen Beilagen gegen den Checkout und verlangt disjunkte Publish-/Beilagenpfade. Vor einer Änderung prüft es das JSON-Ziel: Der Zielpfad muss neu sein, sein Elternverzeichnis bereits existieren und der Pfad muss außerhalb von Publish, Inventar, Checkout, Beilagen, NuGet-Paketcache und Lieferbaum liegen. Der Lieferbaum muss ebenfalls ein neuer Pfad mit bestehendem Elternverzeichnis außerhalb aller Eingaben sein. Alle Paketarchive/-mitglieder, Content-Hash-Verknüpfungen und Memberbytes werden geprüft und das SPDX-Dokument wird im Speicher vervollständigt, bevor der Lieferbaum kopiert wird. Danach wird die tatsächliche Dateimenge des Lieferbaums mit den validierten Eingabebytes verglichen und erst anschließend das JSON geschrieben. Bei gewöhnlichen Schreib-/Lesefehlern wird eine durch diesen Lauf angelegte Ausgabe bestmöglich entfernt. Das ist keine Crash-, TOCTOU- oder konkurrierende-Dateisystem-Garantie.

Jede tatsächlich zusammengestellte Lieferdatei erhält einen SPDX-`File`-Eintrag mit genau einem SHA1 und zusätzlich SHA256. Einträge des Lieferpakets werden mit `CONTAINS` verbunden. Projekt-/Hostdateien bleiben als solche aus dem vorhandenen Inventar klassifiziert; eine Paketzugehörigkeit wird für sie nicht behauptet.

Für ausgewählte NuGet-Runtimeassets werden die bereits vom Publish-Inventar gebundenen Paketidentität, Version, Archivmitglied und SDK-geprüften NuGet-Content-Hash übernommen. Das vollständige `.nupkg` wird gegen die im Inventar gebundenen Roharchiv-SHA256-/SHA512-Werte geprüft. Das ausgewählte Archivmitglied wird gelesen und bytegenau mit der gelieferten Datei verglichen. Dieses Mitglied bekommt einen getrennten SPDX-Dateieintrag unter dem NuGet-Paket und die gelieferte Datei eine `COPY_OF`-Beziehung. Das Archivmitglied gehört nicht zur Liefermenge. Der NuGet-Content-Hash ist nicht der Roharchivhash und keiner von beiden ist ein Dateihash des extrahierten Members. Der Paketdatensatz beansprucht keine vollständige Analyse des `.nupkg`-Inhalts.

Die SPDX-Lizenzfelder lauten `NOASSERTION`. Die bekannte Beilagenliste belegt lediglich Vorhandensein und Bytes, keine konkrete Lizenzanwendbarkeit. Untersuchte NuGet-Mitglieder belegen nicht sämtliche statischen nativen Bestandteile oder deren vollständige Herkunft/Lizenzpflichten. Native Provenienz, Lizenzbewertung und Releasebereitschaft bleiben offen; Issue #11 wird dadurch nicht abgeschlossen.

## Reproduzieren

Die versionierte Inventar- und SPDX-Datei in `docs/evidence/` zeichnet den tatsächlich lokal geprüften Lauf auf. Es wurden keine Binärdateien oder Actions-Artefakte veröffentlicht. Die Folge unten ist für einen frischen, vertrauenswürdigen Checkout ausführbar. Sie verwendet die tatsächlich versionierte `MaiksB.Studio.sln`, setzt eindeutige Variablen und legt alle neuen Ausgaben in einem separaten temporären Verzeichnis neben dem Checkout ab. Das Elternverzeichnis muss außerhalb des Checkouts liegen; Inventar, SPDX-Ausgabe und Lieferbaum sind getrennte neue Pfade. Der Trap entfernt nur dieses temporäre Verzeichnis. `create` inventarisiert den frisch erzeugten Publish und dessen direkte `.deps.json`; es attestiert keine übernommenen fremden Artefakte.

Vor jedem .NET-Prozess werden sowohl Avalonia- als auch .NET-CLI-Telemetrie abgeschaltet. Der Restore hält Locked Mode und NuGet-Audit bei und verwendet eine MSBuild-Instanz ohne Node-Reuse; Publish nutzt ebenfalls eine einzelne MSBuild-Instanz.

```sh
set -euo pipefail

ROOT="$(git rev-parse --show-toplevel)"
SOURCE_REV="$(git rev-parse HEAD)"
INVENTORY_TOOL_REV="$(git log -1 --format=%H -- tools/publish_inventory.py)"
ARTIFACT_SBOM_TOOL_REV="$(git log -1 --format=%H -- tools/create_linux_artifact_sbom.py)"
NUGET_PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export NUGET_PACKAGES

WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-issue11.XXXXXX")"
case "$WORK_DIR/" in
  "$ROOT/"*) printf '%s\n' 'Temporary outputs must be outside the checkout.' >&2; exit 2 ;;
esac
trap 'rm -rf -- "$WORK_DIR"' EXIT
DOTNET_CLI_HOME="$WORK_DIR/dotnet-cli-home"
export DOTNET_CLI_HOME
mkdir -p "$DOTNET_CLI_HOME"

PUBLISH_DIR="$WORK_DIR/publish"
ATTACHMENTS_DIR="$WORK_DIR/attachments"
DELIVERY_DIR="$WORK_DIR/delivery"
INVENTORY_PATH="$WORK_DIR/publish-inventory.json"
SPDX_PATH="$WORK_DIR/artifact.spdx.json"
ARCHIVE_PATH="$WORK_DIR/delivery-test.zip"
mkdir -p "$ATTACHMENTS_DIR"

cd "$ROOT"
SDK_VERSION="$(dotnet --version)"
test "$SDK_VERSION" = "10.0.404"
dotnet restore MaiksB.Studio.sln --locked-mode --disable-parallel -m:1 -nr:false -p:NuGetAudit=true
dotnet publish src/MaiksB.Studio/MaiksB.Studio.csproj \
  --configuration Release --framework net10.0 --runtime linux-x64 \
  --self-contained false --no-restore -m:1 -nr:false \
  -p:UseAppHost=false -p:ContinuousIntegrationBuild=true \
  --output "$PUBLISH_DIR"

python3 - "$ROOT" "$ATTACHMENTS_DIR" <<'PY'
import shutil
import sys
from pathlib import Path
from tools.publish_attachments import REQUIRED_ATTACHMENTS

source_root, attachment_root = map(Path, sys.argv[1:])
for relative in REQUIRED_ATTACHMENTS:
    source = source_root / relative
    target = attachment_root / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
PY
python3 -m tools.publish_attachments \
  --source-root "$ROOT" --staging-dir "$ATTACHMENTS_DIR"

python3 -m tools.publish_inventory create \
  --publish-dir "$PUBLISH_DIR" \
  --deps "$PUBLISH_DIR/MaiksB.Studio.deps.json" \
  --lock src/MaiksB.Studio/packages.lock.json \
  --lock src/MaiksB.Studio.Core/packages.lock.json \
  --lock src/MaiksB.Studio.Infrastructure/packages.lock.json \
  --packages-root "$NUGET_PACKAGES" \
  --source-revision "$SOURCE_REV" \
  --inventory-tool-revision "$INVENTORY_TOOL_REV" \
  --dotnet-sdk-version "$SDK_VERSION" --output "$INVENTORY_PATH"
python3 -m tools.publish_inventory verify \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH"

python3 -m tools.create_linux_artifact_sbom \
  --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH" \
  --source-root "$ROOT" --attachments-dir "$ATTACHMENTS_DIR" \
  --delivery-dir "$DELIVERY_DIR" --packages-root "$NUGET_PACKAGES" \
  --artifact-sbom-tool-revision "$ARTIFACT_SBOM_TOOL_REV" \
  --created "$(date -u +%Y-%m-%dT%H:%M:%SZ)" --output "$SPDX_PATH"

# Disposable local ZIP probe only: it is made from the already verified delivery tree.
python3 - "$DELIVERY_DIR" "$ARCHIVE_PATH" <<'PY'
import sys
import zipfile
from pathlib import Path

delivery, archive_path = map(Path, sys.argv[1:])
with zipfile.ZipFile(archive_path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
    for path in sorted(delivery.rglob("*")):
        if path.is_file():
            archive.write(path, path.relative_to(delivery).as_posix())
PY
python3 -m tools.verify_local_linux_artifact_zip \
  --archive "$ARCHIVE_PATH" --delivery-dir "$DELIVERY_DIR" --spdx "$SPDX_PATH"

python3 - "$PUBLISH_DIR" "$ATTACHMENTS_DIR" "$DELIVERY_DIR" <<'PY'
import sys
from pathlib import Path

publish, attachments, delivery = map(Path, sys.argv[1:])
count = lambda root: sum(path.is_file() for path in root.rglob('*'))
publish_count, attachment_count, delivery_count = map(count, (publish, attachments, delivery))
assert attachment_count == 14, attachment_count
assert delivery_count == publish_count + attachment_count
print(f'Publish files: {publish_count}; required attachments: {attachment_count}; delivery files: {delivery_count}')
PY
```

Das zusätzliche ZIP ist ausschließlich eine lokale, temporäre Testkopie aus dem bereits geprüften Lieferverzeichnis. `verify_local_linux_artifact_zip` öffnet die geschriebenen Archivbytes nur lesend, berechnet SHA-256 über genau diese äußeren ZIP-Bytes und liest die Mitglieder ohne Entpacken. Für jeden Eintrag verlangt es, dass der von Python dekodierte Originalname (`ZipInfo.orig_filename`) unverändert mit `ZipInfo.filename` übereinstimmt; danach muss der Originalname ein kanonischer relativer POSIX-Pfad sein. Die eindeutige Originalpfadmenge muss exakt mit dem Lieferverzeichnis und den durch `SPDXRef-Artifact CONTAINS` bezeichneten SPDX-Dateien übereinstimmen; jedes Mitglied wird bytegenau mit der Lieferdatei verglichen und deren SHA-1/SHA-256-Angaben werden geprüft. Separat aufgeführte NuGet-Quellmitglieder gehören nicht zur Liefermenge und werden abgelehnt, falls sie zusätzlich im ZIP liegen. Synthetische Regressionen decken fehlende, zusätzliche, umbenannte, byteveränderte, doppelte und bei Python-Decodierung normalisierte Namen sowie den expliziten Quellmitglieder-Ausschluss ab. Dies ist kein allgemeiner Archivprüfer: nur ZIP, keine Extraktion, keine Signatur-, Metadaten-, Kompressions-, Berechtigungs- oder Plattformsemantik. Das äußere Archiv-SHA-256 ist ein Laufwert, kein SPDX-Dateihash und keine reproduzierbare Build-/Signaturbehauptung. Die Probe erzeugt weder Release- noch Installerdateien; das temporäre ZIP wird mit dem Arbeitsverzeichnis gelöscht und nicht veröffentlicht.

Der ursprüngliche Drei-Argumente-Aufruf oben bleibt als Linux-Kompatibilität erhalten und prüft weiterhin ausschließlich das Linux-Lieferverzeichnis. Die erweiterte Nutzung für alle vier versionierten Desktop-RIDs verlangt `--rid`, `--inventory` und `--spdx`; sie bindet die übergebenen Dateien an genau das entsprechende Paar in [`issue-11-artifact-evidence-pairs.json`](evidence/issue-11-artifact-evidence-pairs.json) und gleicht Inventar-RID/Target/Modus, SPDX-RID sowie Inventar-SHA-256 mit den gelieferten SPDX-Dateien ab. Auf Windows werden Dateipfad-Kollisionen ohne Beachtung der Groß-/Kleinschreibung und Datei/Verzeichnispräfixe abgelehnt; macOS prüft zusätzlich kanonisch äquivalente Unicode-Pfade. Dies sind konservative Zielpfadprüfungen, keine vollständige NTFS-/APFS-Semantik. Der Ablauf leitet keine Herkunft aus ZIP-Metadaten ab. Details, Befehl und Abnahmegrenzen stehen in [`issue-11-four-rid-zip-binding.md`](issue-11-four-rid-zip-binding.md).

Gezielter Test:

```sh
python3 -m unittest tools.test_create_linux_artifact_sbom -v
```

Die versionierte Evidenz lautet `docs/evidence/issue-11-linux-x64-publish-inventory-b6062a5.json` und `docs/evidence/issue-11-linux-x64-artifact.spdx.json`. Der frische Lauf am Quell-/SPDX-Werkzeugstand `b6062a539c4ebaf68f087b9365bee7970982ff1c` nutzte .NET SDK `10.0.404`, `AVALONIA_TELEMETRY_OPTOUT=1`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`, locked Restore mit NuGet-Audit und seriellen Release-Publish. Das Inventar nennt die tatsächliche `publish_inventory.py`-Revision `784834784c814beee7fb35a0795ba773a59de4c6`. `publish_inventory create` erfasste 51 Publish-Dateien, darunter 39 paketgemappte Assets; `verify` und der 14-Datei-Beilagenprüfer bestanden. Der SPDX-Beleg enthält 65 Lieferdateien (51 Publish-Ausgaben plus 14 Beilagen), 39 getrennte Quellmitglieder, 28 NuGet-Paketdatensätze plus das Lieferpaket und 104 Datei-Datensätze insgesamt. Alle 65 Lieferdateien stimmen exakt mit der lokal assemblierten Lieferkopie überein. Die JSON-Dateien wurden auf absolute Arbeitsplatz-, temporäre und Home-Pfade geprüft und enthalten keine solchen Pfade. Der gemeinsame Test der vier historischen Inventar-/SPDX-Paare ist in [der Evidenz-Zuordnungsdokumentation](issue-11-artifact-evidence-pairs.md) beschrieben.

Beim ursprünglichen Werkzeugstand scheiterte ein paralleler Wiederholungslauf vor der Evidenzerstellung mit `CS0006`, weil die Infrastruktur-Referenzassembly im Main-Projektbuild fehlte. Für den korrigierten Head `b6062a5` wurde erneut ein frischer serieller Restore-/Publish-Lauf ausgeführt; genau dieser erzeugte die jetzt versionierte Evidenz. `verify` gegen ein vorhandenes Inventar oder ein SPDX-Dokument ersetzt keinen frischen Publish.

## Tatsächlich geprüfte Negativfälle

Die synthetischen Tests laufen über den bestehenden CI-Einstieg `python3 -m unittest tools/test_create_sbom.py`. Sie prüfen fehlende, zusätzliche und byteveränderte Publishdateien, eine abweichende Paketdatei unter demselben Archivpfad bei aktualisierten Roharchivprüfsummen, zusätzliche Beilagen sowie eine Kollision des Publishpfads mit einer Pflichtbeilage. CLI-Positivkontrolle prüft ein separates Ausgabeziel und exakt dieselbe Dateimenge im Lieferbaum. CLI-Negativkontrollen verwerfen JSON-Ziele innerhalb von Publish, NuGet-Paketcache und Lieferbaum sowie ein bereits vorhandenes JSON-Ziel vor dem ersten Seiteneffekt; eine vorab byteveränderte Paketdatei mit gleichem Memberpfad wird ebenfalls vor Lieferkopie und JSON-Ausgabe abgelehnt. Die abweichende Paketdatei wird vor der Dokumenterzeugung angelegt; damit würde ein unbedingtes `COPY_OF` fälschlich entstehen, während der neue Pfad die falsche Zuordnung ablehnt. Der kombinierte lokale Python-Lauf am korrigierten Werkzeugstand bestand mit 47/47 Tests (`tools/test_create_sbom.py`, `tools/test_publish_inventory.py`, `tools/test_publish_attachments.py`); die gezielte CLI-Datei bestand mit 13/13. Dies sind synthetische Werkzeugtests, kein Angriffstest, keine atomare Dateisystem-/TOCTOU-Garantie und kein plattformübergreifender Publish-Test.

Der datierte Lauf, die genaue Quell-/Werkzeugrevision, die tatsächlich gezählten Lieferdateien und die Prüfsummen stehen in den benachbarten versionierten Evidenzdateien. CI prüft die Python-Regressionen; die frische lokale .NET-Publish-Evidenz ist kein CI-Artefakt.
