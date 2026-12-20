#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

SCHEME="http"
ENV_HOST=""
ENV_PORT=""
if [[ -n "${UCHAT_SERVER:-}" ]]; then
    if [[ "$UCHAT_SERVER" == *"://"* ]]; then
        SCHEME="${UCHAT_SERVER%%://*}"
    fi
    SERVER_ADDR="${UCHAT_SERVER#*://}"
    SERVER_ADDR="${SERVER_ADDR%%/*}"
    if [[ "$SERVER_ADDR" == *:* ]]; then
        ENV_HOST="${SERVER_ADDR%:*}"
        ENV_PORT="${SERVER_ADDR##*:}"
    else
        ENV_HOST="$SERVER_ADDR"
    fi
    if [[ "$ENV_HOST" == "0.0.0.0" || "$ENV_HOST" == "*" || "$ENV_HOST" == "+" ]]; then
        ENV_HOST="127.0.0.1"
    fi
fi

HOST="${1:-${ENV_HOST:-127.0.0.1}}"
PORT="${2:-${UCHAT_PORT:-${ENV_PORT:-5000}}}"

export UCHAT_SERVER="${SCHEME}://${HOST}:${PORT}"

echo "Building client..."
dotnet build src/UChat.App/UChat.App.csproj -m

echo "Starting client ($HOST:$PORT)..."
exec dotnet run --no-build --project src/UChat.App -- "$HOST" "$PORT"