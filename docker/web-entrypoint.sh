#!/bin/sh
set -eu

cat > /app/public/runtime-config.js <<EOF
window.__CC_CONFIG__ = {
  authMode: "${VITE_AUTH_MODE:-dev}",
  devUser: "${VITE_DEV_USER:-dev-operator}"
};
EOF

exec npm run dev:web -- --host 0.0.0.0 --port 5173
