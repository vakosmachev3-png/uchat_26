#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

# Extract host/port from UCHAT_SERVER so readiness check and client use the same target
ENV_HOST=""
ENV_PORT=""
if [[ -n "${UCHAT_SERVER:-}" ]]; then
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

SERVER_PID=""
cleanup() {
    if [[ -n "$SERVER_PID" ]] && kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "Stopping server (PID $SERVER_PID)..."
        kill "$SERVER_PID" 2>/dev/null || true
        wait "$SERVER_PID" 2>/dev/null || true
    fi
}
trap cleanup EXIT INT TERM

echo "Building solution..."
dotnet build uchat.slnx -m

SERVER_BIN="$SCRIPT_DIR/src/UChat.Server/bin/Debug/net9.0/uchat_server"
SERVER_DLL="$SCRIPT_DIR/src/UChat.Server/bin/Debug/net9.0/uchat_server.dll"

if [[ -x "$SERVER_BIN" ]]; then
    SERVER_CMD=("$SERVER_BIN")
else
    SERVER_CMD=(dotnet "$SERVER_DLL")
fi

echo "Starting server on port $PORT..."
"${SERVER_CMD[@]}" --foreground "$PORT" &
SERVER_PID=$!

# Wait until server is listening before opening the GUI client (up to 30 sec)
MAX_ATTEMPTS=150
ATTEMPT=0
until (echo > "/dev/tcp/$HOST/$PORT") 2>/dev/null; do
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "Server exited unexpectedly." >&2
        exit 1
    fi
    ATTEMPT=$((ATTEMPT + 1))
    if (( ATTEMPT >= MAX_ATTEMPTS )); then
        echo "Timed out waiting for server on $HOST:$PORT." >&2
        exit 1
    fi
    sleep 0.2
done

echo "Starting client ($HOST:$PORT)..."
dotnet run --no-build --project src/UChat.App -- "$HOST" "$PORT"
