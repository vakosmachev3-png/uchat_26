#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

case "${1:-}" in
    test)
        dotnet test uchat.slnx --configuration Release
        exit $?
        ;;
esac

echo "Running test suite..."
dotnet test uchat.slnx

exec "$SCRIPT_DIR/run.sh" "$@"