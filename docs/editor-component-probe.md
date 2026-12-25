# AvaloniaEdit: isolierte Komponentenprobe für #260

**Stand 25.12.2026:** Diese Probe untersucht den Kandidaten Avalonia.AvaloniaEdit 11.3.0 mit Avalonia 11.3.9 am gleichen .NET-SDK 10.0.404 wie B-Studio. Sie ist **kein** integrierter Editor und keine Abnahme der Benutzeroberfläche.

## Quellen und Ergebnis
[Nuspec auf NuGet](https://www.nuget.org/packages/Avalonia.AvaloniaEdit/11.3.0), Originaltag [583f2f8279cf50830eb7fd79c73dec554a232abf](https://github.com/AvaloniaUI/AvaloniaEdit/tree/583f2f8279cf50830eb7fd79c73dec554a232abf), [MIT-Lizenz](https://github.com/AvaloniaUI/AvaloniaEdit/blob/583f2f8279cf50830eb7fd79c73dec554a232abf/LICENSE). Die lokal aus dem geladenen NuGet-Paket gelesene Nuspec bestätigt MIT, Repository-Commit und Avalonia 11.0.0 als Paketabhängigkeit. Das Paket enthält keine separate LICENSE/NOTICE-Datei; die Upstream-Lizenz muss bei möglicher späterer Auslieferung mit geprüft werden. Der gelockte Lauf löste Avalonia ausdrücklich als 11.3.9 auf. Sieben direkte/transitive Paket-IDs; neben den Probe-Referenzen nur Avalonia.BuildServices 11.3.2, Avalonia.Remote.Protocol 11.3.9 und MicroCom.Runtime 0.11.0. TextMate wurde nicht installiert; Highlighting-Grammatik, Lizenz von zusätzlichen Assets, vollständiger Produkt-Paketgraph und Auslieferung bleiben offen.

Linux x64: erste Wiederherstellung im isolierten Home scheiterte vor Restore am schreibgeschützten XDG-Laufzeitpfad; separaten beschreibbaren XDG_RUNTIME_DIR gesetzt. Danach Restore erfolgreich, erneut Locked Restore erfolgreich und `dotnet run -c Release --no-restore` grün. **6/6:** exakter Rohtext mit Unicode/Emoji, gemischten Zeilenenden, Tabellen, unbekannten Konstrukten; Zeilennummer-Property, explizite Hash-Änderung, Undo, Redo und ausdrückliche Ersetzung. Keine Quelldatei geändert, keine gerenderte Vorschau, kein integriertes B-Studio-UI, keine native Prüfung, kein TextMate- oder vollständiger Lizenznachweis.

## Reproduzieren (leeres temporäres Projekt außerhalb des Repositorys)
Datei `EditorComponentProbe.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Avalonia" Version="11.3.9" />
    <PackageReference Include="Avalonia.Headless" Version="11.3.9" />
    <PackageReference Include="Avalonia.Themes.Fluent" Version="11.3.9" />
    <PackageReference Include="Avalonia.AvaloniaEdit" Version="11.3.0" />
  </ItemGroup>
</Project>
```

Datei `Program.cs`:

```csharp
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using AvaloniaEdit;
using AvaloniaEdit.Document;

AppBuilder.Configure<Application>()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions())
    .SetupWithoutStarting();
Application.Current!.Styles.Add(new FluentTheme());
const string markdown = "# Überschrift\r\n## Unterüberschrift\n\n**Fett** *Kursiv*\r\n- Liste\n[Verweis](Dokumentation.md)\n\n| A | B |\n|---|---|\n| 😀 | ä |\n\n:::unbekannt\n<custom>x</custom>\n```mermaid\nflowchart TD\n```\r\n";
var editor = new TextEditor { Document = new TextDocument(markdown), ShowLineNumbers = true };
Require(editor.Document.Text == markdown, "raw source/Unicode/mixed EOL roundtrip");
Require(editor.ShowLineNumbers, "line number property");
var offset = editor.Document.Text.IndexOf("## Unter", StringComparison.Ordinal);
editor.Document.Replace(offset, 2, "###");
var edited = markdown.Replace("## Unter", "### Unter", StringComparison.Ordinal);
Require(editor.Document.Text == edited, "visible hash edit only");
editor.Document.UndoStack.Undo();
Require(editor.Document.Text == markdown, "undo exact");
editor.Document.UndoStack.Redo();
Require(editor.Document.Text == edited, "redo exact");
var before = editor.Document.Text;
editor.Document.Replace(editor.Document.Text.IndexOf("Fett", StringComparison.Ordinal), 4, "Stark");
Require(editor.Document.Text == before.Replace("Fett", "Stark", StringComparison.Ordinal), "explicit replacement only");
Console.WriteLine("6/6 synthetic TextEditor/TextDocument checks passed; no actual file or rendering.");
static void Require(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}
```

```bash
dotnet restore --disable-parallel -m:1
dotnet restore --locked-mode --disable-parallel -m:1
dotnet run -c Release --no-restore
```

Erster Restore erzeugt das Lockfile für die Probe; für eine spätere Produktintegration wird das Lockfile des tatsächlichen B-Studio-Projekts separat geprüft. Der obige Test beweist ausschließlich den genannten kleinen Ausschnitt. Die weiteren Ansichtsmodi, Rohtext-/Preview-Bindung, Tastaturkürzel, Syntax-Highlighting, Suchpanel, Lokalisierung, Dirty-State und Theme bleiben Arbeit von #260.
## Erster Produktkomponenten-Kandidat zu #260: explizites Edit-Open und modaler Entwurf

Der Quelltext wird in `MarkdownDraftViewModel.Source` ordinal und unverändert gehalten. `MarkdownDraftView` verwendet den echten AvaloniaEdit-`TextEditor` mit Zeilennummern, drei Ansichten (Quelltext, Vorschau, geteilt), native `TextDocument`-Undo-/Redo-Historie, literales Suchen und Ersetzen sowie explizite, lokalisierte Befehle. `MarkdownDocumentPresenter` bekommt ausschließlich die abgeleitete `Preview` ohne Linkcommand/Linkcontext; der Editor deaktiviert Hyperlink-/E-Mail-Aktivierung und Tabkonvertierung. Die Syntaxregeln sind eigene visuelle Regeln für Überschriften, Betonung, Code und Links mit getrennten hellen/dunklen Farbwerten, nicht ein Markdown-Roundtrip. System verwendet das effektive Theme. Der Quelltext einschließlich unbekannter Konstrukte, relativer Pfade, gemischter Zeilenenden und Unicode wird nicht normalisiert. Der Dirty-State vergleicht den Text ordinal mit dem geöffneten Original. Freeze sperrt die Bearbeitung ohne Entwurfsverlust; die UI speichert keine Quelldatei.

Der neue Button im Dokumentbereich öffnet ausdrücklich einen modalen Entwurf für eine tatsächlich geöffnete Markdown-Identität, nur bei aktuellem ReadWrite-Grant. `OpenMarkdownEditSnapshot` prüft die exakte sichtbare Grant-Version, Workspace, vollständige eindeutige Inventarliste, geschützte Pfadnamen und die aktuelle Session vor/nach der Byte-Lesung. `MarkdownSourceScanner.ReadEditBytesAsync` verwendet dieselbe begrenzte Byte-Lesestrecke wie Browse, ergänzt direkte geschützte Pfad- und beobachtete Nachprüfungen. Striktes UTF-8, separate BOM-Metadaten, originale Zeilenenden und Byte-SHA-256 (einschließlich BOM) werden aus genau den gelesenen Bytes ermittelt; die bisherige angezeigte Textrevision muss weiterhin stimmen. Gleichlange externe Änderungen sind ein Konflikt. Das ist eine Leseprobe, **kein** Dateisystem-Handle-/CAS-Nachweis und keine Schreibeinräumung. Keine Datei-/SQLite-/Git-/Modell-/MCP-Orchestrierung in View oder ViewModel.

Die modale Oberfläche sperrt reguläre Shell-Navigation, bis der Entwurf bewusst geschlossen wird. Bei ungespeicherten Änderungen bleibt Schließen blockiert, bis Verwerfen ausdrücklich gewählt wird; „Weiter bearbeiten“ behält den Text. Autoritätsentzug oder Workspace-/Dokumentwechsel verstecken und frieren den Entwurf ein: keine Raw-/Preview-Projektion mehr, Dirty-Status bleibt, keine stille Verwerfung. Ein noch vorhandener verborgener Dirty-Entwurf kann zur bewussten Entscheidung wieder angezeigt werden, ohne seinen Inhalt offenzulegen. Der Benutzer erhält einen sichtbaren Hinweis, dass Datei-Speichern noch nicht verfügbar ist. Der Save-/Konfliktvertrag einschließlich plattformspezifischer Datei-/Elternidentität und sicherer Publikationsgrenze folgt in #261; Crash-Recovery und vollständige End-to-End-/Native-Abnahme bleiben offen. Das interne `canEdit` der Präsentation ist keine Dateisystemberechtigung. #260 technische Kriterien werden getrennt von #261/#264 bewertet; keine native Abnahme oder Release. Die native SearchPanel-Lokalisierung und vollständige Tastaturbedienung auf den Zielplattformen sind weiter zu prüfen.

Vier gezielte echte Headless-Tests (`MarkdownDraftEditorHeadlessTests`) und zwei Shell-/Entzugsproben (`DocumentEditorOpeningHeadlessTests`) prüfen Light/Dark, drei Modi, Unicode/gemischte EOL, echten UI-Textinput und readonly, Ordinalvergleich, Undo/Redo, Suche/Ersetzen und Find-Tastenkürzel, DE/EN sowie inerte Vorschau. Die erste Highlighting-Probe deckte eine echte XSHD-Regelfalle auf (`#` als Regex-Kommentar); die korrigierte Regel escaped `\#`. Keine Test- oder CI-Gate-Ausnahme. `Avalonia.AvaloniaEdit` 11.3.0 ist im Desktop-/Testgraph exakt gelockt, SPDX neu generiert, paket-/tagbezogene MIT-Hinweise und Pflichtanhänge ergänzt. Fehlende Hinweise werden in den Verpackungsproben abgewiesen. Kein verfügbarer Release-Binärsatz.

Für das Anwendungsende gilt dieselbe Entwurfsgrenze: `MainWindow.TryAdmitEditorShutdown` wird vor Panelabbau und vor `App`-Shutdown-Coordinator aufgerufen; ein vorhandener Entwurf verhindert die Zulassung, bis der Benutzer ihn bewusst schließt. Auch bei einer zuvor ungültig gewordenen Freigabe bleibt ein Dirty-Entwurf verborgen und kann nur ausdrücklich verworfen werden. Erzwungener Prozessabbruch oder OS-Sessionverlust kann den RAM-Entwurf weiterhin verlieren; separate Crash-Recovery ist offen. Der Dialog übernimmt die explizite Theme-Auswahl des Hauptfensters. Headless prüft Parent-Close/Admission vor Deaktivierung und Theme-Übernahme, nicht den nativen macOS-Systemdialog.
