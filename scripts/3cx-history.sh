#!/usr/bin/env bash
#
# One-shot 3CX XAPI probe. No retries: each run does at most one token request,
# one /Defs request and one CallHistoryView request. Use it sparingly.
#
#   ./scripts/3cx-history.sh                       # default test number from .env / +393466932939
#   ./scripts/3cx-history.sh +393471240088         # another customer
#
# The token is saved to /tmp/3cx-token.json (mode 600) and reused if you run
# wget yourself; the script never prints the token.
#
# Run this only while the C# API connector is stopped: a new token invalidates
# the previous one, and the connector would need to reconnect.

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

if [[ -f .env ]]; then
  set -a
  # shellcheck disable=SC1091
  source .env
  set +a
fi

: "${PBX_HOST:?PBX_HOST missing}"
: "${PBX_CLIENT_ID:?PBX_CLIENT_ID missing}"
: "${PBX_CLIENT_SECRET:?PBX_CLIENT_SECRET missing}"

SCOPE="${PBX_SCOPE:-xapi}"
PHONE_INPUT="${1:-${PBX_TEST_PHONE:-+393466932939}}"
PHONE_DIGITS="$(printf '%s' "$PHONE_INPUT" | tr -cd '0-9' | tail -c 10)"
TOKEN_FILE="${3CX_TOKEN_FILE:-/tmp/3cx-token.json}"
OUT_DIR="${3CX_OUT_DIR:-/tmp/3cx-probe}"

mkdir -p "$OUT_DIR"
umask 077

echo "== DNS =="
if ! getent hosts "$PBX_HOST"; then
  echo "Host not resolvable: $PBX_HOST"
  exit 1
fi

echo
echo "== Token =="
wget -qS -O "$TOKEN_FILE" \
  --header='Content-Type: application/x-www-form-urlencoded' \
  --post-data="grant_type=client_credentials&client_id=${PBX_CLIENT_ID}&client_secret=${PBX_CLIENT_SECRET}&scope=${SCOPE}" \
  "https://${PBX_HOST}/connect/token" 2>"$OUT_DIR/token.headers" || true

TOKEN_HTTP="$(awk '/HTTP\// {code=$2} END {print code}' "$OUT_DIR/token.headers" || true)"
echo "token HTTP: ${TOKEN_HTTP:-?}"

if [[ "${TOKEN_HTTP:-}" != "200" ]]; then
  echo "Token rejected. Body:"
  head -c 500 "$TOKEN_FILE" || true
  echo
  exit 2
fi

TOKEN="$(jq -r '.access_token // empty' "$TOKEN_FILE" 2>/dev/null || true)"
if [[ -z "$TOKEN" ]]; then
  echo "access_token missing in the response."
  exit 3
fi

echo "token ok, expires_in=$(jq -r '.expires_in // "?"' "$TOKEN_FILE")s"
echo "saved to $TOKEN_FILE (token not printed)"
echo "read it yourself with: jq -r .access_token $TOKEN_FILE"

echo
echo "== Token claims (no PBX call) =="
TOKEN="$TOKEN" node -e '
const token = process.env.TOKEN;
const parts = token.split(".");
if (parts.length !== 3) {
  console.log("not a JWT");
  process.exit(0);
}
const claims = JSON.parse(Buffer.from(parts[1], "base64url").toString());
console.log(JSON.stringify({
  unique_name: claims.unique_name,
  role: claims.role,
  roles: claims.roles,
  MaxRole: claims.MaxRole,
  scope: claims.scope,
  sub: claims.sub,
}, null, 2));
if (claims.MaxRole === undefined) {
  console.log("(MaxRole is not present in this 3CX build; check role/roles and the /Defs response instead.)");
}
'

echo
echo "== XAPI access check: GET /xapi/v1/Defs =="
wget -qS -O "$OUT_DIR/defs.json" \
  --header="Authorization: Bearer $TOKEN" \
  --header='Accept: application/json' \
  "https://${PBX_HOST}/xapi/v1/Defs?\$select=Id" 2>"$OUT_DIR/defs.headers" || true

DEFS_HTTP="$(awk '/HTTP\// {code=$2} END {print code}' "$OUT_DIR/defs.headers" || true)"
echo "Defs HTTP: ${DEFS_HTTP:-?}"
head -c 300 "$OUT_DIR/defs.json" || true
echo

echo
echo "== CallHistoryView for $PHONE_INPUT (digits: $PHONE_DIGITS) =="
HISTORY_URL="https://${PBX_HOST}/xapi/v1/CallHistoryView?\$top=20&\$orderby=SegmentStartTime%20desc&\$filter=contains(SrcDn,'${PHONE_DIGITS}')%20or%20contains(DstDn,'${PHONE_DIGITS}')%20or%20contains(SrcCallerNumber,'${PHONE_DIGITS}')%20or%20contains(DstCallerNumber,'${PHONE_DIGITS}')"

wget -qS -O "$OUT_DIR/call-history.json" \
  --header="Authorization: Bearer $TOKEN" \
  --header='Accept: application/json' \
  "$HISTORY_URL" 2>"$OUT_DIR/call-history.headers" || true

HISTORY_HTTP="$(awk '/HTTP\// {code=$2} END {print code}' "$OUT_DIR/call-history.headers" || true)"
echo "CallHistoryView HTTP: ${HISTORY_HTTP:-?}"
jq . "$OUT_DIR/call-history.json" 2>/dev/null || cat "$OUT_DIR/call-history.json"
