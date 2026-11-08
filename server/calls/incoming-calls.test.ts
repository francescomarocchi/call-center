import assert from 'node:assert/strict';
import test from 'node:test';
import {
  applyRoutedParticipants,
  isRoutableStatus,
  type RoutedCall,
} from './incoming-calls.js';

test('route-point statuses that can be routed are recognisable', () => {
  for (const status of ['Ringing', 'Connected', 'Hold', 'Held']) {
    assert.equal(isRoutableStatus(status), true, status);
  }
  for (const status of ['Undefined', 'Dialing', '']) {
    assert.equal(isRoutableStatus(status), false, status);
  }
});

function routedCall(): RoutedCall {
  return {
    callId: 42,
    destination: '+393466932939',
    extension: '201',
    resultParticipantId: 7,
    participantIds: new Set([7]),
  };
}

test('updates routed participants and finds the internal leg', () => {
  const call = routedCall();

  applyRoutedParticipants(call, [
    { id: 8, callid: 42, party_dn: '' },
    { id: 9, callid: 42, party_dn: '10000' },
    { id: 10, callid: 99, party_dn: '' },
    null,
    'not-an-object',
    { id: 11, callid: 42, party_dn: '' },
  ]);

  assert.deepEqual([...call.participantIds].sort((a, b) => a - b), [8, 9, 11]);
  assert.equal(call.internalParticipantId, 11);
});

test('ignores a malformed routed participant payload', () => {
  const call = routedCall();
  const before = new Set(call.participantIds);

  applyRoutedParticipants(call, undefined);
  applyRoutedParticipants(call, { value: [] });

  assert.deepEqual([...call.participantIds], [...before]);
});
