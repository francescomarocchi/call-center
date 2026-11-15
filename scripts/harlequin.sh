#!/usr/bin/env bash
# Opens the local docker-compose MySQL database in Harlequin.
#
#   ./scripts/harlequin.sh                # normal mode, Darcula theme
#   ./scripts/harlequin.sh --read-only    # refuse DML/DDL
#   HARLEQUIN_THEME=catppuccin-mocha ./scripts/harlequin.sh
#
# Requires: harlequin + the MySQL adapter
#   pipx install harlequin
#   pipx inject harlequin harlequin-mysql
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

read_env() {
  local key="$1"
  [[ -f .env ]] || return 0
  local line
  line="$(grep -E "^${key}=" .env | tail -n 1 || true)"
  [[ -n "$line" ]] || return 0
  local value="${line#*=}"
  value="${value%$'\r'}"
  value="${value%\"}"; value="${value#\"}"
  value="${value%\'}"; value="${value#\'}"
  printf '%s' "$value"
}

HOST="${MYSQL_HOST:-127.0.0.1}"
PORT="${MYSQL_PORT:-3307}"
DATABASE="${MYSQL_DATABASE:-callcenter}"
USER="${MYSQL_USER:-callcenter}"
PASSWORD="${MYSQL_PASSWORD:-$(read_env MYSQL_PASSWORD)}"
PASSWORD="${PASSWORD:-callcenter}"
THEME="${HARLEQUIN_THEME:-dracula}"

if ! command -v harlequin >/dev/null 2>&1; then
  echo "harlequin non è installato." >&2
  echo "Installa con:  pipx install harlequin && pipx inject harlequin harlequin-mysql" >&2
  exit 1
fi

HELP_TEXT="$(harlequin --help 2>&1 || true)"
if ! grep -q "mysql Adapter Options" <<<"$HELP_TEXT"; then
  echo "Adapter MySQL non installato in Harlequin." >&2
  echo "Installa con:  pipx inject harlequin harlequin-mysql" >&2
  exit 1
fi

if [[ "$HOST" == "127.0.0.1" || "$HOST" == "localhost" ]]; then
  if ! (exec 3<>"/dev/tcp/${HOST}/${PORT}") 2>/dev/null; then
    echo "MySQL non raggiungibile su ${HOST}:${PORT}." >&2
    echo "Avvia il database con:  docker compose up -d db" >&2
    exit 1
  fi
fi

ARGS=(
  -a mysql
  -h "$HOST"
  -p "$PORT"
  -U "$USER"
  --password "$PASSWORD"
  --database "$DATABASE"
  --theme "$THEME"
)

# Ignore the user's default Harlequin profile (it may target another adapter).
if [[ " $* " != *" --profile "* ]]; then
  ARGS+=(--profile None)
fi

if [[ "${HARLEQUIN_READ_ONLY:-0}" == "1" && " $* " != *" --read-only "* ]]; then
  ARGS+=(--read-only)
fi

exec harlequin "${ARGS[@]}" "$@"
