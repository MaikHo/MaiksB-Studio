# Issue #11: synthetischer SPDX-Dateinachweis

Dieser kleine Testnachweis prüft, wie ein späteres Artefakt-SBOM die tatsächlich vorliegenden Ausgabedateien getrennt vom vorhandenen NuGet-Quellgraphen darstellen könnte. Er ist kein Release-Werkzeug und erzeugt keine SBOM für einen echten Build.

## Bestehende Verträge

`tools/create-sbom.py` bildet aus Lockfiles, `project.assets.json` und NuGet-Metadaten den aufgelösten Paket- und Projektgraphen. `artifacts/maiksb-studio.spdx.json` enthält daher Pakete, deren Versionen, deklarierte Lizenzangaben und Abhängigkeitskanten; es enthält keine `File`-Einträge für einen bestimmten Publish. Es darf nicht als SBOM eines ausgelieferten Verzeichnisses bezeichnet werden. Insbesondere ist ein Lockfile-/NuGet-Content-Hash kein SHA-256 der einzelnen Publish-Datei und nicht der vollständige Hash des komprimierten `.nupkg`-Archivs.

`tools/publish_inventory.py` beschreibt die rohe Publish-Ausgabe. Es speichert SHA-256 der wirklichen Datei-Bytes, wählt Paketdateien aus dem exakten RID-`.deps.json` aus und prüft diese durch Bytevergleich mit dem bezeichneten Eintrag im gelockten `.nupkg`. Die gesonderten Projekt- und Hostdateien werden als erwartete Ausgaben inventarisiert; das Werkzeug behauptet für sie keine Paketherkunft. `tools/publish_attachments.py` prüft separat eine feste Beilagenliste und ihre Bytes gegen den Checkout. Diese beiden Verträge bilden nicht automatisch ein gemeinsames Paketverzeichnis oder SPDX-Dokument.

## SPDX-2.3-Modell im Fixture

Die offizielle [SPDX-2.3-Dateispezifikation](https://spdx.github.io/spdx-spec/v2.3.1/file-information/) erlaubt `SHA256` als Datei-Checksumme und beschreibt den Dateipfad relativ zum Paket bzw. Verzeichnis. Die offizielle URL `/v2.3/` leitet auf den veröffentlichten Patchstand 2.3.1 weiter. Tabelle 39 verlangt genau eine `SHA1`-Prüfsumme je `File`; `SHA256` ist zusätzlich zulässig. Das Fixture prüft deshalb beide Prüfsummen für jedes Datei-Element. SHA1 ist hier Formatkonformität, kein alleiniger Integritätsnachweis: der starke SHA-256 und der exakte Bytevergleich dienen dem synthetischen Kopienachweis. Die [Paket-Spezifikation](https://spdx.github.io/spdx-spec/v2.3.1/package-information/) erlaubt, ein Verzeichnis als Paket zu beschreiben. Die [Beziehungs-Spezifikation](https://spdx.github.io/spdx-spec/v2.3.1/relationships-between-SPDX-elements/) definiert `DESCRIBES`, `CONTAINS` und `COPY_OF`; `COPY_OF` bedeutet eine exakte Kopie.

`tools/test_artifact_sbom_fixture.py` erstellt zur Laufzeit ausschließlich synthetische Bytes und ein kleines In-Memory-ZIP im temporären Python-Prozess. Es modelliert ein zusammengefasstes Ausgabeverzeichnis als SPDX-Paket, listet die Publish- und Beilagendatei-Bytes als getrennte `File`-Elemente mit SHA-1 und SHA-256 und beschreibt die enthaltenen Dateien. Eine synthetische `.dll` wird einem Paketarchivmitglied nur dann über `COPY_OF` zugeordnet, wenn die vom Anfang an übergebenen Ausgabe-Bytes exakt mit dem Archivmitglied übereinstimmen; bei bereits abweichenden Bytes wird die normale Dateierfassung samt Hashes beibehalten, aber die Beziehung ausgelassen. Die Negativkontrolle würde bei bedingungslosem Erzeugen der Beziehung fehlschlagen.

Die `deps.json`, `runtimeconfig.json` und `LICENSE` sind im Beispiel eigene Datei-Elemente im Ausgabepaket und erhalten keine erfundene NuGet-Zuordnung. In einem künftigen echten Nachweis müsste die Beilagenliste zunächst separat nach ihrem bestehenden Vertrag geprüft und dann mit dem rohen Publish-Dateisatz zusammengeführt werden. Pfadkollisionen wären dabei ausdrücklich zu behandeln. Der Test zeigt ein SPDX-Datenmodell, aber keinen vollständigen SPDX-Validator, keinen Build- oder Origin-Attest und keine Freigabe.

Reproduzieren:

```sh
python3 -m unittest tools.test_artifact_sbom_fixture -v
```

Der Test nutzt nur die Python-Standardbibliothek, schreibt keine Paket- oder Release-Datei und lädt keine Artefakte hoch. Die Fixture-Namespace-Domain `example.invalid` und sämtliche Namen/Bytes sind synthetisch.

## Offene Grenzen

Dies belegt keine tatsächlichen Projekt-/Host-Dateien eines Builds, keine Vollständigkeit eines realen Publish-Verzeichnisses, keine Signatur oder Provenienz, keine Gesamtheit statischer Bestandteile und keine Anwendbarkeit von Lizenzen. Die reale Zuordnung eines Paketassets bleibt an den bisherigen Locked-Restore-, `.deps.json`- und Archivbytevergleich-Vertrag gebunden. Für Projekt-/Hostdateien müsste Herkunft separat und nachvollziehbar belegt werden; Dateihash allein behauptet sie nicht. Unbekannte statische/native Bestandteile und Lizenzpflichten bleiben offen. Das bestehende `DEPENDENCIES.md`, der Quellgraph, die Publish-Inventare und Beilagenprüfung wurden nicht geändert; #11 und sein Release-Gate bleiben offen.
