import assert from 'node:assert/strict';
import test from 'node:test';
import type { CallControlConnection } from '../callcontrol/connection.js';
import { HangupService } from './hangup.js';

function fakeConnection(attempts: number[]): CallControlConnection {
  return {
    request: async (path: string) => {
      const match = /participants\/(\d+)\/drop$/.exec(path);
      const participantId = match ? Number(match[1]) : -1;
      attempts.push(participantId);
      if (participantId === 1) throw new Error('prima gamba rifiutata');
      return { finalstatus: 'Success' };
    },
  } as unknown as CallControlConnection;
}

test('tries strategies in order and only drops the first match', async () => {
  const attempts: number[] = [];
  const dropped: number[] = [];
  const visited: string[] = [];

  const service = new HangupService({
    getConnection: async () => fakeConnection(attempts),
    strategies: [
      {
        resolve: () => {
          visited.push('incoming');
          return null;
        },
      },
      {
        resolve: () => {
          visited.push('routed');
          return {
            sourceDn: '201',
            participantIds: [9],
            onDropped: (participantId) => dropped.push(participantId),
          };
        },
      },
      {
        resolve: () => {
          visited.push('outgoing');
          return null;
        },
      },
    ],
  });

  await service.hangup();

  assert.deepEqual(visited, ['incoming', 'routed']);
  assert.deepEqual(attempts, [9]);
  assert.deepEqual(dropped, [9]);
});

test('falls back to the next participant when a leg cannot be dropped', async () => {
  const attempts: number[] = [];
  const dropped: number[] = [];

  const service = new HangupService({
    getConnection: async () => fakeConnection(attempts),
    strategies: [
      {
        resolve: () => ({
          sourceDn: '201',
          participantIds: [1, 2],
          onDropped: (participantId) => dropped.push(participantId),
        }),
      },
    ],
  });

  await service.hangup();

  assert.deepEqual(attempts, [1, 2]);
  assert.deepEqual(dropped, [2]);
});

test('an already-ended resolution stops without dropping anything', async () => {
  const attempts: number[] = [];
  let connectionRequested = false;

  const service = new HangupService({
    getConnection: async () => {
      connectionRequested = true;
      return fakeConnection(attempts);
    },
    strategies: [{ resolve: () => 'ended' }],
  });

  const result = await service.hangup();

  assert.equal(result, null);
  assert.equal(connectionRequested, false);
  assert.deepEqual(attempts, []);
});

test('throws when no strategy finds an active call', async () => {
  const service = new HangupService({
    getConnection: async () => fakeConnection([]),
    strategies: [{ resolve: () => null }],
  });

  await assert.rejects(service.hangup(), /Nessuna chiamata attiva/);
});
