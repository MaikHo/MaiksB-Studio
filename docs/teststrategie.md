# Teststrategie

- **Unit:** Pfad- und Eingabevalidierung, Workspace-Auswahl, ViewModel-Zustände, DE/EN und Abbruch.
- **Integration:** reale SQLite-Dateien, Neustart, Zugriffskonkurrenz, FTS5, zwei getrennte Workspace-Ablagen, unerreichbare Quellen, unvollständiger Scan, widerrufene Lesefreigabe. Synthetische Fixtures; öffentliche Test-Repos nur bewusst und optional.
- **UI:** Avalonia Headless für Bindings und Interaktion. Native Desktop-Starts und visuelle Bedienung separat pro Plattform mit Befund dokumentieren.
- **Provider/MCP:** lokale Stubs für Verträge und Fehler; Live-Integrationen separat und ohne Modellkosten. MCP-Berechtigungen positiv und negativ testen. Keine Private-Daten-Fixtures.
- **CI:** GitHub-Standardrunner für Linux, macOS und Windows, minimale `contents: read`-Berechtigung, Actions auf vollständigen Commit-SHAs, Locked Restore. Build, Unit-Tests, Headless-Smoke und native Runs getrennt berichten; Distribution inkl. Paket-/Lizenzprüfung und SBOM.

## Issue #2 Nachweis (Cloud, Debian 13, linux-x64)

| Prüfschritt | Befehl | Ergebnis |
|---|---|---|
| SDK | `.NET SDK 10.0.404`, Runtime 10.0.15 | Vorhanden; im temporären Benutzerbereich installiert |
| Locked Restore | `dotnet restore MaiksB.Studio.sln --locked-mode` | Exit 0; Lockfiles für `linux-x64`, `osx-x64`, `osx-arm64` und `win-x64` |
| Release-Build | `dotnet build MaiksB.Studio.sln --configuration Release --no-restore` | Exit 0; 0 Warnungen, 0 Fehler |
| Unit | `dotnet test ... --filter "Suite=Unit"` | 1 bestanden, 0 fehlgeschlagen |
| Avalonia Headless | `dotnet test ... --filter "Suite=Headless"` | 1 bestanden, 0 fehlgeschlagen; XAML-Fenster und deutscher Leerzustand geprüft |
| Paket-Audit | `dotnet list MaiksB.Studio.sln package --include-transitive --vulnerable` | Exit 0; aktuell keine anfälligen Pakete |
| SBOM | `python3 tools/create-sbom.py --packages /tmp/nuget-cache --output artifacts/maiksb-studio.spdx.json` | Exit 0; SPDX 2.3, 46 NuGet-Pakete, deterministischer SHA-256 `508b339adc9a4d927bff7e037f12155dcff5d06194d2bf3a89d34b8bfe2eea94` |
| Plattformmatrix | GitHub Actions `ubuntu-latest`, `macos-latest`, `windows-latest` | Push-Run [`47532803373`](https://github.com/MaikHo/MaiksB-Studio/actions/runs/47532803373) auf Commit `d698b7c`; alle drei Build-/Unit-Jobs erfolgreich |
| CI-Headless | Avalonia-Smoke-Job auf `ubuntu-latest` | Im selben Push-Run erfolgreich |
| Native GUI | Normaler `dotnet run` in nativer Sitzung | Nicht nachgewiesen: der separate Cloud-Desktop-Terminalcontainer hat kein `dotnet`; kein GUI-Start wurde behauptet |

Die lokalen Build- und Testbefunde gelten ausschließlich für Linux x64. GitHub CI bestätigt Build und Unit-Tests auf Linux, macOS und Windows, zusätzlich den Headless-Smoke auf Linux. Ein Headless-Smoke ist kein nativer Start. Native Starts auf jeder Plattform bleiben bis zu den jeweiligen Desktop-Läufen offen. `artifacts/maiksb-studio.spdx.json` ist der reproduzierbare gelockte NuGet-Graph, kein Scan eines noch nicht veröffentlichten RID-Artefakts.
