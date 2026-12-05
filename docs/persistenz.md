# Lokale Workspace-Persistenz

`WorkspaceStore` ist ein kleiner lokaler Persistenzkern. Der Aufrufer gibt den Datenwurzelpfad und eine opake `WorkspaceId` ausdrücklich an. Es gibt keinen globalen oder Profil-Fallback. IDs sind zufällige kanonische UUIDs ohne Pfadzeichen; die gespeicherte Identität wird beim Öffnen und vor jedem Zugriff mit der ID verglichen. Wird eine Datenbankdatei einem anderen Workspace-Verzeichnis zugeordnet, wird der Zugriff abgelehnt.

Pro ID liegen `workspace.sqlite` und `index.sqlite` in einem eigenen Verzeichnis. `workspace.sqlite` ist autoritativ und enthält in dieser Stufe nur Schlüssel/Werte. `index.sqlite` enthält ausschließlich abgeleitete Einträge und kann unabhängig geleert und neu aufgebaut werden. Ein Neuaufbau leert die Indexeinträge atomar; er löscht weder Workspace-Zustand noch die Datenbankdatei. Das Produkt speichert noch keine Quellen- oder Suchdaten und registriert Workspace-IDs nicht in einem Benutzerprofil.

Jede Operation öffnet eine eigene SQLite-Verbindung. Die Methoden sind Task-basierte Wrapper um synchrone SQLite-I/O und führen diese Arbeit mit `Task.Run` außerhalb des aufrufenden/UI-Threads aus. Transaktionen sind kurz; der SQLite-Busy-Timeout ist auf zwei Sekunden begrenzt. Es gibt keine eigene Wiederholungswarteschlange. Nach dem Timeout erhält der Aufrufer einen Fehler und kann einen späteren Versuch steuern. Fehler im `WriteAsync`-Callback und Abbruch vor Commit rollen die Workspace-Transaktion zurück.

## Garantien und Grenzen

- Änderungen innerhalb einer einzelnen Datei sind SQLite-Transaktionen. Ein Fehler vor Commit rollt die betreffenden Änderungen zurück.
- `workspace.sqlite` und `index.sqlite` sind zwei Dateien. Es gibt keine gemeinsame Atomarität, und ein Dateisystem-/Prozessausfall kann beide Dateien unterschiedlich weit bringen. Der Index ist abgeleitet und wiederaufbaubar; autoritativer Zustand wird nicht aus dem Index rekonstruiert.
- Dateipfade werden ausschließlich aus dem ausdrücklich angegebenen Root und einer validierten UUID gebildet. Die API kann nicht feststellen, ob ein vom Aufrufer angegebener Pfad auf einem lokalen oder entfernten Dateisystem liegt; das bleibt eine Betriebsvoraussetzung.
- Ein beim Öffnen erkanntes unbekanntes Schema wird verständlich abgelehnt. Die Anwendung führt keine Migration und keine Neuinitialisierung eines bekannten neueren Schemas aus. Das garantiert keine forensische Unverändertheit bei Hardware-, Dateisystem- oder SQLite-Recovery-Vorgängen.
- Die Trennung schützt gegen versehentliche workspaceübergreifende Auswahl in der Anwendung. Sie ist keine Betriebssystem-Isolation gegenüber Prozessen desselben Benutzerkontos und keine Zusicherung gegen Dateiaustausch durch einen lokalen Angreifer.
- `RebuildIndexAsync` ist eine einzelne Indextransaktion. Gleichzeitige Indexoperationen werden durch SQLite koordiniert; ein Timeout kann die Bereinigung verhindern, ohne Workspace-Daten zu verändern.

Es gibt in dieser Stufe keine Scanner, FTS, MCP-, UI-, Backup- oder Restore-Funktionen. Der Store setzt voraus, dass er nicht parallel zu einem externen Prozess betrieben wird, der die Datenbankdateien austauscht oder verändert.
