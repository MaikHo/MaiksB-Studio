# Arbeitsregeln

- Verbindlicher Stack: C#/.NET 10 LTS, Avalonia, ReactiveUI, Microsoft DI. Deutsch für Projektdoku, DE/EN für UI.
- Lies vor Änderungen [Entwicklungsrichtlinien](docs/entwicklungsrichtlinien.md), [Architektur](docs/architektur.md), [Bedrohungsmodell](docs/bedrohungsmodell.md) und das zugehörige Issue. Bedingungen außerhalb des Issues nicht stillschweigend ändern.
- Halte die Verantwortlichkeiten verbindlich ein: Views sind Darstellung und schmale UI-Adapter; ViewModels enthalten Präsentationszustand und ReactiveUI-Commands; Models schützen fachliche Regeln und Invarianten; Application Services führen UI-unabhängige Use Cases aus; Infrastructure implementiert technische Grenzen. Kein SQLite-/Dateisystem-Orchestrieren und keine Avalonia-Controls in ViewModels. Abhängigkeiten zeigen vom Host über Use Cases zu fachlichen Verträgen, nicht vom Kern zu UI oder Infrastruktur.
- Nutze vorhandene .NET-, Avalonia- und ReactiveUI-Mechanismen statt paralleler Eigenbauten. Neue Änderungen benötigen passende Unit-, Integrations- oder Headless-Tests und eine Architekturprüfung zusätzlich zu grünem Build/CI. Dokumentiere Abwägungen und Ausnahmen gemäß Richtlinie; keine mechanischen Zeilenlimits.
- Jede Delegation und jeder Review nennt betroffene Architekturgrenzen, prüfbare Akzeptanzkriterien und relevante Sicherheits-/Testinvarianten. Die Richtlinie gilt für alle Beiträge und hebt keine Eigentümervorgaben auf.
- Pro Aufgabe eigener Branch und PR; nie direkt auf main schreiben. Codex darf nicht mergen. Die Merge-Berechtigung des Technical Lead gilt nur solange vom Eigentümer erteilt. Keine automatischen Freigaben.
- Local First und lesende Quellen. Keine Dokumente, Zugangsdaten, privaten Pfade oder Firmeninformationen in Git, Logs oder externe Provider übertragen.
- Keine kostenpflichtigen Dienste, keine stillen Modellwechsel. Keine Tests behaupten, ohne sie ausgeführt zu haben.
- Änderungen an Sicherheitsgrenzen oder neuen Abhängigkeiten benötigen Nachweis und ggf. ADR; [Lizenz-Gate](DEPENDENCIES.md) einhalten.
