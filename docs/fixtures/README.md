# Synthetische Fixture-Dateien

- [`offline-explorer-fixture.sh`](offline-explorer-fixture.sh): [manuelle native Abnahme](../offline-explorer-manuelle-abnahme.md).
- [`CommandReadinessDiagnosticTests.cs`](CommandReadinessDiagnosticTests.cs) und [`headless-gated-reproduction.patch`](headless-gated-reproduction.patch): [Headless-Gegenproben](../offline-explorer-nachpruefung-v1.md#linux-headless-warum-kann-canexecute-noch-false-sein). Nur in einem separaten Wegwerf-Checkout des Produktstands `82bd2170…` ausführen, nicht als Fix auf main. Der Patch wurde außerdem am historischen Head `68f854b…` geprüft.

Nach Kopieren der beiden Diagnosedateien in das Wurzelverzeichnis des Wegwerf-Checkouts:

```sh
git apply --check headless-gated-reproduction.patch
git apply headless-gated-reproduction.patch
cp CommandReadinessDiagnosticTests.cs tests/MaiksB.Studio.Tests/
dotnet restore MaiksB.Studio.sln --locked-mode
dotnet test tests/MaiksB.Studio.Tests/MaiksB.Studio.Tests.csproj -c Release --no-restore \
  --filter 'FullyQualifiedName~CommandReadinessDiagnosticTests|FullyQualifiedName~DeselectingBlockedCandidate'
```

Der Patch arbeitet nur am Test, nicht am Produktionscode. Er demonstriert das vorübergehende `false` mit gleichen Kandidaten und geprüftem Idle und wartet danach auf tatsächliche Command-Bereitschaft. Die rote Kontrolle besteht darin, ausschließlich dieses neue `Assert.False(openButton.Command.CanExecute(second))` vor `scheduler.Resume()` zu `Assert.True` zu machen; der fokussierte Test muss dann an genau dieser Assertion fehlschlagen. Diesen reproduzierten Zustand nicht mit einem Nachweis des exakten historischen Schedules verwechseln.
