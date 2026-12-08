# Lokale ZIP-zu-SPDX-Dateibindung für vier Desktop-RIDs

Der bestehende read-only ZIP-Prüfer unterstützt mit expliziter Auswahl die vier bereits versionierten Desktop-Profile `linux-x64`, `win-x64`, `osx-arm64` und `osx-x64`. Maßgeblich ist ausschließlich das passende Paar aus [`issue-11-artifact-evidence-pairs.json`](evidence/issue-11-artifact-evidence-pairs.json). Diese vier Einträge sind historische Pfadzuordnungen, keine automatisch aktualisierten Ergebnisse eines neuen Builds. Ein neues ZIP kann mit einem vorhandenen Paar nur geprüft werden, wenn Lieferdateipfade und -bytes zum Inventar und zur SPDX-Liefermenge dieses Paars passen. Bei abweichender neuer Liefermenge muss ein eigenes Evidenzpaar bewusst erzeugt und versioniert werden, bevor es dieser Prüfung als Paar dient. Der Prüfer nimmt weder eine RID aus dem ZIP-Namen an, noch leitet er Paket-Herkunft aus ZIP-Metadaten ab.

## Aufruf

Aus dem Repository-Root für ein bereits entpacktes, lokales Test-ZIP und das dazugehörige Lieferverzeichnis:

```sh
python3 -m tools.verify_local_linux_artifact_zip \
  --archive "$ARCHIVE" \
  --delivery-dir "$UNPACKED_DELIVERY_DIR" \
  --rid "$EXPECTED_RID" \
  --inventory "$INVENTORY_PATH" \
  --spdx "$SPDX_PATH"
```

`EXPECTED_RID` muss exakt einer der vier unterstützten Werte sein. `INVENTORY_PATH` und `SPDX_PATH` müssen genau die beiden versionierten Pfade sein, die dem RID im Paarmanifest zugeordnet sind. Der Prüfer kontrolliert zusätzlich die Inventarschema-Version 2, Inventar-RID, .NET 10.0 Runtime-Target, frameworkabhängigen Modus, Projektpfad, SPDX-Dokumentnamen und die SHA-256-Werte der Inventardateien gegen die durch `SPDXRef-Artifact CONTAINS` ausgewiesene SPDX-Liefermenge. Die vollständigen historischen Paarbeziehungen einschließlich Paketmitgliedszuordnung prüft weiterhin `python3 -m unittest tools.test_artifact_evidence_pairs -v`.

Der frühere Aufruf ohne `--rid` und `--inventory` bleibt für Linux kompatibel und führt den bisherigen Dateipfad-/Bytevergleich fort. Ein erkennbarer SPDX-Dokumentname für ein anderes bekanntes Desktop-RID wird in diesem Modus abgewiesen. Ohne Inventar und explizite RID-Auswahl ist dies trotzdem **keine vollständige RID-/Evidenzbindung**; neue Verwendung soll alle drei Belege explizit angeben.

## Prüfumfang

Das Werkzeug liest die äußeren ZIP-Bytes, gibt deren SHA-256 aus, öffnet das Archiv ohne Entpacken und vergleicht die eindeutigen kanonischen Originalmitgliedpfade mit dem Lieferverzeichnis und der SPDX-Liefermenge. Jedes Mitglied muss bytegleich mit der Lieferdatei sein. Die Datei-SHA-1- und SHA-256-Werte müssen dem SPDX-Eintrag entsprechen. Separat gelistete Quellmitglieder sind nicht in `SPDXRef-Artifact CONTAINS`; zusätzliche solche ZIP-Einträge werden daher abgewiesen.

Windows (`win-x64`) lehnt konservativ Pfadkollisionen ohne Beachtung der Groß-/Kleinschreibung sowie Datei/Verzeichnispräfix-Kollisionen ab. Beide macOS-RIDs wenden zusätzlich die vorhandene NFD-Normalisierung für kanonisch äquivalente Unicode-Pfade an. Dies sind begrenzte Zielpfadmodelle; sie behaupten weder vollständige NTFS-/APFS-Semantik noch die Gleichheit jeder Geräte- oder Volume-Konfiguration. Linux behält seine bisherige exakte, case-sensitive Pfadregel. ZIP-Datei-/Verzeichnissemantik wird nicht durch Extraktion geprüft.

Die synthetische Regression erstellt für alle vier RIDs passende kleine Inventar-/SPDX-Evidenzpaare und lokale ZIPs. Sie deckt gekreuzten RID-/Inventar-/SPDX-Beleg, intern inkonsistente RID-Angaben, fehlende, byteveränderte, exakt doppelte und für Windows/macOS kollidierende Namen ab. Die weiterhin vorhandenen Linux-Prüfungen für zusätzliche, umbenannte, normalisierte und getrennte NuGet-Quellmitglieder bleiben aktiv.

Prüfbefehle am aktuellen Quellstand:

```sh
python3 -m unittest tools.test_create_linux_artifact_sbom tools.test_artifact_evidence_pairs -v
python3 -m unittest discover -s tools -p 'test_*.py'
```

Gezielte ZIP-/RID- und Paarprüfungen bestanden mit 53/53 Tests; die gesamte Python-Werkzeugsuite mit 144/144. CLI-Proben führen den echten Modulaufruf aus: das falsche SPDX-Paar und eine bekannte Windows-SPDX-Identität im alten Drei-Argumente-Linuxmodus werden abgewiesen; der gültige alte Linux-Aufruf besteht. Der explizite Modus akzeptiert die unterstützte Inventarschema-Version als Positivkontrolle und lehnt isoliert `schemaVersion: 999` ab. Alle vier neuen RID-Positivfälle verwenden synthetische Fixtures.

## Grenzen

Dies ist eine lokale Testdatei-Bindung, keine Artefakt-Signatur, Build-Provenienz, neue Herkunftsaussage, Lizenzfreigabe oder Veröffentlichung. Sie führt die Anwendung nicht aus und belegt weder native Prozessarchitektur noch GUI-Verhalten. Die vier neuen Positivkontrollen verwenden ausschließlich synthetische Bytes; es wurde kein Windows- oder macOS-Programm nativ gestartet. Das äußere ZIP-SHA-256 ist ein Messwert über die konkreten Archivbytes, nicht ein wiederverwendbarer SPDX-Dateihash. Es gibt keine Extraktion, Signatur-, Metadaten-, Kompressions-, Berechtigungs- oder vollständige plattformspezifische Dateisystemvalidierung. Issue #11 bleibt als Release-Gate offen.
