# Maik’s B-Studio

![Dein Wissen. Bei dir. Eine Illustration aus Markdown-Karteikarten in einem lokalen Workspace.](.github/assets/studio-banner.svg)

**Deine Markdown-Ordner sind schon da. B-Studio macht sie durchsuchbar, ohne sie umzuziehen.** Die Desktop-App für Linux, macOS und Windows öffnet lokale Quellen, zeigt Dokumente nativ an und folgt unterstützten relativen Links innerhalb derselben Quelle. Der Offline-Explorer braucht weder Konto noch Sprachmodell oder Netzwerk.

[**Aus dem Quellcode starten**](#aus-dem-quellcode-starten) · [Mit Testnotizen ausprobieren](docs/offline-explorer-manuelle-abnahme.md) · [Roadmap](docs/roadmap.md)

## Warum eine Wissenswerkbank?

Stell dir einen Ordner mit Projektnotizen vor: Einstieg, Entscheidungen, Anleitungen. Du willst eine Stelle wiederfinden und ihre Querverweise lesen, ohne die Notizen in einen neuen Editor oder Cloud-Dienst zu übertragen. In B-Studio wählst du den Ordner bewusst als Quelle aus. Später öffnest du den Workspace wieder und arbeitest mit der gespeicherten Quelle weiter.

```text
Workspace öffnen → Markdown-Ordner auswählen → Suchen oder stöbern → Fundstelle lesen
```

| Wenn du … | Fang hier an |
| --- | --- |
| **deine Notizen ausprobieren** willst | [Manuelle Kurzabnahme mit synthetischem Markdown](docs/offline-explorer-manuelle-abnahme.md) · [Testnotizen erzeugen](docs/fixtures/README.md) |
| **wissen willst, was schon funktioniert** | [Offline-Explorer und Linknavigation](docs/abnahme-offline-explorer-v1.md) · [Nachprüfung und bekannte Grenzen](docs/offline-explorer-nachpruefung-v1.md) |
| **den Aufbau verstehen** willst | [Architektur](docs/architektur.md) · [Lokale Persistenz](docs/persistenz.md) · [Bedrohungsmodell](docs/bedrohungsmodell.md) |
| **mitentwickeln** willst | [Beitragsregeln](CONTRIBUTING.md) · [Entwicklungsrichtlinien](docs/entwicklungsrichtlinien.md) · [Teststrategie](docs/teststrategie.md) |

## Was heute geht, was später kommt

- **Heute, ohne Modell:** Lokale Markdown-Quellen mit gespeicherten Freigaben, Dokumentvorschau, relative Linknavigation, Volltextsuche, [Lesezeichen für geöffnete Fundstellen](https://github.com/MaikHo/MaiksB-Studio/issues/64) und Quellenwiderruf. Die Oberfläche ist auf Deutsch und Englisch nutzbar.
- **Geführte Einrichtung:** Über **Einrichtung** wählst du zuerst einen Workspace und anschließend optional eine Markdown-Quelle. Beide Schritte nutzen die bestehenden ausdrücklichen Öffnen- und Importaktionen. Ein Abbruch der Quellenauswahl macht einen bereits geöffneten Workspace nicht rückgängig; eine bloße Auswahl aktiviert keine Quelle. Zuletzt geöffnete Workspaces werden nur innerhalb der Sitzung angeboten. Die native HiDPI- und Accessibility-Abnahme ist noch nicht abgeschlossen. [Einrichtungs- und Bedienungscheckliste](docs/issue-113-native-ui-checklist.md).
- **Quellenzugriff bewusst umstellen (#259):** Im Quellenmanager wird pro Workspace und Quelle „Nur lesen“ bzw. „Lesen/Schreiben“ angezeigt. Bestehende, neue und erneut erteilte Freigaben bleiben standardmäßig lesend. Der Moduswechsel erfordert eine getrennte ausdrückliche Bestätigung und kann widerrufen werden. Dies ist noch keine Freigabe zur Dateiänderung: produktive Quelldatei-Bearbeitung, Speichern, Konfliktbehandlung und Dateiverwaltung folgen separat; kein Modell-, MCP- oder Git-Schreibrecht. [Schreibgrenze und Editorplanung](docs/adr/0030-aktive-wissenspflege.md).
- **Markdown-Entwurf (#260, erster Schnitt):** Eine ausdrücklich geöffnete Markdown-Datei aus einer aktuellen ReadWrite-Quelle kann über „Markdown-Entwurf öffnen“ vorübergehend im echten Quelltexteditor bearbeitet werden. Quelltext, Vorschau und Split View, Zeilennummern, Syntaxfarben, Undo/Redo und Suchen/Ersetzen stehen im Entwurfsfenster zur Verfügung. Originaldatei bleibt unverändert; Speichern ist noch nicht verfügbar. Ungespeicherte Änderungen verlangen beim Schließen eine ausdrückliche Verwerfentscheidung. Kein WYSIWYG, kein Autosave, kein Modell-/MCP-Zugriff. [Komponenten- und Sicherheitsgrenzen](docs/editor-component-probe.md).
- **TXT ausdrücklich freigeben:** Neben dem normalen Markdown-Import gibt es die Auswahl „Ordner mit Markdown und TXT freigeben“. Sie gilt nur für den gewählten Ordner. Bestehende Quellen bleiben Markdown-only; eine andere Formatwahl erfordert Widerruf und erneuten Import. TXT wird als Klartext angezeigt und erzeugt keine ausgehend interpretierten Markdown-Links. [Formatwahl, Freigaben und Index](docs/persistenz.md). Native Bedienabnahme steht noch aus.
- **Rückverweise (Backlinks):** Beim Öffnen eines Suchtreffers werden eindeutige eingehende Markdown-Links aus der autorisierten Quelle angezeigt. Einen angezeigten Rückverweis kannst du ausdrücklich öffnen; B-Studio prüft dabei Freigabe und Dokumentrevision erneut. Ein dauerhafter Backlink-Index und die ausführliche Kennzeichnung mehrdeutiger Ziele sind noch nicht verfügbar. [Linknavigation und Grenzen](docs/issue-121-explicit-links-provenance-boundary.md).
- **Eigene Notizen:** Im geöffneten Workspace kannst du Notizen anlegen, bearbeiten und speichern. Der ausdrückliche Markdown-Export schreibt den Notiztext in eine von dir gewählte Datei, ohne eine vorhandene Datei zu ersetzen. Die Notiz liegt getrennt von deinen eingebundenen Quellen und vom Suchindex. [Notizen und Export im Detail](docs/persistenz.md#autoritative-lokale-notizen).
- **Learning Studio, ohne Modell:** Öffne einen Workspace und wähle den Lernbereich, wenn der Workspace die Lernfunktion bereitstellt. Dort kannst du Lernpfade, Lektionen, Übungen und Karteikarten manuell anlegen und bearbeiten. Der Fortschritt zeigt abgeschlossene Lektionen aus der vollständig gelesenen gespeicherten Liste; bei einem unvollständigen oder fehlgeschlagenen Lesevorgang wird er nicht angezeigt. Wähle eine gespeicherte Übung, um Versuche ausdrücklich als richtig, falsch oder unbeantwortet zu erfassen; optional gibst du einen nächsten Wiederholungstermin in UTC an. Die Versuche lassen sich erneut laden und werden in den isolierten Workspace-Restore übernommen. Es gibt keine automatische Benotung oder Terminplanung. Für Lernpfad, Lektion, Übung oder Karteikarte kannst du die gespeicherten manuellen Quellenreferenzen ausdrücklich laden und bearbeiten (eine Angabe pro Zeile, ohne Zugriff auf die referenzierten Quellen). Mit „Lernpfad als JSON exportieren“ speicherst du den vollständigen gespeicherten Stand des ausgewählten Pfads einschließlich seiner Fortschritts- und Quellenreferenzdaten ausdrücklich in einer neuen lokalen JSON-Datei. Vorhandene Dateien werden nicht überschrieben; ungespeicherte Entwürfe bleiben im Editor. Die technische Umsetzung von [#123](https://github.com/MaikHo/MaiksB-Studio/issues/123) ist abgeschlossen. Die [native Bedienabnahme](https://github.com/MaikHo/MaiksB-Studio/issues/11#issuecomment-8061126735) bleibt unter #11 offen. Optionale KI-Lernvorschläge sind eine spätere unabhängige Erweiterung.
- **Research Lab, ohne Modell:** Öffne einen Workspace und wähle **Forschungsexperimente** (bei verfügbarer Research-Funktion). Du kannst Beispiele, Simulationen und Messungen getrennt erfassen, Fragestellung, Aufbau, Software-/Datenversion, Reproduktionsschritte, Quellenhinweise, Messgrößen und optionale Rohbeobachtungen speichern und später wieder öffnen. Die Exportvorschau lässt sich als Markdown, JSON oder CSV vorbereiten und ausdrücklich kopieren. Native Zwischenablage und produktive Wiederherstellung sind noch nicht vollständig abgenommen. [Lokale Persistenz und Export](docs/persistenz.md).
- **Backup und Wiederherstellung:** Über **Backup und Wiederherstellung** kannst du den geöffneten Workspace ausdrücklich als SQLite-Sicherung speichern. Für Restore wählst du eine Sicherung, einen Elternordner und einen neuen Ordnernamen; der wiederhergestellte Workspace wird nicht automatisch geöffnet. Vorhandene Ziele bleiben unverändert, alte Quellenfreigaben inaktiv; Quellen und Suchindex sind nicht Teil des Backups. [Persistenz und Wiederherstellung](docs/persistenz.md). Native Dateidialoge sind noch nicht vollständig abgenommen.
- **Optional, lokal:** [Ollama oder LM Studio auf demselben Rechner](docs/issue-116-desktop-provider-status.md) als Textmodell-Anbieter konfigurieren, Verbindung und Modellliste prüfen und bewusst einen kurzen synthetischen Test starten. Der Offline-Explorer benötigt diese Einrichtung nicht. [Integrationsnachweis für den Anbieter-Test](https://github.com/MaikHo/MaiksB-Studio/pull/139#issuecomment-7570902435).
- **Lokaler Chat:** Über **Lokaler Chat** wählst du Ollama oder LM Studio. Bei Loopback gibst du die genaue Modell-ID ein. Für einen selbst kontrollierten privaten LAN-Server kannst du ein temporäres Profil mit sichtbarer Zieladresse ausdrücklich aktivieren, die Verbindung prüfen und die Modellliste laden. Unverschlüsseltes HTTP erfordert eine separate Bestätigung. Erst „Nachricht senden“ übergibt den Prompt. Ein vollständig abgeschlossener Austausch lässt sich ausdrücklich im aktuellen Workspace speichern. **Gespeicherte Gespräche anzeigen** lädt jeweils bis zu 50 IDs mit UTC-Datum in stabiler ID-Reihenfolge; Auswahl trägt die ID ein, erst der ausdrückliche Öffnen-Befehl liest den Gesprächsinhalt. Nach dem Öffnen kannst du das validierte JSON zum manuellen Kopieren anzeigen oder das Gespräch nach einer zusätzlichen Bestätigung aus dem aktuellen Workspace löschen. Über **JSON-Datei speichern …** kann ausdrücklich eine neue lokale Datei für das aktuell wieder geöffnete Gespräch ausgewählt werden. Bestehende Dateien, bekannte Quellpfade und verwaltete Workspace-Pfade werden gemäß bestehender lexikalischer Exportgrenze abgewiesen; keine automatische Speicherung oder Kopie. Kein automatischer Verlauf und kein Cloud-Fallback; die native Desktop- und reale LAN-/Modellprüfung stehen noch aus. [Chat und Grenzen](docs/issue-120-local-chat-panel.md).
- **Lokale Embeddings und hybride Suche (integriert; #117/#118 technisch abgeschlossen):** Im Suchergebnis-Tab lässt sich der eingeklappte Bereich „Lokale Embeddings (Ollama)“ öffnen. Modell-ID, eigene Revisionskennung (kein geprüfter Digest) und volle Dimension ausdrücklich angeben; nur die betätigte Aktion übergibt den gewählten Treffer an `127.0.0.1:11434`, der optionale Cache bleibt abgeleitet. „Suchanfrage lokal einbetten und hybrid suchen“ überträgt ausschließlich die Anfrage und zeigt die begrenzte Rangliste mit Quellen-ID, Revision, Evidenzart und RRF. Eine separat gewählte hybride Fundstelle öffnet nur nach erneuter Grant-/Revisionsprüfung; die Volltextliste bleibt unabhängig. Keine Gesamtabdeckung oder Modellqualität aus Cache-/Rangdaten ableiten. [Technischer Nachweis und Grenzen](docs/issue-117-embedding-cache.md).
- **Frage mit bis zu vier Fundstellen (integrierter Teilschnitt #119):** Im normalen Volltextresultat bewusst Treffer auswählen, lokalen Chat öffnen und Kontext ersetzen, erweitern oder leeren. Angezeigt werden die gewählten Identitäten (Pfad, Quelle und Revision). Erst das Senden der Frage erlaubt die erneute Prüfung und Übergabe dieser begrenzten Auswahl an das gewählte Loopback-Modell. Mehrere zugeordnete Referenzen werden ausdrücklich einzeln ausgewählt und revisionsgenau geöffnet; unbekannte Belege bleiben sichtbar. LAN-Kontexttransfer, Verlaufsspeicherung dieses RAG-Austauschs und echte Modellabnahme sind nicht Bestandteil dieses Schnitts. Ein Quellenverweis belegt keine inhaltliche Richtigkeit. [Technischer Nachweis](docs/issue-119-rag-antwortfreigabe.md).
- **Weiterhin offen:** Reale Modell-/Versions- und Plattformabnahme für semantische Suche und RAG, reale Verbindungsabnahme für [explizite LAN-Profile](https://github.com/MaikHo/MaiksB-Studio/issues/141). [Produktvision](docs/produktvision.md) und [Roadmap](docs/roadmap.md) beschreiben die Richtung, nicht den verfügbaren Funktionsumfang.
- **Freigabestand:** Die [Grundarchitektur ist freigegeben](docs/architektur-freigabe.md). Der [Abnahmebericht](docs/abnahme-offline-explorer-v1.md) dokumentiert einen geprüften Offline-Schnitt, keine Produkt- oder Binärfreigabe. Die Veröffentlichung bleibt an [Release-Gate #11](https://github.com/MaikHo/MaiksB-Studio/issues/11) gebunden.

> **Nur eigene oder selbst kontrollierte Quellen einbinden.** Andere nicht vertrauenswürdige Personen oder Prozesse dürfen dort nicht gleichzeitig schreiben können. B-Studio erkennt oder erzwingt diese Nutzungsgrenze nicht. [Vertrauensgrenze und Begründung](docs/adr/0026-quelldateien-vertrauensgrenze.md)

## Aus dem Quellcode starten

Voraussetzung: .NET SDK **10.0.404** gemäß [`global.json`](global.json), die für Avalonia nötigen Plattformbibliotheken und eine Desktop-Sitzung. Der Paketrestore kann Internet benötigen; der Offline-Explorer selbst nicht.

```sh
git clone https://github.com/MaikHo/MaiksB-Studio.git
cd MaiksB-Studio
dotnet restore MaiksB.Studio.sln --locked-mode
dotnet run --project src/MaiksB.Studio --no-restore
```

Zum Einstieg reichen die [synthetischen Testnotizen](docs/fixtures/README.md) und ein separater Test-Workspace. Die [Kurzabnahme](docs/offline-explorer-manuelle-abnahme.md) führt durch Wiederöffnen, relative Links, Tastaturbedienung und Widerruf.

<details>
<summary><strong>Release-Build und Tests für Mitentwickler</strong></summary>

```sh
dotnet restore MaiksB.Studio.sln --locked-mode
dotnet build MaiksB.Studio.sln --configuration Release --no-restore
dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Unit"
dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Integration"
dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Headless"
```

Build, Unit-/Integrations-/Headless-Tests und native Desktop-Abnahme sind unterschiedliche Nachweise. [Teststrategie](docs/teststrategie.md) · [Desktop-CI](https://github.com/MaikHo/MaiksB-Studio/actions/workflows/desktop-ci.yml) · [Lokalisierung](docs/lokalisierung.md)

</details>

[Beiträge und Branch-Workflow](CONTRIBUTING.md) · [Sicherheit melden](SECURITY.md) · [Lizenz](LICENSE) · [Abhängigkeiten](DEPENDENCIES.md) · [Drittanbieterhinweise](THIRD-PARTY-NOTICES.md)
