# Beiträge

Vor Planung und Änderung sind die [verbindlichen Entwicklungsrichtlinien](docs/entwicklungsrichtlinien.md), [Architektur](docs/architektur.md), [Bedrohungsmodell](docs/bedrohungsmodell.md) und das ausgewählte Issue zu lesen. Die Richtlinie beschreibt Verantwortlichkeiten, Beispiele, Tests, Architekturprüfung, Ausnahmen und den Umgang mit bestehenden Übergangsschulden.

1. Issue mit Scope, Abhängigkeiten und prüfbaren Kriterien auswählen.
2. Eigenen Branch von aktuellem main anlegen, z. B. `feature/2-desktop-ci`. Keine Direkt-Commits auf main.
3. Kleine, überprüfbare Änderungen; passende Tests tatsächlich ausführen und Ergebnis, Umgebung, Architekturprüfung und offene Grenzen im PR dokumentieren. Sicherheitsmeldungen bitte nicht als öffentliche Issues.
4. Vor Merge Diff, Architekturverantwortlichkeiten, Lizenz-/Sicherheitsgrenzen und CI-Nachweise prüfen. Grüne CI allein ist keine Architekturfreigabe. Der Eigentümer oder der ausdrücklich autorisierte Technical Lead führt den Merge durch, nie der Implementierungsagent. Produktabnahme bleibt beim Eigentümer.
