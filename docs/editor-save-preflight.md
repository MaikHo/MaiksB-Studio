# Markdown-Save: Vorprüfung und Nachweisgrenze (#261)

Die Vorprüfung erzeugt einen **reinen Speicher-Kandidaten**, keine Dateiwirkung. Sie ist nicht an den Desktop-Save-Button, den MCP-Host, Modell-Tools oder Reconciliation angeschlossen. Der aktuelle Entwurf bleibt autoritativ; ein positives Vorprüfungsergebnis ist kein Save-Erfolg.

## Abgegrenzter Ablauf

1. Expliziten menschlichen Auftrag und aktive Workspace-/Source-Generation über den vorhandenen Edit-Open-Use-Case prüfen.
2. Exakt dieselbe relative Pfadidentität und ursprüngliche Text- und Byte-Revision (SHA-256 inkl. BOM) erneut lesen; Fremdänderung, fehlendes oder uneindeutiges Ziel, Widerruf bzw. Abbruch liefern keinen Kandidaten.
3. Unveränderten Text nicht neu schreiben. Verlustfrei UTF-8 kodieren, den ursprünglichen Encoding-BOM unverändert anwenden, gemischte EOL und Unicode einschließlich unbekannter Markdown-Syntax erhalten; ungültige UTF-16-Surrogate und Grenzüberschreitungen ablehnen. Falls eine BOM-lose Datei nach dem Bearbeiten mit U+FEFF beginnen würde, ist ihr Wiederöffnen unter der ursprünglichen BOM-Policy nicht eindeutig: kein stilles Umdeuten oder Entfernen.
4. Kandidatbytes privat im Speicher halten; der weiterverwendende Adapter muss Datei-/Elternidentität, aktuelle Autorität und exakte erwartete Revision am tatsächlichen Commit erneut sicherstellen. Keine sichere Commit-API wird aus dem Vorprüfungsresultat abgeleitet.

## Restgrenze: tatsächliche Mutation

Ein reines Hash-Preflight gefolgt von einem ersetzenden Rename ist **kein Compare-and-swap**. Ein Fremdprozess kann in der Lücke die Datei ändern. Auch ein Rename-Exchange mit Erhalt der verdrängten Datei ersetzt sichtbar den Zielnamen, bevor der verdrängte Stand verglichen werden kann. Eine nachträgliche Rückbewegung kann wiederum eine zwischenzeitliche Änderung verdecken. Neben offenen File-Handles sind Parent-/Symlink-/Hardlink-/Mount-Identität, Rechteentzug zwischen Staging und Commit, Abbruch, Fehler beim Flush und Wiederanlauf zu prüfen. Für macOS und Windows werden noch keine nativen Commit-Eigenschaften behauptet.

Deshalb ist der produktive Save weiterhin gesperrt. Keine automatische neue Datei, kein Autosave, keine Konvertierung, kein Retry und kein Index-Update als Ersatz. Ein künftiger Commit-Adapter braucht die nachgewiesenen Schutzgrenzen aus [ADR 0030](adr/0030-aktive-wissenspflege.md); die abschließende Integration mit #263 und das Native-/Release-Gate bleiben getrennt.

## Reproduzierbare Tests

- `dotnet test tests/MaiksB.Studio.Core.Tests -c Release --filter FullyQualifiedName~PrepareMarkdownSaveTests`
- 12 synthetische Core-Prüffälle: BOM ja/nein, exakte Bytes/Hash, unveränderter Entwurf und gleich lange Fremdänderung, explizite Aktion, Workspace, Scope-Dublette, Owner, Generation, Widerruf/Abbruch während Read, ungültige Surrogate, Größenlimit, führendes U+FEFF. Kein produktiver Dateizugriff. Die Tests verifizieren nicht die atomare Mutation.

Zwei zusätzliche Integrationsfälle verwenden den echten Scanner/Workspace mit isolierten temporären Dateien: UTF-8 mit/ohne BOM, Originalbytes und Änderungszeit unverändert, keine Staging-Datei, gleich lange externe Änderung als Konflikt. Die gesamte Core-Suite (319/319) und die Edit-Snapshot-/Save-Vorprüfungs-Integrationsgruppe (15/15) bestanden auf Linux x64; gelockter Restore und Release-Build erfolgreich (bekannte AVLN3001-Warnung).

Eine isolierte Linux-Gegenprobe mit Python-Standardbibliothek und libc `renameat2(RENAME_EXCHANGE)` bestätigte drei Fälle auf dem temporären Dateisystem: Vorab-Hash plus `os.replace` verdrängt externe Bytes ohne Wiederherstellungsdatei; atomarer Exchange bewahrt die verdrängte Revision, ändert aber den Zielnamen vor dem Vergleich; ein blindes Zurücktauschen verdrängt eine zwischenzeitlich erneut geänderte Zieldatei. Das belegt keine allgemeine Dateisystem- oder Plattformgarantie.

## Eigentümerentscheidung 25.12.2026

**Direktes Speichern wird ohne nachgewiesenen exklusiven Dateizugriff gesperrt.** Kein Rename-Exchange mit späterem Konflikt oder Rücktausch als Ersatz für Exklusivität. Ein Hash, eine Dateiidentität, ein freiwilliger POSIX-Lock und ein erfolgreicher Edit-Open begründen für sich kein Schreibrecht. Der Desktop zeigt den Original-Save ausdrücklich deaktiviert. Der Entwurf bleibt im Arbeitsspeicher; die Quelle wird nicht überschrieben. Ein wirklich exklusiver und sicherer Commit-Pfad fehlt derzeit auf allen Zielsystemen und ist noch nicht freigegeben.

Ein separat gewählter neuer Markdown-Kopiepfad außerhalb aller bekannten aktiven/deaktivierten Quellwurzeln und verwalteter Workspace-Daten bleibt zulässig. Keine automatische Kopie, keine Änderung der ausgewählten Quelle, keine Indexaktualisierung und keine Bereinigung des Dirty-State. Eine vorhandene Zieldatei wird niemals ersetzt. Die Rohtext-Kodierung übernimmt die ursprüngliche BOM-Policy und bewahrt EOL/Unicode. Der Nutzer erhält klare Zustände zu vorhandener Datei, unzulässigem Ziel, Entzug, Abbruch, Fehler und nicht verifizierbarer Publikation.

Der Edit-Open trägt auf unterstützten Unix-Plattformen nun beobachtete Datei-, Eltern- und Wurzelidentität (Device/Mount, Inode, Geburtszeit; Dateiänderungszeit zusätzlich) aus Descriptor-relativem `openat`/NOFOLLOW und erneut gelesener Pfadbindung. Linux x64: [Linux statx ABI](https://github.com/torvalds/linux/blob/master/include/uapi/linux/stat.h), [fcntl-Flags](https://github.com/torvalds/linux/blob/master/include/uapi/asm-generic/fcntl.h); Darwin Intel/ARM64: [stat64-Layout und fstat](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/stat.h), [INODE64-Symbolwahl](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/cdefs.h), [fcntl-Flags](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/fcntl.h). Hardlinks, Symlinks, Submounts und beobachtete Datei-/Elternwechsel werden abgewiesen. Fehlt auf einer Plattform oder einem Dateisystem die native Identitätsinformation, bleibt allenfalls der ursprüngliche rein lesende Entwurfsweg verfügbar; kein Commit-Recht. Die beobachteten Identitäten sind **kein** Beweis exklusiven Zugriffs.

Der getrennte Kopierpfad hält am finalen Publikationspunkt die SQLite-Reservierung derselben Workspace-Quelle und prüft alle bekannten Quellwurzeln erneut. Linux x64 bevorzugt im gebundenen, kontrollierten Workspace-Datenordner eine namenlose 0600-Datei via openat/O_TMPFILE (ohne O_EXCL, aber mit O_CLOEXEC). Nur bei explizit bekannten Nichtunterstützungsfehlern des Open (EISDIR, EINVAL, EOPNOTSUPP) bleibt der bisherige atomar reservierte private 0700-Stagingpfad erhalten; macOS nutzt unverändert diesen benannten Pfad. Andere Open-Fehler führen nicht zu einem zweiten Versuch. Die No-replace-Publikation verwendet die offene Stage-Datei und den gebundenen Zielparent: Linux `linkat` über `/proc/self/fd` (keine Staging-Namensreferenz), macOS [fclonefileat](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/clonefile.h) (Quelle per FD, bereits vorhandenes Ziel wird abgewiesen). Nur dieselbe beobachtete Volume-ID; nicht unterstütztes Unix, fehlendes procfs, nicht unterstütztes Clone-/Link-Dateisystem oder anderes Volume blockieren die Kopie ohne Fallback. Windows bleibt für diesen neuen Editor-Kopiepfad bis zum gleichwertigen Parent-Handle-Nachweis explizit gesperrt; es wird nicht auf den älteren path-basierten Export ausgewichen. Bestehende andere Exporte bleiben unverändert. Native Zielbytes und Parent werden auf Unix nachgeprüft; bei Unsicherheit niemals blind wiederholen. Keine Bereinigung im gewählten Ausgabeordner. Namenloses Staging benötigt keine Namensbereinigung vor Publikation; bei Prozessende vor dem Link bleibt auf dem getesteten Linux-Dateisystem kein benannter Rückstand. Bei benanntem Staging wird nur der eigene verifizierte Workspace-Stagingname bereinigt; ein Prozessabbruch vor finally kann private Rohdaten zurücklassen. Unbekannte private Rückstände bleiben unberührt. Keine automatische Wiederaufnahme, kein Löschen nach Präfix oder Alter, keine Garantie über Stromausfall oder andere Dateisysteme. Die App-kontrollierte private Workspace-Ablage ist wie bisher eine Vertrauensgrenze gegen andere Nutzer, nicht eine Sandbox gegen einen böswilligen Prozess derselben OS-Identität. Kein allgemeines CAS, keine Exklusivitäts- oder Stromausfallgarantie für die Quelldatei.

Die native macOS-Dateioperation muss separat in CI, die visuelle/native Bedienung durch den Eigentümer nachgewiesen werden. Auch der Unix-Parent kann nach dem letzten Pfadvergleich von einem unkooperativen Prozess derselben OS-Identität verschoben werden. FD-relative Publikation schreibt dann nicht auf ein fremd aufgelöstes Ziel, kann aber im verschobenen ursprünglichen Verzeichnis sichtbar werden; die Nachprüfung meldet dies als OutcomeUnknown. Diese verbleibende Grenze wird nicht als absolute Source-Isolation dargestellt. Kein Produktiv- oder Release-Nachweis.

## Geschützte Vorfahren im Editorpfad

Die Editor-Zulassung und die beiden Edit-Byte-Reader verwenden dieselbe Ausschlussregel für alle relativen Pfadsegmente wie die Verzeichnis-Vorprüfung. Auch ein expliziter ReadWrite-Grant erlaubt keinen Edit-Snapshot unter einem geschützten Verzeichnisnamen wie `.env`, `.env.local`, `credentials` oder `secret.txt` (Groß-/Kleinschreibung unabhängig). Ähnlich benannte, ansonsten zulässige Pfade bleiben erlaubt. Das bereits explizit freigegebene rein lesende Browsing wird dadurch nicht geändert. Die Prüfung ermöglicht keine Quellmutation und ersetzt keinen nativen Exklusivitätsnachweis.

Die gleiche Namensgrenze gilt für sämtliche Komponenten der ausdrücklich ausgewählten absoluten Quellwurzel; ein Grant auf einen geschützten Ordner oder dessen Unterordner darf den Filter nicht umgehen. Der Editor-Button, Core, direkter Edit-Byte-Reader, nativer Edit-Open sowie die rein hypothetische Auswirkungsvorschau verwenden diese gemeinsame Regel. Die bestehende read-only Scanner-/Browse-Grenze bleibt unverändert.

## Windows: native Identitätsbeobachtung für den lesenden Entwurf (#261)

Für lokale feste NTFS-Volumes ergänzt `WindowsMarkdownTarget` den bisherigen
Byte-only-Entwurfspfad. Der Adapter öffnet vorhandene Namen ausschließlich
lesend, hält die beobachteten Verzeichnishandles während der Dateilesung,
fordert den normalisierten Namen des tatsächlich geöffneten Handles an und
verwirft Reparse Points, Dateigeräte, Hardlinks, beobachtete Volumewechsel und
nicht übereinstimmende Namen. Der Dateihandle erlaubt nur lesende gemeinsame
Zugriffe; eine bereits konkurrierende Schreiböffnung wird abgewiesen. Der tatsächlich geöffnete Handle muss NTFS bestätigen. Die
Volume-ID und 64-bit-NTFS-Datei-ID sowie die Erstellungs-, Änderungs- und
Schreibzeit werden zusammen mit den begrenzten Originalbytes geprüft; der
sichtbare Pfad wird anschließend erneut geöffnet und verglichen. Eine namens-
oder inhaltsgleiche externe Ersetzung lässt sich dadurch auch unter Windows
als beobachteter Identitätskonflikt erkennen. Auf nicht unterstützten
Dateisystemen bleibt die bisherige lesende Byte-only-Grenze; tatsächliche
Zugriffs-/Pfad-/Identitätsfehler sind keine Aufforderung zum Fallback.

Microsoft-Primärquellen: [CreateFileW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew),
[GetFinalPathNameByHandleW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfinalpathnamebyhandlew),
[BY_HANDLE_FILE_INFORMATION](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/ns-fileapi-by_handle_file_information),
[GetVolumeInformationByHandleW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getvolumeinformationbyhandlew)
und [FILE_BASIC_INFO](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_basic_info).
Die 64-bit-ID ist insbesondere nicht als ReFS-Identität geeignet. Die
Zeitwerte dienen der Gleichheitsprüfung, nicht als plattformübergreifende
Zeitordnung.

Die Grenzen bleiben bestehen: Dies ist ein lesender Win32-Namenspfad mit
gehaltenen und erneut beobachteten Handles, **kein** dokumentierter
handle-relativer Mutation-Pfad, kein atomarer Versionsvergleich am Commit
und keine Garantie gegen sämtliche lokalen Race-/Mapping-Szenarien. Die
Windows-Kopie und das direkte Original-Save bleiben unverändert gesperrt.
`BoundSavePreflightRejectsSameBytesOnReplacedFileOrParent` prüft auf Windows
zusätzlich zum Unix-Pfad den tatsächlichen Austausch bei unveränderten
Bytes; `WindowsBoundReadRejectsHardlinkReparseAncestorAndConcurrentWriter` prüft
Hardlink, Reparse-Vorfahren und konkurrierende Schreiböffnung. Die
Windows-Ausführung ist in der Plattform-CI getrennt vom lokalen Linux-Lauf
nachzuweisen; keine native Bedienabnahme wird daraus abgeleitet.

### Abgegrenzte Windows-Exklusivitätsprobe für die Originaldatei (#261)

`WindowsExclusiveOriginalSaveProbeTests` unterscheidet den bisherigen lesenden
Originalzustandscheck vom tatsächlichen Schreibhandle auf einer ausschließlich
synthetischen lokalen NTFS-Datei. Geprüft werden der Vergleich der ursprünglich
beobachteten Bytes und Datei-ID **am selben** exklusiv (`FileShare.None`)
geöffneten ReadWrite-Handle, fremde Read-/Write-Opens, Dateiumbenennung,
Umbenennung des Eltern- und Quellordners sowie der Versuch, einen zusätzlichen
Hardlink anzulegen. Erst nach den Negativproben werden im synthetischen Test
neue UTF-8-Bytes mit ursprünglichem BOM in die Originaldatei geschrieben und
der gleiche Datei-ID-Nachweis wiederholt. Ein zweiter Test hält eine
writefähige Memory-Mapping-Ansicht nach Schließen des erzeugenden Streams:
Die Exklusivöffnung muss weiterhin scheitern, danach wird sie nach dem Ende
der Ansicht erneut möglich. Quellen: [CreateFileW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew),
[CreateHardLinkW](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-createhardlinkw),
[FILE_RENAME_INFORMATION](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntifs/ns-ntifs-_file_rename_information).

Die Probe ist **keine** Produktimplementierung. Insbesondere begründet die
beobachtete Win32-Exklusivität bei gewöhnlichen Handles keine sichere
Auflösung aller Vorfahren vor der Exklusivöffnung, kein atomisches
Inhalts-CAS, keinen beweisbaren Wiederanlauf nach einem Prozess- oder
Stromabbruch während einer In-place-Schreiboperation und keine Garantie
gegen sämtliche anderen NTFS-APIs. Existierende/jederzeit entstehende
Aliase und Dateisystemgrenzen sind getrennt zu belegen. Die produktive
Originalspeicherung bleibt gesperrt. Kein neuer Grant, keine Änderung an
direktem Speichern, Export oder abgeleiteten Daten. Windows-Ausführung nur
im Plattform-CI, nicht durch einen Linux-Test mit nicht ausgeführtem
Windows-Zweig oder durch Eigentümer-Native-Abnahme ersetzen.
