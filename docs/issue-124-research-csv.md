# Research Lab: CSV-Messwertansicht

`ResearchExperimentCsv.Export` ist eine reine Core-Projektion in Text. Sie öffnet keine Dateien, greift nicht auf Quellen zu und verändert weder das Modell noch JSON- oder Markdown-Export.

## Tabellenvertrag

- Der Header und die Spaltenreihenfolge sind fest: `experiment_index`, `kind`, `question`, `setup`, `software_version`, `data_version`, `reproduction_steps`, `source_references`, `measure_name`, `measure_value`, `measure_unit`.
- Es gibt eine Zeile pro Messgröße. Experimente folgen der Eingabereihenfolge; Messgrößen folgen ihrer Reihenfolge im Experiment. Der 1-basierte `experiment_index` hält Zuordnung auch bei sonst identischen Experimenten stabil. Metadaten, Reproduktionsschritte und Quellenreferenzen werden pro Messgrößenzeile wiederholt.
- Schritte und Quellenreferenzen werden innerhalb ihrer Zelle mit LF verbunden. Kommas, Anführungszeichen und Zeilenumbrüche in Zellen werden durch doppelte Anführungszeichen umschlossen; enthaltene Anführungszeichen werden verdoppelt. Zeilen enden einheitlich mit CRLF.
- Messwerte bleiben eingegebener Text und werden nicht anhand der aktuellen Kultur konvertiert. Optionale Einheiten erscheinen als leere Zelle. Zahlen sollten invariant (Punkt als Dezimaltrennzeichen) eingegeben werden, wenn sie in Tabellenprogrammen als Zahlen weiterverarbeitet werden sollen.

## Abgrenzung zu JSON

CSV ist eine flache Messwertansicht, kein Round-trip-Format. Es enthält keine `schemaVersion`; Schritt- und Quellenlisten werden zu einer Zeilenzelle verbunden und damit nicht als typisierte, getrennte JSON-Arrays repräsentiert. Die Wiederholung der Experimentmetadaten pro Messgröße dient dem Filtern und Sortieren in Tabellenprogrammen. JSON bleibt die strukturierte Projektion mit eigenen Arrays und Schema-Version.

## Exportvertrag: JSON v1 und ausdrücklich gewähltes JSON v2

Die Rohbeobachtungen bleiben optionale, manuell erfasste Klartextnotizen im bestehenden Experiment. Der bisherige JSON-v1-Export bleibt Standard für JSON und behält seine bisherige Struktur und Ausgabe-Bytes. Eine zusätzliche Formatwahl „JSON mit Rohbeobachtungen (v2)“ / “JSON with raw observations (v2)” erzeugt `schemaVersion: 2`; jedes Experiment erhält nach `measures` ein `rawObservations`-Feld als JSON-String. Auch ein leerer gespeicherter Wert wird ausdrücklich als `"rawObservations": ""` ausgegeben. Reihenfolge von Experimenten, Feldern und Sammlungen folgt der vorhandenen Projektion; Text einschließlich Unicode, führender/abschließender Leerzeichen und CR/LF-Mischung bleibt im String unverändert. Es gibt keine automatische Beifügung zu v1 und keinen Import- oder Round-trip-Vertrag.

Die Vorschau liest beim ausdrücklichen Vorbereiten den bestätigten gespeicherten Stand des aktuell ausgewählten Experiments. Kopieren ist ein separater ausdrücklicher Schritt und bleibt an Aktivierung, Workspace, Experiment, Format und Exportgeneration gebunden. Entwürfe im Rohtexteditor werden nicht ausgegeben; Format- und Auswahlwechsel sowie erneutes Öffnen verwerfen eine alte Vorschau. Die Funktion öffnet keine Dateien, ruft kein Netzwerk oder Modell auf und verändert weder Persistenz noch Backup.

Markdown und CSV bleiben unverändert und enthalten keinen Rohtext. CSV bleibt eine flache Messwertansicht; Markdown bleibt die bestehende lesbare Einzelversuchsprojektion. Dieser Exportvertrag erfüllt nur einen kleinen Teil von #124 und beansprucht keinen vollständigen Issue-Abschluss.

Freie Textfelder, die nach optionalem führendem Whitespace mit `=`, `+`, `-` oder `@` beginnen, erhalten zur Abwehr geläufiger Tabellenformeln ein führendes Apostroph. Vollständig als invariant parsebare Dezimalwerte bleiben unverändert, damit negative und positive Messzahlen ihre Schreibweise behalten. Das ist eine defensive Maßnahme, keine Garantie für alle Tabellenprogramme oder Importwege. CSV sollte aus nicht vertrauenswürdigen Quellen nicht als ausführbarer oder sicherer Inhalt behandelt werden.
