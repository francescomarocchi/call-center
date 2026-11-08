import assert from 'node:assert/strict';
import test from 'node:test';
import type { CallParticipant } from '../callcontrol/wire.js';
import {
  deriveOutgoingSnapshot,
  selectCallParticipants,
} from './call-state.js';

function participant(overrides: Partial<CallParticipant> = {}): CallParticipant {
  return {
    id: 1,
    callid: 100,
    legid: 1,
    status: 'Ringing',
    dn: '201',
    party_dn: 'MakeCall',
    device_id: 'device-a',
    ...overrides,
  };
}

test('empty participant list produces the ringing phase', () => {
  const snapshot = deriveOutgoingSnapshot([], undefined);
  assert.deepEqual(snapshot.participants, []);
  assert.equal(snapshot.phase, 'ringing');
  assert.equal(snapshot.active, false);
});

test('while the operator device rings the call is not active', () => {
  const snapshot = deriveOutgoingSnapshot([participant()], 100);
  assert.equal(snapshot.active, false);
  assert.equal(snapshot.phase, 'dialing');
});

test('a talking-operated leg makes the call active', () => {
  const snapshot = deriveOutgoingSnapshot(
    [
      participant({ id: 1, status: 'Connected', device_id: 'app' }),
      participant({ id: 2, status: 'Ringing', device_id: 'phone' }),
    ],
    100,
  );

  assert.equal(snapshot.active, true);
  assert.equal(snapshot.phase, 'active');
  assert.equal(snapshot.internal?.id, 1);
});

test('a held call remains active for the dialer', () => {
  const snapshot = deriveOutgoingSnapshot(
    [participant({ status: 'Held', party_dn: '+393466932939' })],
    100,
  );

  assert.equal(snapshot.active, true);
  assert.equal(snapshot.phase, 'active');
});

test('participants from another call are ignored', () => {
  const snapshot = deriveOutgoingSnapshot(
    [
      participant({ id: 1, callid: 100, status: 'Connected' }),
      participant({ id: 2, callid: 200, status: 'Ringing', device_id: 'other' }),
    ],
    200,
  );

  assert.equal(snapshot.participants.length, 1);
  assert.equal(snapshot.participants[0]?.id, 2);
});

test('without a known call id the newest participant selects the call', () => {
  const selected = selectCallParticipants(
    [
      participant({ id: 4, callid: 10 }),
      participant({ id: 9, callid: 20 }),
    ],
    undefined,
  );

  assert.equal(selected.callId, 20);
  assert.deepEqual(
    selected.participants.map((item) => item.id),
    [9],
  );
});
