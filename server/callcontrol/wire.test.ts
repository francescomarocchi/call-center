import assert from 'node:assert/strict';
import test from 'node:test';
import { extractDnParticipants } from './wire.js';

test('extracts participants of the requested DN only', () => {
  const participants = extractDnParticipants(
    [
      {
        dn: '201',
        participants: [{ id: 1 }, { id: 2 }],
      },
      {
        dn: '202',
        participants: [{ id: 3 }],
      },
    ],
    '201',
  );

  assert.deepEqual(participants, [{ id: 1 }, { id: 2 }]);
});

test('flattens multiple entries for the same DN', () => {
  const participants = extractDnParticipants(
    [
      { dn: '201', participants: [{ id: 1 }] },
      { dn: '201', participants: [{ id: 2 }, { id: 3 }] },
    ],
    '201',
  );

  assert.deepEqual(
    participants.map((participant) => participant.id),
    [1, 2, 3],
  );
});

test('ignores malformed DNs, participants and non-array payloads', () => {
  assert.deepEqual(extractDnParticipants(undefined, '201'), []);
  assert.deepEqual(extractDnParticipants({ value: [] }, '201'), []);
  assert.deepEqual(
    extractDnParticipants(
      [
        null,
        'not-an-object',
        { dn: '201' },
        { dn: '201', participants: null },
        { dn: '201', participants: [null, 'not-an-object', { id: 7 }] },
      ],
      '201',
    ),
    [{ id: 7 }],
  );
});
