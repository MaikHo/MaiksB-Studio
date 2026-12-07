# ADR 0026: Vertrauensgrenze beim Lesen freigegebener Quelldateien

- Status: **Option A als Vertrauensgrenze für v1 durch den Product Owner akzeptiert**; keine technische Implementierungs- oder Releasefreigabe
- Datum: 2026-12-07
- Scope: Festgehaltene v1-Nutzungsentscheidung und verbleibende technische Dateisystemgrenze aus dem abgeschlossenen Issue #26; #11 bleibt ein separates Release-Gate
- Prüfstand: `0a3f1ea8328fac8368e1407342e2346b1bc051bf`

## Anlass

Der Quellenimport, die Reconciliation, der Suchtreffer-Open und der read-only Browser verwenden lokale Dateisystemadapter. Bereits vorhandene Grants, Scope-Prüfungen, Kandidatenbindung, Limits und Fehlerzustände begrenzen diese Vorgänge. Sie beantworten aber nicht die Produktfrage, gegen welche lokale Schreibberechtigung die Anwendung Quellen lesen können muss. Eine Auswahl im Dialog oder eine unveränderte Pfadzeichenfolge ist keine Dateisystemisolation.

Issue #26 ist abgeschlossen. Diese ADR hält die akzeptierte v1-Nutzungsgrenze, verbleibende technische Risiken und mögliche spätere Alternativen fest; sie ändert weder Scannerverhalten noch Verträge, Berechtigungen oder Release-Gates.

## Tatsächlicher Ist-Stand

`MarkdownSourceScanner` liegt in Infrastructure und implementiert die bestehenden Core-Verträge `IMarkdownSourceScanner` und `IMarkdownSourceBrowser`. Der Scanner prüft Root-/Dateiattribute und Dateityp, enumeriert Pfadnamen und öffnet ausgewählte Pfade anschließend mit `FileStream` im Lesemodus. Diese Schritte sind getrennt. `BrowseSourceDocuments` hält Grant-, Workspace-, Scope- und erneute Kandidatenprüfungen in Core; Import und `ReconcileSource` indexieren nur einen vollständigen, passend gebundenen Scan. Für einen abgelehnten oder unvollständigen Reconcile-Scan verwirft der bestehende Pfad Teilresultate.

Das ist ein vorhandenes defensives Verhalten, kein handlegebundener Root-Vertrag und kein Schutz gegen parallele Änderungen durch einen anderen Prozess. Die verfügbare .NET-API [`File.OpenHandle`](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.openhandle?view=net-10.0) nimmt einen Datei-`path` entgegen und liefert einen `SafeFileHandle`; sie dokumentiert keinen relativ zu einem bereits autorisierten Root-Handle aufgelösten Pfad. Sie ist nicht der hier beschriebene Scannerpfad und ein Methodenwechsel allein löst die offene Produktgrenze daher nicht.

Auch ein später gebundener Handle würde zunächst nur das geöffnete Objekt adressieren. Er macht dessen Inhalt nicht unveränderlich, wenn ein anderer Prozess mit Schreibrecht dieselbe Datei in-place ändern darf; dafür müsste die Vertrauensannahme oder ein zusätzlicher OS-seitiger Schreibschutz ausdrücklich festgelegt werden.

Die integrierte Probe aus [#87](https://github.com/MaikHo/MaiksB-Studio/pull/87) ist ein nützliches, enges Datenorakel: bei aktivem Grant erhält ein echter temporärer SQLite-/FTS-Workspace den alten Treffer, wenn ein synthetisches Ergebnis abgelehnt wird; ein vollständiges Ergebnis ersetzt ihn. Der unabhängige Testreview berichtet 291/291 Solutiontests und dokumentiert den CI-Stand zu diesem Reviewzeitpunkt ([Abnahme und Grenzen](https://github.com/MaikHo/MaiksB-Studio/pull/87#issuecomment-7489295406)); der gesonderte finale Integrationsentscheid belegt nach unverändertem Basis-/Head-Stand 5/5 CI-Jobs ([Votum](https://github.com/MaikHo/MaiksB-Studio/pull/87#issuecomment-7489311666)). Das belegt Index-/Grantfolgen dieses Falls, nicht die Identität des geöffneten Dateisystemobjekts.

## Vertrauensoptionen und v1-Entscheidung

### A. Explizit benutzerkontrollierte lokale Quellen (KISS-Baseline)

**Entschiedene Nutzungsgrenze für v1:** Quellen sollen selbst kontrollierte lokale Quellen sein. Nutzer:innen dürfen dafür keine Ordner verwenden, in die andere nicht vertrauenswürdige Personen oder Prozesse gleichzeitig schreiben können. Die Anwendung erkennt oder erzwingt diese Grenze derzeit nicht automatisch. Sie bietet keine Isolation gegen bösartige lokale Konkurrenz; der Scanner ist keine Sicherheitsbarriere zwischen Prozessen mit derselben Benutzeridentität. Die Wahl eines Ordners oder eine unveränderte Pfadzeichenfolge beweist diese Vertrauensannahme nicht.

Aus dieser Entscheidung folgt keine pauschale Unterstützung oder Ablehnung von Mounts, Wechseldatenträgern, freigegebenen oder synchronisierten Verzeichnissen. Die Anwendung klassifiziert solche Umgebungen nicht automatisch. Nutzer:innen müssen selbst beurteilen, ob die Quelle unter ihrer Kontrolle steht und keine nicht vertrauenswürdigen gleichzeitigen Schreiber hat. Die Entscheidung begründet keine Garantie gegen Kontenübernahme, Administrator oder Kernel.

Diese Grenze erhält den bestehenden Use-Case-/Infrastructure-Schnitt und erfordert keine parallele native Abstraktion. Sie darf nicht als Schutz gegen feindliche lokale Konkurrenz, Kontenübernahme, Administrator oder Kernel formuliert werden.

### B. Optionaler strikt rootgebundener Native Reader in Infrastructure

Nur falls die Schutzanforderung später ausdrücklich geändert wird, kann ein einzelner Infrastructure-Reader als möglicher nächster Schnitt untersucht werden. Sein noch zu spezifizierender Vertrag müsste einen vom gewährten Root aus aufgelösten, tatsächlich geöffneten regulären Gegenstand lesen, die bestehenden Größenlimits einhalten und Ablehnung/Unverfügbarkeit statt Bytes oder eines leeren vollständigen Scans zurückgeben. Core behielte Grant-, Workspace- und Scope-Autorität; Views und ViewModels bekämen keine Datei- oder Sicherheitslogik. Bestehende Core-Verträge wären zunächst weiterzuverwenden, soweit sie diesen Vertrag korrekt ausdrücken. Das wäre erst nach genauer Vertrags- und Plattformprüfung zu entscheiden.

**Linux-Kandidat:** [`openat2(2)`](https://man7.org/linux/man-pages/man2/openat2.2.html) stellt Root-bezogene Auflösungsregeln wie `RESOLVE_BENEATH`/`RESOLVE_IN_ROOT` und Link-Regeln bereit. Die Linux man-pages nennen Linux 5.6 als Einführung. Der Aufruf ist ein Linux-Systemaufruf ohne glibc-Wrapper; ein Adapter müsste ABI, `syscall`-Übergabe, unterstützte Kernel, Root-Handle, Dateityp, Limits und Fehler wie `EAGAIN` auf den tatsächlich zugelassenen Dateisystemen belegen. Eine strengere Betriebsart darf bei fehlender Fähigkeit nicht still auf den aktuellen Pfad-Open zurückfallen.

**macOS separat:** Apples [XNU-Header `fcntl.h`](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/sys/fcntl.h#L120-L185) führt die No-Follow-Konstanten `O_NOFOLLOW` und `O_NOFOLLOW_ANY`; derselbe festgelegte Quellstand deklariert `openat` und trägt dafür eine Header-Availability-Angabe ([Deklaration](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/sys/fcntl.h#L730-L740)). Diese Headerquelle belegt weder SDK-Verfügbarkeit noch Laufzeit-Mindestversion oder B-Studio-Support. Apples archivierte [`open(2)`-Manpage](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/open.2.html) beschreibt `O_NOFOLLOW` für den Zielpfad der Öffnung; das allein belegt keine vollständige Root-/Komponentenauflösung. Die recherchierten Apple-Primärquellen belegen native Bausteine, aber weder deren Eignung als gleichwertigen Linux-`openat2`-Vertrag noch ein für B-Studio geprüftes Minimum an macOS-Versionen. Falls App Sandbox eingesetzt wird, beschreibt Apple außerdem [benutzerausgewählten Dateizugriff und Security-scoped URLs](https://developer.apple.com/documentation/Security/accessing-files-from-the-macos-app-sandbox); diese Prozessberechtigung ist separat von der Identität einer einzelnen Datei zu bewerten. Die aktuelle Projektmatrix testet macOS x64 und arm64 auf den jeweiligen CI-Runnern; sie bestimmt kein Deployment-Minimum. Beide Architekturen und jedes festgelegte Minimum müssten für einen nativen Adapter gesondert gebaut und geprüft werden.

**Windows sekundär:** Microsoft dokumentiert bei [`CreateFile3`](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfile3) eine Option, Pfadumleitungen durch Reparse Points/Symlinks abzulehnen; die API ist laut Anforderungen ab Windows 11 24H2 und Windows Server 2025 verfügbar und nimmt einen Pfad. [`NtCreateFile`](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntcreatefile) dokumentiert ein `RootDirectory`-Handle für relative Namen. Diese Bausteine ergeben noch keinen geprüften B-Studio-Reader. Ältere Windows-Versionen, NTFS-/ReFS-/SMB-Verhalten, Reparse-Typen und ein belastbarer Vertrag benötigen separate Prüfung; Unix-Semantik wird nicht übertragen.

Nur eine tatsächlich native Implementierung und plattformspezifische Tests könnten diese Option weiter begründen. Der Vorschlag behauptet keine Verfügbarkeit oder Abnahme durch SDK-Dokumentation, CI-Runnernamen oder vorhandene Pfadtests.

### Dokumentierte SDKs und tatsächlich getestete Plattformen

Der Desktop zielt auf `net10.0`; [sein Projekt](../../src/MaiksB.Studio/MaiksB.Studio.csproj) listet `linux-x64`, `osx-x64`, `osx-arm64` und `win-x64`; [`global.json`](../../global.json) fordert SDK `10.0.404` mit `rollForward` auf `latestPatch` und ohne Pre-Releases. Diese Angaben definieren weder ein minimales Linux-Kernel-/Dateisystemniveau noch ein macOS-Deployment-Target oder eine Windows-Mindestversion. Die dokumentierte CI-Matrix baut/tests die aktuellen Ubuntu-, macOS-Intel-, macOS-ARM- und Windows-Runner; sie belegt die tatsächlich dort ausgeführten Läufe, keine älteren OS-/Kernelstände. Der oben verlinkte #87-Nachweis enthält keinen nativen Reader. Für dieses ADR wurden keine Tests oder Plattform-Builds ausgeführt.

### C. Tatsächliche Prozess-/Account-Isolation

Wenn die Anforderung auch einen feindlichen lokalen Prozess mit derselben Benutzeridentität umfasst oder die Quelldateien nicht vertrauenswürdig sind, wäre ein Worker unter derselben Identität keine zusätzliche Sicherheitsgrenze. Eine stärkere Alternative wäre ein separat berechtigter Account oder eine vom Betriebssystem erzwungene Sandbox mit minimalem Zugriff ausschließlich auf freigegebene Quellen, eng begrenztem IPC, Nichtvererbung unnötiger Handles und kontrollierter Lebensdauer. ACLs, Dateiauswahl, Betrieb, Portabilität und Wiederherstellung wären Teil des Entwurfs. Das ist deutlich teurer, plattformabhängig und kein Anlass, eine allgemeine Sandbox selbst zu bauen. Auch dies schützt nicht automatisch gegen Administrator- oder Kernelkontrolle.

## Noch offene Produktfragen

Die Vertrauensgrenze Option A für v1 ist entschieden. Vor einem späteren stärkeren Schutz oder einer Ausweitung der Produktgrenze wären gesonderte Entscheidungen nötig:

1. Falls stärkerer Schutz gefordert wird: Gegen welchen konkreten Angreifer und auf welchen OS-Versionen/Architekturen muss er gelten? Genügt ein optionaler Native Reader, dessen Capability bei fehlender Unterstützung geschlossen ausfällt?
2. Falls eine getrennte OS-Identität verlangt wird: Sind Installation, Quellfreigabe und Betrieb eines minimalprivilegierten Readers Produktanforderung?

**KISS-Folge:** Option A ist die festgelegte Vertrauensgrenze für v1. Option B darf erst als begrenzter Infrastructure-Schnitt entworfen werden, wenn eine konkrete stärkere Schutzanforderung und Zielplattformen benannt sind. Option C setzt eine echte OS-Isolationsanforderung voraus.

## Architekturgrenzen, defensive Orakel und Restnachweise

Core bleibt zuständig für Workspace-/Source-Grants, Scope, Revalidierung und die Regel, nur vollständige gebundene Scanresultate zu indexieren. Infrastructure bleibt Eigentümer des lokalen Dateisystemzugriffs, Limits, Typ- und Fehlerabbildung sowie eines möglichen Native Readers. Views/Picker bleiben UI-Adapter; Präsentation vermittelt keine Autorität. SQLite-Grant und FTS-Index bleiben getrennte Rollen ohne gemeinsame Transaktion. Die in #87 geprüfte Erhaltung des bisherigen FTS-Zustands bei abgelehntem Scan bleibt ein notwendiges, aber nicht ausreichendes Orakel.

Vor einer strengeren Native-Reader-Entscheidung fehlen mindestens: exakte Root-Handle-Bindung und Close-/Dispose-Lifetime; Typ-/Link-/Mount-Regeln der unterstützten Plattformen und Dateisysteme; begrenzte Lese- und Fehlersemantik; Fail-closed-Verhalten ohne stillen Fallback; Tests auf festgelegten Mindestversionen und Architekturen. Harmlose Vertragstests mit synthetischen Quellen können Core-/Indexfolgen belegen, ersetzen aber keine native Abnahme des tatsächlichen Opens. In diesem Entscheidungsschritt wurde keine Race-Reproduktion, kein Angriff, kein Native Adapter und kein Test ausgeführt.

Issue [#26](https://github.com/MaikHo/MaiksB-Studio/issues/26) ist abgeschlossen und hat die v1-Nutzungsgrenze samt Restrisiko dokumentiert; daraus folgt keine technische Race-Freiheit oder Releasefreigabe. Release-/Lieferfreigabe bleibt unverändert Aufgabe des separaten [Issue #11](https://github.com/MaikHo/MaiksB-Studio/issues/11).

## Technische Vorarbeiten und Quellen

- Issue-Reviews: [defensive Vorprüfung und Plattformoptionen](https://github.com/MaikHo/MaiksB-Studio/issues/26#issuecomment-7483630303), [Reconcile-/Browser-Vertragsgrenze](https://github.com/MaikHo/MaiksB-Studio/issues/26#issuecomment-7487919970), [Abnahme des synthetischen #87-Nachweises](https://github.com/MaikHo/MaiksB-Studio/issues/26#issuecomment-7489322172).
- Bestehender Browserpfad und dessen ausdrücklich nicht atomare Dateisystemgrenze: [ADR 0024](0024-read-only-source-browsing.md).
- Linux: [`openat2(2)` man-pages](https://man7.org/linux/man-pages/man2/openat2.2.html).
- Apple: [XNU-Header `fcntl.h`, No-Follow-Konstanten](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/sys/fcntl.h#L120-L185) und [openat-Deklaration](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/sys/fcntl.h#L730-L740), [archivierte macOS `open(2)`-Manpage](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/open.2.html), [App-Sandbox-Dateizugriff](https://developer.apple.com/documentation/Security/accessing-files-from-the-macos-app-sandbox).
- .NET: [`File.OpenHandle`, .NET 10](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.openhandle?view=net-10.0).
- Windows, nachrangig: [CreateFile3](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfile3), [NtCreateFile](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntcreatefile).
