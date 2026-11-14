import assert from 'node:assert/strict';
import test from 'node:test';
import {
  normalizeOptions,
  PromptManager,
  PromptValidationError,
} from './prompt-manager.js';

function createManager(defaultTimeoutMs = 200) {
  const sent: unknown[] = [];
  const manager = new PromptManager({
    broadcast: (payload) => sent.push(payload),
    defaultTimeoutMs,
    maxTimeoutMs: 1_000,
  });
  return { manager, sent };
}

test('a prompt is broadcast and resolved by the first answer', async () => {
  const { manager, sent } = createManager();
  const request = manager.request({
    title: 'Chiamata in ingresso',
    question: 'A quale interno?',
    options: ['201', '202'],
  });

  assert.equal(sent.length, 1);
  assert.deepEqual(
    (sent[0] as { type: string }).type,
    'operator-prompt',
  );
  assert.deepEqual(
    request.prompt.options.map((option) => option.value),
    ['201', '202'],
  );

  const outcome = manager.answer(request.prompt.requestId, '201');
  assert.deepEqual(outcome, { ok: true, answer: '201' });

  const resolution = await request.result;
  assert.equal(resolution.status, 'answered');
  if (resolution.status === 'answered') assert.equal(resolution.answer, '201');

  assert.equal(manager.hasPending(), false);
  assert.equal(sent.length, 2);
  assert.equal(
    (sent[1] as { type: string }).type,
    'operator-prompt-closed',
  );
});

test('an option outside the list is rejected without closing the prompt', () => {
  const { manager } = createManager();
  const request = manager.request({ options: ['201'] });

  const invalid = manager.answer(request.prompt.requestId, '999');
  assert.equal(invalid.ok, false);
  assert.equal(manager.hasPending(), true);

  manager.answer(request.prompt.requestId, '201');
});

test('a custom answer is accepted only when allowCustom is true', async () => {
  const { manager } = createManager();

  const rejected = manager.request({ options: ['201'] });
  assert.equal(manager.answer(rejected.prompt.requestId, 'Qualsiasi').ok, false);

  const accepted = manager.request({ allowCustom: true });
  assert.equal(manager.answer(accepted.prompt.requestId, 'Interno 201').ok, true);
});

test('the request times out when nobody answers', async () => {
  const { manager, sent } = createManager(15);
  const request = manager.request({ options: ['201'], timeoutMs: 10 });

  const resolution = await request.result;
  assert.equal(resolution.status, 'timeout');
  assert.equal(manager.hasPending(), false);

  const closed = sent.at(-1) as { type: string; reason: string };
  assert.equal(closed.type, 'operator-prompt-closed');
  assert.equal(closed.reason, 'timeout');
});

test('only the first answer wins', async () => {
  const { manager } = createManager();
  const request = manager.request({ options: ['201', '202'] });

  assert.equal(manager.answer(request.prompt.requestId, '201').ok, true);
  assert.equal(manager.answer(request.prompt.requestId, '202').ok, false);

  const resolution = await request.result;
  if (resolution.status === 'answered') assert.equal(resolution.answer, '201');
});

test('a single request can be cancelled by id', async () => {
  const { manager } = createManager();
  const request = manager.request({ options: ['201'] });

  assert.equal(manager.cancel(request.prompt.requestId, 'caller-disconnected'), true);
  assert.equal(manager.cancel(request.prompt.requestId, 'again'), false);

  const resolution = await request.result;
  assert.equal(resolution.status, 'cancelled');
  if (resolution.status === 'cancelled') {
    assert.equal(resolution.reason, 'caller-disconnected');
  }
});

test('pending prompts are exposed oldest first and can be cancelled', async () => {  const times = [1_000, 2_000, 3_000];
  let index = 0;
  const sent: unknown[] = [];
  const manager = new PromptManager({
    broadcast: (payload) => sent.push(payload),
    now: () => times[Math.min(index, times.length - 1)],
    createId: () => `prompt-${++index}`,
  });

  const first = manager.request({ options: ['201'] });
  const second = manager.request({ options: ['202'] });

  assert.deepEqual(
    manager.getPending().map((prompt) => prompt.requestId),
    [first.prompt.requestId, second.prompt.requestId],
  );

  assert.equal(manager.cancelAll('test'), 2);
  assert.equal((await first.result).status, 'cancelled');
  assert.equal((await second.result).status, 'cancelled');
  assert.equal(manager.hasPending(), false);
});

test('a prompt without options requires allowCustom', () => {
  const { manager } = createManager();
  assert.throws(
    () => manager.request({ question: 'Scrivi qualcosa' }),
    PromptValidationError,
  );
});

test('option normalization accepts strings and objects and drops duplicates', () => {
  assert.deepEqual(
    normalizeOptions([
      '201',
      { value: '202', label: 'Ufficio' },
      { value: '201', label: 'Duplicate' },
      '',
      null,
      { label: 'senza valore' },
    ]),
    [
      { value: '201', label: '201' },
      { value: '202', label: 'Ufficio' },
    ],
  );
});
