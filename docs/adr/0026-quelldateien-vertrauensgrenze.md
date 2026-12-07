# ADR 0026: Vertrauensgrenze beim Lesen freigegebener Quelldateien

- Status: **Vorgeschlagen / nicht entschieden**; keine Produkt- oder Releasefreigabe
- Datum: 2026-12-07
- Scope: Entscheidungsvorbereitung zu Issue #26; #11 bleibt ein separates Release-Gate
- Prüfstand: `0a3f1ea8328fac8368e1407342e2346b1bc051bf`

## Anlass

Der Quellenimport, die Reconciliation, der Suchtreffer-Open und der read-only Browser verwenden lokale Dateisystemadapter. Bereits vorhandene Grants, Scope-Prüfungen, Kandidatenbindung, Limits und Fehlerzustände begrenzen diese Vorgänge. Sie beantworten aber nicht die Produktfrage, gegen welche lokale Schreibberechtigung die Anwendung Quellen lesen können muss. Eine Auswahl im Dialog oder eine unveränderte Pfadzeichenfolge ist keine Dateisystemisolation.

Diese ADR hält Alternativen und offene Plattformbefunde fest. Sie ändert weder das tatsächliche Bedrohungsmodell noch die bestehenden Verträge, Einsatzgrenzen oder Release-Gates.

## Tatsächlicher Ist-Stand

`MarkdownSourceScanner` liegt in Infrastructure und implementiert die bestehenden Core-Verträge `IMarkdownSourceScanner` und `IMarkdownSourceBrowser`. Der Scanner prüft Root-/Dateiattribute und Dateityp, enumeriert Pfadnamen und öffnet ausgewählte Pfade anschließend mit `FileStream` im Lesemodus. Diese Schritte sind getrennt. `BrowseSourceDocuments` hält Grant-, Workspace-, Scope- und erneute Kandidatenprüfungen in Core; Import und `ReconcileSource` indexieren nur einen vollständigen, passend gebundenen Scan. Für einen abgelehnten oder unvollständigen Reconcile-Scan verwirft der bestehende Pfad Teilresultate.

Das ist ein vorhandenes defensives Verhalten, kein handlegebundener Root-Vertrag und kein Schutz gegen parallele Änderungen durch einen anderen Prozess. Der vorhandene .NET-Aufruf [`File.OpenHandle`](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.openhandle?view=net-10.0) nimmt einen Datei-`path` entgegen und liefert einen `SafeFileHandle`; er dokumentiert keinen relativ zu einem bereits autorisierten Root-Handle aufgelösten Pfad. Der Methodenwechsel allein löst die offene Produktgrenze daher nicht.

Auch ein später gebundener Handle würde zunächst nur das geöffnete Objekt adressieren. Er macht dessen Inhalt nicht unveränderlich, wenn ein anderer Prozess mit Schreibrecht dieselbe Datei in-place ändern darf; dafür müsste die Vertrauensannahme oder ein zusätzlicher OS-seitiger Schreibschutz ausdrücklich festgelegt werden.

Die integrierte Probe aus [#87](https://github.com/MaikHo/MaiksB-Studio/pull/87) ist ein nützliches, enges Datenorakel: bei aktivem Grant erhält ein echter temporärer SQLite-/FTS-Workspace den alten Treffer, wenn ein synthetisches Ergebnis abgelehnt wird; ein vollständiges Ergebnis ersetzt ihn. Die unabhängige Abnahme berichtet 291/291 Solutiontests und CI 5/5 ([Abnahme und Grenzen](https://github.com/MaikHo/MaiksB-Studio/pull/87#issuecomment-7489295406)). Das belegt Index-/Grantfolgen dieses Falls, nicht die Identität des geöffneten Dateisystemobjekts.

## Vertrauensoptionen und vorläufige Empfehlung

### A. Explizit benutzerkontrollierte lokale Quellen (KISS-Baseline)

Annahme: Die Person wählt und kontrolliert die Quelle; die Anwendung schützt gegen gewöhnliche Änderungen oder Fehler, verlangt gültige Grants und veröffentlicht bei unvollständigem Lesen keine Teilresultate. Ein absichtlich feindlicher lokaler Prozess mit Schreibzugriff auf denselben Quellbaum gehört nicht zur angenommenen Schutzgrenze. Der Scanner ist kein Sicherheitsbarrier zwischen Prozessen mit derselben Benutzeridentität. Ob ein gewählter Pfad ein lokales Dateisystem, einen Mount oder ein Wechselmedium bezeichnet, ist im vorhandenen Produkt nicht zuverlässig als Sicherheitsstufe feststellbar.

Dies ist die verhältnismäßige Empfehlung für den bestehenden lokalen Desktop-Schnitt, **falls der Product Owner diese Vertrauensannahme ausdrücklich akzeptiert**. Sie erhält den bestehenden Use-Case-/Infrastructure-Schnitt und erfordert keine parallele native Abstraktion. Sie darf nicht als Schutz gegen feindliche lokale Konkurrenz, Kontenübernahme, Administrator oder Kernel formuliert werden.

### B. Optionaler strikt rootgebundener Native Reader in Infrastructure

Falls der Product Owner die Baseline nicht akzeptiert, kann ein einzelner Infrastructure-Reader als möglicher nächster Schnitt untersucht werden. Sein noch zu spezifizierender Vertrag müsste einen vom gewährten Root aus aufgelösten, tatsächlich geöffneten regulären Gegenstand lesen, die bestehenden Größenlimits einhalten und Ablehnung/Unverfügbarkeit statt Bytes oder eines leeren vollständigen Scans zurückgeben. Core behielte Grant-, Workspace- und Scope-Autorität; Views und ViewModels bekämen keine Datei- oder Sicherheitslogik. Bestehende Core-Verträge wären zunächst weiterzuverwenden, soweit sie diesen Vertrag korrekt ausdrücken. Das wäre erst nach genauer Vertrags- und Plattformprüfung zu entscheiden.

**Linux-Kandidat:** [`openat2(2)`](https://man7.org/linux/man-pages/man2/openat2.2.html) stellt Root-bezogene Auflösungsregeln wie `RESOLVE_BENEATH`/`RESOLVE_IN_ROOT` und Link-Regeln bereit. Die Linux man-pages nennen Linux 5.6 als Einführung. Der Aufruf ist ein Linux-Systemaufruf ohne glibc-Wrapper; ein Adapter müsste ABI, `syscall`-Übergabe, unterstützte Kernel, Root-Handle, Dateityp, Limits und Fehler wie `EAGAIN` auf den tatsächlich zugelassenen Dateisystemen belegen. Eine strengere Betriebsart darf bei fehlender Fähigkeit nicht still auf den aktuellen Pfad-Open zurückfallen.

**macOS separat:** Apples [XNU-Header `fcntl.h`](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/fcntl.h#L2016) führt `O_NOFOLLOW`; der Header deklariert `openat` mit `__MAC_10_10`-Availability ([Deklaration](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/fcntl.h#L3024-L3028)). Das XNU-Repository ist archiviert und schreibgeschützt; die Header-Angabe ist ein Hinweis auf dokumentierte native Verfügbarkeit, keine Prüfung aktueller SDKs oder ein B-Studio-Supportversprechen. Apples archivierte [`open(2)`-Manpage](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/open.2.html) beschreibt `O_NOFOLLOW` für den Zielpfad der Öffnung; das allein belegt keine vollständige Root-/Komponentenauflösung. Die recherchierten Apple-Primärquellen belegen native Bausteine, aber weder deren Eignung als gleichwertigen Linux-`openat2`-Vertrag noch ein für B-Studio geprüftes Minimum an macOS-Versionen. Falls App Sandbox eingesetzt wird, beschreibt Apple außerdem [benutzerausgewählten Dateizugriff und Security-scoped URLs](https://developer.apple.com/documentation/Security/accessing-files-from-the-macos-app-sandbox); diese Prozessberechtigung ist separat von der Identität einer einzelnen Datei zu bewerten. Die aktuelle Projektmatrix testet macOS x64 und arm64 auf den jeweiligen CI-Runnern; sie bestimmt kein Deployment-Minimum. Beide Architekturen und jedes festgelegte Minimum müssten für einen nativen Adapter gesondert gebaut und geprüft werden.

**Windows sekundär:** Microsoft dokumentiert bei [`CreateFile3`](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfile3) eine Option, Pfadumleitungen durch Reparse Points/Symlinks abzulehnen; die API ist laut Anforderungen ab Windows 11 24H2 und Windows Server 2025 verfügbar und nimmt einen Pfad. [`NtCreateFile`](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntcreatefile) dokumentiert ein `RootDirectory`-Handle für relative Namen. Diese Bausteine ergeben noch keinen geprüften B-Studio-Reader. Ältere Windows-Versionen, NTFS-/ReFS-/SMB-Verhalten, Reparse-Typen und ein belastbarer Vertrag benötigen separate Prüfung; Unix-Semantik wird nicht übertragen.

Nur eine tatsächlich native Implementierung und plattformspezifische Tests könnten diese Option weiter begründen. Der Vorschlag behauptet keine Verfügbarkeit oder Abnahme durch SDK-Dokumentation, CI-Runnernamen oder vorhandene Pfadtests.

### Dokumentierte SDKs und tatsächlich getestete Plattformen

Der Desktop zielt auf `net10.0`; [sein Projekt](../../src/MaiksB.Studio/MaiksB.Studio.csproj) listet `linux-x64`, `osx-x64`, `osx-arm64` und `win-x64`; [`global.json`](../../global.json) pinnt SDK `10.0.404`. Diese Angaben definieren weder ein minimales Linux-Kernel-/Dateisystemniveau noch ein macOS-Deployment-Target oder eine Windows-Mindestversion. Die dokumentierte CI-Matrix baut/tests die aktuellen Ubuntu-, macOS-Intel-, macOS-ARM- und Windows-Runner; sie belegt die tatsächlich dort ausgeführten Läufe, keine älteren OS-/Kernelstände. #87 bestand mit den dort protokollierten Testzahlen und CI 5/5, aber enthielt keinen nativen Reader. Für dieses ADR wurden keine Tests oder Plattform-Builds ausgeführt.

### C. Tatsächliche Prozess-/Account-Isolation

Wenn die Anforderung auch einen feindlichen lokalen Prozess mit derselben Benutzeridentität umfasst oder die Quelldateien nicht vertrauenswürdig sind, wäre ein Worker unter derselben Identität keine zusätzliche Sicherheitsgrenze. Eine stärkere Alternative wäre ein separat berechtigter Account oder eine vom Betriebssystem erzwungene Sandbox mit minimalem Zugriff ausschließlich auf freigegebene Quellen, eng begrenztem IPC, Nichtvererbung unnötiger Handles und kontrollierter Lebensdauer. ACLs, Dateiauswahl, Betrieb, Portabilität und Wiederherstellung wären Teil des Entwurfs. Das ist deutlich teurer, plattformabhängig und kein Anlass, eine allgemeine Sandbox selbst zu bauen. Auch dies schützt nicht automatisch gegen Administrator- oder Kernelkontrolle.

## Noch nötige Entscheidung des Product Owners

Vor einer Produktänderung muss der Owner entscheiden:

1. Akzeptiert B-Studio als Einsatzgrenze ausdrücklich die benutzerkontrollierte Quelle und den Ausschluss eines feindlichen konkurrierenden Prozesses mit Schreibzugriff? Sind Mounts/Wechselmedien darin enthalten, obwohl das Programm sie nicht zuverlässig klassifiziert?
2. Falls nicht: Gegen welchen konkreten Angreifer muss Schutz gelten und auf welchen OS-Versionen/Architekturen muss die Anwendung ihn anbieten? Genügt ein optionaler Native Reader, dessen Capability bei fehlender Unterstützung geschlossen ausfällt?
3. Falls der geforderte Schutz eine getrennte OS-Identität verlangt: Sind Installation, Quellfreigabe und Betrieb eines minimalprivilegierten Readers überhaupt Produktanforderung?

**KISS-Empfehlung:** Option A beibehalten, sofern der Owner sie für den vorgesehenen lokalen Desktopbetrieb akzeptiert. Option B erst dann als begrenzten Infrastructure-Schnitt entwerfen, wenn eine konkrete stärkere Schutzanforderung und Zielplattformen benannt sind. Option C nur bei einer echten OS-Isolationsanforderung verfolgen. Dieser ADR-Entwurf nimmt die Entscheidung nicht vorweg.

## Architekturgrenzen, defensive Orakel und Restnachweise

Core bleibt zuständig für Workspace-/Source-Grants, Scope, Revalidierung und die Regel, nur vollständige gebundene Scanresultate zu indexieren. Infrastructure bleibt Eigentümer des lokalen Dateisystemzugriffs, Limits, Typ- und Fehlerabbildung sowie eines möglichen Native Readers. Views/Picker bleiben UI-Adapter; Präsentation vermittelt keine Autorität. SQLite-Grant und FTS-Index bleiben getrennte Rollen ohne gemeinsame Transaktion. Die in #87 geprüfte Erhaltung des bisherigen FTS-Zustands bei abgelehntem Scan bleibt ein notwendiges, aber nicht ausreichendes Orakel.

Vor einer strengeren Native-Reader-Entscheidung fehlen mindestens: exakte Root-Handle-Bindung und Close-/Dispose-Lifetime; Typ-/Link-/Mount-Regeln der unterstützten Plattformen und Dateisysteme; begrenzte Lese- und Fehlersemantik; Fail-closed-Verhalten ohne stillen Fallback; Tests auf festgelegten Mindestversionen und Architekturen. Harmlose Vertragstests mit synthetischen Quellen können Core-/Indexfolgen belegen, ersetzen aber keine native Abnahme des tatsächlichen Opens. In diesem Entscheidungsschritt wurde keine Race-Reproduktion, kein Angriff, kein Native Adapter und kein Test ausgeführt.

Release-/Lieferfreigabe bleibt unverändert Aufgabe des separaten [Issue #11](https://github.com/MaikHo/MaiksB-Studio/issues/11). Diese ADR schließt weder #26 noch #11.

## Technische Vorarbeiten und Quellen

- Issue-Reviews: [defensive Vorprüfung und Plattformoptionen](https://github.com/MaikHo/MaiksB-Studio/issues/26#issuecomment-7483630303), [Reconcile-/Browser-Vertragsgrenze](https://github.com/MaikHo/MaiksB-Studio/issues/26#issuecomment-7487919970), [Abnahme des synthetischen #87-Nachweises](https://github.com/MaikHo/MaiksB-Studio/issues/26#issuecomment-7489322172).
- Bestehender Browserpfad und dessen ausdrücklich nicht atomare Dateisystemgrenze: [ADR 0024](0024-read-only-source-browsing.md).
- Linux: [`openat2(2)` man-pages](https://man7.org/linux/man-pages/man2/openat2.2.html).
- Apple: [XNU-Header `fcntl.h`](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/fcntl.h), [archivierte macOS `open(2)`-Manpage](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/open.2.html), [App-Sandbox-Dateizugriff](https://developer.apple.com/documentation/Security/accessing-files-from-the-macos-app-sandbox).
- .NET: [`File.OpenHandle`, .NET 10](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.openhandle?view=net-10.0).
- Windows, nachrangig: [CreateFile3](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfile3), [NtCreateFile](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntcreatefile).
