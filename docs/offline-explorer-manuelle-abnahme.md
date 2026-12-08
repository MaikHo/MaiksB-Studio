# Native Kurzabnahme: Offline-Explorer (#63) und relative Links (#24)

Zuerst auf einem nativen macOS-Desktop, danach Linux. **Kein Release-Test:** Der Ablauf prüft die Bedienung am echten Fenster. Issue [#26](https://github.com/MaikHo/MaiksB-Studio/issues/26) ist mit der v1-Nutzungsgrenze abgeschlossen: Es sollen nur selbst kontrollierte lokale Quellen ohne gleichzeitige Schreibmöglichkeit durch andere nicht vertrauenswürdige Personen oder Prozesse verwendet werden. Die Anwendung erkennt oder verhindert solche Schreibzugriffe nicht automatisch und bietet keine Isolation gegen bösartige lokale Konkurrenz; diese technische Grenze ist in [ADR 0026](adr/0026-quelldateien-vertrauensgrenze.md) dokumentiert. Diese Checkliste prüft sie nicht technisch. [Release-Gate #11](https://github.com/MaikHo/MaiksB-Studio/issues/11), IDE-Previewer und Windows sind ebenfalls nicht abgedeckt. Keine echten Wissensbestände oder Zugangsdaten verwenden.

Für eine davon getrennte native Probe eines unveröffentlichten Lieferartefakts je RID siehe die [Abnahmevorlage zu Issue #11](issue-11-native-acceptance-template.md). Sie ersetzt diese Bediencheckliste nicht und erteilt keine Releasefreigabe.

## Starten

Native .NET-10-SDK-Installation passend zur Plattform. Für Vergleichbarkeit idealerweise SDK 10.0.404. In Bash oder Zsh:

```sh
git clone https://github.com/MaikHo/MaiksB-Studio.git MaiksB-Studio-abnahme
cd MaiksB-Studio-abnahme
git switch --detach 82bd2170c2e76e366e05e60a063af936ba10b80a
git rev-parse HEAD
dotnet --version
dotnet restore MaiksB.Studio.sln --locked-mode
dotnet build MaiksB.Studio.sln --configuration Release --no-restore
dotnet run --project src/MaiksB.Studio --configuration Release --no-build --no-restore
```

Für einen Neustart nur den `dotnet run`-Befehl wiederholen. Der Paketrestore kann Internet benötigen, der eigentliche Explorer-Test nicht. Die Version ist der geprüfte Stand mit Bericht v1.0; der Produktcode entspricht `271a47d…`.

Die [Fixture-Datei](fixtures/offline-explorer-fixture.sh) als `offline-explorer-fixture.sh` speichern und in einem zweiten Terminal `bash offline-explorer-fixture.sh` ausführen. Die Ausgabe nennt drei getrennte Pfade und `LAB`. Nur `quelle` freigeben, **nicht** das gemeinsame Elternverzeichnis. Für jede Plattform die Fixture neu erzeugen. Das Skript löscht nichts.

## Sechs Häkchen

- [ ] **Persistenz:** Im frischen Workspace A über „Markdown-Ordner auswählen“ ausschließlich `quelle` importieren. App komplett schließen. Neu starten und A wieder öffnen. Die freigegebene Quelle ist ohne Neuimport vorhanden. Quelle wählen und im Tab „Markdown“ ggf. „Dokumente anzeigen“ anklicken.
- [ ] **Auswahl und sichtbarer Inhalt:** `start.md`, `docs/ziel.md` und `ziel.md` werden angeboten. `notiz.txt` und `outside.md` erscheinen nicht. Erst `start.md` auswählen und bewusst „Dokument öffnen“ auslösen. Vorschau zeigt `STARTFIXTURE`, Fett/Code und Tabelle lesbar.
- [ ] **Tastatur, relative Navigation und Zurück:** Mit Tab zum Link „Ziel im Unterordner“; Fokus erkennbar, mit Enter öffnen. Erwartet `ZIELUNTERORDNER`, nicht `ZIELROOT`. „Zurück“ mit Tastatur bringt `STARTFIXTURE` zurück. Optional über den Link im Unterordner zu `../start.md` innerhalb derselben Quelle navigieren.
- [ ] **Pfadgrenzen und fehlendes Ziel:** Externe, absolute, außerhalb liegende, unbekannte und Fragment-Ziele bleiben inert; kein Browser oder OS-Handler startet. Optional nach Anzeige von `start.md` im zweiten Terminal das vorhandene Unterordnerziel umbenennen. Wenn der Link noch interaktiv ist, muss er fehlend/nicht verfügbar melden; wenn die Anzeige bereits aktualisiert wurde, darf er inert sein. Nie `ZIELROOT` als Ersatz oder dauerhaft „wird geöffnet …“.
- [ ] **Widerruf und Workspace-Trennung:** Quelle in A widerrufen. Kein Weiteröffnen alter Kandidaten, nach Neustart fehlt die Freigabe weiterhin. In separat geöffnetem Workspace B ohne Freigabe erscheinen keine Dokumente aus A.
- [ ] **Sprache, Bedienung und Schließen:** DE → EN → DE. Status und Bedienbeschriftung folgen der Sprache, Fokus bleibt erkennbar. Liste und Dokument sind auch bei vergrößerter Darstellung lesbar. App schließen und neu starten; kein Hänger.

Optionaler Umbenennungstest: `LAB` auf den von der Fixture ausgegebenen Pfad setzen. Danach

```sh
mv "$LAB/quelle/docs/ziel.md" "$LAB/quelle/docs/ziel.md.test-ausgeblendet"
# Nach der Prüfung zurückbenennen:
mv "$LAB/quelle/docs/ziel.md.test-ausgeblendet" "$LAB/quelle/docs/ziel.md"
```

**Rückmeldung:** `Plattform/Architektur · SDK · Commit · 6/6 oder Nummer des Fehlers · beobachtetes Verhalten`. Wenn ein Status nur kurz sichtbar ist, die genaue Aktion davor nennen. Keine privaten Pfade oder Dokumente teilen.
