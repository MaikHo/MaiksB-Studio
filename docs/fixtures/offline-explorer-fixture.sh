#!/usr/bin/env bash
set -euo pipefail

# Nur künstliche Daten. Schreibt ausschließlich in ein neues temporäres Verzeichnis.
lab=$(mktemp -d "${TMPDIR:-/tmp}/bstudio-abnahme.XXXXXX")
mkdir -p "$lab/workspace-a" "$lab/workspace-b" "$lab/quelle/docs"
cat > "$lab/quelle/start.md" <<'MD'
# STARTFIXTURE

- **Fett** und `Inline-Code`

| Feld | Wert |
| --- | --- |
| Probe | Lokal |

[Ziel im Unterordner](docs/ziel.md)
[Ziel im Root](ziel.md)
[Nicht vorhanden](docs/fehlt.md)
[Außerhalb](../outside.md)
[Absolut](/outside.md)
[Extern](https://example.invalid/)
[Fragment](docs/ziel.md#zielunterordner)
MD
cat > "$lab/quelle/docs/ziel.md" <<'MD'
# ZIELUNTERORDNER

[Start über Elternordner](../start.md)
MD
printf '# ZIELROOT\n' > "$lab/quelle/ziel.md"
printf 'Nicht Markdown\n' > "$lab/quelle/notiz.txt"
printf '# NICHTFREIGEGEBEN\n' > "$lab/outside.md"
printf 'LAB=%s\nWorkspace A: %s\nWorkspace B: %s\nQuelle: %s\n' "$lab" "$lab/workspace-a" "$lab/workspace-b" "$lab/quelle"
