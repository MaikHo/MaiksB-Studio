# ADR 0030: Aktive Wissenspflege – Schreibgrenze, Editor und Konflikte

**Status:** Produktanforderung beschlossen ([#258](https://github.com/MaikHo/MaiksB-Studio/issues/258)), Quellmodus/Grant-Migration integriert (#265/#266). Edit-Open als integrierter Leseschnitt (#267) zu [#259](https://github.com/MaikHo/MaiksB-Studio/issues/259) / #260; separate neue Kopie (#268) integriert, direkte Originalmutation ohne sicheren exklusiven Zugriff gesperrt. Der nachstehende historische Ausgangszustand wird durch die Statuszeile und die folgenden Stufen eingeordnet.

**Datum:** 25.12.2026. **Ist-Basis:** Main `363f37455f7681c2a5285b1f0d0a5aa4769f6c9f`, Avalonia 11.3.9, .NET 10. Kein Stackwechsel und keine Binärfreigabe.

## Kontext und Entscheidung

[ADR 0024](0024-read-only-source-browsing.md), [ADR 0025](0025-safe-relative-markdown-navigation.md) und [ADR 0026](0026-quelldateien-vertrauensgrenze.md) beschreiben den existierenden lesenden Browser und die ausdrücklich begrenzte Vertrauensentscheidung für v1. Der Scanner prüft Typ/Pfad vor Open; dies isoliert nicht gegen gleichzeitige lokale Manipulation. Zum ursprünglichen Entwurfsstand trug `SourceGrant` SourceId, Root, IsEnabled, Formats, Generation, **keinen Schreibmodus**. `IWorkspaceSourceGrantReader` und `IMarkdownSourceBrowser` bleiben lesend, `IWorkspaceReconciliationSession` schreibt nur abgeleitete Indexdaten. Die bestehende SQLite-Notiz-Revision und NoReplaceFilePublisher für Export/Snapshot sind keine Compare-and-swap-Autorität für bestehende Quelldateien. Diese Trennung bleibt bestehen.

Die neue Funktion ist ein eigenständiges, menschlich ausgelöstes Editor-/Dokumentverwaltungsmodul. Das persistente Grant-Konzept wird um einen geschlossenen Modus ReadOnly/ReadWrite ergänzt (Migrationsdefault zwingend ReadOnly). Ein vorhandener oder neuer Import gibt niemals ohne separate ausdrückliche Aktivierung Schreibrecht. Ältere Workspace-Snapshots werden nicht zu schreibenden Quellen; Restore übernimmt keine aktive alte Freigabe. Aktivierung/Entzug erfolgt als expliziter Core-Use-Case mit der vorhandenen Workspace-/Source-Identität und verbindlicher Versionsänderung; bei unklarer Version, deaktiviertem Grant oder mehrdeutiger Zuordnung fail-closed. Kein zusätzliches Schatten-Grant-Verzeichnis. Das Design einer Migration muss Autoritäts- und Indexrolle, bisherige Grants, Regrant, Restore und Schema-Kompatibilität sämtlicher Lesepfade prüfen.

**ReadWrite ist notwendig, aber nicht ausreichend.** Nur eine konkrete menschliche Aktion in der aktiven Session kann einen begrenzten Mutation-Auftrag mit Workspace, Quelle, Generation, kanonischem Ziel und erwarteter Revision freigeben. Kein Access Mode aus Modell-Ausgabe oder Dokumentinhalt. Der lesende MCP-Host erhält keinen Mutationsport. Modell-/Tool-Aufrufe, Vorschau, Search, Watcher und Reindex dürfen weder Quelldateien/-verzeichnisse verändern noch die Grant-Autorität erweitern. Der vorhandene Schreibpfad für den abgeleiteten Index bleibt im autorisierten Lifecycle erhalten.

**Eigentümerentscheidung 27.12.2026:** Direkte Bearbeitung der explizit schreibberechtigten Originaldateien bleibt zwingend. Ein separater von B-Studio verwalteter Arbeitsordner ist kein Ersatz für diese Anforderung ([#258, Entscheidung](https://github.com/MaikHo/MaiksB-Studio/issues/258#issuecomment-8131008829)). Die Sperre bei nicht nachgewiesener sicherer Exklusivität bleibt bestehen. Eine ausdrücklich gewählte neue Kopie bleibt ein separater vorhandener Vorgang, keine Erfüllung des Original-Save-Kriteriums.

## Modulgrenzen und alleiniger Rohtext

```mermaid
flowchart TD
  U[Explizite Benutzeraktion] --> E[Editor-View und Editor-VM]
  E --> B[Quelltextbuffer mit Dirty-State]
  B --> P[Inerte Markdown-Vorschau]
  E --> C[Core-Use-Case: Freigabe und Revision]
  C --> A{Aktueller ReadWrite-Grant und sichere Mutation?}
  A -->|Nein / Konflikt| D[Entwurf behalten, verständlicher Status]
  A -->|Ja, belegter Operationsvertrag| I[Infrastructure: gebundener Dateisystemport]
  I --> V{Wirkung verifiziert?}
  V -->|Nein / unbekannt| D
  V -->|Ja| R[Vorhandene Reconciliation / Lifecycle]
```

Textalternative: Der Editor verwaltet nur Rohtext, Dokumentidentität, Revision, Dirty-State und Ansichtsmodus; die Vorschau liest daraus und kann weder Text noch Grants verändern. Core koordiniert explizite Save-/Create-/Move-/Delete-Use-Cases über schmale technische Ports. Erst eine bestätigte Dateiwirkung darf bestehende Reindex-/Invalidierungspfade auslösen. Keine neue Indexarchitektur, keine direkte Datei-/SQLite-Orchestrierung in View oder ViewModel.

Ein Texteditor darf **keine** Markdown-Parsing-Rückserialisierung beim Speichern verwenden. Quelltext, Vorschau allein und Split View (links Rohtext/rechts abgeleitet) gehören zur selben Dokumentidentität. Vorschau bleibt mit bestehendem Markdig-Renderer und seinen inerten Grenzen; ungespeicherte Links sind weder neue Quellen noch neue Navigationsautorität. Formatierungswerkzeuge, wenn später vorhanden, führen nur ausdrücklich angeforderte Textoperationen aus. Unbekannte Syntax und Formatzeichen bleiben unverändert. Kein Autosave der Quelldatei als Standard.

## Revision, Kodierung und Editierzustand

Die vorhandene Suchrevision (SHA-256 des dekodierten Textes) ist eine Referenzidentität, nicht zwingend eine exakte Byte-Revision. Für Mutationen zusätzlich Byte-Revision und plattformspezifische Datei-/Elternidentität aus explizitem Edit-Open, UTF-8-Validierung ohne stillen Ersatz, BOM-Status und bestehende Zeilenenden erfassen. Ein unveränderter Buffer darf nicht neu geschrieben werden. Bei nicht unterstützter Kodierung oder nicht verlustfrei repräsentierbarem Zustand bleibt die Datei lesend oder es bedarf einer separaten ausdrücklich gewählten Export-/Konvertierungsaktion; keine stillschweigende Normalisierung. Neu erzeugte Dateien bekommen einen dokumentierten UTF-8-Default; bestehende gemischte Zeilenenden sind Teil der Textgestalt, nicht per Save zu harmonisieren.

`Conflict` (abweichende Revision oder Dateiidentität), `Missing`, `NotAuthorized`, `Unsupported`, `Cancelled`, `Failure`, `Committed` und `OutcomeUnknown` sind unterschiedliche Zustände. Ein fehlerhafter oder unklarer Save löscht weder Buffer noch letzte verifizierte Dateiversion, meldet keinen Erfolg und startet keinen blinden Retry. Vor Verschließen/Dokument-/Workspacewechsel ungespeicherte Änderungen bewusst speichern, verwerfen oder Wechsel abbrechen. Lokale Crash-Entwürfe sind separate private Workspace-Daten, keine Kopie in der Quellwurzel und keine Autorität; Entwürfe müssen an Source/Revision gebunden, geschützt und ausdrücklich wiederaufgenommen/verworfen werden. Umfang, Aufbewahrung und Restore-Auswirkungen werden in #261 geprüft. Kein Modell/MCP/Index erhält ungespeicherten Text automatisch.

## Dateisystemgrenze und Alternativen

1. Lexikalische Pfadprüfung allein, vorab Hash prüfen und dann `File.Move(...overwrite: true)` – abgelehnt: fremder Prozess kann zwischen Readback und Rename einen neuen Stand oder ein anderes Ziel einsetzen.
2. Gebundene Wurzel/Elternhandles, no-follow Pfadauflösung, Dateiidentität, Rechte/Generation und reservierte Staging-Datei am Zielvolume – geeigneter Untersuchungsansatz, keine allgemeine Race-Garantie. Geschützte Verzeichnisse/Dateien (.git, Secrets, andere Workspace-/Quellwurzeln, Symlink/Reparse, Sonderdateien, nicht unterstützte Mounts/Hardlinks usw.) müssen auch unter gleichzeitiger Änderung abgewiesen werden. Unbekannte Plattform-/FS-Eigenschaft ist kein Fallback zur unsicheren Pfadöffnung.
3. No-replace für Neuanlage/Bewegung in ein neues Ziel – getrennt vom Ersetzen. Existierender Zielname ist Konflikt, nie still überschreiben. Bestehende `NoReplaceFilePublisher`-Semantik ist nur Ausgangspunkt; ihre aktuelle Export-Grenze darf nicht umgangen werden.
4. Bestehende Datei ersetzen – `rename`, `File.Replace` oder Windows `ReplaceFileW` sind kein atomarer Vergleich mit erwarteter Revision. Zu prüfen sind sichere Staging-/Publikationsverfahren mit Erhalt der tatsächlich verdrängten Version (z. B. Austausch- oder Backup-Verfahren), Nachprüfung ihrer Revision/Identität und Konfliktpfad ohne unbelegte Rückrollgarantie. Selbst ein atomarer Austausch beweist weder, dass die verdrängte Version der erwarteten entspricht, noch schützt er vor einem fremden Prozess mit offenen Handles. Kein produktiver Ersatz, wenn neue Inhalte unbemerkt verloren gehen könnten; verbleibende nicht tragbare Risiken blockieren die betroffene Operation. Ein anderer Vorgang (z. B. explizite neue Datei) ist kein heimlicher Save-Ersatz.

| Plattform | Primärquellen und Kandidaten | Nicht daraus ableiten |
| --- | --- | --- |
| Linux | [openat2](https://man7.org/linux/man-pages/man2/openat2.2.html): Auflösungsbeschränkungen, dirfd; [renameat2](https://man7.org/linux/man-pages/man2/rename.2.html): EXCL/No-replace und Exchange; fehlende Unterstützung als Fehler. | Kein allgemeines atomisches Inhalts-CAS, keine Mount-/NFS- oder Crash-Garantie. |
| macOS | [Apple open(2)](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/open.2.html) und [Darwin rename(2)](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/man/man2/rename.2), `openat`/no-follow, `renameatx_np` mit RENAME_EXCL/RENAME_SWAP abhängig von FS. | Nicht bloß letzte Pfadkomponente prüfen; Austausch ist kein Versionsvergleich. Native Tests APFS/Unterstützung/Elternwechsel erforderlich. |
| Windows | [CreateFileW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew), Reparse-Handling und Share-Modi; [ReplaceFileW](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-replacefilew) mit Backup. | Keine pauschale Reparse-Isolation, CAS oder Garantie für FAT/Netz/Cloud-Sync; sekundäre Plattform separat prüfen. |

Vor produktiver Freigabe je Operationsart: deterministische Negativproben für Eltern-/Zielaustausch, Symlink/Reparse, Hardlink, geschützte Namen, fehlende Rechte, Race mit externer Änderung, Cancellation/Widerruf vor Commit, unverfälschte Originaldaten auch bei Fehlern. Unkooperative fremde Schreiber bleiben ausdrücklich ein separat zu bewertendes Risiko; #26 ist keine Schreibfreigabe. Keine pauschale Netzwerk-/Mount-Unterstützung, keine stillen Sicherheits-Ausnahmen.

Erfolgreicher Commit und anschließende Indexaktualisierung sind keine gemeinsame Transaktion. Der bestehende Reconcile-Pfad verarbeitet die autorisierte aktuelle Source-Generation; Reload/Watcher-Hinweis und expliziter Reindex verwenden denselben Index, nicht Editorbuffer. Bei Mutation Dateiwirkung verifizieren und betroffene Quell-/Dokument-Operationen invalidieren; alte Cache-/FTS-/Graph-/Backlink-/Semantische Ergebnisse nicht als aktuell melden, bei Indexfehler Status „Index ausstehend“ und Retry. Revisionierte Lesezeichen und Referenzen bleiben beim alten Stand/stale. Verschieben, Löschen, Umbenennen erfordern ausdrückliche Zielprüfung, konkrete Bestätigung für Löschen, keine automatische Referenzreparatur und keine Änderung von .git.

## Komponenten-Vorprüfung (#260)

[NuGet Avalonia.AvaloniaEdit 11.3.0](https://www.nuget.org/packages/Avalonia.AvaloniaEdit/11.3.0), Quelltag [11.3.0 am Commit 583f2f8279cf50830eb7fd79c73dec554a232abf](https://github.com/AvaloniaUI/AvaloniaEdit/tree/583f2f8279cf50830eb7fd79c73dec554a232abf): [MIT-Lizenz](https://github.com/AvaloniaUI/AvaloniaEdit/blob/583f2f8279cf50830eb7fd79c73dec554a232abf/LICENSE), net6.0/netstandard2.0; SourceLink als Buildabhängigkeit, Avalonia-Referenz im Tag; Beispielversion 11.3.0. Quellcode zeigt `TextEditor.Document`, `TextChanged`, `SyntaxHighlighting`, `ShowLineNumbers`, Undo/Redo und `SearchPanel` mit Suche/ReplaceNext/ReplaceAll. Das ist der erste sinnvolle Kandidat ohne vollständige Eigenentwicklung. TextMate ist ein separates Paket mit zusätzlichen Grammatik-/Theme-Abhängigkeiten; Lizenz der konkret ausgelieferten Grammatiken/Assets und der gelockte Paketgraph werden getrennt geprüft. Keine unüberlegte Aktivierung von Hyperlinks, Completion, externer Grammatik oder Downloads. Bestehende sichere Vorschau wiederverwenden, nicht durch WebView ersetzen.

[Isolierte Komponentenprobe](../editor-component-probe.md): AvaloniaEdit 11.3.0 mit Avalonia 11.3.9 und .NET 10.0.404 auf Linux x64; gelockter Wiederherstellungslauf und 6/6 synthetische TextEditor-/TextDocument-Prüfungen (Zeichen/Unicode/gemischte EOL, Hash-Edit, Undo/Redo, ausdrückliche Ersetzung, Zeilennummer-Property) erfolgreich. Kein Quelldatei-Write, keine gerenderte B-Studio-UI. Ungeprüft bleiben Produktintegration, Headless-/Native-Bedienung, TextMate und Lizenz aller ausgelieferten Bestandteile, drei Ansichten, tatsächliche Highlighting-/Searchpanel-/Theme-/Shortcut-Funktionen. #260 bleibt offen. Keine Abhängigkeitsaufnahme oder Release-Freigabe durch diese ADR.

## Abnahme und Umsetzung

[#259](https://github.com/MaikHo/MaiksB-Studio/issues/259) klärt Mode/Migration/Autorität und konkrete native Schreibmechanismen; [#260](https://github.com/MaikHo/MaiksB-Studio/issues/260) belegt Editor-Komponente getrennt. #261–#263 liefern begrenzte Save-/Verwaltungs-/Lifecycle-Schnitte; #264 prüft die komplette Anforderung. Die Tests müssen Unit-, Integrations-, Architektur- und Headless-Evidenz trennen; Linux/macOS primär, Windows sekundär, tatsächliche native Abnahme gesondert durch Eigentümer. Release-Gate #11 bleibt offen.
