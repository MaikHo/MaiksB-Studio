# Native Abnahmevorlage für Issue #11

Diese Vorlage ergänzt die vorhandenen Publish-, Dateiinventar- und SPDX-Nachweise um eine **noch auszuführende** native Desktop-Abnahme. Ein erfolgreiches Restore, Build, Cross-Publish, SPDX-/ZIP-Prüfung oder Avalonia-Headless-Test ist kein nativer Prozess- oder GUI-Test. Es gibt hier keine Freigabe; Issue [#11](https://github.com/MaikHo/MaiksB-Studio/issues/11) bleibt offen.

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
3. Vor dem Entpacken ZIP-Prüfsumme und Mitgliederliste aufnehmen. Nur in ein neu erzeugtes leeres Verzeichnis im Benutzer-Tempbereich entpacken; nicht in App-/Systemverzeichnisse und nicht über ein bestehendes Verzeichnis. Keine `sudo`-/Administratorrechte, keine Installation, keine Registrierung und keine Änderungen an System-, Runtime-, Firewall-, Gatekeeper- oder Desktopkonfiguration.

   Vorher nur die Dateinamen des synthetischen ZIP anzeigen; das ist keine Integritätsprüfung:

   ```sh
   unzip -Z1 "$ARCHIVE"
   ```

   ```powershell
   tar.exe -tf $Archive
   ```

   Frisches, leeres Ziel erzeugen und nur das synthetische Test-ZIP dort entpacken:

   ```sh
   # Linux
   UNPACK_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-native.XXXXXX")"
   unzip -q "$ARCHIVE" -d "$UNPACK_ROOT"

   # macOS
   UNPACK_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/maiksb-native.XXXXXX")"
   ditto -x -k "$ARCHIVE" "$UNPACK_ROOT"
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
5. Die falsche-RID-Negativkontrolle auf derselben synthetischen Fixture über den vorhandenen SPDX-CLI ausführen. `WRONG_RID` muss einer der drei anderen unterstützten RIDs sein; `NEG_DELIVERY` und `NEG_SPDX` müssen neue, getrennte Pfade sein. Die erwartete Zurückweisung darf weder Lieferkopie noch JSON-Ausgabe erzeugen:

   ```sh
   set -eu
   ARTIFACT_SBOM_TOOL_REV="$(git -C "$ROOT" log -1 --format=%H -- tools/create_linux_artifact_sbom.py)"
   if python3 -m tools.create_linux_artifact_sbom \
     --publish-dir "$PUBLISH_DIR" --inventory "$INVENTORY_PATH" \
     --source-root "$ROOT" --attachments-dir "$ATTACHMENTS_DIR" \
     --delivery-dir "$NEG_DELIVERY" --packages-root "$NUGET_PACKAGES" \
     --artifact-sbom-tool-revision "$ARTIFACT_SBOM_TOOL_REV" \
     --rid "$WRONG_RID" --created "$(date -u +%Y-%m-%dT%H:%M:%SZ)" \
     --output "$NEG_SPDX"; then
     echo "FEHLER: falscher RID wurde angenommen" >&2
     exit 1
   fi
   test ! -e "$NEG_DELIVERY"
   test ! -e "$NEG_SPDX"
   ```

   Damit wird nur die RID-Bindung der vorhandenen synthetischen/dateibezogenen Evidenz geprüft. Das ist keine Ausführung des falschen Pakets und kein Plattformtest. Den richtigen RID anschließend unverändert beibehalten.
6. ZIP-Identität (äußere Bytes) und Dateibeleg separat protokollieren. Für `linux-x64` zusätzlich den bestehenden Prüfer gegen das bereits extrahierte Lieferverzeichnis und passende SPDX-Datei ausführen:

   ```sh
   python3 -m tools.verify_local_linux_artifact_zip \
     --archive "$ARCHIVE" --delivery-dir "$UNPACKED_DELIVERY_DIR" \
     --spdx "$SPDX_PATH"
   ```

   Der Prüfer vergleicht exakte Mitgliedspfade/-bytes und SPDX-SHA-1/SHA-256 und gibt die SHA-256 der äußeren ZIP-Bytes aus. Er ist dokumentiert und getestet **nur für das Linux-x64-SPDX-Lieferverzeichnis**. Nicht als Windows- oder macOS-ZIP-Prüfer ausgeben. Für die anderen drei Profile existiert am Vorlagenstand kein entsprechender versionsgebundener ZIP-zu-SPDX-Verifikator. Dort gilt ein fehlender solcher Beleg als `NICHT ABGENOMMEN`; eine erfolgreiche Hashanzeige oder manuelle Dateiliste ersetzt ihn nicht. Keine neue ZIP-Prüfsoftware im Rahmen dieser Checkliste voraussetzen.
7. Hashwerte mit den plattformüblichen Bordmitteln ablesen, ohne daraus Herkunft abzuleiten:

   ```sh
   sha256sum "$ARCHIVE"                 # Linux
   shasum -a 256 "$ARCHIVE"             # macOS
   ```

   ```powershell
   (Get-FileHash -Algorithm SHA256 -LiteralPath $Archive).Hash.ToLowerInvariant()
   ```

   Diese Befehle lesen nur die äußeren Archivbytes. Die zuvor erwartete Prüfsumme muss unabhängig feststehen. ZIP-Mitgliederlisten (`unzip -Z1`, `tar -tf` oder Dateibrowser) sind nur Listen, kein Bytevergleich. Ein falscher erwarteter RID muss mit dem vorhandenen RID-Validator abgewiesen werden; ein „falscher RID“-Lauf ist eine Negativkontrolle, keine alternative Laufzeitprobe.

## Startparameter und synthetischer Rundlauf

Vor dem Start `MaiksB.Studio.runtimeconfig.json`, `MaiksB.Studio.deps.json`, Inventar und SPDX-Dateiliste lesen. `runtimeconfig.json` benennt das Framework und dessen Version; mit dem zum Testgerät passenden `dotnet --info` beziehungsweise `dotnet --list-runtimes` abgleichen. Keine Desktop-Runtime aus dem Projektnamen ableiten. Der dokumentierte Build ist frameworkabhängig; bei fehlender passender Runtime wird abgebrochen und `BLOCKIERT` protokolliert, nicht nachinstalliert. Die CPU-/Prozessarchitektur des Geräts und des tatsächlich verwendeten .NET-Hosts muss zum RID passen. Den auf den Plattformen vorhandenen Host `dotnet` starten:

```text
dotnet MaiksB.Studio.dll
```

Dieser Aufruf ist nur zulässig, wenn das Testpaket genau diesen Assemblypfad enthält und die Runtimekonfiguration diesen Host verlangt. Andernfalls `BLOCKIERT` markieren und erst nach Klärung des exakten gelieferten Startvertrags fortsetzen. Keine ausführbare Datei aus einem anderen RID ausprobieren.

Vor dem Start die Maschine, den tatsächlichen .NET-Host und die Desktop-Session mit Bordmitteln protokollieren. Diese Abfragen lesen nur Umgebungsdaten:

```sh
# Linux
uname -m
dotnet --info
printf 'session=%s display=%s wayland=%s\n' \
  "${XDG_SESSION_TYPE:-unset}" "${DISPLAY:-unset}" "${WAYLAND_DISPLAY:-unset}"

# macOS: hw.machine ist die Hardwarearchitektur; dotnet --info zeigt die Hostarchitektur/RID.
uname -m
sysctl -n hw.machine
dotnet --info
```

```powershell
# Windows: tatsächliches OS und Architektur des gestarteten dotnet-Hosts festhalten.
Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, OSArchitecture
dotnet --info
```

Unter macOS darf ein Apple-Silicon-Gerät mit einem x64-.NET-Host nicht als Intel-Mac-Probe protokolliert werden: `hw.machine` und `dotnet --info` müssen beide zur jeweiligen Probe passen. Wenn Architektur oder tatsächlicher Avalonia-Backend nicht sicher ermittelt werden können, bleibt diese Teilprobe `BLOCKIERT`.

Für jede Plattform eine frische temporäre synthetische Fixture nach [`offline-explorer-fixture.sh`](fixtures/offline-explorer-fixture.sh) erzeugen; nur den explizit vorgesehenen Unterordner `quelle` importieren. Die komplette Ablaufbeschreibung steht in [der manuellen Explorer-Abnahme](offline-explorer-manuelle-abnahme.md). Im laufenden nativen Fenster mindestens:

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
Status: NICHT BEGONNEN | BLOCKIERT | FEHLGESCHLAGEN | BESTANDEN (nur diese Einzelprobe)
Datum / Prüfer:
RID:
Repo-Commit / App-Projektversion:
Inventarrevision / SPDX-Toolrevision / SPDX-Datei:
ZIP-Dateiname / unabhängig erwarteter SHA-256 / lokal gemessener SHA-256:
Memberliste geprüft / exakter RID-Validator / Ergebnis der falschen-RID-Negativkontrolle:
Entpackpfad frisch und leer / unveränderte Inventarverifikation:
runtimeconfig-Framework + Version / dazu passende installierte Runtime:
Hardwarearchitektur / Betriebssystem + Version / .NET-Hostarchitektur:
Prozessarchitektur / GUI sichtbar / Desktopbackend bzw. Sessiontyp:
Fixture-ID (synthetisch, ohne absoluten Pfad) / Browse / Link / Zurück:
Widerruf / externe oder nicht freigegebene Ziele inert / Tastatur / DE→EN→DE:
Prozess beendet / temporäre Fixture entfernt:
Fehlerausgabe (ohne private Pfade) / offene Laufzeit- oder Lizenzprüfung:
Lizenz-/Notice-/Native-Provenienz: separater Release-Gate-Status, niemals aus diesem GUI-Test ableiten
```

`BESTANDEN` gilt nur für die einzelne beobachtete native Bedienprobe und die dazugehörige Geräte-/Prozessidentität. Für ein RID ohne gültigen Dateibeleg, verifizierte Runtimekonfiguration, passende CPU-/Hostarchitektur oder sichtbare native GUI bleibt der Status `NICHT ABGENOMMEN`. Auch vier bestandene native Bedienproben schließen #11 nicht: konkrete Native-Komponenten-Provenienz, statische Komponenten, Lizenzanwendbarkeit und Pflichtbeilagen müssen separat für das tatsächlich vorgesehene Lieferartefakt nachgewiesen werden. Bis dahin keine Binärfreigabe.
