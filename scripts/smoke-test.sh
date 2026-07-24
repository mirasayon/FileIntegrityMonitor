#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TEMP="$(mktemp -d)"
trap 'rm -rf "$TEMP"' EXIT

mkdir -p "$TEMP/monitored"
cp "$ROOT/config/fimconfig.example.json" "$TEMP/fimconfig.json"
printf 'trusted\n' > "$TEMP/important.conf"

pushd "$TEMP" >/dev/null
dotnet run --project "$ROOT/src/Fim/Fim.csproj" -- init --config "$TEMP/fimconfig.json"
printf 'alpha\n' > "$TEMP/monitored/test.txt"

set +e
dotnet run --project "$ROOT/src/Fim/Fim.csproj" -- scan --config "$TEMP/fimconfig.json"
SCAN_EXIT=$?
set -e

if [[ "$SCAN_EXIT" -ne 2 ]]; then
  echo "Expected scan exit code 2 after file creation, got $SCAN_EXIT" >&2
  exit 1
fi

dotnet run --project "$ROOT/src/Fim/Fim.csproj" -- scan --accept --config "$TEMP/fimconfig.json"
printf 'beta\n' > "$TEMP/monitored/test.txt"

set +e
dotnet run --project "$ROOT/src/Fim/Fim.csproj" -- scan --config "$TEMP/fimconfig.json"
SCAN_EXIT=$?
set -e

if [[ "$SCAN_EXIT" -ne 2 ]]; then
  echo "Expected scan exit code 2 after modification, got $SCAN_EXIT" >&2
  exit 1
fi

dotnet run --project "$ROOT/src/Fim/Fim.csproj" -- verify-log --config "$TEMP/fimconfig.json"
popd >/dev/null

echo "Smoke test passed."
