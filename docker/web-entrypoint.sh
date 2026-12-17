#!/bin/sh
set -eu

REALTIME_URL="${VITE_REALTIME_URL:-}"
if [ -n "$REALTIME_URL" ]; then
  REALTIME_URL_JS="\"$REALTIME_URL\""
else
  REALTIME_URL_JS="null"
fi

cat > /app/public/runtime-config.js <<EOF
window.__CC_CONFIG__ = {
  authMode: "${VITE_AUTH_MODE:-dev}",
  devUser: "${VITE_DEV_USER:-dev-operator}",
  apiBaseUrl: "${VITE_API_BASE_URL:-/api}",
  authApiBaseUrl: "${VITE_AUTH_API_BASE_URL:-/auth-api}",
  realtimeTransport: "${VITE_REALTIME_TRANSPORT:-websocket}",
  realtimeUrl: ${REALTIME_URL_JS}
};
EOF

exec npm run dev:web -- --host 0.0.0.0 --port 5173
