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
            echo "Usage: uchat_server [--foreground] <port>"
            exit 0
            ;;
        *)
            if [[ -z "$CLI_PORT" ]]; then
                CLI_PORT="$arg"
            else
                echo "Usage: uchat_server [--foreground] <port>" >&2
                exit 1
            fi
            ;;
    esac
done

ENV_PORT=""
if [[ -n "${UCHAT_SERVER:-}" ]]; then
    SERVER_ADDR="${UCHAT_SERVER#*://}"
    SERVER_ADDR="${SERVER_ADDR%%/*}"
    if [[ "$SERVER_ADDR" == *:* ]]; then
        ENV_PORT="${SERVER_ADDR##*:}"
    fi
fi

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
    SERVER_CMD+=(--foreground)
fi
if [[ -n "$CLI_PORT" ]]; then
    SERVER_CMD+=("$CLI_PORT")
fi

exec "${SERVER_CMD[@]}"
