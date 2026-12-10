# Issue #116: Desktop-Status für lokale Modellanbieter

## Votum und Abgrenzung

Dieser PR ergänzt den offenen Adapter-Schnitt um einen spezialisierten Präsentationsbaustein für die explizite Anbieterwahl, promptfreie Verbindungsprüfung, Modellliste, Modellauswahl und einen bewusst ausgelösten synthetischen Stream-Test. Die bestehenden providerneutralen Core-Verträge bleiben unverändert. Adapter und ViewModel werden über `DesktopServices` registriert; die Adapter sind lazy Singletons im Besitz des Root-Service-Providers. Auswahl und Auflösen der ViewModel/View lösen keine Anfragen aus.

Der Stream-Test ist kein Knowledge Chat (#120): Er sendet ausschließlich den fest eingebauten Prompt `Reply with one short word: ready.` nach expliziter Anbieterwahl, erfolgreicher Modellabfrage und Modellauswahl. Textfragmente werden nicht angezeigt oder gespeichert. Es gibt keine Provider- oder Modell-Autowahl und keinen Fallback. Die numerischen Loopback-Profile, deaktivierter Proxy/Redirect, bekannte API-Pfade, Ollama-Metadatenprüfung und LM-Studio `store: false` bleiben Teil der getrennten Adaptergrenze.

Die spezialisierte Avalonia-View ist als begrenzte, im bestehenden MainWindow angeordnete Überlagerung erreichbar. Der Produktions-Composition-Root liefert das Provider-ViewModel ausdrücklich; der lokalisierte Umschalter bleibt im Startzustand inaktiv. Die Überlagerung übernimmt die Sprache des bestehenden Workspace-Umschalters. Öffnen und Anbieterwahl senden keine Anfrage. Prüftaste, Modellliste und synthetischer Stream bleiben einzelne explizite Bedienaktionen. Das Schließen des Panels storniert einen laufenden Provider-Vorgang; das MainWindow fordert ebenfalls dessen Abbruch an, wenn es geschlossen wird. Dieser Anschluss ändert weder die Adaptergrenze noch die Workspace-/Quellenfreigabe.

Die Headless-Integration öffnet sowohl das durch `DesktopServices` komponierte MainWindow als auch Testinstanzen mit synthetischem Provider. Sie prüft die tatsächliche Toggle-/Panel-Hierarchie, Panel-Layout und sichtbare Provider-View, DE→EN→DE über die vorhandene Sprachschaltfläche, den inerten Start und die Anbieterwahl, die expliziten Buttons sowie den Abbruch beim Schließen des Panels und MainWindow. Native GUI-, Screenreader-, HiDPI- und echte Server-/Serverlog-Prüfungen sind damit nicht belegt.

## Prüfnachweise

Die abschließende Revision, der Status der PR-CI und tatsächlich ausgeführte Befehle werden im offenen PR #139 gepflegt. Lokaler Build/Restore wurde bei der Bearbeitung nicht gestartet, weil das gemeinsame Dateisystem nur 22 MiB frei hatte. Es gibt in diesem Checkout keine neue Prüfung gegen einen echten Anbieter. Ein älterer Real-Server-Smoke gehört ausschließlich zu seiner dort dokumentierten Revision und belegt diesen UI-Schnitt nicht.

Headless- und Unit-Prüfungen verwenden ausschließlich synthetische Provider. Sie prüfen Inertheit bei Start und Auswahl, explizite Commands, Modellbindung, den festen Stream-Prompt, DE/EN/DE, typisierte Fehler, Timeout und Abbruch. Das belegt weder Serverlogs noch den tatsächlichen Ausführungsort eines Servers, native GUI/Screenreader/HiDPI noch eine reale lokale Installation.
