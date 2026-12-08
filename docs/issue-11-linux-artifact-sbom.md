# Begrenzter Linux-x64-Dateinachweis für Issue #11

Dieser Nachweis bezieht sich auf genau einen lokal frisch erzeugten, frameworkabhängigen `linux-x64`-Publish und auf den separat geprüften Beilagensatz. Er ergänzt das rohe Publish-Inventar um eine SPDX-2.3-Dateiliste für die zusammengestellte lokale Liefermenge. Er ist weder eine Veröffentlichung noch eine Lizenzfreigabe oder ein vollständiges Inventar aller statischen Bestandteile nativer Pakete.

Das Format folgt der [SPDX 2.3.1 File Information Specification](https://spdx.github.io/spdx-spec/v2.3.1/file-information/): pro Datei ist SHA1 erforderlich; SHA256 wird ergänzend für den Bytevergleich geführt. Beziehungen folgen der [SPDX Relationship Syntax](https://spdx.github.io/spdx-spec/v2.3.1/relationships-between-spdx-elements/).

## Vertrag und Grenzen

`tools/create_linux_artifact_sbom.py` verwendet die vorhandenen Prüfer aus `publish_inventory.py` und `publish_attachments.py`. Es verlangt das exakte .NET-10-`linux-x64`-Frameworkziel, `framework-dependent` und die vorhandene Projektidentität; prüft das rohe Publish gegen sein Inventar, die erforderlichen Beilagen gegen den Checkout und verlangt disjunkte Publish-/Beilagenpfade. Vor einer Änderung prüft es das JSON-Ziel: Der Zielpfad muss neu sein, sein Elternverzeichnis bereits existieren und der Pfad muss außerhalb von Publish, Inventar, Checkout, Beilagen, NuGet-Paketcache und Lieferbaum liegen. Der Lieferbaum muss ebenfalls ein neuer Pfad mit bestehendem Elternverzeichnis außerhalb aller Eingaben sein. Alle Paketarchive/-mitglieder, Content-Hash-Verknüpfungen und Memberbytes werden geprüft und das SPDX-Dokument wird im Speicher vervollständigt, bevor der Lieferbaum kopiert wird. Danach wird die tatsächliche Dateimenge des Lieferbaums mit den validierten Eingabebytes verglichen und erst anschließend das JSON geschrieben. Bei gewöhnlichen Schreib-/Lesefehlern wird eine durch diesen Lauf angelegte Ausgabe bestmöglich entfernt. Das ist keine Crash-, TOCTOU- oder konkurrierende-Dateisystem-Garantie.

Jede tatsächlich zusammengestellte Lieferdatei erhält einen SPDX-`File`-Eintrag mit genau einem SHA1 und zusätzlich SHA256. Einträge des Lieferpakets werden mit `CONTAINS` verbunden. Projekt-/Hostdateien bleiben als solche aus dem vorhandenen Inventar klassifiziert; eine Paketzugehörigkeit wird für sie nicht behauptet.

Für ausgewählte NuGet-Runtimeassets werden die bereits vom Publish-Inventar gebundenen Paketidentität, Version, Archivmitglied und SDK-geprüften NuGet-Content-Hash übernommen. Das vollständige `.nupkg` wird gegen die im Inventar gebundenen Roharchiv-SHA256-/SHA512-Werte geprüft. Das ausgewählte Archivmitglied wird gelesen und bytegenau mit der gelieferten Datei verglichen. Dieses Mitglied bekommt einen getrennten SPDX-Dateieintrag unter dem NuGet-Paket und die gelieferte Datei eine `COPY_OF`-Beziehung. Das Archivmitglied gehört nicht zur Liefermenge. Der NuGet-Content-Hash ist nicht der Roharchivhash und keiner von beiden ist ein Dateihash des extrahierten Members. Der Paketdatensatz beansprucht keine vollständige Analyse des `.nupkg`-Inhalts.

Die SPDX-Lizenzfelder lauten `NOASSERTION`. Die bekannte Beilagenliste belegt lediglich Vorhandensein und Bytes, keine konkrete Lizenzanwendbarkeit. Untersuchte NuGet-Mitglieder belegen nicht sämtliche statischen nativen Bestandteile oder deren vollständige Herkunft/Lizenzpflichten. Native Provenienz, Lizenzbewertung und Releasebereitschaft bleiben offen; Issue #11 wird dadurch nicht abgeschlossen.

## Reproduzieren

Die versionierte Inventar- und SPDX-Datei in `docs/evidence/` zeichnet den tatsächlich lokal geprüften Lauf auf. Es wurden keine Binärdateien oder Actions-Artefakte veröffentlicht. Für einen neuen Lauf muss zuerst ein frischer vertrauenswürdiger Checkout auf den gewünschten Commit erzeugt und ein neuer Release-Publish erstellt werden. `create` inventarisiert den frisch erzeugten Publish und dessen direkte `.deps.json`; es attestiert keine übernommenen fremden Artefakte.

Vor jedem .NET-Prozess ist der Avalonia-Telemetrie-Opt-out zu setzen. Die folgenden Namen für temporäre Pfade sind Beispiele; sie werden nicht in der Evidenz gespeichert:

```sh
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export PATH="/path/to/dotnet-10.0.404:$PATH"
export NUGET_PACKAGES="/path/to/nuget-cache"
dotnet restore MaiksB-Studio.sln --locked-mode --disable-parallel -p:NuGetAudit=true
dotnet publish src/MaiksB.Studio/MaiksB.Studio.csproj \
  --configuration Release --framework net10.0 --runtime linux-x64 \
  --self-contained false --no-restore -m:1 -p:UseAppHost=false \
  -p:ContinuousIntegrationBuild=true -o /tmp/maiksb-linux-publish
```

Der Repository-Lock-/Auditvertrag bleibt maßgeblich. Danach wird das rohe Inventar über den vorhandenen CLI-Einstieg erstellt (SDK-Version und Quell-/Toolrevisionen müssen den tatsächlichen Lauf nennen):

```sh
python3 -m tools.publish_inventory create \
  --publish-dir /tmp/maiksb-linux-publish \
  --deps /tmp/maiksb-linux-publish/MaiksB.Studio.deps.json \
  --lock src/MaiksB.Studio/packages.lock.json \
  --lock src/MaiksB.Studio.Core/packages.lock.json \
  --lock src/MaiksB.Studio.Infrastructure/packages.lock.json \
  --packages-root "$NUGET_PACKAGES" \
  --source-revision <source-commit> --inventory-tool-revision <publish_inventory-commit> \
  --dotnet-sdk-version 10.0.404 --output /tmp/publish-inventory.json
```

Stelle die Dateien aus `REQUIRED_ATTACHMENTS` in `publish_attachments.py` mit exakten relativen Pfaden in ein eigenes lokales Verzeichnis und prüfe sie separat mit `tools/publish_attachments.py`. Erzeuge dann die lokale Lieferkopie und den Beleg:

```sh
python3 -m tools.create_linux_artifact_sbom \
  --publish-dir /tmp/maiksb-linux-publish \
  --inventory /tmp/publish-inventory.json \
  --source-root /path/to/fresh-checkout \
  --attachments-dir /tmp/maiksb-attachments \
  --delivery-dir /tmp/maiksb-linux-delivery \
  --packages-root "$NUGET_PACKAGES" \
  --artifact-sbom-tool-revision <commit> \
  --created <UTC-ISO-8601> --output /tmp/artifact.spdx.json
```

Die versionierte Evidenz lautet `docs/evidence/issue-11-linux-x64-publish-inventory-b6062a5.json` und `docs/evidence/issue-11-linux-x64-artifact.spdx.json`. Der frische Lauf am Quell-/SPDX-Werkzeugstand `b6062a539c4ebaf68f087b9365bee7970982ff1c` nutzte .NET SDK `10.0.404`, `AVALONIA_TELEMETRY_OPTOUT=1`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`, locked Restore mit NuGet-Audit und seriellen Release-Publish. Das Inventar nennt die tatsächliche `publish_inventory.py`-Revision `784834784c814beee7fb35a0795ba773a59de4c6`. `publish_inventory create` erfasste 51 Publish-Dateien, darunter 39 paketgemappte Assets; `verify` und der 14-Datei-Beilagenprüfer bestanden. Der SPDX-Beleg enthält 65 Lieferdateien (51 Publish-Ausgaben plus 14 Beilagen), 39 getrennte Quellmitglieder, 28 NuGet-Paketdatensätze plus das Lieferpaket und 104 Datei-Datensätze insgesamt. Alle 65 Lieferdateien stimmen exakt mit der lokal assemblierten Lieferkopie überein. Die JSON-Dateien wurden auf absolute Arbeitsplatz-, temporäre und Home-Pfade geprüft und enthalten keine solchen Pfade.

Beim ursprünglichen Werkzeugstand scheiterte ein paralleler Wiederholungslauf vor der Evidenzerstellung mit `CS0006`, weil die Infrastruktur-Referenzassembly im Main-Projektbuild fehlte. Für den korrigierten Head `b6062a5` wurde erneut ein frischer serieller Restore-/Publish-Lauf ausgeführt; genau dieser erzeugte die jetzt versionierte Evidenz. `verify` gegen ein vorhandenes Inventar oder ein SPDX-Dokument ersetzt keinen frischen Publish.

## Tatsächlich geprüfte Negativfälle

Die synthetischen Tests laufen über den bestehenden CI-Einstieg `python3 -m unittest tools/test_create_sbom.py`. Sie prüfen fehlende, zusätzliche und byteveränderte Publishdateien, eine abweichende Paketdatei unter demselben Archivpfad bei aktualisierten Roharchivprüfsummen, zusätzliche Beilagen sowie eine Kollision des Publishpfads mit einer Pflichtbeilage. CLI-Positivkontrolle prüft ein separates Ausgabeziel und exakt dieselbe Dateimenge im Lieferbaum. CLI-Negativkontrollen verwerfen JSON-Ziele innerhalb von Publish, NuGet-Paketcache und Lieferbaum sowie ein bereits vorhandenes JSON-Ziel vor dem ersten Seiteneffekt; eine vorab byteveränderte Paketdatei mit gleichem Memberpfad wird ebenfalls vor Lieferkopie und JSON-Ausgabe abgelehnt. Die abweichende Paketdatei wird vor der Dokumenterzeugung angelegt; damit würde ein unbedingtes `COPY_OF` fälschlich entstehen, während der neue Pfad die falsche Zuordnung ablehnt. Der kombinierte lokale Python-Lauf am korrigierten Werkzeugstand bestand mit 47/47 Tests (`tools/test_create_sbom.py`, `tools/test_publish_inventory.py`, `tools/test_publish_attachments.py`); die gezielte CLI-Datei bestand mit 13/13. Dies sind synthetische Werkzeugtests, kein Angriffstest, keine atomare Dateisystem-/TOCTOU-Garantie und kein plattformübergreifender Publish-Test.

Der datierte Lauf, die genaue Quell-/Werkzeugrevision, die tatsächlich gezählten Lieferdateien und die Prüfsummen stehen in den benachbarten versionierten Evidenzdateien. CI prüft die Python-Regressionen; die frische lokale .NET-Publish-Evidenz ist kein CI-Artefakt.
