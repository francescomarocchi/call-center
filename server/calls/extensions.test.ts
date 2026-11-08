import assert from 'node:assert/strict';
import test from 'node:test';
import { extractExtensionDns } from './extensions.js';

test('extracts only Wextension DNs, excluding the app DN and other types', () => {
  const targets = extractExtensionDns(
    [
      { dn: '202', type: 'Wextension' },
      { dn: '201', type: 'Wextension' },
      { dn: 'a21', type: 'Wroutepoint' },
      { dn: 'a21', type: 'Wextension' },
      { dn: '203', type: 'Extension' },
      { dn: '300', type: 'Queue' },
    ],
    'a21',
  );

  assert.deepEqual(targets, ['201', '202']);
});

test('deduplicates and sorts numerically', () => {
  const targets = extractExtensionDns(
    [
      { dn: '202', type: 'Wextension' },
      { dn: '201', type: 'Wextension' },
      { dn: '202', type: 'Wextension' },
      { dn: '100', type: 'Wextension' },
    ],
    'a21',
  );

  assert.deepEqual(targets, ['100', '201', '202']);
});

test('ignores malformed entries and non-array payloads', () => {
  assert.deepEqual(extractExtensionDns(undefined, 'a21'), []);
  assert.deepEqual(extractExtensionDns({ value: [] }, 'a21'), []);
  assert.deepEqual(
    extractExtensionDns(
      [
        null,
        'not-an-object',
        { dn: '', type: 'Wextension' },
        { dn: 201, type: 'Wextension' },
      ],
      'a21',
    ),
    [],
  );
});
