# #119 – Eindeutige RAG-Antwort und abschließender Berechtigungsabgleich

Eine explizit genehmigte Übertragung mit einer anfänglich gültigen Quelle ist nicht gleichzeitig eine Freigabe zur späteren Anzeige eines Ergebnisses nach einem Widerruf. Im Core-Use-Case wurden solche synthetischen Antworten vorher als `Ready` ausgegeben; der Desktop-Host hatte bereits eine eigene abschließende Prüfung, die unverändert bestehen bleibt. Der neue Core-Abgleich verwendet denselben Grant-Vertrag wie vor der Provider-Anfrage. Ein fehlender, deaktivierter, geänderter oder mehrdeutiger Grant, ein Workspace-Wechsel oder ein fehlgeschlagener Readback führt nach abgeschlossener Anfrage zu `ResultNotAuthorized`, Cancellation zu `Cancelled`. Keine Antwort und keine Referenz wird zurückgegeben. Dies kann bereits beim Provider angekommenen Text nicht zurückholen und ist keine atomare Sperre zwischen letzter Prüfung und späterer Nutzung. Referenzen bleiben historische, revisionsgebundene Identitäten; kein erneuter Dokumentzugriff oder Austausch der Quelle.

Der Antwortvertrag verlangt eindeutige JSON-Eigenschaftsnamen. .NET 10 `JsonDocumentOptions.AllowDuplicateProperties = false` verwirft doppelte bzw. äquivalent JSON-escaped Namen vor der Zuordnung angebotener Referenzen; unbekannte Referenzschlüssel und doppelt aufgeführte Arraywerte behalten ihre bisherige Behandlung. Modellantworten bleiben unbestätigt; weder diese Prüfung noch Quellenidentität belegt die fachliche Wahrheit.

## Grenzen des ersten Stub-Schnitts

Damals nur synthetische Quellen, echte lokale SQLite-Fixture und Stub-Provider; keine reale Modell-/LAN-Anfrage oder native Abnahme, kein Release. Der spätere reale Loopback-Nachweis steht unten.

## 25.12.2026 – explizite Mehrfachauswahl im Chat

Der bestehende einzelne Fundstellenpfad wird durch einen ausdrücklich gewählten, maximal vier Treffer umfassenden Kontext erweitert. „Ersetzen“ übernimmt genau den aktuell sichtbaren Suchtreffer; „Hinzufügen“ erweitert die angezeigte Liste, ohne Daten zu lesen oder einen Provider aufzurufen; „Auswahl leeren“ verwirft den Kontext. Der zuletzt übernommene Suchtreffer bleibt der aktuelle Auswahlanker. Frühere Treffer müssen weiterhin als exakt dieselben Resultatobjekte in der aktuellen Ergebnisliste, im selben Owner/Workspace, im sichtbaren Quell-/Filter-Scope und mit identischem Grant vorliegen. Eine versehentliche fünfte oder doppelte Auswahl wird nicht als weiterer Kontext zugelassen. Bei einem neuen Suchlauf oder einer erkannten Änderung ist die erneute Auswahl nötig.

Erst die eigentliche Sendeschaltfläche autorisiert alle angezeigten Identitäten, nicht weitere Suchtreffer. Der Host gibt ausschließlich die ausgewählten Treffer und deren deduplizierte, aktuelle Grants an den unveränderten begrenzten Retrieval-Use-Case weiter. Die Transferentscheidung vergleicht Reihenfolge und vollständige revalidierte Quellenprovenienz sowie den ausgewählten Loopback-Provider und Modellnamen. Der Core prüft weiterhin 8 KiB je Dokument, 16 KiB für den Kontext sowie die separate Grenze des serialisierten Prompts und behandelt Text als unvertrauenswürdige Daten. Die abschließende Core- und Host-Grant-Prüfung umfasst alle verwendeten Quellen, nicht nur den letzten Treffer. Kein LAN-/Cloud-Transfer, kein automatischer Kontextabruf, keine Speicherung der unbestätigten Antwort.

Die Referenzauswahl zeigt ausschließlich vom Core auf tatsächlich angebotene Schlüssel abgebildete Identitäten. Bei mehreren Referenzen wird keine implizit gewählt; der Benutzer wählt eine einzelne aus. Der Öffnungsbefehl nimmt diese exakte Referenz als Snapshot mit und prüft erneut die gesamte explizite Auswahl. Die Dokumentöffnung prüft denselben Grant und exakt dieselbe Revision, verzichtet bei einem Zitat auf Stale-Reconciliation und akzeptiert den ausgewählten älteren Treffer nur über den aktuellen hostgebundenen Guard. Der gewöhnliche Suchöffnungsweg bleibt auf den aktuell gewählten Treffer beschränkt. Keine freie Pfadöffnung aus Modelltext. Die Prüfung ist nicht atomar mit der späteren Verwendung; ein bereits übertragener Text oder ein bereits angezeigtes Ergebnis lässt sich nicht rückwirkend zurückholen.

Headless-Tests mit zwei tatsächlich freigegebenen synthetischen Quellen und fünf Suchtreffern prüfen Auswahl, Datenmenge, fehlende Übernahme nicht gewählter Treffer, doppelten/fünften Treffer, Leeren, Stale vor Send, Widerruf eines früheren Treffers während des modellierten Provideraufrufs, Wechsel der aktuellen Auswahl, Abbruch und Öffnung einer früheren gemappten Referenz unabhängig vom letzten Auswahlanker bzw. Ablehnung nach Dateirevisionwechsel. Diese damaligen Headless-Proben waren synthetisch und keine echte Modell-, native GUI-, Netzwerk- oder unabhängige Abnahme.

Zusätzlich wurde eine Vorbereitungslücke im bestehenden Dateiexport-Headless-Test sichtbar: im ersten gemeinsamen Testlauf konnte die Export-Schaltfläche nach der Status-/Sprachänderung noch nicht fokussiert werden (isoliert 1/1 erfolgreich). Der Test wartet vor dem weiteren Tastendruck auf sowohl fachliche Zulässigkeit als auch die tatsächlich aktivierte Schaltfläche. Die Funktion selbst wurde nicht geändert; die Ursache des einmalig beobachteten Fokusfehlers ist nicht abschließend belegt. Danach zwei gezielte Shell-Gesamtläufe erfolgreich (34/34 und 36/36 vor der abschließenden Labelpräzisierung). Zusätzliche Gegenproben umfassen einen tatsächlichen Vier-Fundstellen-Kontext (vier Dokumente in zwei Grants) und verspätete Antwort nach Auswahlwechsel.

## 26.12.2026 – realer lokaler Modell-Smoke (synthetische Daten)

Der tatsächlich integrierte Produktstand `2f552fbecc2f4b921396e893ede68201c60edad7`
wurde in einem isolierten Linux-x64-CPU-Labor mit echten Modellanfragen geprüft. Der
normale Desktop-Host, die explizite Auswahl, lokale SQLite-Quellen, Core-Retrieval,
der **echte** `OllamaTextModelProvider` und sein NDJSON-Transport liefen zusammen
in einer Headless-Desktop-Bedienprobe. Ein transparenter Testadapter zählt die
Anfragen und zeichnet ausschließlich die synthetischen Testdaten auf; er weist
das echte Modell an und ersetzt weder HTTP noch Inferenz. Die verwendete
Loopback-URI und der 30-Sekunden-Gesamttimeout entsprechen dem Standardprofil.
Keine Änderung an der Produktimplementierung, keine tatsächlichen Benutzer-,
Firmen- oder privaten Quellen.

| Laborparameter | Tatsächlich verwendet |
| --- | --- |
| Provider | [Ollama 0.40.25](https://github.com/ollama/ollama/releases/tag/v0.40.25), offizielles Linux-amd64-Archiv SHA-256 `48dae470e2cf4a5d42d36dcf8a9364facef4bd277bf2a7a5e7518a9991d4ef99`; nur CPU-Dateien entpackt |
| Modell | [qwen2.5:14b-instruct-q3_K_M](https://ollama.com/library/qwen2.5%3A14b-instruct-q3_K_M), Model-List-ID `4d8dbee0507f`, Gewichtsdigest `ab276aaec8a716b37167d63977c10db5e29807e6a2a8b9ebfa3ba8bb20602796` (7.339.204.448 Bytes, SHA-256 geprüft) |
| Betrieb | Numerischer Loopback `127.0.0.1:11434`, `OLLAMA_NO_CLOUD=1` ([Ollama-FAQ](https://docs.ollama.com/faq)), Serverlog bestätigt deaktivierte Cloud; 100 % CPU, Kontext 2048, eine parallele Anfrage, Modell separat vorgewärmt |
| Maschine | Eigenes temporäres Labor, ca. 9,7 GiB RAM, 9 logische CPUs, kein Produktivserver und keine Benutzergeräte |

### Tatsächliche Ergebnisse

| Fall | Beobachtung | Modellaufrufe und Zeit am UI-Test |
| --- | --- | --- |
| Erste erfolgreiche Antwort | `CERULEAN-37` aus dem ausgewählten `chosen.md`, genau angebotener Referenzschlüssel; Core bindet Pfad, Source-ID und Revision; Referenzöffnung trifft dieselbe Datei, kein Speichern | 1 Aufruf, 15,0 s; echter vollständiger Stream |
| Erfolg mit finalem Prüf-Harness wiederholt | Erneut gültige JSON-Antwort und exakt zugeordnete Referenz, sichtbarer Status „inhaltlich nicht geprüft“, Speicherung nicht verfügbar | 1 Aufruf, 17,0 s; echter vollständiger Stream |
| Abbruch nach erstem realen Delta | Client-Cancellation beobachtet; Stream nicht vollständig, keine Teilantwort oder Referenz angezeigt; Serverlog meldet den Abbruch dieser Aufgabe | 1 Aufruf, 5,8 s |
| Grant-Widerruf nach erstem realen Delta | SQLite-Grant tatsächlich deaktiviert; Provider liefert später gültige JSON-Antwort mit richtigem Schlüssel und erwarteter Antwort, dennoch keine Anzeige/Referenz und keine Speicherung | 1 Aufruf, 12,5 s; echter vollständiger Stream |

Die alternative synthetische, aber **nicht ausgewählte** Quelle mit dem Decoy
`MAGENTA-99` war nie Bestandteil des tatsächlich übertragenen Prompts. Das ist
ein Nachweis der konkreten Auswahlgrenze, **kein** Nachweis genereller
Prompt-Injection-Sicherheit oder inhaltlicher Modellqualität. Die Abbruchprobe
belegt nur den beobachteten Abbruch von diesem Laborserver, nicht eine
allgemeine Zeit bis zur freigewordenen Inferenzkapazität. Der Widerruf kann
bereits vor der Entscheidung gesendeten Quelltext nicht zurückholen. Die
erste laufzeitige Anfrage umfasste laut Serverlog 184 Eingabe-/49 generierte
Tokens, rund 14,93 s nur für diese Anfrage. Es ist kein Cold-Start-, Last-, Vergleichs-
oder 64k-Kontext-Benchmark.

Der [strukturierte Prüfnachweis](evidence/issue-119-real-loopback-smoke.json)
ordnet jede Messung dem konkreten Modus zu. Der [opt-in Testpatch](evidence/issue-119-real-loopback-lab.patch)
betrifft ausschließlich die private Headless-Testdatei, nicht den normalen
Testlauf und nicht die Anwendung. Er wird nicht automatisch ausgeführt oder
ein Modell automatisch heruntergeladen.

### Reproduktion (eigener isolierter Test-Clone)

Erfordert .NET SDK 10.0.404, eine bewusst eingerichtete vertrauenswürdige lokale
Ollama-Instanz mit deaktivierten Cloud-Funktionen und genügend Platz/RAM.
Der obige Prüfstand ist kein Vorschlag, das konfigurierte Modell oder
den Server der Benutzerin/des Benutzers zu ändern. Für ein vergleichbares
Labor den genannten Modelldigest prüfen; Modell-Weights werden nicht mitgeliefert.
Nur synthetische Quellen der Test-Fixture verwenden.

In einem **neuen Clone**, nicht im Arbeitsverzeichnis des produktiven Projekts,
die Testdatei ausschließlich für die manuelle Probe ergänzen. Lade den verlinkten
Patch separat herunter und prüfe seine SHA-256
`ba5a58579c1485765e7d335c3726deb6bedc84c1186f27f4c397a9fc2fac3115`.
Die exakte Basis und der verifizierte Patch sind hier wichtig, weil der
Patch ohne Kontextzeilen erzeugt wurde.

```bash
git checkout --detach 2f552fbecc2f4b921396e893ede68201c60edad7
git apply --check --unidiff-zero /Pfad/zum/issue-119-real-loopback-lab.patch
git apply --unidiff-zero /Pfad/zum/issue-119-real-loopback-lab.patch
git hash-object tests/MaiksB.Studio.Tests/LocalChatShellHeadlessTests.cs
# Erwarteter Blob: a056f3794d27320e393874e45f5fde026b0e935c
dotnet restore MaiksB.Studio.sln --locked-mode
dotnet build MaiksB.Studio.sln -c Release --no-restore
```

Der Patch wurde in einem zweiten frischen Checkout auf denselben Git-Blob
reproduziert. Die folgende Probe setzt die lokal und bewusst gestartete
Ollama-Instanz und das vorgewärmte Testmodell voraus. Sie darf nur gegen
diese isolierte synthetische Laborinstanz ausgeführt werden. Der Modellstart
ist getrennt; die Tests lösen keinen Modelldownload aus.

```bash
export B_STUDIO_REALMODEL_TEST=qwen2.5:14b-instruct-q3_K_M
export B_STUDIO_REALMODEL_TIMEOUT=30
for action in success cancel revoke; do
  B_STUDIO_REALMODEL_ACTION="$action" B_STUDIO_REALMODEL_PROOF="$PWD/proof-$action.json" \
    dotnet test tests/MaiksB.Studio.Tests -c Release --no-build --no-restore \
    --filter 'FullyQualifiedName~PrivateRealLoopbackRagSmoke'
done
```

Damit ist der im Auftrag geforderte reale lokale Test des RAG-Transfers,
der verifizierbaren Referenz und der Abbruch-/Widerrufsgrenzen technisch
erbracht. Die früheren Stub- und SQLite-Tests decken darüber hinaus
Mehrfachauswahl, unbekannte Schlüssel, unvollständiges JSON, Revisionen
und weitere Gegenfälle ab. **Nicht** abgenommen sind der tatsächlich
vom Benutzer gewählte KI-Server oder dessen Modell/Version, native
Bedienung, allgemeine Modellqualität, semantische Suche mit echten
Embeddings und die LAN-Verbindung (#141). Das Release-Gate #11 bleibt
unverändert.
