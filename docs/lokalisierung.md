# Lokalisierung der Desktop-Shell

Die UI-Texte für Workspace, Quellenfreigabe, Suche, Reindex und Widerruf liegen in `WorkspaceCopy.resx` (Deutsch als neutrale Sprache) und `WorkspaceCopy.en.resx` (Englisch als Satellitenressource). `ResourceManager` und MSBuild/.NET-resgen übernehmen Laden und Kultur-Fallback; es gibt keine zusätzliche Laufzeitabhängigkeit oder eigene Ressourcentechnik.

`WorkspaceViewModel` hält weiterhin nur den ausgewählten Sprachzustand und einen unveränderlichen Snapshot der aktuell darzustellenden Shell-Beschriftungen. Die Übersetzungstexte selbst stehen in den Ressourcen. Beim Aktivieren abonniert das ViewModel den Sprachzustand; bei Deaktivierung wird diese Subscription wie bisher freigegeben. Bei erneuter Aktivierung wird der aktuelle Sprachwert erneut abgebildet. `ReactiveWindow` bleibt alleiniger Eigentümer der View-Aktivierung.

`de` ist die neutrale Ressourcenkultur. `en` verwendet die englische Satellitenressource; für Kulturen ohne eigene Satellitenressource greift `ResourceManager` auf die neutrale deutsche Ressource zurück. Fehlt ein Schlüssel in allen passenden Ressourcensätzen, erscheint sichtbar `[[Schlüsselname]]`, damit unvollständige Übersetzungen auffallen.

Die Ressourcen werden mit Unit-Tests auf beide UI-Sprachen, Kultur-Fallback und fehlende Schlüssel geprüft. Der bestehende Avalonia-Headless-Smoke-Test prüft Sprachwechsel, Workspace-Auswahl, Import, Suche und Widerruf durch echte Fenster-Controls. Weitere Kulturen, Pluralregeln und formatierte/nutzerdatengestützte Texte sind nicht Teil dieser Ressourcenschicht.
