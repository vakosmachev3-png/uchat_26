#!/usr/bin/env bash
set -euo pipefail

case "${1:-}" in
    test)
        dotnet test uchat.slnx --configuration Release
        exit $?
        ;;
esac

unset UCHAT_PORT

HOST="${1:-127.0.0.1}"
PORT="${2:-5000}"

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

echo "Starting server on port $PORT..."
dotnet run --no-build --no-launch-profile --project src/UChat.Server -- "$PORT" &
SERVER_PID=$!

# Wait until server is listening before opening the GUI client
until (echo > "/dev/tcp/$HOST/$PORT") 2>/dev/null; do
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "Server exited unexpectedly." >&2
        exit 1
    fi
    sleep 0.2
done

echo "Starting client ($HOST:$PORT)..."
dotnet run --no-build --project src/UChat.App -- "$HOST" "$PORT"