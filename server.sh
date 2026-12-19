#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

FOREGROUND=false
CLI_PORT=""

for arg in "$@"; do
    case "$arg" in
        -f|--foreground)
            FOREGROUND=true
            ;;
        -h|--help)
            echo "Usage: uchat_server <port>"
            exit 0
            ;;
        *)
            if [[ -z "$CLI_PORT" ]]; then
                CLI_PORT="$arg"
            else
                echo "Usage: uchat_server <port>" >&2
                exit 1
            fi
            ;;
    esac
done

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

READY_HOST="${ENV_HOST:-127.0.0.1}"
READY_PORT="${CLI_PORT:-${UCHAT_PORT:-${ENV_PORT:-}}}"

if [[ -z "$READY_PORT" ]]; then
    echo "Usage: uchat_server <port>" >&2
    exit 1
fi

echo "Building server..."
dotnet build src/UChat.Server/UChat.Server.csproj -m

SERVER_BIN="$SCRIPT_DIR/src/UChat.Server/bin/Debug/net9.0/uchat_server"
SERVER_DLL="$SCRIPT_DIR/src/UChat.Server/bin/Debug/net9.0/uchat_server.dll"

if [[ -x "$SERVER_BIN" ]]; then
    SERVER_CMD=("$SERVER_BIN")
else
    SERVER_CMD=(dotnet "$SERVER_DLL")
fi

if [[ "$FOREGROUND" == true ]]; then
    if [[ -n "$CLI_PORT" ]]; then
        exec "${SERVER_CMD[@]}" "$CLI_PORT"
    else
        exec "${SERVER_CMD[@]}"
    fi
fi

if (echo > "/dev/tcp/$READY_HOST/$READY_PORT") 2>/dev/null; then
    echo "Error: port $READY_PORT on $READY_HOST is already in use." >&2
    exit 1
fi

LOG_FILE="$(mktemp "${TMPDIR:-/tmp}/uchat_server.XXXXXX")"

if [[ -n "$CLI_PORT" ]]; then
    nohup "${SERVER_CMD[@]}" "$CLI_PORT" > "$LOG_FILE" 2>&1 < /dev/null &
else
    nohup "${SERVER_CMD[@]}" > "$LOG_FILE" 2>&1 < /dev/null &
fi
SERVER_PID=$!

# Wait until server is listening (up to 30s)
MAX_ATTEMPTS=150
ATTEMPT=0
until (echo > "/dev/tcp/$READY_HOST/$READY_PORT") 2>/dev/null; do
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        cat "$LOG_FILE" >&2
        rm -f "$LOG_FILE"
        exit 1
    fi
    ATTEMPT=$((ATTEMPT + 1))
    if (( ATTEMPT >= MAX_ATTEMPTS )); then
        echo "Timed out waiting for server on $READY_HOST:$READY_PORT." >&2
        cat "$LOG_FILE" >&2
        kill "$SERVER_PID" 2>/dev/null || true
        exit 1
    fi
    sleep 0.2
done

grep -E '^uchat_server ' "$LOG_FILE" || echo "uchat_server started (PID: $SERVER_PID) on http://$READY_HOST:$READY_PORT (port $READY_PORT)"
echo "Log file: $LOG_FILE"
echo "Stop server: kill $SERVER_PID"