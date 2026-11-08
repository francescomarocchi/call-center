import assert from 'node:assert/strict';
import test from 'node:test';
import type { CallParticipant } from '../callcontrol/wire.js';
import {
  isActiveStatus,
  isInternalCandidate,
  isTalkingStatus,
} from './participants.js';

function participant(overrides: Partial<CallParticipant> = {}): CallParticipant {
  return {
    id: 1,
    callid: 100,
    legid: 1,
    status: 'Connected',
    dn: '201',
    party_dn: 'MakeCall',
    device_id: 'device-a',
    ...overrides,
  };
}

test('status helpers distinguish talking from hold', () => {
  assert.equal(isTalkingStatus('Connected'), true);
  assert.equal(isTalkingStatus('Hold'), false);
  assert.equal(isActiveStatus('Hold'), true);
  assert.equal(isActiveStatus('Held'), true);
  assert.equal(isActiveStatus('Ringing'), false);
});

test('a registered device or a MakeCall party counts as a local leg', () => {
  assert.equal(
    isInternalCandidate(
      participant({ legid: 2, device_id: 'device-a', party_dn: '+393466932939' }),
    ),
    true,
  );
  assert.equal(
    isInternalCandidate(
      participant({ legid: 2, device_id: undefined, party_dn: 'MakeCall' }),
    ),
    true,
  );
  assert.equal(
    isInternalCandidate(
      participant({
        legid: 2,
        device_id: undefined,
        party_dn: '+393466932939',
      }),
    ),
    false,
  );
});
