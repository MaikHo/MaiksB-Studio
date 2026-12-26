# Technische Abnahme: Offline-Explorer und interne Navigation · v1.0

**Stand: 07.12.2026 · Technische Abnahme bestanden, keine Produkt- oder Releasefreigabe.**

**Gegenstand:** Der freigegebene Produktschnitt #63 → #24. Er ergänzt die [Architekturfreigabe](architektur-freigabe.md) und den [Bericht v1.1 zur Grundarchitektur](architektur-abnahme-v1.md), ersetzt sie aber nicht. Produktbasis vor diesem Schnitt: [`eac9905a89bbe065ef6eaa3dfcddf733d8c6b9bc`](https://github.com/MaikHo/MaiksB-Studio/tree/eac9905a89bbe065ef6eaa3dfcddf733d8c6b9bc).

## Was sich für den Nutzer ändert

Vorher blieb nach Öffnen eines bestehenden Workspaces die Liste genehmigter Quellen zwar verfügbar, aber eine dauerhaft freigegebene Quelle konnte nicht direkt erneut als Dokumentliste geöffnet werden. Import-/Reindex-Scan und Suche waren getrennte vorhandene Zugänge. Markdown-Vorschauen renderten inerte Links. Jetzt: Workspace erneut öffnen → freigegebene Quelle wählen → ein Dokument aus der begrenzten Liste ausdrücklich öffnen → einen relativen Link im selben Quellenroot aktivieren → zurück. Kein neuer Import, Indexaufbau, LLM-Call, Netzabruf oder OS-Linkhandler als Voraussetzung. Bereits importierte ungebundene Vorschauen und Treffer außerhalb der expliziten Browse-Darstellung erhalten dadurch keine neue Linkautorität.

## Architektur und Entscheidungen

**Historische Übersicht (vereinfachte Darstellung).** Der vollständige Originaldiagrammtext bleibt unverändert versioniert.

![Historischer Offline-Explorer](diagrams/historisch-offline-explorer.png)

**Textalternative:** SourceBrowserViewModel ruft BrowseSourceDocuments auf; der Use Case nutzt den gebundenen Grant-Reader und IMarkdownSourceBrowser, dessen Adapter lokale Metadaten und gezieltes Lesen liefert. Das ViewModel überträgt das UI-neutrale Dokument an DocumentViewModel und der Presenter stellt es über den Markdig AST dar. Native Eingabe erzeugt nur einen Proposal an den Browser-ViewModel; sie autorisiert keinen Zugriff.

[Originale Mermaid-Quelle](diagrams/historisch-offline-explorer.mmd) · [Graphviz-Quelle der Übersicht](diagrams/historisch-offline-explorer.dot)

- **#63 · Liste vor Text.** [ADR 0024](adr/0024-read-only-source-browsing.md). Der [Core-Use-Case](../src/MaiksB.Studio.Core/Sources/BrowseSourceDocuments.cs) koordiniert Scope, Grant-Lesung und Kandidatenmitgliedschaft. [Infrastructure](../src/MaiksB.Studio.Infrastructure/Sources/MarkdownSourceBrowser.cs) teilt Filter und Budgets des Scanners; die Liste liest keine Dokumenttexte. Nur der ausgewählte und revalidierte Kandidat wird gelesen. Grants liegen weiterhin autoritativ im Workspace-Store; FTS bleibt abgeleitet und ist nicht Teil dieses Lesepfads.
- **#24 · Link als Vorschlag, nicht als Autorisierung.** [ADR 0025](adr/0025-safe-relative-markdown-navigation.md). Markdig 1.6.0 (BSD-2-Clause, unverändert) liefert Syntax; der [Presenter](../src/MaiksB.Studio/Views/MarkdownDocumentPresenter.cs) rendert statisch bzw. erzeugt einen nativen Button für einen sicher aufgelösten Kandidaten. Der [Browser-VM](../src/MaiksB.Studio/ViewModels/SourceBrowserViewModel.cs) prüft expliziten Darstellungskontext, Kandidatenliste und Epochen; Core revalidiert den Grant auch für Zurück. Fehlende Datei und Widerruf sind getrennt. Zurück ist bewusst begrenzt und kein allgemeiner Verlauf. Keine neue Rendering- oder Autorisierungsbibliothek; kein zweiter Operations-Lifecycle und keine Ablage eigener Suchtreffer.
- **Plattformpfade.** Kandidaten des Browse-Vertrags haben `/` als Segmenttrenner. Die Dateisystemgrenze übersetzt erst beim tatsächlichen Öffnen in den nativen Trenner; ein Unix-Dateiname mit literalem Backslash wird nicht unter einem kollidierenden kanonischen Namen angeboten. Keine Übersetzung frei eingegebener oder dekodierter URIs in Dateipfade.
- **Abbruch/Reaktivierung.** Der vorhandene Fenster-Lifecycle und die Workspace-/Quellenepochen bleiben maßgeblich; die zusätzliche Darstellungsgeneration trennt Navigation von einem gleichnamigen neu angezeigten Dokument. Ein verspäteter Link/Rücksprung darf weder dessen Inhalt noch den Öffnungsstatus übernehmen. Tabellen, Listen, Inline-Format und Code bleiben begrenzt gerendert. Absolute/externe, mehrdeutige, nicht gelistete Ziele, Anker/Query und aktive Bilder, HTML oder Mermaid werden nicht ausgeführt; nicht navigierbare Ziele bleiben sichtbar.

## Prüfnachweise am konkreten Stand

| Slice | Geprüfter PR-Head und integrierter Produktcommit | Eigene Linux-x64-Prüfung · SDK 10.0.404 | GitHub-PR-CI |
| --- | --- | --- | --- |
| #63 | [PR #66](https://github.com/MaikHo/MaiksB-Studio/pull/66), `c613548069cf15015fe32b949d34c09556b18457` → `33137f81d188d54ed89743bbbc44577edb2e5b0e` | 252/252 (102 Core, 150 Desktop); separat 51 Headless, 52 Integration, 51 Unit; 12 fokussierte Tests | [47720944324](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47720944324), 5/5 |
| #24 | [PR #67](https://github.com/MaikHo/MaiksB-Studio/pull/67), `1a138f9e258da057cf3066f759735e320b71805b` → `271a47d88327f25ba4ce83a1377f8632306cfff0` | 258/258 (104 Core, 154 Desktop); separat 54 Headless, 54 Integration, 51 Unit; 16 fokussierte Tests | [47738637294](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47738637294), 5/5 |

Plattform-CI: Linux, Windows, macOS Apple Silicon und Intel sowie separater Linux-Headless-Job. Headless bedeutet hier gerenderte Oberfläche mit echtem Avalonia-Headless-Pointer-/Keyboard-Input und echten Bindings, **kein** Start einer nativen Desktop-App. Die Dateisystem-/SQLite-Navigation ist separat mit synthetischen Dateien geprüft. Locked Restore, transitive NuGet-Prüfung, gezieltes XAML-Warning-Gate und unveränderter SBOM in den Prüfprotokollen. Paketgraph, Lizenzen und Laufzeitabhängigkeiten wurden durch die Slices nicht erweitert.

**Befunde aus der Abnahme:** Bei #63 demonstrierten zusätzliche Gegenproben veralteten Öffnungszustand und Refresh-Wechsel; sie wurden vor Integration korrigiert ([Review](https://github.com/MaikHo/MaiksB-Studio/pull/66#issuecomment-7467809605)). Bei #24 demonstrierten nicht kooperative Antworten einen hängenden Öffnungsstatus und verspäteten Rücksprung trotz damals grüner Standardtests; der Korrekturstand besitzt separate Regressionen. Später belegte [Windows-CI](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47736461605/job/146357542627) den abweichenden nativen Kandidatenpfad; die Lösung liegt am Adapter, nicht in einer schwächeren Assertion. Ein separates Linux-Headless-Ergebnis am Vorläufer zeigte einmal `CanExecute == false` nach einer Auswahl; Wiederholungen bestanden. Das ist keine gesicherte Ursachenanalyse; davon zu trennen ist der separate macOS-Test zur Presenter-Bindungsreihenfolge, der jetzt auf das beobachtete Binding wartet. Siehe die [unabhängige Abnahme mit exakten Prüfnachweisen](https://github.com/MaikHo/MaiksB-Studio/pull/67#issuecomment-7470422380).

## Restgrenzen und Votum

- [#26](https://github.com/MaikHo/MaiksB-Studio/issues/26): keine handlebasierte Dateiidentität/TOCTOU-Garantie. Schutz vor konkurrierendem feindlichem lokalem Dateiaustausch wird nicht behauptet. Keine transaktionsübergreifende Atomarität zwischen Grant, Index und Dateisystem.
- [#25](https://github.com/MaikHo/MaiksB-Studio/issues/25) technischer Branchschutz bleibt Eigentümeraktion. [#11](https://github.com/MaikHo/MaiksB-Studio/issues/11), native Desktop-Smokes und tatsächlicher IDE-Previewer bleiben offen. Kein Binärrelease und keine Freigabe zur Produktion.
- **Empfehlung:** Den eingegrenzten Offline-Leseweg praktisch vorführen und auf Linux, macOS und Windows nativ prüfen (Wiederöffnung, Fokus/Pfeiltasten/Enter, Rücksprung, Zielentfernung). Danach mit Maik bewerten, ob [#64](https://github.com/MaikHo/MaiksB-Studio/issues/64) als nächstes sinnvoll ist. Der Bericht erteilt keine neue Implementierungsfreigabe. Bis zu Maiks ausdrücklicher Entscheidung keine weiteren Produktmodule.

**Spätere Ergänzung:** [Nachprüfung v1.0](offline-explorer-nachpruefung-v1.md) dokumentiert die deterministische Headless-Gegenprobe, den Browse-Benchmark und die gesondert ausstehende native Abnahme.
