# ADR 0027: Autorisierung und Ausgabefluss eines späteren MCP-Clients

- Status: **Anforderungen für einen späteren Anschluss vorgeschlagen; kein echter MCP-Client implementiert oder freigegeben**
- Datum: 2026-12-07
- Scope: Grenzen für eine mögliche Anbindung eines realen MCP-Clients; keine Änderung an #72-Forschungs-Host, Grants oder Quellklassen
- Bezug: Issue #91; lokale Quellen-Vertrauensgrenze siehe [ADR 0026](0026-quelldateien-vertrauensgrenze.md)

## Kontext

Der bestehende MCP-Host aus #72 ist eine synthetische Suchprobe mit fest gebundenem Fixture-Scope. Sie demonstriert ausgewählte Core-Suchprüfungen, aber keine Autorisierung eines echten Clients oder realer Benutzerworkspaces. Dieses Dokument nimmt keine solche Anbindung vorweg.

STDIO beschreibt einen lokalen Transport zwischen Prozessen. Sobald der Client Ausgaben erhält, kann der Client sie verarbeiten, protokollieren, speichern, weiterleiten oder an ein lokales bzw. cloudbasiertes Modell geben. Ein lokaler Prozess und ein lokales STDIO-Kabel beweisen daher nicht, dass Daten beim B-Studio-Host bleiben.

## Vorgeschlagene Anforderungen vor einem echten Anschluss

Ein eigener Entwurf und eine ausdrückliche Produktprüfung müssen vor Implementierung mindestens festlegen:

1. **Client:** welcher konkrete Client beziehungsweise welche Clientinstanz zugelassen ist, wie die Person seine Verbindung und fortdauernde Berechtigung erkennt und widerruft. Ein Anzeigename oder MCP-Tool-Schema ist keine Identität und keine Autorisierung.
2. **Workspace:** welcher geöffnete Workspace für diesen Client freigegeben wird. Workspace-Wechsel oder eine veraltete Workspace-Referenz dürfen nicht still auf einen anderen Workspace übergehen.
3. **Quellen:** welche explizit freigegebenen Source-IDs der Client verwenden darf. Der Host muss bei jeder Operation die aktuelle autoritative Freigabe prüfen und Scope/Widerruf auch nach asynchroner Arbeit beachten. Leerer Scope darf niemals „alle Quellen“ bedeuten.
4. **Ausgaben:** welche Felder der Client erhalten darf – beispielsweise relative Fundstelle, Revision, Metadaten, Auszug oder Dokumentinhalt – sowie passende Mengen-, Größen- und Zeitlimits. Die Freigabe für Suche ist keine automatische Freigabe für vollständige Inhalte.
5. **Datenfluss nach der Übergabe:** bevor die Verbindung aktiviert wird, müssen sichtbare Information und Produktentscheidung berücksichtigen, ob der Client Abfragen oder Antworten speichert, protokolliert, weiterleitet oder an Modelle beziehungsweise Cloud-Dienste sendet. B-Studio kann eine bereits an den Client übergebene Ausgabe nicht durch die lokale STDIO-Verbindung daran hindern.
6. **Widerruf und Fehler:** festlegen, wie Client-, Workspace- oder Source-Widerruf laufende und spätere Antworten stoppt, wie begrenzte Ausgaben durchgesetzt werden und wie sichere Fehler ohne Dokumentinhalt oder absolute private Pfade erscheinen.

Dokumentinhalte und Client-/Modelltext bleiben Datenmaterial. Sie dürfen weder Grants noch Workspace-, Quellen- oder Ausgabeberechtigungen erweitern. Die Autorisierung muss im Host/Core-Pfad liegen; Toolbeschreibungen, Prompts und UI allein sind keine Schutzgrenze.

## Grenzen und Abnahme

Die Anforderungen hier behaupten nicht, dass jede Clientidentität oder nachgelagerte Route technisch verifizierbar ist. Vor Implementierung müssen erreichbare Client-/OS-Garantien, nicht kontrollierbare Weitergabe, Nutzerinformation und fail-closed-Verhalten konkret bewertet und getestet werden. Eine spätere Integration erhält ein eigenes Issue und ändert diese ADR nur nach gesonderter Review.

Diese ADR schließt weder #11 als Release-Gate noch die technische Dateisystemgrenze aus [ADR 0026](0026-quelldateien-vertrauensgrenze.md). Sie ergänzt keine echte MCP-Verbindung, neue Source-Klasse oder Produktfreigabe.
