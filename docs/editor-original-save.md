# Markdown-Originaldatei speichern (#261)

Die Eigentümerentscheidung vom [02.01.2027](https://github.com/MaikHo/MaiksB-Studio/issues/261#issuecomment-8304922809) ersetzt die ältere absolute Exklusivitätsanforderung gegenüber beliebigen externen Prozessen. Die übrigen Freigaben bleiben unverändert. Es gibt kein Autosave, keinen Modell- oder MCP-Schreibzugriff und keine Git-Aktion.

## Bedienung

1. Einen lokalen Workspace und eine lokale Markdown-Quelle auswählen. Der Standard ist Read-only. Die ausdrücklich gewünschte Schreibfreigabe wird getrennt bestätigt.
2. Im Explorer ein vorhandenes Markdown-Dokument öffnen, dann „Markdown-Entwurf öffnen“. Bearbeiten, ohne dass das Original geändert wird.
3. „Speichern (Original)“ bewusst ausführen, wahlweise Cmd+S auf macOS oder Strg+S unter Linux. Die Aktion ist erst bei einem schmutzigen Entwurf, gültiger Freigabe und beobachteter nativer Dateiidentität verfügbar. Bekannte Originalkonflikte sperren den Save.
4. Bei bestätigtem Save ist der geöffnete Stand die neue Vergleichsbasis, der Dirty-State wird bei übereinstimmendem Entwurf gelöscht. Ein erneuter Save arbeitet mit der neuen Revision und Identität. Der bestehende Abgleich wird angefordert; bis zur Bestätigung ist der Index nicht als aktuell ausgewiesen.
5. Bei Konflikt, Fehler oder unbekannter Wirkung bleibt der Entwurf erhalten. Nach einem Austausch mit abweichender verdrängter Version ist das Original möglicherweise bereits ersetzt. Nicht blind erneut speichern und nicht automatisch zurücktauschen. Original und Recovery sorgfältig vergleichen.

## Recovery

Jeder durchgeführte Austausch behält den tatsächlich verdrängten Dateieintrag unter `.maiksb-original-save-<ID>/original.bin` in der privaten Workspace-Datenablage. Der sichtbare Status nennt den relativen Recovery-Pfad. `intent.json` neben der Datei hält Workspace-/Source-ID, relativen Quellpfad, erwartete und Kandidaten-Byte-Revision sowie Erstellzeit fest. Der Manifestzustand `intent-only` ist **kein Beweis für einen vollendeten Austausch**: bei Prozessabbruch zuerst beide Inhalte und Hashes prüfen, nicht allein den Dateinamen oder Manifeststatus. Recovery-Einträge werden nicht automatisch gelöscht. Diese lokale Sicherung ersetzt kein unabhängiges Backup und bietet weder einen Stromausfall- noch einen Schutz vor beliebiger späterer Manipulation.

## Unterstützter erster Schnitt

- Linux x64 auf ext-Dateisystem (Magic 0xEF53), XFS oder Btrfs; macOS Intel/ARM64 auf APFS oder HFS. Der native Exchange muss vom tatsächlichen Dateisystem unterstützt sein. Keine Netz-/FUSE-/unbekannte Dateisysteme.
- Quelle und private Workspace-Datenablage müssen für diesen ersten Schnitt dasselbe native Volume sein. Keine unsichere Copy-and-Replace-Ausweichroute. Gleicher Besitzer und gleiche Gruppe; das ursprüngliche POSIX-Besitzer-Schreibrecht muss vorhanden sein, normale POSIX-Rechte werden an den Kandidaten übertragen. Nicht unterstützte erweiterte Attribute, ACLs und Sonderberechtigungen werden abgelehnt.
- Windows ist noch nicht unterstützt. Kein universeller Compare-and-swap und keine echte native Bedienabnahme durch automatisierte CI.
- Dateiverwaltung (#262), vollständige produktive Index-Lifecycle-Abnahme (#263), End-to-End-/native Prüfung (#264) sowie Release #11 bleiben eigenständig.

Der native Adapter verwendet die vorhandenen descriptor-relativen No-follow-Pfad-/Identitätsprüfungen, die native lokale Dateisystemprüfung, vollständig geschriebenes privates Staging und die bestehende autoritative SQLite-Grant-Transaktionsgrenze. Linux `renameat2(RENAME_EXCHANGE)`, Darwin `renameatx_np(RENAME_SWAP)` tauschen die Einträge; der tatsächlich verdrängte Stand bleibt in der Recovery-Datei. Danach werden Identität und Bytes beider Namen überprüft. Eine unkooperative externe Änderung zwischen letzter Prüfung und Austausch kann trotzdem Wirkung haben. Sie kann eine neue Version in die Recovery-Datei verschieben; der Adapter meldet dann einen Konflikt statt vorbehaltlosem Erfolg. Offene fremde Deskriptoren können auch danach die verdrängte Datei ändern. Gleichzeitige Elternverschiebung kann nicht allgemein ausgeschlossen werden. Keine automatische Rückrollaktion oder pauschale Exklusivitäts-/Crash-Garantie.

Siehe [ADR 0030](adr/0030-aktive-wissenspflege.md), [Bedrohungsmodell](bedrohungsmodell.md) und die [historischen Gegenbefunde](editor-save-preflight.md).

## Primärquellen und technische Nachweise

- [Darwin statfs 64-Bit-Layout](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/sys/mount.h), [ACL-Leseweg](https://github.com/apple-oss-distributions/Libc/blob/71bbe350ab79eef58113991d817ccc6165061a64/posix1e/acl_file.c) und [ACL-Eintragsrückgabe](https://github.com/apple-oss-distributions/Libc/blob/71bbe350ab79eef58113991d817ccc6165061a64/posix1e/acl_entry.c) im gepinnten Originalquellstand; kein allgemeiner Nachweis aller macOS-/Dateisystemvarianten.
- [Linux rename(2)](https://man7.org/linux/man-pages/man2/rename.2.html) und [Darwin Rename-Implementierung](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/vfs/vfs_syscalls.c): atomare Namensoperation ist kein Revisionsvergleich.
- `MarkdownEditSnapshotTests.OriginalSaveUsesBoundExchangeAndRetainsDisplacedBytes`: SQLite-Grant, echte synthetische Dateipublikation, Byte-/BOM-/Unicode-/EOL-Nachweis, konkurrierende Änderung vor und bewusst nach letzter Vorprüfung, nach Austausch tatsächlich verdrängte externe Bytes, Widerruf, Abbruch, fehlende menschliche Handlung, Recovery/Intent.
- `DocumentEditorOpeningHeadlessTests.OriginalSaveButtonPersistsRawTextAndRefreshesTheSameDraftAndIndex`: zweimaliges Speichern im echten Editor, Button und Primärtaste+S, übernommene Revision und Dirty-State, tatsächlicher Indexabgleich und alte/neue FTS-Treffer mit zwei Recovery-Einträgen. Keine Native-GUI-Prüfung.

**macOS ARM-Staging:** [Apple ARM64-ABI für variadische Funktionen](https://developer.apple.com/documentation/xcode/writing-arm64-code-for-apple-platforms) unterscheidet feste und variadische Argumentzuordnung. Die ARM-Diagnose des ersten Kandidaten lieferte stage-metadata, während Original und verwaltete .NET-Stage-Probe ohne erhöhte Attribute/ACLs beobachtet wurden. Auf Darwin verwendet die Implementierung deshalb wie der etablierte Entwurfskopiepfad FileStream(CreateNew, UnixCreateMode=0600) ausschließlich innerhalb der kontrollierten privaten Workspace-Stage und verifiziert deren sichtbare Verzeichnis-/Dateiidentitäten vor Verwendung. Linux behält den descriptorspezifischen nativen Create-Pfad. Keine neue Metadaten-Ausnahme; der exakte ARM-Gegencheck entscheidet.
