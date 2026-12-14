# Issue #117: Befund zum kleinsten testbaren Embedding-Schnitt

**Stand:** 13.12.2026, geprüft auf `main` bei `3877bb1` (enthält #114).

> **Zeitbezug:** Der folgende Befund beschreibt den Ausgangsstand auf Main `3877bb1`, bevor dieser Draft den konkreten Ollama-Aufrufer ergänzt. Die Aussagen „kein Embedding-Adapter“ und „kein realer Aufrufer“ sind Baseline, nicht der Stand dieses Follow-ups.

## Befund

Der bestehende lokale Modellvertrag `ITextModelProvider` bietet Verbindungsprüfung, Modellliste und Textstreaming. Er besitzt weder eine Embedding-Operation noch einen Vertrag für Vektordimensionen. Die registrierten Ollama- und LM-Studio-Adapter implementieren diesen Textvertrag. Der vorhandene Desktop-Aufrufer sendet nach expliziter Auswahl ausschließlich den fest eingebauten synthetischen Textprompt aus #116; er übergibt keine Dokumente.

Der bestehende Quellenpfad liefert vollständige, begrenzte Markdown-Scans für `ReconcileSource` und aktualisiert den abgeleiteten FTS-Index. Es gibt keinen Aufrufer, der Embeddings erzeugt oder konsumiert, keinen Embedding-Speicher und keine Modell-/Quellrevision, anhand derer ein Embedding-Ergebnis als aktuell oder widerrufen erkannt werden könnte. Die vorhandene Workspace-/Quellenfreigabe, Epoche und Cancellation sind sinnvolle Autoritätsgrenzen, aber ihre Verwendung durch einen neuen Vektorpfad wäre noch nicht implementiert oder geprüft.

Damit fehlt dem vorgeschlagenen ersten Slice ein realer, produktiver Aufrufer. Eine nur synthetische Probe mit fest eingebettetem Ergebnis würde Chunking und Metadaten zeigen, aber weder die lokale Modellgrenze noch Rebuild/Widerruf gegen einen tatsächlich genutzten Ergebnisbestand belegen. Eine neue Embedding-API oder Speicherung ohne .NET-Kompilierung und Tests durch ihren Aufrufer wäre hier ein unbestätigtes Produktgerüst.

## Abgrenzung des nächsten sinnvollen Schritts (Ausgangsbefund)

Der aktuelle Stand trägt deshalb noch keine Embedding-Implementierung. Ein späterer Schnitt kann erneut klein gewählt werden, sobald ein konkret aufrufbarer lokaler Embedding-Adapter und dessen Modellkennung feststehen. Dann sollte ein UI-unabhängiger Use Case synthetische, explizit an Workspace und Source gebundene Eingaben verarbeiten und über den realen Aufruf getestet werden. Die Prüfung muss mindestens deterministische Segmentierung, Modell-/Versionskennung, Dimensionen und Quellrevision, Mengen-/Größenlimits, Cancellation sowie Verwerfen veralteter Ergebnisse nach Workspace-/Quellenwiderruf und Modellwechsel abdecken.

Ergebnisse gehören in einen rekonstruierbaren abgeleiteten Speicher, getrennt von autoritativen Nutzerdaten. Der bestehende FTS-Pfad bleibt dabei unverändert. Keine realen Benutzerdokumente, Cloud-/Netzwerkroute, neuen Pakete, Datenbankschema- oder UI-Änderungen sind Bestandteil dieses Befunds.

## Geprüfte Quellen

- [`ITextModelProvider`](../src/MaiksB.Studio.Core/Models/ITextModelProvider.cs): ausschließlich Chat-Textstream-Vertrag.
- [`DesktopServices`](../src/MaiksB.Studio/DesktopServices.cs) und lokale Provideradapter: Registrierung der Textprovider.
- [Architekturfreigabe](architektur-freigabe.md): bestätigt Schichtgrenzen und verlangt konkrete Use Cases statt vorsorglicher Schnittstellen.
- [Bedrohungsmodell](bedrohungsmodell.md): dokumentiert den synthetischen Prompt-/Datenfluss von #116 sowie die bestehenden Workspace-/Quellen-Widerrufsgrenzen.
- [Roadmap](roadmap.md): ordnet #117 vor semantischer Suche #118 ein; die Issue-Kriterien bleiben maßgeblich.

## Kleiner Protokollschnitt im Draft #164

Der nächste Schnitt ergänzt jetzt einen konkreten, eigenständig aufrufbaren Durchlauf: `LocalEmbeddingProbe` im Core ruft `ILocalEmbeddingProvider` auf; `OllamaEmbeddingAdapter` implementiert diesen Vertrag in Infrastructure getrennt von `ITextModelProvider` und dem Chatstream. `src/MaiksB.Studio.EmbeddingProbe` ist ein kleines Console-Programm. Es verlangt eine explizite Modell-ID, liest genau einen begrenzten Text aus stdin und schreibt nur Modell-ID, Eingabeanzahl und Dimensionen auf stdout. Es öffnet keine Datei oder Workspace.

Der Adapter nutzt das vorhandene `LocalModelProviderHttpTransport`: numerische Loopback-IP, bekannte Pfad-Allowlist, Proxy aus, Redirects aus, Cancellation/Timeout und höchstens 1 MiB JSON-Antwort. Vor dem Embedding prüft er den exakten Modellnamen über `/api/tags` und `/api/show`, verwirft bekannte Remote-Metadaten und verlangt die `embedding`-Capability. `/api/embed` sendet explizit `truncate: false` sowie bei Bedarf `dimensions`. Modellantwort, Vektoranzahl, Dimensionsgleichheit/-grenze und endliche Werte werden geprüft. Das ist eine lokale API-Policy-Prüfung, keine Attestierung des Prozesses am Loopback-Port oder eine Garantie über Ollamas Serverlogs/Inferenzort; für reale Nutzung bleiben Cloud-Funktionen auf dem Server auszuschalten.

Der reproduzierbare Integrationstest ruft den Core-Use-Case und den konkreten Adapter mit synthetischen Strings über einen kontrollierten in-process `HttpMessageHandler` auf. Er sendet keine echten HTTP-Verbindungen. Der kopierbare CLI-Aufruf mit synthetischer Eingabe lautet:

```sh
printf '%s' 'synthetic input' | dotnet run --project src/MaiksB.Studio.EmbeddingProbe -- --model 'embeddinggemma:latest'
```

`embeddinggemma:latest` ist hier eine Beispiel-Modell-ID und muss durch die explizite ID eines lokal installierten Embedding-Modells ersetzt werden. Es wurde kein Ollama-Server installiert oder live aufgerufen. Der Testpfad prüft Request-Protokoll, Modellklassifikation, Antwortform, Grenzen, Cancellation/Timeout und Redirect-Ablehnung.

### Verifikation dieses Draft-Standes

Am exakten Branch-Ausgangspunkt `c88a5271bf357c7c8bd3fdd9ebc4ef1d14e82b40`, auf Main `3877bb1741cb8022aa75eb77d946918b56490d49`, wurde mit .NET SDK `10.0.404` und dem vorhandenen NuGet-Cache gearbeitet. Vor Restore/Build waren im normalen Workspace-Dateisystem rund 6,25 GB frei und über 517.000 Inodes frei (Richtwert 3 GiB erfüllt). Verwendete Opt-outs: `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_NOLOGO=1`, `AVALONIA_TELEMETRY_OPTOUT=1`; kein `/dev/shm`, keine Installation und keine zusätzlichen Pakete.

- `dotnet restore MaiksB.Studio.sln --locked-mode`: erfolgreich, alle Projekte bereits wiederhergestellt.
- `dotnet build MaiksB.Studio.sln -c Release --no-restore`: erfolgreich, 0 Warnungen, 0 Fehler.
- `dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj -c Release --no-build --no-restore --filter 'FullyQualifiedName~LocalEmbeddingProbeTests'`: 15/15 bestanden.
- `dotnet test MaiksB.Studio.sln -c Release --no-restore`: 414/414 bestanden (120 Core- und 294 Integrationstests).
- `dotnet run --project src/MaiksB.Studio.EmbeddingProbe -c Release --no-build -- --help`: Exitcode 0; CLI-Hilfe über den tatsächlichen Programmeinstieg.

Der zusätzliche Negativtest `ProbeRejectsProviderResultReturnedAfterCallerCancellation` löste den Aufrufer-Token im Fake-Provider aus und gab danach trotzdem einen formal gültigen Vektor zurück. Vor der Korrektur schlug der Test wie erwartet fehl (`Assert.ThrowsAny()` meldete „No exception was thrown“). Nach der Cancellation-Prüfung unmittelbar nach dem Provider-`await` bestand derselbe Test; die komplette Probe-Suite und der vollständige Solution-Testlauf bestanden anschließend ebenfalls.

Die Testantworten kamen ausschließlich vom in-process Testdouble; die CLI hat keinen Ollama-Endpunkt kontaktiert. Die bestehenden Tests melden zusätzlich, dass `VSTEST_ARTIFACTS_DIRECTORY` fehlt und deshalb ein benutzerprivates temporäres Verzeichnis genutzt wurde. Das betrifft Testartefakte, nicht Eingaben oder Nutzerdaten.

**Historischer Stand von #164 (vor dem Folge-Draft unten):** Der Protokollschnitt #164 selbst enthielt noch kein deterministisches Chunking und keine Dokument-/Modellrevisionsbindung. Das Folge-Draft unten ergänzt inzwischen einen synthetisch aufgerufenen Chunking-Use-Case mit Dokumentrevision und expliziter Modellrevision. Weiter offen bleiben ein rekonstruierbarer Embedding-Speicher, Rebuild/Widerruf in echten Workspaces, Ergebnisverwerfung nach Workspace-/Source-Wechsel, Modellwechsel und eine feste Qualitäts-/Recall-/Laufzeitvergleichsfixture gegen FTS. FTS, Workspace-Schema, reale Workspace-Daten und UI bleiben unverändert. Keine weiteren Providerimplementierungen und keine Pakete.

## Folge-Draft: konkreter Dokument-Use-Case nach #164

Auf `main` `cf005ce63ac63d083de7f89fff01e8e0bc714274` ergänzt `EmbedDocument` im Core den nächsten begrenzten Aufruf. Der Aufrufer gibt `WorkspaceId`, kanonische Source-ID, den synthetischen Text sowie die explizite Modell-ID und Modellrevision direkt hinein. Der Use Case segmentiert den Text, übergibt genau diese Segmente an den bestehenden `ILocalEmbeddingProvider` und ruft darüber den validierenden `LocalEmbeddingProbe` auf. Erst nach dessen Prüfung von Modell-ID, Vektoranzahl, Dimensionsgleichheit und endlichen Werten verbindet er Vektoren und Metadaten in `DocumentEmbeddingResult`.

Die eine Segmentgrenze ist **höchstens 2048 Unicode-Skalarwerte pro Segment und höchstens 8 Segmente pro Dokument**. Das begrenzt den Text auf 16384 Unicode-Skalarwerte, nicht auf eine Tokenzahl. Skalargrenzen werden mit `Rune.DecodeFromUtf16` erkannt; Positionen sind explizit UTF-16-Offsets (Start inklusive, Ende exklusiv). Ungültige UTF-16-Sequenzen, darunter unpaired Surrogate, werden abgewiesen. Leerer Text liefert null Segmente ohne Provideraufruf. Ein nichtleerer Text über der Grenze wird vor dem Provideraufruf abgewiesen. Die bestehenden Requestlimits begrenzen zusätzlich die UTF-8-Bytes und Vektordimensionen des Providerprotokolls.

Whitespace-Regel: Jeder deterministische Textabschnitt bleibt mit exaktem Originaltext und Originaloffset im Ergebnis, sodass die geordnete Konkatenation aller Segmenttexte den Originaltext byte-/zeichengetreu rekonstruiert. Abschnitte, für die `string.IsNullOrWhiteSpace` gilt, werden bewusst nicht an den Provider gesendet und erhalten bewusst keinen Vektor (`Vector.Count == 0`). Ein ausschließlich aus Whitespace bestehendes Dokument behält daher seine Segmente, ruft den Provider nicht auf und hat Dimension 0. Gemischte Dokumente betten die übrigen Segmente normal ein; Whitespace-Abschnitte bleiben in der Rückverfolgung, erhalten aber keinen Vektor. Der allgemeine Providervertrag bleibt unverändert und lehnt Whitespace-Eingaben weiterhin ab.

`DocumentRevision` berechnet die vorhandene SHA-256-Revision aus genau dem übergebenen Text. Wenn ein Provideraufruf stattfindet, kommt `ModelId` aus dessen validierter Antwort. Bei leerem oder ausschließlich aus Whitespace bestehendem Dokument wird kein Provider aufgerufen; `ModelId` ist in diesem Fall nur die explizit angeforderte ID und keine geprüfte Providerkennung. `ModelRevision` wird immer als explizite Provenienzangabe vom Aufrufer mitgegeben; die synthetische Fixture nutzt `fixture-revision-7`. Der Wert wird nicht als Providerattestierung oder Modellname ausgegeben. Das Ergebnis bindet beide Modellkennungen, Workspace-/Source-ID, Dokumentrevision, Segmentposition und Vektor zusammen, bleibt aber transient und wird nirgends gespeichert.

Die Tests in `tests/MaiksB.Studio.Core.Tests/EmbedDocumentTests.cs` rufen `EmbedDocument.ExecuteAsync` mit synthetischen IDs/Texten und einem in-process `ILocalEmbeddingProvider`-Fake auf. Sie prüfen Mehrfachsegmentierung und Reconstruction, stabile Wiederholung, Emoji an der Segmentgrenze ohne Surrogatteilung, leeren und überlangen Text, reine Whitespace-Segmente sowie vollständige Whitespace-Dokumente, Provideraufrufe und Metadaten sowie Cancellation vor und nach dem Provider-`await`. Ein zusätzlicher Negativfall prüft ein unpaired Surrogate; alle negativen Fälle stoppen vor Ausgabe beziehungsweise Vektorübernahme.

**Nicht geprüfte Scope-Grenze:** Diese Übergabe prüft weder vorhandene `IWorkspaceSession`- oder Source-Grant-Freigaben noch Epochen/Widerruf. `WorkspaceId` und Source-ID sind hier explizit gebundene Metadaten, keine Berechtigung. Der synthetische Aufrufer hat keinen realen Workspace-Zugriff. Es wird keine selbst erfundene Autorisierung eingeführt. Echtes Workspace-Laden, verspätetes Ergebnisverwerfen nach Widerruf, Persistenz/Rebuild, Modellwechsel und FTS-Vergleich bleiben Folgearbeit aus #117. Kein Dateilesen, kein HTTP-/LLM-Aufruf, keine DB-, UI-, FTS- oder Paketänderung.

## Verwerfungsprobe für verspätete Ergebnisse (Folgeschnitt auf Main `5abf8183`)

Der integrierte Core-Use-Case `EmbedDocument` hat weiterhin keinen produktiven Workspace-Aufrufer und keinen Speicher-/Indexport. Er erhält vom Aufrufer Text und IDs; diese Werte prüfen weder eine Freigabe noch deren Aktualität. Ein produktiver Validator oder neuer Datenpfad würde hier ohne Aufrufer nur tote Architektur schaffen. Dieser Schnitt ergänzt daher ausschließlich eine synthetische Verwerfungsprobe und hält die offene Integrationsgrenze fest.

`EmbeddingDiscardBoundaryTests` verwendet `EmbedDocument` mit einem kontrolliert verzögerten `ILocalEmbeddingProvider`, einem synthetischen `IWorkspaceSourceGrantReader`, expliziten Workspace-/Quellenepochen und einem nur im Test vorhandenen Sink. Der Fake wartet auf ein Freigabesignal und ignoriert Cancellation absichtlich, sodass er auch nach einem Abbruch eine formal gültige Modellantwort zurückgeben kann. Die positive Probe akzeptiert ein Ergebnis nur bei unverändertem Owner, passender Epoche und weiterhin aktivem exakt gebundenem Grant. Drei getrennte Negativproben isolieren die Kriterien: (1) Cancellation bei unverändertem Workspace, Grant und Epochensnapshot lässt den verspätet antwortenden Provider nicht bis zum Sink gelangen; (2) bei gleicher Workspace-ID, Source-ID, Root und Quellenepoche wird ausschließlich `IsEnabled` des aktuellen Grants geändert, ohne Cancellation, und die Grantprüfung verwirft das zurückgekehrte transiente Ergebnis; (3) bei unverändert gültigem Grant und ohne Cancellation ändert sich ausschließlich die Quellenepoche, und die Epochenprüfung verwirft das Ergebnis. Jede gestartete Operation und jeder blockierte Fake werden mit begrenzten Await-Zeiten beobachtet und im Fixture-Dispose abgebrochen/freigegeben.

Die beiden neuen Scope-Gegenproben wurden zusätzlich jeweils durch temporäres Entfernen genau ihres Testprädikats geprüft: ohne `SourceGrant.IsEnabled` scheiterte der Grant-Fall an `Assert.False` (tatsächliches Ergebnis `true`); ohne Vergleich der Quellenepoche scheiterte der Epoch-Fall ebenso. Beide zielgerichteten Mutationstests waren damit rot. Die Prädikate wurden danach wiederhergestellt; die endgültige Datei enthält keinen Mutationstest-Hilfscode und keine produktive Änderung.

Diese Fixture prüft den Vertrag der bestehenden Bausteine, nicht die Autorisierung eines produktiven Embedding-Pfads. Ihr Sink und die erneute Grant-/Epoch-Prüfung sind Testcode und dürfen nicht als implementierter Application-Use-Case interpretiert werden. Es gibt in der Probe keinen Speichercommit. Die konkrete offene Grenze für einen späteren Verbraucher bleibt die Zeit **nach dessen letzter Grant-/Epoch-Prüfung und vor dem tatsächlichen Speicher-/Indexcommit**: Ein Widerruf oder Ownerwechsel kann in diese Lücke fallen. Grant-Store, abgeleiteter Speicher und Quellenowner teilen keine Transaktion; diese Prüfung belegt weder atomare Aufnahme noch eine Garantie über bereits zugelassene Commits. Cancellation hilft nur als Abbruchsignal und verleiht oder entzieht für sich allein keine Berechtigung. Workspace-/Source-IDs, Revisionen und Modelllabels sind Bindungs-/Provenienzwerte, keine Autoritätsnachweise.

Eine belastbare produktive Übernahme bleibt offen, bis ein konkreter Aufrufer feststeht und ein gemeinsamer Commit-Vertrag definiert ist: welcher Besitzer die Workspace-/Source-Epochen erfasst, wie aktuelle Grants gegen die exakte Rootbindung revalidiert werden, wie ein Widerruf neue Übernahmen gegenüber bereits zugelassenen Transaktionen schließt, und welche Nicht-Atomaritätsgrenze zwischen Grant und abgeleitetem Speicher akzeptiert wird. Bis dahin gibt es weiterhin weder reale Workspace-/Dateizugriffe noch Embedding-Speicher, Rebuild, FTS-Änderungen oder produktive Verwerfungsbehauptungen.
