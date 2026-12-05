# Arbeitsregeln

- Verbindlicher Stack: C#/.NET 10 LTS, Avalonia, ReactiveUI, Microsoft DI. Deutsch für Projektdoku, DE/EN für UI.
- Lies [Architektur](docs/architektur.md), [Bedrohungsmodell](docs/bedrohungsmodell.md) und das zugehörige Issue. Bedingungen außerhalb des Issues nicht stillschweigend ändern.
- Pro Aufgabe eigener Branch und PR; nie direkt auf main schreiben. Codex darf nicht mergen. Die Merge-Berechtigung des Technical Lead gilt nur solange vom Eigentümer erteilt. Keine automatischen Freigaben.
- Local First und lesende Quellen. Keine Dokumente, Zugangsdaten, privaten Pfade oder Firmeninformationen in Git, Logs oder externe Provider übertragen.
- Keine kostenpflichtigen Dienste, keine stillen Modellwechsel. Keine Tests behaupten, ohne sie ausgeführt zu haben.
- Änderungen an Sicherheitsgrenzen oder neuen Abhängigkeiten benötigen Nachweis und ggf. ADR; [Lizenz-Gate](DEPENDENCIES.md) einhalten.
