# Native UI-Prüfung für Issue #113

Diese Checkliste ergänzt die bestehende [Offline-Explorer-Abnahme](offline-explorer-manuelle-abnahme.md). Picker-Abbruch, Quellenvertrauen, Import, Widerruf und Workspace-Trennung bleiben dort beschrieben. Die beiden Dokumente ersetzen weder die CI-Headless-Prüfung noch das Release-Gate [#11](https://github.com/MaikHo/MaiksB-Studio/issues/11).

## Status

- **Headless:** Die versionierten Tests prüfen die gebundene Auswahl und den ausdrücklichen Öffnen-Befehl für sitzungsinterne zuletzt geöffnete Workspaces sowie System/Hell/Dunkel, DE/EN, Automation-Namen und Tastaturfokus am Avalonia-Fenster. Der Einrichtungsdialog verwendet dieselben Öffnen-/Import-Commands und den gemeinsamen Operations-Lifecycle; Headless prüft Picker-Abbruch in beiden Schritten, den unveränderten Ist-Zustand vor Erfolg, die erhaltene Öffnung nach Importabbruch und den Erhalt eines ausdrücklich hinzugefügten Grants beim Schließen. Ein widerrufener Grant bleibt nach erneutem Öffnen widerrufen.
- **Native GUI / HiDPI / Screenreader:** Nicht in dieser Cloud-Umgebung ausgeführt. Die Punkte unten sind noch offene manuelle Abnahmen; sie sind keine Produktfreigabe.
- **Persönliche Daten:** Für die Probe ausschließlich frische, synthetische Workspaces verwenden. Keine privaten Pfade oder Quellen in Rückmeldungen kopieren.

## Manuelle Abnahme

1. App auf einer unterstützten nativen Desktopplattform mit frischen synthetischen Workspaces starten. Einen Workspace ausdrücklich öffnen und danach einen zweiten ausdrücklich öffnen. In „Zuletzt in dieser Sitzung“ den ersten nur auswählen: der aktive Workspace muss unverändert bleiben. Erst „Auswahl öffnen“ darf wechseln. Auswahl darf keine Quelle importieren und keine Freigabe hinzufügen oder widerrufen. Nach App-Neustart wird keine dauerhafte MRU-Liste zugesagt.
2. Den Erscheinungsbild-Selector mit Tab erreichen. Fokus muss sichtbar bleiben; Screenreader bzw. Accessibility-Inspektor muss den Namen „Erscheinungsbild“ und die Auswahl System/Hell/Dunkel ansagen. Jede Auswahl muss auf das Fenster angewandt werden. „System“ muss wieder der Plattform-/Avalonia-Vorgabe folgen.
3. DE → EN → DE wechseln. MRU-Aktionen, Theme-Auswahl und zugängliche Namen müssen in der sichtbaren Sprache folgen, ohne den aktuellen Workspace zu wechseln.
   Den gleichen Wechsel im geöffneten Einrichtungsdialog durchführen; Schrittüberschriften, Vertrauenshinweis und Aktionen müssen mitwechseln, während die Auswahl und der aktuelle Workspace unverändert bleiben.
4. Auf einer HiDPI-Anzeige sowie bei 200-%-Skalierung prüfen, dass Workspace-Auswahl, Theme-Auswahl, Fokusindikator und Status nicht abgeschnitten sind und mit Tastatur erreichbar bleiben.
5. „Einrichtung“ öffnen, in Schritt 1 den Workspace-Picker abbrechen und den bestehenden Workspace prüfen. Danach einen Workspace ausdrücklich auswählen; die Einrichtung muss zu Schritt 2 wechseln und den Vertrauenshinweis vor „Quelle hinzufügen“ zeigen. Quellpicker abbrechen und anschließend die Einrichtung schließen: der bereits geöffnete Workspace bleibt geöffnet, eine abgebrochene Quelle bleibt ohne Freigabe. Eine synthetische Quelle ausdrücklich hinzufügen, dann „Fertig“ wählen; Workspace und erfolgreich hinzugefügte Quelle bleiben bestehen. Auswahl allein darf weder öffnen noch freigeben. Anschließend die bestehenden Widerruf- und Workspace-Isolation-Schritte der [Explorer-Checkliste](offline-explorer-manuelle-abnahme.md) ausführen.

Protokolliere Plattform, Architektur, Skalierung, Commit und jedes tatsächliche Ergebnis. Nicht ausgeführte native Punkte bleiben offen; eine erfolgreiche Bedienprobe ist keine Release-, Sicherheits- oder Lizenzfreigabe.
