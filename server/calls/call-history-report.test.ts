import assert from 'node:assert/strict';
import { mock } from 'node:test';
import test from 'node:test';
import axios from 'axios';
import type { AppConfig } from '../config.js';
import { CallHistoryService } from './call-history.js';
import { CallJournal } from './call-journal.js';

test('uses the CDR report when CallHistoryView is empty', async () => {
  const requested: string[] = [];

  mock.method(
    axios,
    'get',
    (async (url: string) => {
      requested.push(url);
      if (url.includes('/CallHistoryView')) {
        return { status: 200, data: { value: [] } };
      }
      if (url.includes('/ReportCallLogData/Pbx.GetCallLogData(')) {
        return {
          status: 200,
          data: {
            value: [
              {
                CdrId: 'cdr-1',
                StartTime: '2026-11-12T12:49:16.000Z',
                SourceType: 0,
                DestinationType: 1,
                SourceDn: '201',
                SourceDisplayName: 'Giulia Ferri',
                DestinationCallerId: '+393466932939',
                Answered: true,
                TalkingDuration: 'PT1M58S',
              },
            ],
          },
        };
      }
      throw new Error(`unexpected request: ${url}`);
    }) as never,
  );

  try {
    const service = new CallHistoryService(
      { pbxHost: 'pbx.invalid', callHistoryDays: 90 } as AppConfig,
      async () => 'test-token',
      new CallJournal('/tmp/opencode/does-not-exist.json'),
    );

    const result = await service.byPhone('+393466932939');
    assert.equal(result.source, '3cx-report');
    assert.equal(result.calls.length, 1);
    assert.equal(result.calls[0].phone, '+393466932939');
    assert.equal(result.calls[0].answered, true);
    assert.equal(result.calls[0].durationSeconds, 118);
    assert.equal(requested.length, 2);
    assert.match(requested[1], /ReportCallLogData/);
    assert.match(requested[1], /SourceCallerId/);
    assert.match(requested[1], /DestinationCallerId/);
  } finally {
    mock.restoreAll();
  }
});
