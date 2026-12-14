# ADR 0028: Begrenzter Kontext aus erneut geöffneten Suchtreffern

**Status:** Angenommen für den Core-Eingang zu #119
**Datum:** 2026-12-14

## Kontext

Ein erfolgreiches `OpenSearchHit` belegt eine aktuelle Freigabe und einen passenden Inhalt zum Lesezeitpunkt. Es erteilt für sich allein keine Freigabe, diesen Inhalt einem späteren Modellcaller zu übergeben. Such-Snippets sind für eine erneute Verwendung ungeeignet: Sie tragen keine verlässliche Inhaltsrevision und können gekürzt sein. Modelltext darf keine Quellenidentität oder Berechtigung festlegen.

## Entscheidung

Core `BuildSelectedRetrievalContext` nimmt eine ausdrückliche Trefferliste, einen Workspace-Reader und den Host-seitig autorisierten Quellscope entgegen. Es begrenzt die Auswahl auf vier Elemente, öffnet jedes über den vorhandenen `OpenSearchHit`-Use-Case erneut und übernimmt ausschließlich den neu gelesenen Text und die Provenienz aus `OpenedSourceDocumentIdentity`. Jedes Element trägt Workspace-ID, Source-ID, relativen Pfad und exakte SHA-256-Revision. Ein Dokument darf höchstens 8 KiB UTF-8 und die Gesamtauswahl höchstens 16 KiB umfassen.

Die Operation ist atomar nach außen: Auswahlfehler, doppelte Auswahl, fremder Workspace, fehlender/entzogener Grant, Stale-Revision, Scan-/Speicherfehler, Überschreitung und Abbruch ergeben keine Elemente. Erst wenn jedes Element revalidiert ist, gibt Core den unveränderlichen Kontext zurück. Der synthetische Fachgrenzen-Test übergibt ausschließlich `Ready`-Ergebnisse an seinen Stub-Caller und bestätigt, dass abgelehnte Daten keinen Eingang erreichen.

## Alternativen

- **Geöffnetes Dokument oder Snippet direkt wiederverwenden:** verworfen, weil die frühere Öffnung keinen aktuellen Grant und keine erneute Auswahlfreigabe belegt.
- **Mehrfach-Öffnungs-/Scanpfad neu implementieren:** verworfen; jeder Treffer verwendet den bestehenden Core-Öffnungspfad mit dessen Grant-, bounded-scan- und Revisionsprüfungen.
- **Modell, Provider oder Transport hier aufrufen:** verworfen; der Auftrag ist die Retrieval-Grenze. Versand, Providerwahl und Inferenzlokalität brauchen eine getrennte, ausdrückliche Grenze.

## Folgen und Grenzen

Dokumentinhalt bleibt untrusted Datenmaterial. Diese Grenze interpretiert oder führt Inhalt nicht aus und akzeptiert keine Quellenbelege aus Modelltext. Das Ergebnis ist transient, nicht persistiert, und bewirkt keinen Versand. Es gibt keine gemeinsame Transaktion über mehrere einzelne Grant-Lese-/Scanvorgänge und keine Garantie gegen Änderungen durch konkurrierende Fremdprozesse nach der Prüfung. Ein künftiger Caller muss `Ready` verlangen und weiterhin eigene Versand-/Providerbedingungen erfüllen.
