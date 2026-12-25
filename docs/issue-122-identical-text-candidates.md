# #122 – Kandidaten für identischen gelesenen Text

Dieser kleine Core-Schnitt prüft nur eine explizite Auswahl von höchstens 128 Dokumenten. `FindIdenticalSourceTextCandidates` gruppiert sie nach aktiver Quelle und führt zwei bewusst getrennte Lesephasen aus. `BrowseSourceDocuments.OpenBatchAsync` erstellt pro Quelle und Phase genau ein begrenztes Metadateninventar und öffnet daraus ausschließlich die ausgewählten Kandidaten. Die zweite Phase erstellt neue Inventare. Die Zahl der Inventarisierungen ist damit höchstens zweimal die Zahl der ausgewählten aktiven Quellen, unabhängig von der Zahl der Auswahlen je Quelle. Es gibt keinen Volltextscan, keinen Index und keinen neuen Leser.

Der bestehende `OpenAsync` bleibt für andere Aufrufer unverändert. Die Batchgrenze prüft die Workspace-ID, Scope und aktiven Grant vor dem Inventar, nach dem Inventar, vor und nach jedem einzelnen Lesevorgang. Jeder Pfad muss kanonisch sein und exakt mit einem eindeutigen Pfad-/Längenpaar aus dem jeweiligen Inventar übereinstimmen. Das Inventar wird nicht als Freigabe behandelt; jeder ausgewählte Inhalt wird erst nach seiner erneuten Grantprüfung gelesen. Vor Rückgabe werden Workspace und alle verwendeten Grants nochmals geprüft.

Die Revision ist der bestehende SHA-256-Wert des tatsächlich gelesenen UTF-8-Texts. Gleiche Revisionen gruppieren mindestens zwei verschiedene Source-ID-/relativen Pfad-Identitäten. Wiederholte Angaben desselben Dokuments zählen nur einmal. Unterschiedliche Texte gleicher Byte-Länge sind keine Kandidaten. Beide Phasen lesen jede eindeutige Auswahl erneut; Widerruf, Abbruch oder eine abweichende Revision verwirft das gesamte Ergebnis.

Die Ausgabe enthält nur Workspace-indirekte Quelldatei-Identität (Source-ID und relativen Pfad) sowie die Revision. Sie enthält keinen Text und keinen absoluten Pfad. Text, Identitäten und Kandidaten werden nicht gespeichert; sie leben nur während des Aufrufs beziehungsweise im Ergebnis des Aufrufers. Die beiden Phasen sind keine atomare Dateisystemmomentaufnahme. Dateien und Grants können sich zwischen Inventarisierung, gezieltem Lesen, den Phasen und der letzten Grantprüfung ändern; die erneuten Prüfungen erkennen viele, aber nicht alle zeitgleichen Änderungen und stellen keine gemeinsame Transaktion her. Ein Ergebnis ist ein Befund zur Textgleichheit und keine Freigabe zum Zusammenführen, Ersetzen oder Öffnen. Vor späterer Darstellung oder Öffnung muss der Aufrufer die aktuelle Sitzung berücksichtigen und die bestehende Browse-Autorisierung erneut ausführen. Der Aufrufer muss laufende Arbeit beim Austausch seiner Workspace-Sitzung abbrechen; ein verspätetes Ergebnis nach Abbruch wird verworfen.

## Architekturgrenze

`MaiksB.Studio.Core` erhält den UI-unabhängigen Use Case und ruft den vorhandenen `BrowseSourceDocuments`-Vertrag auf. `IMarkdownSourceBrowser` bleibt der bestehende Infrastructure-Port; Grantautorität bleibt in der Workspace-Sitzung. Es gibt keine View, kein ViewModel, keine Shell-/DI-Änderung, keinen Scanner-/Provider-Eingriff, keine Persistenz und keine neue Abhängigkeit. Das vermeidet die alte `OpenedSourceDocumentIdentity` als Eingabe oder Autorisierungsnachweis.

Die Unit-Tests rufen den echten neuen Use-Case-Einstieg mit synthetischen Grant- und Browser-Fakes auf. Sie zählen `ListAsync`- und `OpenAsync`-Aufrufe pro Quelle und Phase bei mehreren Auswahlen und bei mehreren Quellen. Sie decken außerdem gleiche Texte auf zwei Pfaden, wiederholte Identität, unterschiedliche gleich lange Texte, Revisionstausch, Widerruf während und nach den Lesephasen, Workspaceabweichung, unsichere relative Pfade, Abbruch bei verzögerter Antwort und die deterministische Auswahlgrenze ab. Ein späterer UI-/Hostanschluss ist nicht Bestandteil dieses Teilumfangs.

## Lifecycle-Nachtrag (#263)

Der vollständige Vergleich gibt zusätzlich alle endgültig verifizierten
Dokumentidentitäten zurück, auch wenn ihre Texte verschieden sind. Kein
Teil- oder Fehlerergebnis enthält diese Liste. Die UI beobachtet pro gewählter
Quelle den bestehenden Reconciler, ausdrücklich auch die gemerkte erste Quelle.
Unveränderte ausgewählte Revisionen bleiben bestätigt; Änderungen, fehlende
oder mehrdeutige Pfade sowie nicht bestätigte Abgleiche ziehen das Vergleichsergebnis
mit DE/EN-Hinweis zurück. Unbeteiligte Dateien werden nicht als Änderung der
gewählten Revisionen behandelt. Der bestehende explizite Scan-Handoff prüft dieselben
Identitäten. Workspace/Grant/Epoch, Vergleichsgeneration und Reconciler-Owner
bleiben die Grenzen; gleich alte Hint-Generationen können mehrere echte Scans
enthalten. Beobachter werden bei Wechsel, neuer Prüfung, Widerruf bzw. Deaktivierung
abgemeldet, alte UI-Callbacks verworfen. Nur Ergebnis-Metadaten gelangen in die
UI-Warteschlange; keine neue Scan-Implementierung, kein neuer Index, keine
Dateimutations- oder Modellfreigabe. Bis zur erneuten ausdrücklichen Prüfung bleiben
Auswahl und gemerkte Metadaten erhalten; ein vorhandenes Inventar ist keine
Autorität, eine geänderte Datei mit neuer Länge eventuell erst nach neuem Browse
auswählbar. Kein Live- oder nativer Abnahmenachweis.
Ein fehlgeschlagener manueller Reindex bleibt im bestehenden Quellenmanager-Status
sichtbar; ohne erfolgreich gebundenen Scan-Handoff ersetzt er allein den historisch
gekennzeichneten Vergleichsbefund nicht. Fehler im beobachteten Hintergrundpfad
ziehen dagegen dessen Nachweis zurück. Keine der Darstellungen ist Live-Autorität.
