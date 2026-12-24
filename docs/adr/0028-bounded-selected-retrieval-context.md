# ADR 0028: Begrenzter Kontext aus erneut geöffneten Suchtreffern

**Status:** Angenommen für den Core-Eingang zu #119; begrenzter Antwortablauf als unregistrierter Core-Schnitt ergänzt
**Datum:** 2026-12-14

## Kontext

Ein erfolgreiches `OpenSearchHit` belegt eine aktuelle Freigabe und einen passenden Inhalt zum Lesezeitpunkt. Es erteilt für sich allein keine Freigabe, diesen Inhalt einem späteren Modellcaller zu übergeben. Such-Snippets sind für eine erneute Verwendung ungeeignet: Sie tragen keine verlässliche Inhaltsrevision und können gekürzt sein. Modelltext darf keine Quellenidentität oder Berechtigung festlegen.

## Entscheidung

Core `BuildSelectedRetrievalContext` nimmt eine ausdrückliche Trefferliste, einen Workspace-Reader und den Host-seitig autorisierten Quellscope entgegen. Es begrenzt die Auswahl auf vier Elemente, öffnet jedes über den vorhandenen `OpenSearchHit`-Use-Case erneut und übernimmt ausschließlich den neu gelesenen Text und die Provenienz aus `OpenedSourceDocumentIdentity`. Jedes Element trägt Workspace-ID, Source-ID, relativen Pfad und exakte SHA-256-Revision. Ein Dokument darf höchstens 8 KiB UTF-8 und die Gesamtauswahl höchstens 16 KiB umfassen.

Die Operation ist atomar nach außen: Auswahlfehler, doppelte Auswahl, fremder Workspace, fehlender/entzogener Grant, Stale-Revision, Scan-/Speicherfehler, Überschreitung und Abbruch ergeben keine Elemente. Nach dem letzten Öffnen liest Core genau einmal die aktuellen Grants dieses Workspace und vergleicht für jede gepufferte Quelle Source-ID, aktiven Zustand und dieselbe Rootbindung, die beim Öffnen bestätigt wurde. Ein fehlender, mehrfach vorhandener, deaktivierter oder verschobener Grant sowie ein fehlgeschlagener oder abgebrochener Readback verwirft den ganzen Kontext. Der synthetische Fachgrenzen-Test öffnet A, hält B an, widerruft A und setzt B fort; ausschließlich die abschließende aggregierte Grant-Prüfung verhindert die Rückgabe des gepufferten A-Texts.

## Alternativen

- **Geöffnetes Dokument oder Snippet direkt wiederverwenden:** verworfen, weil die frühere Öffnung keinen aktuellen Grant und keine erneute Auswahlfreigabe belegt.
- **Mehrfach-Öffnungs-/Scanpfad neu implementieren:** verworfen; jeder Treffer verwendet den bestehenden Core-Öffnungspfad mit dessen Grant-, bounded-scan- und Revisionsprüfungen.
- **Modell, Provider oder Transport hier aufrufen:** verworfen; der Auftrag ist die Retrieval-Grenze. Versand, Providerwahl und Inferenzlokalität brauchen eine getrennte, ausdrückliche Grenze.

## Folgen und Grenzen

`GenerateAnswerFromSelectedContext` bildet einen kleinen Core-Ablauf aus genau diesem `Ready`-Ergebnis und dem vorhandenen `StreamTextModelRequest`. Er verwendet keine Such-Snippets, ruft nur die explizit benannte registrierte Provider-/Modell-Auswahl auf und ist weder im Desktop noch in einem anderen Host registriert. Dokumentinhalt und Frage werden als JSON-Stringwerte serialisiert; die vollständige UTF-8-Serialisierung einschließlich Escapezeichen und Instruktionen muss innerhalb des Promptlimits liegen, sonst erfolgt kein Provideraufruf. JSON-Abgrenzung und eine Instruktion, Quelldaten als nicht vertrauenswürdig zu behandeln, begrenzen die Datenform; sie garantieren keinen Schutz vor Prompt-Injection oder Modellfehlverhalten.

Erst nach erfolgreicher Revalidierung entstehen zufällige, laufbezogene Referenzschlüssel. Die Schlüssel werden ausschließlich auf Workspace, Source-ID, relativen Pfad und Revision der akzeptierten Core-Provenienz abgebildet. Ein Modell kann nur einen dieser Schlüssel zu einer verifizierten Fundstellenidentität auflösen. Nicht angebotene Schlüssel erscheinen getrennt als unbelegt; ohne aufgelöste Referenz oder bei einem unbelegten Schlüssel ist `HasMissingEvidence` wahr. Das Ergebnis kennzeichnet generierten Freitext zusätzlich stets als unverified. Eine verifizierte Referenz belegt die Identität und Revision der Fundstelle, nicht die Wahrheit einer Aussage. Freitext bleibt untrusted und kann weiterhin unbelegte Behauptungen oder zusätzliche Pfade enthalten; Schlüssel, Pfade, Grants oder Provenienz aus diesem Text werden nie zu autoritativen Referenzen.

Der Ablauf puffert die Antwort bis zum expliziten Streamabschluss und gibt bei Abbruch, Fehler, Antwortlimit oder ungültigem Antwort-JSON keinen Teiltext als Erfolg aus. Es gibt keine Persistenz, Logs, automatische Modellauswahl, Netzwerk-/Provideränderung oder Hostintegration in diesem Schnitt. Unmittelbar vor dem ersten Provideraufruf verlangt `GenerateAnswerFromSelectedContext` eine explizite Entscheidung über einen Host-Seam. Dessen Prüfkontext enthält ausschließlich die aktive Workspace-ID, die revalidierten Workspace-/Source-/Pfad-/Revisionsidentitäten und die explizit gewählte Provider-/Modell-ID; Frage, Prompt und Dokumenttext werden nicht übergeben. Ablehnung, Ausnahme oder Abbruch liefern ein kategorisiertes leeres Ergebnis und rufen keinen Provider auf. Es gibt keinen produktionsfähigen Default-Allow-Aufrufer; spätere Hosts müssen die Entscheidung ausdrücklich implementieren. Der Guard liegt nach Kontextaufbau und Promptlimitierung. Ein positives Prüfergebnis und die tatsächliche Übergabe der Bytes sind keine gemeinsame Transaktion: Widerruf oder Dateisystemwechsel nach dem letzten Readback und vor dem Provideraufruf können weiterhin konkurrieren. Bereits gestartete Streams werden von dieser Prüfung nicht erneut autorisiert; Atomarität oder Schutz gegen parallele lokale Schreiber wird nicht behauptet.
