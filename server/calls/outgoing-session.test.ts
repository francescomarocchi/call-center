import assert from 'node:assert/strict';
import test from 'node:test';
import type { CallParticipant } from '../callcontrol/wire.js';
import {
  applyMakeCallResult,
  applyOutgoingParticipants,
} from './outgoing-session.js';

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

function state() {
  return {
    callId: 100,
    seenParticipants: false,
    hadTargetLeg: false,
    lastPhase: undefined,
  };
}

test('an empty first poll does not end the session', () => {
  assert.equal(applyOutgoingParticipants(state(), []), null);
});

test('an empty poll after participants ends the session', () => {
  const session = state();
  session.seenParticipants = true;

  const transition = applyOutgoingParticipants(session, []);
  assert.equal(transition?.type, 'ended');
});

test('the first phase change emits a state', () => {
  const session = state();
  const transition = applyOutgoingParticipants(session, [participant()]);

  assert.equal(transition?.type, 'state');
  if (transition?.type === 'state') {
    assert.equal(transition.phase, 'dialing');
    assert.equal(transition.subject?.id, 1);
  }
  assert.equal(session.lastPhase, 'dialing');
});

test('an unchanged phase emits nothing', () => {
  const session = state();
  applyOutgoingParticipants(session, [participant()]);
  assert.equal(applyOutgoingParticipants(session, [participant()]), null);
});

test('a disappearing target leg ends the session', () => {
  const session = state();
  const internal = participant({
    id: 1,
    legid: 1,
    status: 'Connected',
    device_id: 'app',
    party_dn: undefined,
  });
  const target = participant({
    id: 2,
    legid: 2,
    status: 'Connected',
    device_id: undefined,
    party_dn: '+39',
  });

  applyOutgoingParticipants(session, [internal, target]);

  const transition = applyOutgoingParticipants(session, [internal]);

  assert.equal(transition?.type, 'ended');
  if (transition?.type === 'ended') {
    assert.equal(transition.participant?.id, 1);
  }
});

test('the makecall result updates the session identity', () => {
  const session: {
    callId?: number;
    participantId?: number;
    internalParticipantId?: number;
  } = {};

  applyMakeCallResult(session, { id: 7, callid: 42 });

  assert.equal(session.callId, 42);
  assert.equal(session.participantId, 7);
  assert.equal(session.internalParticipantId, 7);
});

test('a makecall result without an id still updates the call id', () => {
  const session: {
    callId?: number;
    participantId?: number;
    internalParticipantId?: number;
  } = { participantId: 3, internalParticipantId: 3 };

  applyMakeCallResult(session, { callid: 42 });

  assert.equal(session.callId, 42);
  assert.equal(session.participantId, 3);
  assert.equal(session.internalParticipantId, 3);
});
