# Research Lab: CSV-Messwertansicht

`ResearchExperimentCsv.Export` ist eine reine Core-Projektion in Text. Sie öffnet keine Dateien, greift nicht auf Quellen zu und verändert weder das Modell noch JSON- oder Markdown-Export.

## Tabellenvertrag

- Der Header und die Spaltenreihenfolge sind fest: `experiment_index`, `kind`, `question`, `setup`, `software_version`, `data_version`, `reproduction_steps`, `source_references`, `measure_name`, `measure_value`, `measure_unit`.
- Es gibt eine Zeile pro Messgröße. Experimente folgen der Eingabereihenfolge; Messgrößen folgen ihrer Reihenfolge im Experiment. Der 1-basierte `experiment_index` hält Zuordnung auch bei sonst identischen Experimenten stabil. Metadaten, Reproduktionsschritte und Quellenreferenzen werden pro Messgrößenzeile wiederholt.
- Schritte und Quellenreferenzen werden innerhalb ihrer Zelle mit LF verbunden. Kommas, Anführungszeichen und Zeilenumbrüche in Zellen werden durch doppelte Anführungszeichen umschlossen; enthaltene Anführungszeichen werden verdoppelt. Zeilen enden einheitlich mit CRLF.
- Messwerte bleiben eingegebener Text und werden nicht anhand der aktuellen Kultur konvertiert. Optionale Einheiten erscheinen als leere Zelle. Zahlen sollten invariant (Punkt als Dezimaltrennzeichen) eingegeben werden, wenn sie in Tabellenprogrammen als Zahlen weiterverarbeitet werden sollen.

## Abgrenzung zu JSON

CSV ist eine flache Messwertansicht, kein Round-trip-Format. Es enthält keine `schemaVersion`; Schritt- und Quellenlisten werden zu einer Zeilenzelle verbunden und damit nicht als typisierte, getrennte JSON-Arrays repräsentiert. Die Wiederholung der Experimentmetadaten pro Messgröße dient dem Filtern und Sortieren in Tabellenprogrammen. JSON bleibt die strukturierte Projektion mit eigenen Arrays und Schema-Version.

## Offene Teilanforderung: manuelle Rohbeobachtungen

Das Research-Panel speichert optionale, manuell erfasste Rohbeobachtungen inzwischen getrennt von Messgrößen. Diese Klartextnotizen bleiben im Workspace-Datensatz; die hier beschriebenen Markdown-, JSON- und CSV-Verträge geben sie weiterhin nicht aus. Eine spätere Exportänderung braucht einen eigenen expliziten Vertragsschnitt mit Tests für alle drei Formate und Versions-/Kompatibilitätsentscheidung. Bis dahin darf die Oberfläche keinen Export der Rohbeobachtungen suggerieren.

Freie Textfelder, die nach optionalem führendem Whitespace mit `=`, `+`, `-` oder `@` beginnen, erhalten zur Abwehr geläufiger Tabellenformeln ein führendes Apostroph. Vollständig als invariant parsebare Dezimalwerte bleiben unverändert, damit negative und positive Messzahlen ihre Schreibweise behalten. Das ist eine defensive Maßnahme, keine Garantie für alle Tabellenprogramme oder Importwege. CSV sollte aus nicht vertrauenswürdigen Quellen nicht als ausführbarer oder sicherer Inhalt behandelt werden.
