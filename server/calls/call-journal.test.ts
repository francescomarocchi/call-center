import assert from 'node:assert/strict';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import test from 'node:test';
import type { AppConfig } from '../config.js';
import { CallHistoryService } from './call-history.js';
import {
  CallJournal,
  normalizeDigits,
  type JournalCall,
} from './call-journal.js';

async function tempJournal(): Promise<{ journal: CallJournal; file: string; cleanup: () => Promise<void> }> {
  const directory = await mkdtemp(path.join(tmpdir(), 'call-journal-'));
  const file = path.join(directory, 'journal.json');
  return {
    journal: new CallJournal(file),
    file,
    cleanup: () => rm(directory, { recursive: true, force: true }),
  };
}

test('normalizes phone numbers for journal lookup', () => {
  assert.equal(normalizeDigits('+39 346 693 2939'), '3466932939');
  assert.equal(normalizeDigits('0039-346-693-2939'), '3466932939');
});

test('records a real answered call and persists it', async () => {
  const { journal, file, cleanup } = await tempJournal();
  try {
    const id = await journal.start({
      phone: '+393466932939',
      extension: '201',
      at: '2026-11-12T10:00:00.000Z',
    });

    journal.phase(id, 'ringing');
    journal.phase(id, 'active', '2026-11-12T10:00:00.000Z');
    journal.end(id, '2026-11-12T10:02:00.000Z');
    await journal.flush();

    const calls = await journal.byPhone('+393466932939');
    assert.equal(calls.length, 1);
    assert.equal(calls[0].answered, true);
    assert.equal(calls[0].durationSeconds, 120);
    assert.equal(calls[0].outcome, 'Risposta');
    assert.equal(calls[0].extension, '201');

    // A new instance must reload the persisted entry.
    const reloaded = await new CallJournal(file).byPhone('+393466932939');
    assert.equal(reloaded.length, 1);
    assert.equal(reloaded[0].id, id);
  } finally {
    await cleanup();
  }
});

test('falls back to the Call Control journal when XAPI is unavailable', async () => {
  const { journal, cleanup } = await tempJournal();
  try {
    const id = await journal.start({
      phone: '+393466932939',
      extension: '201',
      at: '2026-11-12T10:00:00.000Z',
    });
    journal.phase(id, 'active', '2026-11-12T10:00:02.000Z');
    journal.end(id, '2026-11-12T10:02:02.000Z');
    await journal.flush();

    const service = new CallHistoryService(
      { pbxHost: 'pbx.invalid' } as AppConfig,
      async () => {
        throw new Error('offline');
      },
      journal,
    );

    const result = await service.byPhone('+393466932939');
    assert.equal(result.source, 'journal');
    assert.equal(result.calls.length, 1);
    assert.equal(result.calls[0].answered, true);
    assert.equal(result.calls[0].durationSeconds, 120);
    assert.match(result.warning ?? '', /Token 3CX non disponibile/);
  } finally {
    await cleanup();
  }
});

test('records an unanswered call and filters by phone', async () => {
  const { journal, cleanup } = await tempJournal();
  try {
    const first = await journal.start({
      phone: '+393466932939',
      extension: '201',
    });
    journal.end(first);

    const second = await journal.start({
      phone: '+393471240088',
      extension: '201',
    });
    journal.phase(second, 'active');
    journal.end(second);
    await journal.flush();

    const mario = await journal.byPhone('+393466932939');
    assert.equal(mario.length, 1);
    assert.equal(mario[0].answered, false);
    assert.equal(mario[0].outcome, 'Non risposta');

    const all = await journal.all();
    assert.equal(all.length, 2);
    assert.deepEqual(
      all.map((entry: JournalCall) => entry.phone).sort(),
      ['+393466932939', '+393471240088'],
    );
  } finally {
    await cleanup();
  }
});
