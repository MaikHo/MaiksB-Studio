# ADR 0021: Enger AVLN3001-Gate für Avalonia-XAML

- **Status:** Vorgeschlagen im Draft zu Issue #50; unabhängige Abnahme ausstehend
- **Datum:** 2026-12-06
- **Geltungsbereich:** Desktop-Projekt, Avalonia 11.3.9, Release-Build und CI

## Entscheidung

Die projektweite `NoWarn`-Ausnahme für AVLN3001 wird entfernt. Der Strict-Release-Build führt weiterhin `-warnaserror` aus; ausschließlich AVLN3001 wird über `-warnnotaserror:AVLN3001` als sichtbare Warnung bis zum nachgelagerten Gate zugelassen. `tools/verify_avalonia_xaml_warning.py` liest die tatsächliche Compilerdiagnose und akzeptiert exakt ein Paar aus XAML-Dateiname und Avalonia-URI:

```text
MainWindow.axaml
avares://MaiksB.Studio/MainWindow.axaml
```

Jede weitere betroffene XAML-Datei oder URI, ein fehlender erwarteter Befund oder eine nicht erkennbare AVLN3001-Ausgabe lässt den Buildschritt fehlschlagen. Alle übrigen Warncodes bleiben durch `-warnaserror` unmittelbar Fehler. Ein negativer CI-Nachweis auf Linux fügt vorübergehend ein synthetisches `WarningGateProbe.axaml` mit einem erforderlichen Konstruktor hinzu. Der Strict-Build erzeugt die zweite AVLN3001-Meldung; die Probe bestätigt, dass der exakt eine zusätzliche URI-Eintrag von der Allowlist abgelehnt wird. Anschließend entfernt das Skript beide Quelldateien, und der folgende normale Gate-Build führt einen `Rebuild` ohne Probe aus.

## Pfadinventar am Entscheidungsstand

| XAML-Ressource | Codebehind / Erzeugung | Aktueller Runtime-/Populate-Pfad | AVLN3001-Bewertung |
|---|---|---|---|
| `App.axaml` | `App.axaml.cs`; öffentlicher parameterloser `App()` | `App.Initialize()` ruft `AvaloniaXamlLoader.Load(this)`; App wird von Avalonia erzeugt | Kein Befund |
| `MainWindow.axaml` | `MainWindow.axaml.cs`; produktiver Konstruktor erhält die spezialisierten Module und ist DI-gebunden | `DesktopServices` löst `MainWindow` auf; sein Konstruktor ruft den kompilierten Populate-Pfad über `AvaloniaXamlLoader.Load(this)` auf | Einziger erlaubter Befund; der URI-Loader kann den Typ nicht selbst konstruieren |
| `Views/WorkspaceView.axaml` | `WorkspaceView.axaml.cs`; öffentliche parameterlose Konstruktion | Der Window-XAML-Baum erzeugt das Control; `Load(this)` lädt dessen eigenen XAML-Baum | Kein Befund |
| `Views/SearchView.axaml` | `SearchView.axaml.cs`; öffentliche parameterlose Konstruktion | Der Window-XAML-Baum erzeugt das Control; `Load(this)` lädt dessen eigenen XAML-Baum | Kein Befund |
| `Views/SearchResultsView.axaml` | `SearchResultsView.axaml.cs`; öffentliche parameterlose Konstruktion | `DocumentView.axaml` enthält das Control; `Load(this)` lädt dessen eigenen XAML-Baum | Kein Befund |
| `Views/SourceManagerView.axaml` | `SourceManagerView.axaml.cs`; öffentliche parameterlose Konstruktion | Der Window-XAML-Baum erzeugt das Control; `Load(this)` lädt dessen eigenen XAML-Baum | Kein Befund |
| `Views/DocumentView.axaml` | `DocumentView.axaml.cs`; öffentliche parameterlose Konstruktion | Der Window-XAML-Baum erzeugt das Control; `Load(this)` lädt dessen eigenen XAML-Baum | Kein Befund |

`x:DataType` dient kompilierten Bindings, konstruiert aber kein ViewModel. Der Window-Constructor, DI-Auflösung und die UI-Lifecyclesemantik bleiben unverändert. Es entsteht kein neuer Produktions-Fallback, kein Service Locator und kein zusätzlicher Konstruktor.

## Versionsgebundene Belege und Alternativen

Der Compilerbefund wurde nach Locked Restore auf dem Ausgangscommit `226c9e3e62ae02782ca4e104693049bc1605f1a9` lokal neu erzeugt: Desktop-`Rebuild` mit leerem `NoWarn` und `-warnaserror` scheiterte ausschließlich an AVLN3001 für `MainWindow.axaml`. Derselbe Build mit `-warnnotaserror:AVLN3001` zeigte eine sichtbare Warnung und endete erfolgreich. Die Version ist in `Directory.Packages.props` auf Avalonia 11.3.9 festgelegt.

Der gepinnte [Avalonia-Compilerpfad `XamlCompilerTaskExecutor.cs`](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Build.Tasks/XamlCompilerTaskExecutor.cs) erzeugt AVLN3001 für die jeweilige Ressource, wenn der generierte URI-Dispatcher weder einen öffentlichen parameterlosen Konstruktor, einen `IServiceProvider`-Konstruktor noch einen kompilierten Buildpfad findet. Der kompilierte `AvaloniaXamlLoader.Load(this)`-Pfad verwendet den generierten `!XamlIlPopulate`-Aufruf; das ist nicht der URI-Lader, dessen Warnung hier gemeint ist. Der gepinnte [Diagnosefilter `XamlCompilerDiagnosticsFilter.cs`](https://github.com/AvaloniaUI/Avalonia/blob/11.3.9/src/Avalonia.Build.Tasks/XamlCompilerDiagnosticsFilter.cs) extrahiert den Diagnosecode und Schweregrad per Regex aus den übergebenen AnalyzerConfig-Dateien und verarbeitet EditorConfig-Abschnitte nicht dateispezifisch. Ein `NoWarn` oder `-warnnotaserror` für diesen Code lässt sich damit nicht nur auf `MainWindow.axaml` beschränken.

Die Alternativen wurden so bewertet:

1. **AVLN3001 als Fehler belassen:** Strict Build scheitert am aktuell beabsichtigten DI-Windowpfad.
2. **`NoWarn` im Desktopprojekt belassen:** der Code wird ohne sichtbare Diagnostic für jede zukünftige XAML-Ressource dieses Projekts unterdrückt; verworfen.
3. **Öffentlichen parameterlosen Konstruktor bzw. Default-Service-Provider ergänzen:** würde nur den URI-Lader zufriedenstellen, aber die produktive DI-/Lifecyclegrenze umgehen oder einen unnötigen produktiven Fallback hinzufügen; nicht geändert.
4. **Code global als sichtbare Warnung und nachgeschaltete URI-Allowlist:** gewählt. Das Gate inspiziert die tatsächlichen Compilerdiagnosen, ist versions-/ressourcenspezifisch und prüft die Negativprobe mit echtem synthetischem XAML.

## Previewer und Grenzen

Der Cloud-Desktop bot keine Avalonia-fähige IDE oder Previewer-Extension; eine praktische Vorschau wurde daher nicht ausgeführt. Headless, Runtime-Loader und `!XamlIlPopulate` ersetzen diesen Nachweis nicht. Avalonias aktuelle Dokumentation verlangt ein eigenständiges Desktop-Executable und beschreibt den XAML-Previewer in Visual Studio, VS Code und Rider: [XAML live previewer und Design-Time-Einstellungen](https://docs.avaloniaui.net/docs/app-development/xaml-preview-and-design-settings).

Reproduzierbare manuelle Prüfung nach unabhängiger IDE-Installation:

1. Repository in Rider mit AvaloniaRider-Plugin, Visual Studio mit Avalonia-Extension oder VS Code mit Avalonia-Extension öffnen; Solution im Repo-Root mit `dotnet restore MaiksB.Studio.sln --locked-mode` wiederherstellen und Release-Build ausführen.
2. Nacheinander `App.axaml`, `MainWindow.axaml` und die fünf Views unter `Views/` öffnen. Im IDE-Menü die XAML Preview/Split View einschalten und den dokumentierten Previewer-Schritt „Build“ ausführen.
3. Die erzeugte Preview je Ressource auf den sichtbaren Control-Baum und das jeweilige XAML prüfen; besonders `MainWindow.axaml` separat dokumentieren, da sein produktiver Typ nur über DI konstruiert wird und kein URI-Konstruktor vorgesehen ist. Eine Previewer-Konstruktion, die einen solchen Default verlangt, gilt als nicht unterstützt, bis eine separate isolierte Design-Time-Entscheidung getroffen ist.
4. Zusätzlich im Terminal `python3 tools/verify_avalonia_xaml_warning.py --verify` ausführen; dies prüft die Compilerdiagnosen, nicht die Darstellung des Previewers.

## Übernahme in #34

Für die spätere Gesamt-Abnahme festhalten: (a) `NoWarn` entfernt, (b) Strict-Build bleibt aktiv mit genau einem AVLN3001-Code ausnahmsweise sichtbar nicht-as-error, (c) das Gate whitelisted nur MainWindow-Datei und URI, (d) synthetische zweite XAML-Warnung ist negativ nachgewiesen, (e) die sieben Ressourcenkonstruktionen wurden inventorisiert, (f) IDE-Previewer bleibt bis zu einem tatsächlichen IDE-Lauf ungeprüft. Ändert sich Avalonia, Loaderpfad, MainWindow-Konstruktor oder Diagnoseausgabe, muss die Versionsbegründung samt Negativprobe erneut bestätigt oder die Allowlist entfernt werden.
