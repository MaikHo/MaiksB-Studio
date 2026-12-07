# Offline-Explorer-Benchmark

Separates Reproduktionsprojekt außerhalb der Anwendungssolution. Es erzeugt ausschließlich eigene synthetische Dateien und eine eigene SQLite-Akte in einem neuen temporären Verzeichnis und räumt dieses wieder auf. Keine reale Quelle übergeben. Wähle für vergleichbare Messungen ein eigenes temporäres Verzeichnis auf einem lokalen Dateisystem, außerhalb von `.git`. Geprüft auf Linux/ext4; macOS- oder Windows-Zahlen sind nicht Teil des Belegs.

```sh
dotnet restore tools/offline-explorer-benchmark/Benchmark.csproj --locked-mode
dotnet build tools/offline-explorer-benchmark/Benchmark.csproj -c Release --no-restore
for size in 100 1000 10000; do
  dotnet tools/offline-explorer-benchmark/bin/Release/net10.0/Benchmark.dll "$size"
done
```

Zwei Serien und Auswertung stehen in [`messung-1.jsonl`](messung-1.jsonl), [`messung-2.jsonl`](messung-2.jsonl) und dem [Nachprüfbericht](../../docs/offline-explorer-nachpruefung-v1.md#browse-pfad-zeit-und-speicher). Zeit und Speicher werden beobachtet, nicht durch feste Timing-Assertions als CI-Gate erzwungen. Keine neuen Bibliotheken gegenüber Core/Infrastructure.
