import assert from 'node:assert/strict';
import test from 'node:test';
import {
  extractMakeCallResult,
  isPollResponse,
  parseCallEventData,
  parseListenerPacket,
  parseParticipantEntity,
} from './events.js';

const raw = (payload: unknown) => Buffer.from(JSON.stringify(payload));

test('parses participant entity paths', () => {
  assert.deepEqual(parseParticipantEntity('/callcontrol/201/participants/96'), {
    sourceDn: '201',
    participantId: 96,
  });
  assert.equal(parseParticipantEntity('/callcontrol/201'), null);
  assert.equal(parseParticipantEntity('/callcontrol/201/participants/x'), null);
  assert.equal(parseParticipantEntity(null), null);
});

test('parses listener packets and their attached data', () => {
  const packet = parseListenerPacket(
    raw({
      event: {
        event_type: 4,
        entity: '/callcontrol/201/participants/96',
        attached_data: { RequestID: 'abc' },
      },
    }),
  );

  assert.equal(packet?.eventType, 4);
  assert.equal(packet?.entity, '/callcontrol/201/participants/96');
  assert.deepEqual(packet?.attachedData, { RequestID: 'abc' });

  assert.equal(parseListenerPacket(raw({ event: null })), null);
  assert.equal(parseListenerPacket(Buffer.from('not-json')), null);
});

test('parses per-call response data', () => {
  assert.deepEqual(
    parseCallEventData(raw({ event: { attached_data: { RequestID: 'call-1-2' } } })),
    { RequestID: 'call-1-2' },
  );
  assert.equal(parseCallEventData(raw({ event: {} })), null);
  assert.equal(parseCallEventData(Buffer.from('not-json')), null);
});

test('detects the current session poll response', () => {
  assert.equal(isPollResponse({ RequestID: 'call-7-3' }, 7), true);
  assert.equal(isPollResponse({ RequestID: 'call-7-3' }, 8), false);
  assert.equal(isPollResponse({}, 7), false);
});

test('extracts the makecall result participant', () => {
  assert.deepEqual(extractMakeCallResult({ result: { id: 7, callid: 42 } }), {
    id: 7,
    callid: 42,
  });
  assert.equal(extractMakeCallResult({ result: null }), null);
  assert.equal(extractMakeCallResult(undefined), null);
  assert.equal(extractMakeCallResult('nope'), null);
});
