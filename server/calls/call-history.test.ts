import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildFilter,
  buildReportFilter,
  mapReportRow,
  mapRow,
  mergeCalls,
  normalizePhoneDigits,
  parseIsoDuration,
  type CallHistoryEntry,
} from './call-history.js';

test('normalizes Italian numbers to the last ten digits', () => {
  assert.equal(normalizePhoneDigits('+39 346 693 2939'), '3466932939');
  assert.equal(normalizePhoneDigits('0039-346-693-2939'), '3466932939');
  assert.equal(normalizePhoneDigits('3466932939'), '3466932939');
});

test('builds an OData filter across source and destination fields', () => {
  const filter = buildFilter('3466932939');
  assert.match(filter, /contains\(SrcDn,'3466932939'\)/);
  assert.match(filter, /contains\(DstCallerNumber,'3466932939'\)/);
  assert.match(filter, / or /);
});

test('builds the CDR report filter on caller fields', () => {
  const filter = buildReportFilter('3466932939');
  assert.equal(
    filter,
    "contains(SourceCallerId,'3466932939') or contains(DestinationCallerId,'3466932939')",
  );
});

test('maps an outbound CDR report row', () => {
  const entry = mapReportRow({
    CdrId: 'cdr-1',
    StartTime: '2026-11-12T12:49:16.000Z',
    Direction: 'Outbound',
    SourceType: 0,
    DestinationType: 1,
    SourceDn: '201',
    SourceDisplayName: 'Giulia Ferri',
    DestinationCallerId: '+393466932939',
    Answered: true,
    TalkingDuration: 'PT1M58S',
    DstRecId: 90412,
  });

  assert.equal(entry.id, 'report-cdr-1');
  assert.equal(entry.direction, 'outbound');
  assert.equal(entry.phone, '+393466932939');
  assert.equal(entry.operator, 'Giulia Ferri');
  assert.equal(entry.extension, '201');
  assert.equal(entry.durationSeconds, 118);
  assert.equal(entry.answered, true);
  assert.equal(entry.recordingId, 90412);
});

test('maps an inbound CDR report row without an explicit Direction', () => {
  const entry = mapReportRow({
    CdrId: 'cdr-2',
    StartTime: '2026-11-12T13:00:00.000Z',
    SourceType: 1,
    DestinationType: 0,
    SourceCallerId: '+393466932939',
    DestinationDn: '207',
    DestinationDisplayName: 'Elena Marchetti',
    Answered: false,
    TalkingDuration: 'PT0S',
  });

  assert.equal(entry.direction, 'inbound');
  assert.equal(entry.phone, '+393466932939');
  assert.equal(entry.operator, 'Elena Marchetti');
  assert.equal(entry.extension, '207');
  assert.equal(entry.answered, false);
  assert.equal(entry.outcome, 'Non risposta');
});

test('parses 3CX ISO durations', () => {
  assert.equal(parseIsoDuration('PT2M31S'), 151);
  assert.equal(parseIsoDuration('PT45S'), 45);
  assert.equal(parseIsoDuration('P1DT1H2M3S'), 90_123);
  assert.equal(parseIsoDuration('PT0S'), 0);
  assert.equal(parseIsoDuration('nope'), null);
});

test('maps an outbound segment to the workspace shape', () => {
  const entry = mapRow({
    SegmentId: 42,
    SegmentStartTime: '2026-11-11T15:42:00Z',
    SegmentEndTime: '2026-11-11T15:44:00Z',
    CallTime: 'PT1M58S',
    CallAnswered: true,
    SrcDn: '201',
    DstDn: '+393466932939',
    SrcDisplayName: 'Giulia Ferri',
    SrcInternal: true,
    DstExternal: true,
    SrcRecId: 90412,
  });

  assert.equal(entry.direction, 'outbound');
  assert.equal(entry.phone, '+393466932939');
  assert.equal(entry.operator, 'Giulia Ferri');
  assert.equal(entry.extension, '201');
  assert.equal(entry.durationSeconds, 118);
  assert.equal(entry.answered, true);
  assert.equal(entry.recordingId, 90412);
});

test('merges journal calls with XAPI calls without duplicating the same call', () => {
  const base: CallHistoryEntry = {
    id: 'xapi-1',
    startedAt: '2026-11-12T10:00:00.000Z',
    endedAt: '2026-11-12T10:02:00.000Z',
    direction: 'outbound',
    phone: '+393466932939',
    operator: '',
    extension: '201',
    durationSeconds: 120,
    answered: true,
    outcome: 'Risposta',
    recordingId: null,
  };

  const sameCallFromJournal: CallHistoryEntry = {
    ...base,
    id: 'journal-1',
    startedAt: '2026-11-12T10:00:30.000Z',
  };
  const differentCall: CallHistoryEntry = {
    ...base,
    id: 'journal-2',
    startedAt: '2026-11-12T14:00:00.000Z',
    answered: false,
    outcome: 'Non risposta',
  };

  const merged = mergeCalls([base], [sameCallFromJournal, differentCall]);
  assert.equal(merged.length, 2);
  assert.equal(merged[0].id, 'journal-2');
  assert.equal(merged[1].id, 'xapi-1');
});

test('maps an unanswered inbound segment', () => {
  const entry = mapRow({
    SegmentId: 43,
    SegmentStartTime: '2026-11-11T16:00:00Z',
    SegmentEndTime: '2026-11-11T16:00:20Z',
    CallAnswered: false,
    SrcDn: '+393466932939',
    DstDn: '207',
    DstDisplayName: 'Elena Marchetti',
    SrcExternal: true,
    DstInternal: true,
  });

  assert.equal(entry.direction, 'inbound');
  assert.equal(entry.phone, '+393466932939');
  assert.equal(entry.operator, 'Elena Marchetti');
  assert.equal(entry.extension, '207');
  assert.equal(entry.durationSeconds, 20);
  assert.equal(entry.answered, false);
  assert.equal(entry.outcome, 'Non risposta');
});
