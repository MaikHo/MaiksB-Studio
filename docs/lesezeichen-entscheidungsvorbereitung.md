# Entscheidungsvorbereitung: Lesezeichen (#64)

**Status: Vorschlag, nicht zur Implementierung freigegeben.** Bezug: [#64](https://github.com/MaikHo/MaiksB-Studio/issues/64), [#8 Migration](https://github.com/MaikHo/MaiksB-Studio/issues/8), [#6 Backup](https://github.com/MaikHo/MaiksB-Studio/issues/6), [#7 Restore](https://github.com/MaikHo/MaiksB-Studio/issues/7). Analyse am Stand `82bd2170…`; #26 und #11 bleiben unverändert.

## Empfehlung

**Erst die versionierte Schemaänderung (#8) abnehmen; dann, nur nach Freigabe, #64 klein und dauerhaft umsetzen. Vor regulärer Nutzung mit unersetzlichen Lesezeichen müssen Backup und Restore (#6 → #7) abgenommen sein.** Kein Index, Key-Value-Kurzweg oder absoluter Dateipfad als Lesezeichen-Speicher. Wenn wir #6/#7 noch nicht liefern wollen, bleibt #64 ein isolierter Test mit Wegwerfdaten oder wartet.

| Alternative | Vorteil | Warum / wann |
| --- | --- | --- |
| Typisierte Tabelle in der autoritativen `workspace.sqlite` | Eine Workspace-Akte, Rebuild des Index löscht keine Nutzerdaten. Add/List/Open/Remove können geordnet und geprüft werden. | Empfehlung nach #8. Eine gezielte Tabelle mit Zugehörigkeit zur Quelle und eindeutiger relativer Referenz. |
| Nur temporäres Lesezeichen | Kein Schemaeingriff, Bedienprobe. | Erfüllt #64 nicht; darf nicht als dauerhaft ausgegeben werden. |
| Speicherung in FTS, allgemeinen Einstellungen oder separater unkoordinierter Datei | Am Anfang weniger Schemaarbeit. | Schlechter für Restore, Scope, Migration und konsistente Freigabeprüfung; FTS bleibt abgeleitet. |

## Fachlicher Mindestumfang

- Ein bereits bewusst geöffnetes, berechtigt dargestelltes Dokument merken, lokale Einträge anzeigen, wiederöffnen und entfernen. Vorschlag: zuerst Browse, Link und Zurück; Suche nur aufnehmen, wenn der Suchtreffer ebenfalls ein aktuell geprüftes geöffnetes Dokument als dieselbe Typgrenze liefert. Keine Ordner, Pfadheuristik, Anker, Notizen, Exporte oder beliebige URLs.
- Identität: Workspace über die validierte Akte, opaque `SourceId`, kanonischer relativer Pfad und Digest des tatsächlich dargestellten Inhalts. [DocumentRevision](../src/MaiksB.Studio.Core/Search/OpenSearchHit.cs) vorhandenen Content-Digest prüfen/wiederverwenden; er ist keine Inode- oder Rohdatei-Identität. Kein Dokumenttext und kein absoluter Quellenpfad duplizieren. Dieselbe Datei in einer anderen Quelle oder anderem Workspace bleibt ein anderer Bezug.
- Beim Speichern aktive Freigabe und Workspace in derselben Store-Transaktion prüfen; ein altes UI-Signal ist kein Autorisierungsnachweis. Beim Öffnen einen **frischen** Kandidaten ermitteln, nicht auf die früher gespeicherte Länge vertrauen. Den vorhandenen sicheren Browse-Pfad nutzen und die gelesene Revision vor Präsentation prüfen. Ein erneuter Listenlauf belegt Abwesenheit nur bei vollständiger, nicht mehrdeutiger Liste. Kein Fallback auf gleichen Namen, anderen Workspace, Index oder früheren Text.
- Geändert, nach vollständiger Prüfung fehlend, nicht verfügbar und widerrufen getrennt ausweisen. Vorschlag für #64: Änderung zeigt keinen neuen Text als altes Lesezeichen; bewusst erneut im normalen Browse öffnen und neu merken. Die bestehende Freigabelogik kann dieselbe Source-ID nach expliziter Wiederfreigabe desselben Roots wiederverwenden. Vor #64 ausdrücklich entscheiden: Genügt dann eine aktuelle Freigabe plus identischer Digest oder soll ein altes Lesezeichen separat bestätigt werden? Ohne persistent nachprüfbare Grant-Historie keine solche Garantie versprechen.

## Abhängigkeit und Abnahme

1. **#8 vor #64:** Gegenwärtig validieren Workspace- und Index-Datei Rollen, Workspace-ID, Tabellenform und Schema. Entscheidung: Versionsführung pro Rolle oder bewusst beide Rollen migrieren. Echte versionierte Alt-Fixtures, Downgrade-Verweigerung, transaktionaler Rollback von Schema plus Version je Datei, Neustart bei teilweiser Migration und unveränderte fremde/ungültige Dateien. Keine Zusage einer gemeinsamen atomaren Änderung zweier SQLite-Dateien.
2. **#64 erst dann, falls freigegeben:** Core-Tests für Revision, Widerruf, nicht kooperativen alten Lauf, gleiche Dateilänge bei geändertem Inhalt sowie unvollständiges Listing. SQLite-Integration für Neustart, Workspace-/Quellenisolation und FTS-Rebuild. Headless-Verhalten für zwei Quellen mit gleichem Dateinamen, Wechsel des Workspaces, Commands und DE/EN. Eigenes Use Case/Workspace-Port nur an der echten fachlichen Grenze; keine SQL-/Dateisystemverantwortung im `SourceBrowserViewModel`.
3. **#6 → #7 vor Alltagsnutzung:** Konsistenter autoritativer SQLite-Snapshot, kein einfaches Kopieren einer live geschriebenen WAL-Datenbank. [Microsoft.Data.Sqlite Backup API](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/backup) als Mechanismus prüfen; eine Sicherung kann Schreibvorgänge blockieren und ist kein plattformweiter Snapshot. Restore zunächst in Staging validieren, unveränderte Ausgangsdaten bei Abbruch, klare belegte Rollback-Regel, Index der wiederhergestellten Akte neu ableiten. Alte Sicherung darf still widerrufene Grants nicht wieder aktivieren; Restore-Policy bzw. Erneuerung der Quellenfreigaben vorab entscheiden.

**Zu entscheiden:** (A) nur vorhandene Browse-Einstiege oder auch geprüfte Suche; (B) Verhalten nach expliziter Wiederfreigabe; (C) #64 vor #6/#7 ausschließlich als Wegwerf-Pilot oder erst danach. Das Live-TOCTOU-Risiko zwischen Prüfung und Dateizugriff bleibt in #26 und wird durch Digest, Backup oder gute Tests nicht beseitigt.
