# Konsistenz der historischen Artefaktbelege für Issue #11

Die kompakte Zuordnung [`issue-11-artifact-evidence-pairs.json`](evidence/issue-11-artifact-evidence-pairs.json) bindet je Desktop-RID das historische Publish-Inventar an den zugehörigen SPDX-Dateinachweis. Der Test liest diese vorhandenen JSON-Dateien; er erzeugt oder verändert keine Belege.

`python3 -m unittest tools.test_artifact_evidence_pairs -v` prüft für alle vier Paare:

- Das RID in Inventar und SPDX-Dokument entspricht dem Eintrag in der Zuordnung.
- Die Inventar-Pfade und SHA-256-Werte sind in der Lieferdateimenge des SPDX-Belegs enthalten. Die Lieferdateimenge wird ausschließlich über `CONTAINS` vom Paket `SPDXRef-Artifact` bestimmt. Die außerhalb dieser Menge geführten Paketquellmitglieder werden dadurch nicht als gelieferte Dateien behandelt; die verbleibenden 14 enthaltenen Einträge sind die geprüften Beilagen.
- Jede `COPY_OF`-Beziehung zeigt von einer enthaltenen Lieferdatei zu einem separaten Paketquellmitglied, und beide SPDX-Dateieinträge haben denselben SHA-256.

Für Linux ist das richtige Inventar `issue-11-linux-x64-publish-inventory-b6062a5.json`. Das ältere generisch benannte `issue-11-linux-x64-publish-inventory.json` hat ebenfalls 51 Pfade und dieselbe RID, aber acht abweichende Projektdatei-Hashes. Ein Negativtest bindet es kontrolliert an denselben Linux-SPDX-Beleg und verlangt die Ablehnung. Ein weiterer Test ersetzt synthetisch den Linux-SPDX-Partner durch Windows-SPDX und prüft die RID-Ablehnung.

Am Stand `a7f6f358006a2067979e35d59633779aaa9658ed` bestanden die gezielten drei Tests und die gesamte Werkzeugtestsuite mit 122/122. Geprüft wurden 51 Linux- bzw. 52 Windows/macOS-Publishdateien sowie 39 bzw. 40 `COPY_OF`-Beziehungen je Nachweis. Es gab keinen neuen .NET-Publish.

Dieser Test ist ein kleiner Konsistenzcheck der versionierten Zuordnungen und der genannten SPDX-Beziehungen, kein allgemeiner Validator der SPDX-Spezifikation. Er belegt weder Vollständigkeit der Herkunft noch Lizenzen, native Ausführung oder Releasefähigkeit; Issue #11 bleibt davon unabhängig ein offenes Release-Gate.
