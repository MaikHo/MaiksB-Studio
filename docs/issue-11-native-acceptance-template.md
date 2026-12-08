# Native Abnahmevorlage für Issue #11

Diese Vorlage ergänzt die vorhandenen Publish-, Dateiinventar- und SPDX-Nachweise um eine **noch auszuführende** native Desktop-Abnahme. Ein erfolgreiches Restore, Build, Cross-Publish, SPDX-/ZIP-Prüfung oder Avalonia-Headless-Test ist kein nativer Prozess- oder GUI-Test. Es gibt hier keine Freigabe; Issue [#11](https://github.com/MaikHo/MaiksB-Studio/issues/11) bleibt offen.

**Arbeitsordner:** Alle `python -m tools...`-Befehle und die RID-Negativ-/Positivkontrolle aus dem Root des exakten Repo-Checkouts ausführen. Die Bash-/Zsh-Beispiele gelten nur für Linux/macOS; der ausdrücklich markierte RID-Kontrollblock benötigt Bash wegen seiner Array-Syntax. Windows-Beispiele verwenden PowerShell direkt, ohne Git Bash oder WSL. Die Anwendung selbst wird mit dem Arbeitsordner auf dem extrahierten Lieferverzeichnis gestartet. Vorher die Variablen auf die zum konkreten Evidenzpaar gehörenden Pfade setzen.

```sh
# Linux/macOS; den Repo-Root bestimmen und dort bleiben, bis der App-Start beginnt.
ROOT="$(git rev-parse --show-toplevel)"
cd "$ROOT"
```

```powershell
# Windows PowerShell, kein Bash-Subsystem erforderlich.
$Root = (git rev-parse --show-toplevel).Trim()
Set-Location $Root
```

Die Vorlage ist an den Checkout-Bestand `78fb6a14061f8e6822189e1adb6c10bbe37f256a` gebunden. Im App-Projekt steht `net10.0`, es sind nur `linux-x64`, `win-x64`, `osx-x64` und `osx-arm64` deklariert und die dokumentierten Publishes verwenden `--self-contained false` sowie `UseAppHost=false`. Damit enthält der Publish keinen .NET-Runtime-Bundle und keinen nativen AppHost. Der tatsächliche Startvertrag ist deshalb anhand des **mitgelieferten** `MaiksB.Studio.runtimeconfig.json` und `MaiksB.Studio.deps.json` zu erfassen; nicht pauschal eine `Microsoft.WindowsDesktop.App`-/Desktop-Runtime voraussetzen. Ein frameworkabhängiger Start benötigt einen passenden .NET-Host und das dort angeforderte Framework. Keine Runtime, Systembibliothek, Berechtigung oder Konfiguration für diesen Test installieren oder verändern.

Die existierende [`offline-explorer-manuelle-abnahme.md`](offline-explorer-manuelle-abnahme.md) enthält den synthetischen Browse-/Linkablauf. Diese Vorlage ergänzt den Release-Gate-Kontext und macht den tatsächlichen Plattformprozess, Paketidentität, Architektur und Nicht-Abnahmezustände pro RID protokollierbar. Für den App-Start gilt die Nutzungsgrenze aus [ADR 0026](adr/0026-quelldateien-vertrauensgrenze.md): nur eigens kontrollierte synthetische lokale Quellen; kein gleichzeitiger nicht vertrauenswürdiger Schreibzugriff.

## Vorbedingungen und Belegkette

1. Ausschließlich ein separat bereitgestelltes, **synthetisches, unveröffentlichtes** Test-ZIP verwenden. Keine Nutzerdaten oder Zugangsdaten. Das ZIP muss aus dem konkret geprüften Lieferverzeichnis stammen, nicht aus einem unbekannten Drittartefakt. Vor dem Entpacken Dateiname, Quelle außerhalb des Repositories, Übertragungsweg und erwarteten SHA-256-Wert erfassen. Der erwartete Wert muss vom Besitzer dieses Testlaufs unabhängig übermittelt worden sein; ein Hash, der nur aus derselben Datei gelesen wurde, belegt keine Herkunft.
2. Auf dem zu testenden Gerät Repository-Commit, Toolrevision, Publish-Inventar, SPDX-Datei, App-Projekt und Checkliste erfassen. Keine Evidenz aus einem anderen RID übernehmen. Vorhandene maschinenlesbare Linux-, Windows- und macOS-JSON-Belege zeigen Dateiidentität und begrenzte Paketzuordnung; sie sind keine Herkunftsatteste für ein später übergebenes ZIP.

   Der aktuelle Repo-Stand enthält diese vorigen, RID-spezifischen Evidenzpaare. Vor der Nutzung `sourceRevision`, `inventoryToolRevision` und `artifactSbomToolRevision` innerhalb der JSON-Dateien erfassen; eine jüngere Doku- oder Toolrevision ersetzt den belegten Quellstand nicht:

   | RID | Publish-Inventar | SPDX-Dateibeleg |
   | --- | --- | --- |
   | `linux-x64` | [`issue-11-linux-x64-publish-inventory-b6062a5.json`](evidence/issue-11-linux-x64-publish-inventory-b6062a5.json) | [`issue-11-linux-x64-artifact.spdx.json`](evidence/issue-11-linux-x64-artifact.spdx.json) |
   | `win-x64` | [`issue-11-win-x64-publish-inventory.json`](evidence/issue-11-win-x64-publish-inventory.json) | [`issue-11-win-x64-artifact.spdx.json`](evidence/issue-11-win-x64-artifact.spdx.json) |
   | `osx-x64` | [`issue-11-osx-x64-publish-inventory.json`](evidence/issue-11-osx-x64-publish-inventory.json) | [`issue-11-osx-x64-artifact.spdx.json`](evidence/issue-11-osx-x64-artifact.spdx.json) |
   | `osx-arm64` | [`issue-11-osx-arm64-publish-inventory.json`](evidence/issue-11-osx-arm64-publish-inventory.json) | [`issue-11-osx-arm64-artifact.spdx.json`](evidence/issue-11-osx-arm64-artifact.spdx.json) |

   Für Linux ist das allgemeine `issue-11-linux-x64-publish-inventory.json` ein älterer, anderer Prüflauf; für diese Zuordnung nur den Eintrag mit `b6062a5` verwenden.
3. **Vor jeder Entpackung** gemessenen SHA-256 gegen den unabhängig erhaltenen Sollwert vergleichen. Bei Nichtübereinstimmung sofort abbrechen; weder Mitgliederlisten auswerten noch entpacken oder starten.

   ```sh
   # Linux
   EXPECTED_SHA256="<unabhängig übermittelter lowercase SHA-256>"
   ACTUAL_SHA256="$(sha256sum "$ARCHIVE" | awk '{print $1}')"
   test "$ACTUAL_SHA256" = "$EXPECTED_SHA256" || { echo 'ZIP-Hash stimmt nicht' >&2; exit 1; }

   # macOS
   EXPECTED_SHA256="<unabhängig übermittelter lowercase SHA-256>"
   ACTUAL_SHA256="$(shasum -a 256 "$ARCHIVE" | awk '{print $1}')"
   test "$ACTUAL_SHA256" = "$EXPECTED_SHA256" || { echo 'ZIP-Hash stimmt nicht' >&2; exit 1; }
   ```

   ```powershell
   $ExpectedSha256 = "<unabhängig übermittelter lowercase SHA-256>"
   $ActualSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $Archive).Hash.ToLowerInvariant()
   if ($ActualSha256 -cne $ExpectedSha256) { throw 'ZIP-Hash stimmt nicht; nicht entpacken.' }
   ```

   Erst nach erfolgreichem Vergleich Mitgliederliste aufnehmen. Nur in ein neu erzeugtes leeres Verzeichnis im Benutzer-Tempbereich entpacken; nicht in App-/Systemverzeichnisse und nicht über ein bestehendes Verzeichnis. Keine `sudo`-/Administratorrechte, keine Installation, keine Registrierung und keine Änderungen an System-, Runtime-, Firewall-, Gatekeeper- oder Desktopkonfiguration.

   Nach dem Hashvergleich und noch vor dem Entpacken nur Dateinamen des synthetischen ZIP anzeigen; das ist keine Integritätsprüfung:

   ```sh
   unzip -Z1 "$ARCHIVE"
   ```

   ```powershell
   Add-Type -AssemblyName System.IO.Compression.FileSystem
   $Zip = [IO.Compression.ZipFile]::OpenRead($Archive)
   try { $Zip.Entries | Select-Object -ExpandProperty FullName } finally { $Zip.Dispose() }
   ```

   Frisches, leeres Ziel erzeugen und nur das synthetische Test-ZIP dort entpacken:

   ```sh
   # Linux/macOS
   UNPACK_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-native.XXXXXX")"
   unzip -q "$ARCHIVE" -d "$UNPACK_ROOT"
   ```

   ```powershell
   $UnpackRoot = Join-Path ([IO.Path]::GetTempPath()) ("maiksb-native-" + [Guid]::NewGuid().ToString("N"))
   New-Item -ItemType Directory -Path $UnpackRoot | Out-Null
   Expand-Archive -LiteralPath $Archive -DestinationPath $UnpackRoot
   ```

   Falls der erwartete Zielordner schon existiert, nicht überschreiben, sondern eine neue zufällige Arbeitskennung verwenden. Der Besitzer der Probe muss das synthetische Archiv bereitstellen; keine unbekannten Archive ausprobieren.
4. Zusätzlich zum Liefer-ZIP muss ein unverändertes rohes Publish-Verzeichnis und das exakt dazu erzeugte Inventar vorhanden sein. Das bestehende Inventarwerkzeug akzeptiert nicht die zusammengeführte Lieferkopie oder das ZIP als `PUBLISH_DIR`; die ZIP-Mitgliederliste enthält auch nicht zuverlässig die Abgrenzung zum rohen Publish. Wenn nur ein Liefer-ZIP ohne das dazugehörige rohe Publish-Verzeichnis und Inventar vorliegt, bleibt die Dateikette `NICHT ABGENOMMEN`.

   Gegen das zugehörige rohe Publish-Inventar ausführen:

   ```sh
   python3 -m tools.publish_inventory verify \
     --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH"
   ```

   `PUBLISH_DIR` bezeichnet dabei exakt den rohen Publish-Unterbaum, nicht den Gesamtordner mit Beilagen oder das ZIP. Den vorhandenen Beilagenprüfer mit demselben Quellencheckout und einem eigenen Staging-Unterbaum ausführen. Das SPDX-Evidenzpaar sowie sein Toolrevisionseintrag anhand der passenden RID-Dokumentation bestimmen. Keine Dateien, Beilagen oder Pfade manuell reparieren.
5. Auf denselben Eingaben den **richtigen RID** und einen **anderen unterstützten RID** über den SPDX-CLI prüfen. Der richtige RID muss erfolgreich sein; der andere RID muss mit Exitcode `1` und genau der Inventory-RID-Diagnose scheitern, bevor Lieferverzeichnis oder JSON angelegt werden. Zwischen den Läufen unterscheiden sich nur RID und getrennte neue Ausgabeziele.

   Bash (Array-Syntax erforderlich, Linux/macOS): im Repo-Root ausführen; `EXPECTED_RID` und Eingabepfade aus demselben Evidenzpaar setzen. Die temporäre Ausgabe liegt außerhalb des Checkouts:

   ```bash
   set -eu
   cd "$ROOT"
   case "$EXPECTED_RID" in
     linux-x64) WRONG_RID=win-x64 ;;
     win-x64) WRONG_RID=linux-x64 ;;
     osx-x64) WRONG_RID=osx-arm64 ;;
     osx-arm64) WRONG_RID=osx-x64 ;;
     *) echo 'RID nicht unterstützt' >&2; exit 2 ;;
   esac
   CONTROL_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-rid-control.XXXXXX")"
   POS_DELIVERY="$CONTROL_ROOT/positive-delivery"
   POS_SPDX="$CONTROL_ROOT/positive.spdx.json"
   NEG_DELIVERY="$CONTROL_ROOT/negative-delivery"
   NEG_SPDX="$CONTROL_ROOT/negative.spdx.json"
   ARTIFACT_SBOM_TOOL_REV="$(git -C "$ROOT" log -1 --format=%H -- tools/create_linux_artifact_sbom.py)"
   CREATED_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
   COMMON_ARGS=(--publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH"
     --source-root "$ROOT" --attachments-dir "$ATTACHMENTS_DIR"
     --packages-root "$NUGET_PACKAGES"
     --artifact-sbom-tool-revision "$ARTIFACT_SBOM_TOOL_REV" --created "$CREATED_UTC")
   python3 -m tools.create_linux_artifact_sbom "${COMMON_ARGS[@]}" \
     --delivery-dir "$POS_DELIVERY" --rid "$EXPECTED_RID" --output "$POS_SPDX" \
     >"$CONTROL_ROOT/positive.log" 2>&1 || { cat "$CONTROL_ROOT/positive.log" >&2; exit 1; }
   grep -Eq '^Wrote SPDX-2\.3 file evidence for [1-9][0-9]* delivered files\.$' "$CONTROL_ROOT/positive.log"
   test -d "$POS_DELIVERY"
   test -s "$POS_SPDX"

   set +e
   python3 -m tools.create_linux_artifact_sbom "${COMMON_ARGS[@]}" \
     --delivery-dir "$NEG_DELIVERY" --rid "$WRONG_RID" --output "$NEG_SPDX" \
     >"$CONTROL_ROOT/negative.log" 2>&1
   NEG_EXIT=$?
   set -e
   test "$NEG_EXIT" -eq 1
   NEG_DIAG="$(cat "$CONTROL_ROOT/negative.log")"
   EXPECTED_DIAG="Artifact SPDX evidence failed: Inventory is not the expected framework-dependent $WRONG_RID publish"
   test "$NEG_DIAG" = "$EXPECTED_DIAG"
   test ! -e "$NEG_DELIVERY"
   test ! -e "$NEG_SPDX"
   printf 'correct RID %s: PASS; wrong RID %s: rejected before outputs with expected diagnosis\n' "$EXPECTED_RID" "$WRONG_RID"
   ```

   Windows: dieselbe Kontrolle direkt in PowerShell aus dem Repo-Root ausführen; `Root`, `PublishDir`, `InventoryPath`, `AttachmentsDir`, `NugetPackages` und `ExpectedRid` aus demselben Evidenzpaar setzen. Sie benötigt weder Git Bash noch WSL:

   ```powershell
   Set-Location $Root
   $WrongRid = switch ($ExpectedRid) {
     "linux-x64" { "win-x64"; break }
     "win-x64" { "linux-x64"; break }
     "osx-x64" { "osx-arm64"; break }
     "osx-arm64" { "osx-x64"; break }
     default { throw "RID nicht unterstützt" }
   }
   $ControlRoot = Join-Path ([IO.Path]::GetTempPath()) ("maiksb-rid-control-" + [guid]::NewGuid().ToString("N"))
   if (Test-Path -LiteralPath $ControlRoot) { throw "Temporärer Kontrollordner ist nicht neu; erneut erzeugen." }
   New-Item -ItemType Directory -Path $ControlRoot | Out-Null
   $PosDelivery = Join-Path $ControlRoot "positive-delivery"
   $PosSpdx = Join-Path $ControlRoot "positive.spdx.json"
   $NegDelivery = Join-Path $ControlRoot "negative-delivery"
   $NegSpdx = Join-Path $ControlRoot "negative.spdx.json"
   $ToolRevision = (git log -1 --format=%H -- tools/create_linux_artifact_sbom.py).Trim()
   $CreatedUtc = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
   $PythonCommand = Get-Command py.exe -ErrorAction SilentlyContinue
   $PythonPrefix = @("-3")
   if (-not $PythonCommand) {
     $PythonCommand = Get-Command python.exe -ErrorAction SilentlyContinue
     $PythonPrefix = @()
   }
   if (-not $PythonCommand) { throw "Python 3 fehlt; nichts installieren, Probe blockiert." }
   $Common = @("-m", "tools.create_linux_artifact_sbom",
     "--publish-dir", $PublishDir, "--inventory", $InventoryPath,
     "--source-root", $Root, "--attachments-dir", $AttachmentsDir,
     "--packages-root", $NugetPackages,
     "--artifact-sbom-tool-revision", $ToolRevision, "--created", $CreatedUtc)
   $PosArgs = @($PythonPrefix + $Common + @("--delivery-dir", $PosDelivery, "--rid", $ExpectedRid, "--output", $PosSpdx))
   $PosText = & $PythonCommand.Source @PosArgs 2>&1
   $PosExit = $LASTEXITCODE
   if ($PosExit -ne 0 -or (($PosText -join "`n") -notmatch '^Wrote SPDX-2\.3 file evidence for [1-9][0-9]* delivered files\.$')) { throw "Richtiger RID scheiterte: $($PosText -join ' ')" }
   if (-not (Test-Path -LiteralPath $PosDelivery -PathType Container) -or -not (Test-Path -LiteralPath $PosSpdx -PathType Leaf)) { throw "Positivlauf erzeugte nicht beide erwarteten Ausgaben." }
   $NegArgs = @($PythonPrefix + $Common + @("--delivery-dir", $NegDelivery, "--rid", $WrongRid, "--output", $NegSpdx))
   $NegText = & $PythonCommand.Source @NegArgs 2>&1
   $NegExit = $LASTEXITCODE
   $ExpectedDiagnostic = "Artifact SPDX evidence failed: Inventory is not the expected framework-dependent $WrongRid publish"
   if ($NegExit -ne 1 -or ($NegText -join "`n") -cne $ExpectedDiagnostic) { throw "Wrong-RID-Kontrolle hatte nicht die erwartete Diagnose: $($NegText -join ' ')" }
   if ((Test-Path -LiteralPath $NegDelivery) -or (Test-Path -LiteralPath $NegSpdx)) { throw "Wrong-RID-Kontrolle hinterließ Ausgaben." }
   Write-Output "correct RID $ExpectedRid: PASS; wrong RID $WrongRid: rejected before outputs with expected diagnosis"
   ```

   Damit ist die Diagnose kausal an die falsche RID-Auswahl gebunden: dieselben Eingaben erzeugen mit dem belegten RID tatsächlich das SPDX-JSON und Lieferverzeichnis, während nur der falsche RID die exakte Inventory-Diagnose ausgibt. Die falsche Probe startet kein anderes RID-Paket und ist kein Plattformtest.
6. ZIP-Identität (äußere Bytes) und Dateibeleg separat protokollieren. Den vorhandenen read-only Prüfer gegen das bereits extrahierte Lieferverzeichnis und das **exakte RID-/Inventar-/SPDX-Paar** aus [`issue-11-artifact-evidence-pairs.json`](evidence/issue-11-artifact-evidence-pairs.json) ausführen. Das Paar anhand des erwarteten RID wählen; nicht nach Dateinamen raten:

   ```sh
   python3 -m tools.verify_local_linux_artifact_zip \
     --archive "$ARCHIVE" --delivery-dir "$UNPACKED_DELIVERY_DIR" \
     --rid "$EXPECTED_RID" --inventory "$INVENTORY_PATH" --spdx "$SPDX_PATH"
   ```

   Die Manifestpaare sind die vier historischen, versionierten RID-Zuordnungen. Ein neu gebautes ZIP passt nur, wenn sein vollständiger Lieferdateisatz mit den gepaarten Inventar-/SPDX-Dateien übereinstimmt; bei Abweichung muss ein neues Paar ausdrücklich erzeugt und versioniert werden. Für die drei anderen Profile sind `--rid`, Inventar und SPDX ebenfalls erforderlich; falsche oder gekreuzte Paare werden abgewiesen. Das explizite Verfahren akzeptiert nur die unterstützte Inventarschema-Version. Ohne `--rid` und `--inventory` bleibt der bisherige Linux-Aufruf kompatibel, weist bekannte anderslautende Desktop-SPDX-Identitäten ab, belegt aber keine vollständige Inventar-/RID-Paarbindung. Der Prüfer vergleicht exakte Mitgliedspfade/-bytes und SPDX-SHA-1/SHA-256 und gibt die SHA-256 der äußeren ZIP-Bytes aus. Windows-Pfade werden konservativ auf Groß-/Kleinschreibungs- und Datei/Verzeichnispräfix-Kollisionen geprüft; macOS zusätzlich auf kanonisch äquivalente Unicode-Pfade. Das bildet weder NTFS noch APFS vollständig nach. Diese Prüfung und die vier synthetischen Profile sind keine native Windows-/macOS-Ausführung und kein historischer Build-, Lizenz- oder Herkunftsnachweis. Eine erfolgreiche Hashanzeige oder manuelle Dateiliste ersetzt die Datei-Bindung nicht. Details und Grenzen stehen in [`issue-11-four-rid-zip-binding.md`](issue-11-four-rid-zip-binding.md).
   Die gemessene äußere ZIP-Prüfsumme aus Schritt 3 unverändert protokollieren; sie ist kein Signatur- oder Lieferkettenattest. ZIP-Mitgliederlisten (`unzip -Z1`, `tar -tf` oder Dateibrowser) sind nur Listen, kein Bytevergleich. Ein falscher erwarteter RID muss mit dem vorhandenen RID-Validator abgewiesen werden; ein „falscher RID“-Lauf ist eine Negativkontrolle, keine alternative Laufzeitprobe.

## Startparameter und synthetischer Rundlauf

Vor dem Start `MaiksB.Studio.runtimeconfig.json`, `MaiksB.Studio.deps.json`, Inventar und SPDX-Dateiliste lesen. `runtimeconfig.json` benennt das Framework und dessen Version; mit dem zum Testgerät passenden `dotnet --info` beziehungsweise `dotnet --list-runtimes` abgleichen. Keine Desktop-Runtime aus dem Projektnamen ableiten. Der dokumentierte Build ist frameworkabhängig; bei fehlender passender Runtime wird abgebrochen und `BLOCKIERT` protokolliert, nicht nachinstalliert. Die CPU-/Prozessarchitektur des Geräts und des tatsächlich verwendeten .NET-Hosts muss zum RID passen. Den auf den Plattformen vorhandenen Host `dotnet` starten:

```sh
cd "$UNPACKED_DELIVERY_DIR"
dotnet MaiksB.Studio.dll
```

```powershell
Set-Location $UnpackedDeliveryDir
dotnet .\MaiksB.Studio.dll
```

Dieser Aufruf ist nur zulässig, wenn das Testpaket genau diesen Assemblypfad enthält und die Runtimekonfiguration diesen Host verlangt. Andernfalls `BLOCKIERT` markieren und erst nach Klärung des exakten gelieferten Startvertrags fortsetzen. Keine ausführbare Datei aus einem anderen RID ausprobieren.

Vor dem Start die Maschine, den tatsächlichen .NET-Host und die Desktop-Session mit Bordmitteln protokollieren. Diese Abfragen lesen nur Umgebungsdaten:

```sh
# Linux
uname -m
dotnet --info
printf 'session=%s display=%s wayland=%s\n' \
  "${XDG_SESSION_TYPE:-unset}" "${DISPLAY:-unset}" "${WAYLAND_DISPLAY:-unset}"

# macOS: uname -m ist nicht allein als physische Hardwarebestimmung zu verwenden.
uname -m
dotnet --info
```

```powershell
# Windows: tatsächliches OS und Architektur des gestarteten dotnet-Hosts festhalten.
Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, OSArchitecture
dotnet --info
```

Unter macOS getrennt erfassen: (a) die physische Hardware über Apple-Menü → „Über diesen Mac“ und das Feld „Chip“ bzw. „Prozessor“; (b) die tatsächlich verwendete `dotnet`-Architektur über deren `dotnet --info`; (c) den gestarteten `dotnet`-Prozess in der Aktivitätsanzeige, Spalte „Art/Kind“. `uname -m` allein ist kein Beleg der physischen Mac-Hardware. Apples [Rosetta-Erklärung](https://support.apple.com/en-us/102527) beschreibt Intel-Code auf Apple Silicon: Ein Intel/x64-dotnet-Prozess auf einem Mac mit Apple-Chip ist eine Rosetta-Probe, keine native Intel-Mac-Probe. Wenn Hardwarequelle, laufender Prozess oder Architektur nicht sicher getrennt beobachtet werden können, bleibt die Probe `BLOCKIERT`.

Für Linux/macOS die [`offline-explorer-fixture.sh`](fixtures/offline-explorer-fixture.sh) frisch ausführen. Windows benötigt weder Git Bash noch WSL; die folgende PowerShell erstellt dieselben synthetischen Dateien und zwei neue Workspace-Verzeichnisse ausschließlich unter dem Benutzer-Tempverzeichnis:

```powershell
$Lab = Join-Path ([IO.Path]::GetTempPath()) ("bstudio-abnahme-" + [guid]::NewGuid().ToString("N"))
if (Test-Path -LiteralPath $Lab) { throw "Temp-Fixture-Pfad ist nicht neu; erneut erzeugen." }
$Utf8NoBom = [System.Text.UTF8Encoding]::new($false)
foreach ($Relative in @("workspace-a", "workspace-b", "quelle\docs")) {
  [IO.Directory]::CreateDirectory((Join-Path $Lab $Relative)) | Out-Null
}
$Start = @'
# STARTFIXTURE

- **Fett** und `Inline-Code`

| Feld | Wert |
| --- | --- |
| Probe | Lokal |

[Ziel im Unterordner](docs/ziel.md)
[Ziel im Root](ziel.md)
[Nicht vorhanden](docs/fehlt.md)
[Außerhalb](../outside.md)
[Absolut](/outside.md)
[Extern](https://example.invalid/)
[Fragment](docs/ziel.md#zielunterordner)
'@
$Target = @'
# ZIELUNTERORDNER

[Start über Elternordner](../start.md)
'@
[IO.File]::WriteAllText((Join-Path $Lab "quelle\start.md"), $Start, $Utf8NoBom)
[IO.File]::WriteAllText((Join-Path $Lab "quelle\docs\ziel.md"), $Target, $Utf8NoBom)
[IO.File]::WriteAllText((Join-Path $Lab "quelle\ziel.md"), "# ZIELROOT`n", $Utf8NoBom)
[IO.File]::WriteAllText((Join-Path $Lab "quelle\notiz.txt"), "Nicht Markdown`n", $Utf8NoBom)
[IO.File]::WriteAllText((Join-Path $Lab "outside.md"), "# NICHTFREIGEGEBEN`n", $Utf8NoBom)
Write-Output "LAB=$Lab"
Write-Output "Workspace A: $(Join-Path $Lab 'workspace-a')"
Write-Output "Workspace B: $(Join-Path $Lab 'workspace-b')"
Write-Output "Quelle: $(Join-Path $Lab 'quelle')"
```

Vor dem GUI-Rundlauf ausdrücklich `workspace-a` als **frischen neuen Workspace** im nativen Dialog wählen und nur `quelle` freigeben, nicht `LAB` oder den Elternordner. Falls die Anwendung beim Start einen vorher gespeicherten Workspace automatisch öffnet, diesen für den Test nicht verwenden: zuerst den vorgesehenen Wechseldialog öffnen, den gerade erstellten `workspace-a` auswählen und anhand des leeren Zustands sicherstellen, dass er neu ist. Dateien und beide Workspace-Ordner bleiben bis zum Ende im temporären `LAB`; nichts in einen vorhandenen Workspace kopieren. Die vollständige Ablaufbeschreibung steht in [der manuellen Explorer-Abnahme](offline-explorer-manuelle-abnahme.md). Im laufenden nativen Fenster mindestens:

- synthetische erwartete Markdown-Dateien auswählen und die eindeutigen Fixture-Markierungen anzeigen;
- den relativen Link zum erwarteten Zieldokument im gleichen Quellenroot öffnen und über „Zurück“ zum Ausgangsdokument gehen;
- einen außerhalb liegenden oder nicht freigegebenen Link inert lassen; keinen Browser oder OS-Linkhandler starten;
- mit Tastatur bedienen, sichtbaren Fokus und Beschriftungen prüfen, Sprachwechsel DE → EN → DE ansehen;
- Quelle widerrufen, danach sicherstellen, dass alte Kandidaten nicht mehr zu öffnen sind; App schließen und sicherstellen, dass der Prozess endet.

Ein erfolgreicher Prozessstart ohne die sichtbaren Schritte ist kein GUI-Erfolg. Ein Avalonia-Headless-Test zählt nicht als Desktopprozess. Ein X11-/XWayland-Test zählt nicht als nativer Wayland-Test. Ein CI-Ergebnis oder Screenshot ersetzt die dokumentierte Laufzeit- und Architekturzuordnung nicht.

## RID-spezifische Abgrenzung

| RID | Native Abnahmebedingung | Separat dokumentieren / darf nicht verwechselt werden |
| --- | --- | --- |
| `linux-x64` | x86-64-Linux, passender x64-.NET-Host, tatsächlicher Desktopprozess mit sichtbarer GUI. `Program` verwendet `UsePlatformDetect`; der Lock enthält Avalonia 11.3.9/X11, aber kein `Avalonia.Wayland`. Die versionierte Linux-Dokumentation beschreibt den Standardpfad auf Wayland als XWayland. Für Desktop-X11 nennt sie unter anderem `libx11-6`, `libice6`, `libsm6` und `libfontconfig1`; das Skia-Asset ist gegen glibc 2.17 gebaut. Fehlende Voraussetzungen nur protokollieren. | Linux-Headless ist separat. Für X11 `DISPLAY`, Sessiontyp und gestarteten Prozess protokollieren. Ein nativer Wayland-Backendpfad ist in diesem Projekt nicht aktiviert; eine native Wayland-Abnahme ist daher `NICHT VERFÜGBAR`, kein bestandenes XWayland-Ergebnis. Keine GUI- oder Bibliotheksinstallation für diesen Test. |
| `win-x64` | Windows-x64-Gerät und x64-.NET-Host, tatsächlicher Prozess und Fenster. Kein Adminstart. | Die Linux-Cross-Publish-Evidenz ist kein Windows-Prozessbeleg. .NET-Runtime anhand Runtimeconfig und installierter Frameworkliste wählen. Betriebssystem-/Avalonia-Mindestversion gegen die gelockte .NET-10- und Avalonia-11.3.9-Dokumentation prüfen; die Testvorlage setzt keine pauschale Mindestversion fest. |
| `osx-x64` | **Intel-Mac-Hardware** (`x86_64`) und x64-.NET-Host; native Prozess-/GUI-Probe auf dieser Maschine. | Ein x64-Prozess auf Apple-Silicon-Mac unter Rosetta ist eine eigene Kompatibilitätsprobe, keine native Intel-Hardware-Abnahme. Hardwarearchitektur und App-/Hostarchitektur getrennt erfassen. |
| `osx-arm64` | Apple-Silicon-Hardware und arm64-.NET-Host; Prozess als arm64 beobachten; native GUI-Probe. | Ein Rosetta-x64-Prozess oder ein Intel-Testgerät erfüllt diese Abnahme nicht. ARM64-Cross-Publish auf Linux ist kein macOS-Prozessbeleg. |

Die versionsgebundene Avalonia-11-Dokumentation beschreibt für Linux X11 direkt und Wayland als Preview für diese Generation; die aktuelle Dokumentation zu Avalonia 12.1+ darf nicht rückwirkend auf 11.3.9 angewandt werden. Die [Microsoft-.NET-Installationsübersichten für Windows](https://learn.microsoft.com/en-us/dotnet/core/install/windows), [macOS](https://learn.microsoft.com/en-us/dotnet/core/install/macos) und [Linux](https://learn.microsoft.com/en-us/dotnet/core/install/linux) sind vor der Testplanung mit der tatsächlichen .NET-Runtime-Version abzugleichen. Sie beschreiben Runtime-Verfügbarkeit, nicht Kompatibilität dieser konkreten nativen Pakete. Die [Avalonia-11-Plattformübersicht](https://v11.docs.avaloniaui.net/docs/overview/supported-platforms/) und [Linux-Anleitung](https://v11.docs.avaloniaui.net/docs/platform-specific-guides/linux) sind die Versionsquelle für Desktopbackend und Plattformvoraussetzungen. Apples [Rosetta-Beschreibung](https://support.apple.com/en-us/102527) erklärt die Übersetzung von Intel-Apps auf Apple Silicon; sie ersetzt keine Intel-Hardwareprobe.

Die im Avalonia-11-Dokumentationsstand gelisteten Betriebssysteme/Distributionen können vom aktuellen .NET-10-Support abweichen. Für jede konkrete Maschine die Schnittmenge der jeweiligen passenden offiziellen Runtime- und UI-Framework-Anforderungen belegen. Diese Vorlage legt keine bisher nicht geprüften Mindestplattformen fest. Systembibliotheken aus `ldd` oder ähnlichen Werkzeugen abzulesen ist kein vollständiger nativer Abhängigkeits-, Lizenz- oder statischer Provenienznachweis.

## Protokoll je RID

Ein getrenntes Protokoll pro RID anlegen. Keine absoluten Nutzerpfade, Dokumentinhalte oder Kontodaten aufnehmen. Hashes und Commit-IDs sind keine Signatur- oder Lieferkettenatteste.

```text
ZIP-zu-SPDX-Datei-Bindung: BESTANDEN | NICHT ABGENOMMEN | NICHT VERFÜGBAR
Native Bedienprobe: NICHT BEGONNEN | BLOCKIERT | FEHLGESCHLAGEN | BESTANDEN (nur gebundenes Test-ZIP)
Datum / Prüfer:
RID:
Repo-Commit / App-Projektversion:
Inventarrevision / SPDX-Toolrevision / SPDX-Datei:
ZIP-Dateiname / unabhängig erwarteter SHA-256 / lokal gemessener SHA-256:
Memberliste geprüft / exakter RID-Validator / Ergebnis der falschen-RID-Negativkontrolle:
Entpackpfad frisch und leer / unveränderte Inventarverifikation:
runtimeconfig-Framework + Version / dazu passende installierte Runtime:
Hardwarequelle + Chip/Prozessor / Betriebssystem + Version:
dotnet --info Architektur/RID / laufender Prozessname+PID+Art / Avalonia-Backend bzw. Sessiontyp:
Fixture-ID (synthetisch, ohne absoluten Pfad) / Browse / Link / Zurück:
Widerruf / externe oder nicht freigegebene Ziele inert / Tastatur / DE→EN→DE:
Prozess beendet / temporäre Fixture entfernt:
Fehlerausgabe (ohne private Pfade) / offene Laufzeit- oder Lizenzprüfung:
Lizenz-/Notice-/Native-Provenienz: separater Release-Gate-Status, niemals aus diesem GUI-Test ableiten
```

`Native Bedienprobe: BESTANDEN` ist nur zulässig, wenn genau das zuvor per erwarteter SHA-256 und passendem RID-Evidenzsatz gebundene Test-ZIP ausgeführt wurde und Geräte-/Prozessidentität sowie sichtbare GUI dokumentiert sind. Ein Hashvergleich allein bindet keine Dateien im ZIP an SPDX. Wenn eine ZIP-zu-SPDX-Datei-Bindung fehlt, `NICHT ABGENOMMEN` eintragen und das Artefakt nicht als native Abnahme bewerten; eine trotzdem ausgeführte reine Explorationsbeobachtung darf nur als „beobachtet, nicht abgenommen“ notiert werden. Für ein RID ohne gültigen Dateibeleg, verifizierte Runtimekonfiguration, passende CPU-/Hostarchitektur oder sichtbare native GUI bleibt der Status ebenfalls `NICHT ABGENOMMEN`. Auch vier bestandene native Bedienproben schließen #11 nicht: konkrete Native-Komponenten-Provenienz, statische Komponenten, Lizenzanwendbarkeit und Pflichtbeilagen müssen separat für das tatsächlich vorgesehene Lieferartefakt nachgewiesen werden. Bis dahin keine Binärfreigabe.
