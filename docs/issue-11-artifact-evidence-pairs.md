# Konsistenz der historischen Artefaktbelege für Issue #11

Die kompakte Zuordnung [`issue-11-artifact-evidence-pairs.json`](evidence/issue-11-artifact-evidence-pairs.json) bindet je Desktop-RID das historische Publish-Inventar an den zugehörigen SPDX-Dateinachweis. Der Test liest diese vorhandenen JSON-Dateien; er erzeugt oder verändert keine Belege.

`python3 -m unittest tools.test_artifact_evidence_pairs -v` prüft für alle vier Paare:

- Das RID in Inventar und SPDX-Dokument entspricht dem Eintrag in der Zuordnung.
- Die Inventar-Pfade und SHA-256-Werte sind in der Lieferdateimenge des SPDX-Belegs enthalten. Die Lieferdateimenge wird ausschließlich über `CONTAINS` vom Paket `SPDXRef-Artifact` bestimmt. Die außerhalb dieser Menge geführten Paketquellmitglieder werden dadurch nicht als gelieferte Dateien behandelt; die verbleibenden 14 enthaltenen Einträge sind die geprüften Beilagen.
- Für jedes Paketasset wird der erwartete Eintrag aus `origin.matches` (Paket-ID, Version, Archivmitglied, Zielpfad und SHA-256) mit dem tatsächlichen `COPY_OF`-Pfad und dem besitzenden Paket aus dessen `CONTAINS`-Bezug abgeglichen. Jede `COPY_OF`-Beziehung zeigt von einer enthaltenen Lieferdatei zu einem separat enthaltenen Paketquellmitglied; beide SPDX-Dateieinträge und der Inventar-Hash müssen übereinstimmen.
- Die 14 zusätzlichen enthaltenen Dateien werden hier nur als Mengen-Konsistenz gezählt. Ihre Herkunft/Beilagenprüfung ist nicht Gegenstand dieses Tests.

Der read-only ZIP-Prüfer bindet seine neue explizite RID-Nutzung zusätzlich an genau die hier zugeordneten Inventar-/SPDX-Dateipfade und prüft Inventar-Target und -Hashes gegen die SPDX-Liefermenge. Der bestehende Drei-Argumente-Linux-Aufruf bleibt für Kompatibilität erhalten. Synthetische ZIP-Positiv- und Negativfälle für alle vier Profile sind in `tools.test_create_linux_artifact_sbom` dokumentiert und behaupten keine neuen historischen ZIP- oder Publishläufe.

Für Linux ist das richtige Inventar `issue-11-linux-x64-publish-inventory-b6062a5.json`. Das ältere generisch benannte `issue-11-linux-x64-publish-inventory.json` hat ebenfalls 51 Pfade und dieselbe RID, aber acht abweichende Projektdatei-Hashes. Ein Negativtest bindet es kontrolliert an denselben Linux-SPDX-Beleg und verlangt die Ablehnung. Ein weiterer Test ersetzt synthetisch den Linux-SPDX-Partner durch Windows-SPDX und prüft die RID-Ablehnung.

Eine synthetische Linux-Negativprobe ändert separat Archivmitglied und Paketbesitzer, lässt aber Dateihashes sowie die Anzahl von 39 `COPY_OF`-Beziehungen unverändert; beide Änderungen werden durch den Herkunftsabgleich abgewiesen. Am ursprünglichen Stand `a7f6f358006a2067979e35d59633779aaa9658ed` bestanden die gezielten drei Tests und die gesamte Werkzeugtestsuite mit 122/122. Für den korrigierten Stand sind die neuen Ergebnisse dem PR zu entnehmen. Geprüft werden 51 Linux- bzw. 52 Windows/macOS-Publishdateien sowie 39 bzw. 40 `COPY_OF`-Beziehungen je Nachweis. Es gab keinen neuen .NET-Publish.

Dieser Test ist ein kleiner Konsistenzcheck der versionierten Zuordnungen und der genannten SPDX-Beziehungen, kein allgemeiner Validator der SPDX-Spezifikation. Er belegt weder Vollständigkeit der Herkunft noch Lizenzen, native Ausführung oder Releasefähigkeit; Issue #11 bleibt davon unabhängig ein offenes Release-Gate.
