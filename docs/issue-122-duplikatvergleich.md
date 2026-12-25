# #122 – Textduplikate im Quellen-Explorer prüfen

Dieser schmale Produktschnitt benutzt den vorhandenen Core-Use-Case `FindIdenticalSourceTextCandidates` im bestehenden Quellen-Explorer. Er umfasst **genau zwei ausdrücklich gewählte, unterschiedliche Dokumente derselben aktuell sichtbaren Quelle**. Er ist keine vollständige Duplikat- oder Ähnlichkeitssuche.

## Bedienung

1. Einen Workspace öffnen und eine freigegebene Quelle auswählen.
2. Im Markdown-Explorer unter der Dokumentauswahl „Textduplikate prüfen“ aufklappen.
3. Zwei unterschiedliche relative Pfade aus der aktuellen begrenzten Liste wählen und „Text vergleichen“ auslösen. Die Auswahl allein liest keinen Inhalt.
4. Bei identischem gelesenem Text erscheinen die beiden relativen Pfade und die gemeinsame Textrevision (SHA-256). Der Hinweis bezeichnet dies als Duplikatkandidat zum Zeitpunkt des Vergleichs. Unterschiedlicher Text, Revision während der Prüfung geändert, fehlende Berechtigung und Abbruch bleiben getrennt. Es wird nichts gelöscht, zusammengeführt, überschrieben, umbenannt oder an ein Modell gesendet.

## Technische Grenzen

- `SourceBrowserView` bindet native Avalonia-Controls, `SourceBrowserViewModel` hält die zwei gewählten Kandidaten und den sprachneutralen Vergleichszustand. Nur die bereits präsentierten Kandidateninstanzen sind auswählbar; keine Eingabe freier Pfade.
- `WorkspaceOperationLifecycle` koordiniert die vorhandene Workspace-/Source-Epoch und Cancellation. Eine Auswahländerung invalidiert die Vergleichsgeneration und cancelt laufende Arbeit; neue Quelle, Workspacewechsel, Listenneuladen, Widerruf und Deaktivierung leeren die Auswahl und den Befund. Ein verspäteter Abschluss darf keinen Befund eines alten Scopes anzeigen.
- Der vorhandene Core-Use-Case liest die ausgewählten Dokumente in zwei getrennten Phasen durch den autorisierten Browser mit erneutem begrenztem Verzeichnisinventar und Grant-/Revisionsprüfung. Er liefert nur Identitäten/Revisionshashes, keinen Text. Der abschließende Grant-Readback muss die jeweilige Source-ID eindeutig enthalten; auch ein widersprüchlicher zusätzlicher Eintrag lehnt das Ergebnis ab. Die SQLite-Rolle hat selbst eine eindeutige ID, die Gegenprobe verwendet einen fehlerhaften synthetischen Reader.
- Kein neuer Datenport, kein Schema, keine KI, keine Verbindung nach außen. Der Ergebnistext zeigt relative Pfade, keine absoluten Wurzeln, Rohfehler oder Dokumenttexte. Dieser Momentbeleg gewährt keine Öffnungs-/Änderungsrechte. Keine atomare Garantie über mehrere Dateilesungen oder gegenüber späteren Änderungen, keine globale Suchabdeckung und kein Nachweis identischer Originalbytes, Formatierung oder fachlicher Gleichbedeutung.
- Der frühere private Stand `21475c52` enthielt noch keine Graphdarstellung. Der unverändert wiederhergestellte Produktschnitt ist jetzt konfliktfrei auf den Graph-Draft #256 (`1a4266ea`) angewandt; beide bleiben bis zur tatsächlichen Integration Kandidaten. Noch offen: Aktualitäts-/Duplikatkandidaten über mehrere Quellen, Wissenslücken-/Widerspruchskandidaten, native Bedienabnahme und Integrationsentscheidung. Der bestehende #250-Draft und dessen Scope bleiben unberührt.

## Erneute Prüfung zusammen mit dem Graph-Draft (25.12.2026)

Der private Checkpoint `B-Studio-122-Textduplikatvergleich-Checkpoint.zip` wurde anhand seines ursprünglichen SHA-256 `cf87ed139415d76f54bc5af46354c4db9f9c6b00c0609f3f931592f6f692b569` zurückgelesen; der enthaltene Patch stimmt mit `9463a3dde8ec7a2f83be33c93a582e5e7ac411b1f0680665dd1786025c7362a3` überein. Alle acht Pfade auf den Graph-Head `1a4266ead575cd26e1abf379a2f4d9fc95c2751d` konfliktfrei angewandt. Die neue Doku korrigiert nur die historische Graphstatus-Aussage. Locked Restore 7 Projekte, Release-Build 0 Fehler und nur die bekannte AVLN3001; 12/12 gezielte Core-, 30/30 gezielte Desktop-/Headless-Tests, vollständige Regression 759/759 Desktop/Integration + 294/294 Core/Architektur = 1053/1053. Unabhängiger Quellenreview des acht-Dateien-Deltas am Tree `a6593989857b01d9758ee4ecf70988504994eda2` positiv; ausschließlich der oben bereits korrigierte historische Doku-Satz beanstandet. Prüfer führte keine eigenen Tests aus. Keine Native-, Realmodell- oder Release-Abnahme.
