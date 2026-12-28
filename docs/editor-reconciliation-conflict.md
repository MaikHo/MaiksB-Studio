# Geöffneter Markdown-Entwurf: externer Abgleich (#263, erster Teilschnitt)

Die vorhandene Watcher-/Reconcile-Kette bleibt der einzige Hintergrundpfad zur abgeleiteten SQLite-Suche. Der Editorbuffer wird weder in den Index übernommen noch durch dessen Inhalt aktualisiert. Der Editor fragt den bereits aktiven Quell-Reconciler einmal nach dem expliziten Öffnen nach einem Catch-up, ohne Dateipfad aus einem Event oder zusätzlichen Watcher. Die Notification trägt die vor dem Scan erfasste Hint-Generation und das Ergebnis desselben Use Cases; ein bereits laufender älterer Scan gilt nicht als Beleg für den neu geöffneten Entwurf.

Nur ein bestätigter vollständiger, exakt an Workspace, Source-Grant samt Generation und Root gebundener Indexlauf kann den beobachteten Textstand des geöffneten Dokuments als geändert, fehlend oder uneindeutig melden. Vor der UI-Veröffentlichung werden Entwurf, Eigentümer, Source-Epoch, aktiver Resource-Owner und Reconciler erneut geprüft. Bei Entzug, Wechsel oder Release wird der Beobachter abgemeldet; verspätete Meldungen werden verworfen. Der UI-Dispatcher erhält ausschließlich abgeleitete Statusdaten, keinen Dokumentinhalt. Fehler bleiben sichtbar, der nächste vorhandene Watcher-Hinweis bzw. periodische Catch-up kann erneut abgleichen; kein neuer Index, keine zweite Modell- oder MCP-Freigabe.

Der Konflikthinweis bleibt auch bei einer später gleichen Textrevision erhalten, bis der Entwurf ausdrücklich geschlossen und neu geöffnet wird. Der autoritative ungespeicherte Buffer, seine Dirty-Markierung und Undo/Redo bleiben unverändert. Die direkte Originalspeicherung bleibt entsprechend Maiks Entscheidung gesperrt. Eine separate ausdrücklich gewählte Kopie bleibt nur nach ihren bestehenden Schutzprüfungen möglich. Ein Textstand aus dem Suchscan ist kein Beweis exklusiven Dateizugriffs oder der nativen Dateiidentität; eine nicht bestätigte Indexierung wird nicht als aktueller Index dargestellt.

### Expliziter Originalzustandscheck (#261)

Die bestehende Reconciliation prüft die Textrevision. Ein externer Austausch der physischen Datei durch eine Datei mit identischem Text kann dieselbe Suchrevision liefern. Über **Originalzustand prüfen** kann der Benutzer deshalb die beim Edit-Open aufgenommenen Bytes und die verfügbare native Dateiidentität mit dem aktuellen Original vergleichen. Der Check verwendet den vorhandenen lesenden `PrepareMarkdownSave`-Use-Case mit dem ursprünglich geöffneten Inhalt (nicht dem ungespeicherten Entwurf), den aktuellen Grant, die Workspace-/Quellenbindung und den normalen Operation-Lifecycle. Er erstellt und publiziert keine Datei und vergibt keine Schreibberechtigung. Auch eine erfolgreiche Beobachtung ist keine Exklusivitäts- oder Aktualitätsgarantie. Bei Konflikt bleibt der vorhandene Dirty-Entwurf erhalten, die bisherige Konfliktwarnung und Impact-Invalidierung greifen, der Indexstatus bleibt unabhängig. Die Originalspeicherung bleibt gesperrt.

Synthetische Headless-Gegenprobe: ursprünglich geöffnete Datei, Dirty-Entwurf, expliziter Check, danach externer Austausch mit identischem Text und neuer nativer Dateiidentität; erneuter Check meldet den Konflikt. Das Original, die Editorbytes und der Dirty-State werden nicht verändert. Die native Beobachtung umfasst Linux x64, macOS x64/ARM64 und lokale feste NTFS-Volumes unter Windows ([Windows-Grenze](editor-save-preflight.md#windows-native-identitätsbeobachtung-für-den-lesenden-entwurf-261)). Auf Plattformen ohne native Identitätsbeobachtung bleibt die Prüfung auf die Byte-Revision begrenzt; der Test verwendet dort eine Byteänderung. Native Bedienprüfung durch den Eigentümer bleibt separat.

Der Teilschnitt betrifft den geöffneten Entwurf und die tatsächliche Hintergrund-FTS-Reconciliation, nicht sämtliche #263-Akzeptanzkriterien. Insbesondere bleiben produktive bestätigte Save-/Create-/Move-/Delete-Operationen, die vollständige projektweite Status-/Indexdarstellung und End-to-End-Abnahmen für sämtliche abgeleiteten Projektionen offen. Keine native Bedien- oder Release-Abnahme.

Im Quellenmanager wird zusätzlich beim ausgewählten Source-Grant der letzte beobachtete Hintergrundabgleich angezeigt. Ein unbekannter, nicht verfügbarer oder fehlgeschlagener Zustand wird nicht als aktueller Index dargestellt. Manuelle Reindex-Meldungen bleiben getrennt. Es wird nur der bestehende Reconciler beobachtet; keine zusätzliche Scananforderung durch Auswahl, keine Hintergrund-Dokumenttexte in der UI-Queue. Workspace-/Grant-/Epoch-/Auswahlwechsel und Deaktivierung lösen den Beobachter ab; verspätete Meldungen werden verworfen. Ein bestätigter Abgleich ist kein Nachweis unveränderter Dateien nach diesem Zeitpunkt.

Für einen explizit geöffneten Suchtreffer verwenden Graph und Backlinks denselben
revisionsgebundenen Scan. Ein neuer bestätigter Hintergrundabgleich wird anhand
eines sortierten Inventars aus relativen Pfaden und Textrevisionen verglichen.
Unveränderte Inventare lassen die eingefrorene Projektion bestehen; ein geändertes
Inventar oder ein nicht bestätigter Lauf desselben aktiven Watchers zieht die
bisherigen Link-/Graph-Nachweise konservativ zurück. Der Benutzer sieht den Hinweis,
das Dokument erneut zu öffnen. Ein neuer expliziter Reindex zieht die Projektion
ebenfalls zurück und verwirft ältere Beobachter. Das angezeigte Dokument und seine
Revision sowie ein eventuell vorhandener ungespeicherter Entwurf bleiben unverändert.
Nur eine korrekt gebundene vollständige Indexbestätigung darf die separate
Textrevision-Beobachtung ändern. Der Beobachter prüft Workspace-, Source- und
Grant-Identität, Hint-Generation und Reconciler-Owner; die UI erhält ausschließlich
Metadaten. Ein Catch-up läuft über denselben vorhandenen Reconciler, nicht über
einen zweiten Index. Dies ist ein konservativer Snapshot-Entzug, keine dauerhafte
Graph- oder Backlink-Indexierung, keine Live-Aktualitätsgarantie und kein Nachweis
einer produktiven Quellmutation.

Auch Volltext- und Hybrid-Trefferlisten sind sichtbar Momentaufnahmen der letzten
ausdrücklichen Suche. Ein beobachteter, vollständig gebundener Quellenabgleich
prüft die angezeigten relativen Trefferpfade und Textrevisionen; fehlen diese
oder sind sie verändert/mehrdeutig, bleibt ein Hinweis zur erneuten Suche.
Fehlgeschlagene Hintergrundabgleiche derselben aktuellen Quelle bleiben als
nicht bestätigt sichtbar, bis der Benutzer die betreffende Suche erneut
ausführt. Die bisherigen Ergebnisobjekte werden nicht auf neuere Revisionen
umgebogen; ihr Öffnen bzw. die Embedding-Freigabe verwendet weiterhin die
bestehende Revision-/Grant-Prüfung. Das beobachtet nur den vorhandenen Watcher
und den expliziten Scan-Handoff, löst keinen zusätzlichen Vollscan, keine
erneute Suche und keinen Modellaufruf aus. Ein bereits laufender Scan kann beim
Beginn der Beobachtung fertig werden; der Hinweis beschreibt deshalb eine
beobachtete Nichtübereinstimmung und keine garantierte zeitliche Live-Änderung.
Neue Treffer und die Rangfolge werden erst bei erneuter ausdrücklicher Suche
berechnet, nicht aufgrund der Beobachtung. Unveränderte Treffer belegen keine
Vollständigkeit.

## Extern verschobener Ordner und gleiche Dateirevision

Die tatsächliche externe Ordnerumbenennung `notes/ → archive/` darf auch dann
keine automatische Neuzuordnung auslösen, wenn die Datei im neuen Pfad dieselbe
Textrevision besitzt. Die neue synthetische Integrationsprobe prüft über den
vorhandenen Reconciler und echte SQLite-Rollen: FTS enthält nach bestätigtem
Abgleich den neuen plattformnativen Pfad (unter Windows mit `\` als Trenner);
die geöffnete Dokumentidentität, Backlinks und Graphpfade bleiben dagegen
Slash-kanonisch. Der alte Treffer und das alte Lesezeichen lassen sich
nicht öffnen. Lesezeichen und Notizreferenz behalten ihre gespeicherte Identität.
Der rekonstruierbare Backlinkindex und die Graphprojektion zeigen nur die neuen
internen relativen Kanten; ein unveränderter äußerer Link auf den alten Pfad
bleibt als fehlendes Ziel sichtbar. Der alte pfadgebundene Embedding-Eintrag
wird entfernt, ein anderer unveränderter Eintrag bleibt erhalten. Erst ein
ausdrücklich angeforderter neuer Embedding-Aufruf darf die neue Identität
cachen. Nach anschließender externer Löschung verschwinden deren FTS-, Backlink-
und Cache-Evidenz wieder, ohne die autoritativen Referenzen zu ändern.

Die ergänzende echte Headless-Bedienprobe verschiebt den Ordner bei offenem
Dirty-Entwurf. Bestätigtes Fehlen des alten Pfads bleibt ein Konflikt;
Entwurftext und Identität bleiben erhalten, Original-Save bleibt deaktiviert,
FTS enthält keine Entwurfsbytes. Erst bewusstes Verwerfen und anschließendes
explizites Öffnen des neuen Pfads lässt einen neuen sauberen Entwurf entstehen.

```bash
dotnet test tests/MaiksB.Studio.Tests -c Release --filter 'FullyQualifiedName~ExternalFolderMoveAndTargetDeletionReconcile|FullyQualifiedName~ExternalFolderMoveWithEqualBytes'
```

Die Proben verwenden synthetische lokale Dateien, tatsächliche externe
`Directory.Move`-/Löschoperationen und die vorhandene bounded Catch-up-Kette
mit einem expliziten Signal. Sie behaupten keine native OS-Ereignisgarantie,
Modellmessung (Embedding-Provider-Stub), produktive B-Studio-Quellmutation,
vollständige Index-/End-to-End-Abnahme, Native- oder Release-Freigabe. Die
Original-Save-/Source-Mutationsgrenze bleibt unverändert offen.
