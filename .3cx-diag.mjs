import 'dotenv/config';
import WebSocket from 'ws';
const host = process.env.PBX_HOST;
const body = new URLSearchParams({ grant_type: 'client_credentials', client_id: process.env.PBX_CLIENT_ID, client_secret: process.env.PBX_CLIENT_SECRET, scope: process.env.PBX_SCOPE ?? 'xapi' });
const res = await fetch(`https://${host}/connect/token`, { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded' }, body });
const { access_token } = await res.json();
const ws = new WebSocket(`wss://${host}/callcontrol/ws`, { headers: { Authorization: `Bearer ${access_token}`, Origin: `https://${host}` } });
const timer = setTimeout(() => { console.log('timeout'); ws.close(); process.exit(0); }, 10000);
ws.on('open', () => {
  const payload = { RequestID: 'diag-list', Path: '/callcontrol' };
  console.log('send', JSON.stringify(payload));
  ws.send(JSON.stringify(payload));
});
ws.on('message', (d) => console.log('message', d.toString()));
ws.on('error', (e) => { console.error('ws error', e.message); clearTimeout(timer); process.exit(1); });
ws.on('close', (c, r) => { console.log('close', c, r.toString()); clearTimeout(timer); process.exit(0); });
