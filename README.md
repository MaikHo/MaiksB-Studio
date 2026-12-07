# Maik’s B-Studio

Eine lokale Wissenswerkbank für Linux, macOS und Windows. Die Avalonia-Shell öffnet lokal ausgewählte Workspaces und lesende Markdown-Quellen. Sie zeigt Markdown als native Controls an und bietet begrenzte lokale FTS5-Suche, manuellen Abgleich und Quellenwiderruf. Es gibt keine Telemetrie, Modellanbindung oder Netzwerkfunktion.

Für v1 sollen nur selbst kontrollierte lokale Quellen verwendet werden. Die Anwendung erkennt oder erzwingt diese Nutzungsgrenze nicht automatisch; siehe [ADR 0026](docs/adr/0026-quelldateien-vertrauensgrenze.md).

**Projektstand:** Die [Grundarchitektur ist freigegeben](docs/architektur-freigabe.md). Der [Abnahmebericht zum Offline-Explorer](docs/abnahme-offline-explorer-v1.md) belegt Wiederöffnung persistierter Quellen und interne Markdown-Navigation. Das ist keine Produkt- oder Releasefreigabe. Die weitere Entwicklung läuft in kleinen, getrennten Schritten; verbindliche Grenzen und Abhängigkeiten stehen in der [Roadmap](docs/roadmap.md).

## Entwickeln

Benötigt wird .NET SDK 10.0.404. Für eine native Desktop-Sitzung:

```sh
dotnet run --project src/MaiksB.Studio
```

Gesperrte Abhängigkeiten, Release-Build und getrennte Testläufe:

```sh
dotnet restore MaiksB.Studio.sln --locked-mode
dotnet build MaiksB.Studio.sln --configuration Release --no-restore
dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Unit"
dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Integration"
dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj --configuration Release --no-build --filter "Suite=Headless"
```

Unit- und Headless-Tests benötigen keine native GUI. Für einen nativen Start müssen das passende .NET-10-Runtime-Paket, Avalonias Betriebssystembibliotheken und eine Desktop-Sitzung verfügbar sein. CI-Builds, Headless-Tests und native GUI-Starts werden getrennt gewertet; native Starts werden in [`docs/teststrategie.md`](docs/teststrategie.md) pro Plattform protokolliert.

- [Produktvision](docs/produktvision.md) und [Roadmap](docs/roadmap.md)
- [Architektur](docs/architektur.md), [Bedrohungsmodell](docs/bedrohungsmodell.md) und [Teststrategie](docs/teststrategie.md)
- [Lokalisierung der Desktop-Shell](docs/lokalisierung.md)
- [Beiträge und Branch-Workflow](CONTRIBUTING.md) · [Sicherheit melden](SECURITY.md)
- [Lizenz](LICENSE) · [Abhängigkeiten](DEPENDENCIES.md) · [Drittanbieterhinweise](THIRD-PARTY-NOTICES.md)
