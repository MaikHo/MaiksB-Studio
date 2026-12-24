# Issue #120: lokales Chat-Panel im Desktop

„Lokaler Chat“ bzw. „Local chat“ öffnet in der Fußzeile das Panel aus #178. In der Shell einen der registrierten lokalen Anbieter wählen; für das standardmäßig verwendete Loopback-Profil die genaue Modell-ID eintragen und die Nachricht ausdrücklich senden. Start, Öffnen und Konfigurieren lösen weder Verbindungstest noch Modellabfrage aus. Der eigenständige Modus aus #178 behält seine explizite Modellabfrage.

## Privaten LAN-Server ausdrücklich auswählen (#141)

1. Ollama oder LM Studio wählen und das explizite private LAN-Profil einschalten.
2. Die eigene numerische Zieladresse mit Schema und Port eingeben. Zulässig sind kanonische RFC1918-IPv4- oder ULA-IPv6-Adressen. DNS-Namen, öffentliche Ziele, Link-Local und IPv4-mapped IPv6 werden abgelehnt. Für HTTP die sichtbare Klartextbestätigung setzen; HTTPS verwendet normale Zertifikatsprüfung.
3. Das Ziel ausdrücklich aktivieren. Die Anzeige nennt die gebundene Adresse; es wurde noch keine Anfrage gesendet. Eine zweite Aktivierung desselben aktiven Profils ist gesperrt.
4. Verbindung prüfen und Modellliste ausdrücklich laden. Ein Modell wählen, den eigenen Text eingeben und erst dann „Nachricht senden“ betätigen. Der Wechsel der Adresse oder des Anbieters deaktiviert das alte Profil; ein aktiver Aufruf wird abgebrochen und darf keine verspätete Antwort in ein anderes Profil übernehmen.

Das Profil ist temporär, keine Adresse oder Zugangsdaten werden für ein LAN-Profil dauerhaft gespeichert. Ein tatsächlicher privater Endpunkt und dessen Vertrauenswürdigkeit müssen vom Nutzer festgelegt werden. Die private IP beweist weder lokale Inferenz noch Serverlogs oder nachgelagerte Datenweitergabe. Die LAN- und Desktop-Interaktionen wurden mit synthetischen Providern geprüft, nicht mit einem echten LAN-Server. Siehe [Bedrohungsmodell](bedrohungsmodell.md#lokale-textmodellprovider-116).

`DesktopServices` verbindet den vorhandenen Katalog der beiden Loopback-Adapter mit `StreamTextModelRequest` und einem Chat-ViewModel pro Fenster. Ein ausdrücklich aktiviertes LAN-Profil erzeugt eine eigene Providerinstanz im Chat, ohne die registrierten Loopback-Defaults zu ändern. Nur Modell-ID und eingegebener Prompt gehen an den gewählten Adapter. Die bestehenden Adapterprüfungen gelten auch beim Senden. Der Nutzer muss der lokalen Instanz vertrauen und Cloud-Funktionen serverseitig abschalten. Loopback belegt weder den Inferenzort noch den Umgang des Servers mit Logs.

Schließen des Panels, Öffnen eines anderen Panels, Fenster-Close und Übernahme eines Workspace deaktivieren den Chat und verwerfen Auswahl, Eingabe und Antwort. Die Ausgabe bleibt schreibgeschützter Klartext. Ein Abbruch garantiert keinen sofortigen Serverstopp.

Verbindungsprüfung, Modellladen und Senden teilen einen atomaren, am UI-Dispatcher zugelassenen Operations-Slot. Ein Operation-Objekt besitzt sein CTS bis der Provideraufruf tatsächlich endet; Cancel/Deaktivierung schließen sofort die Neuzulassung und löschen partielle Antworttexte, lassen Busy und den Slot aber bis zum Drain aktiv. Der Epochenzähler verwirft verspätete Ergebnisse nach Abbruch, Providerwechsel oder Deaktivierung. Fragments und Status werden am Dispatcher publiziert. Bei einem fehlgeschlagenen Abschluss-Dispatch bleibt eine ausstehende Terminalprojektion gespeichert und neue Admission gesperrt (`IsPresentationSynchronizationPending`). Ein erfolgreicher `Post` oder die nächste tatsächliche Panel-Reaktivierung synchronisiert UI-Zustand und Drainstatus auf dem UI-Thread. Ist der Dispatcher dauerhaft nicht mehr verfügbar, kann die Instanz nicht als benutzbar gelten; der Host muss ViewModel und View ersetzen. Er prüft den Pending-Zustand bei einer Reaktivierung und verwendet eine neue Instanz, falls der alte Dispatcher terminal bleibt. Sprachwechsel lokalisiert den bestehenden Operationsstatus neu. Fehler zeigen ausschließlich lokalisierte sichere Kategorien. Das Control verarbeitet Markdown, HTML oder Links nicht aktiv.

Der Benutzer kann einen vollständig abgeschlossenen Austausch ausdrücklich in der aktiven Workspace-Sitzung speichern und anhand der angezeigten ID lokal wieder öffnen. Das ist kein automatischer Gesprächsverlauf. Der Shell-Host bindet die Gesprächsfähigkeit bei Workspace-Wechsel neu; während eines laufenden Speicher-, Lese-, Export- oder Löschvorgangs verhindert er Panel- und Workspace-Wechsel sowie Fensterschließen.

## Ein gespeichertes Gespräch exportieren oder löschen

Öffne das Gespräch im aktuellen Workspace über seine ID und prüfe den angezeigten Text. Die Eingabe der ID allein erlaubt weder Export noch Löschen.

- **JSON anzeigen** liest das Gespräch erneut. Nur wenn der validierte Inhalt noch mit der Anzeige übereinstimmt, erscheint der JSON-Text schreibgeschützt zum Auswählen und manuellen Kopieren. Er enthält auch Gesprächs- und Workspace-ID. Die App erstellt keine Exportdatei, kopiert nichts automatisch und sendet die Daten an keinen Anbieter.
- **Gespräch löschen …** zeigt eine Rückfrage. **Gespräch behalten** bricht sie ab. Erst **Jetzt löschen** entfernt den unveränderten Eintrag aus dem aktuellen Workspace. Bestehende Sicherungen und bereits manuell kopierter Text bleiben erhalten.
- Bei einem geänderten oder fehlenden Eintrag verschwindet die bisherige Anzeige. Öffne die ID erneut, um den aktuellen Stand zu prüfen. Das gilt auch nach einem Fehler oder Abbruch. Ein Abbruch kann eine bereits abgeschlossene Löschung nicht rückgängig machen.

Alle Aktionen sind über Tab und Eingabetaste erreichbar. Die Bestätigung gilt nur für den geöffneten Stand. Ein Wechsel von Gespräch oder Workspace hebt sie auf.

## Grenzen und Prüfung

Automatischer Verlauf, Dateiexport und Cloud-Fallback sind nicht Bestandteil dieses Ablaufs. Die Headless-Probe verwendet ausschließlich synthetische Provider und deterministische Gates. Sie prüft das echte eigenständige Control, explizite Eingabeübergabe, DE/EN-Labels und Klartextausgabe, konkurrierendes Laden/Senden, wiederholte Auslösung, Adapterarbeit nach Cancel, Stale-Ergebnis-Verwerfung nach Providerwechsel/Deaktivierung/Dispose, spätere Neuzulassung nach Drain und Wiederherstellung nach fehlgeschlagenem Abschluss-Dispatch plus fehlgeschlagenem ersten `Post` durch erneutes tatsächliches Anhängen der View.

`LocalChatShellHeadlessTests` bedient das komponierte MainWindow per Tastatur mit synthetischem Provider und temporären Workspaces. Die Fälle prüfen DE/EN, inerten Start und Konfiguration, explizites Senden, Teilantwort, Abschluss, Fehler, Abbruch, Panel- und Fensterschließen sowie Workspacewechsel mit verspätetem Ergebnis. Die zusätzlichen #141-Headless- und Provider-Fälle prüfen explizite Aktivierung, Instanzbindung, Verbindungs-/Modelllisten-/Stream-Aktionen sowie Abbruch und Freigabe alter Instanzen. Native Darstellung und reale LAN-Anbieter bleiben ungeprüft. #120 bleibt für überprüfbare Fundstellen und optionalen Verlauf einschließlich Datenverwaltung offen.


## Ausdrücklich ausgewählte Fundstelle (Loopback)

Im Suchbereich einen konkreten Treffer auswählen. Im lokalen Chat „Ausgewählten Suchtreffer übernehmen“ wählen; dieser Schritt liest keinen Dokumenttext und sendet nichts. Die Anzeige nennt relativen Pfad, Quellen-ID und Revision. Anbieter, Modell-ID und Frage werden bewusst gewählt. „Frage mit dieser Quelle senden“ erlaubt ausschließlich den einmaligen Transfer dieser Revision über das ausgewählte Loopback-Profil. Der normale Senden-Knopf übergibt weiterhin nur den Prompt. Der Kontextpfad ist bei LAN-Profilen gesperrt.

Der Desktop-Host prüft den aktuellen Workspace-/Source-Epoch, das Suchergebnis, den sichtbaren Grant und die genaue Modellroute; Core öffnet die Fundstelle erneut, begrenzt und serialisiert den Inhalt als nicht vertrauenswürdige Daten, prüft die Freigabe nochmals nach der Transferentscheidung und akzeptiert nur eine vollständige strukturierte Modellantwort. Vor Anzeige prüft der Host zusätzlich den aktuellen Grant. Fehlende oder unbekannte Schlüssel werden als fehlender Beleg angezeigt, nicht als Pfad interpretiert. Das Öffnen eines zugeordneten Verweises nutzt denselben revisionsgeprüften Dokumentpfad ohne die normale automatische Stale-Reconciliation: eine geänderte Revision wird nicht ersatzweise geöffnet. Bei Erfolg schließt sich der temporäre Chat. Der Kontextaustausch wird nicht in die bisherige Verlaufsspeicherung übernommen.

Kein Nachweis atomarer Freigabe zwischen endgültigem Check und Versand; kein Schutzversprechen gegen inhaltliche Modellfehler, kein harter Serverstopp und keine Aussage über den tatsächlichen Inferenzort anhand der Loopback-Adresse. Native Bedienprüfung und realer Modelllauf bleiben offen.
