import axios from 'axios';
import type { AppConfig } from '../config.js';
import { errorText } from '../callcontrol/errors.js';
import {
  normalizeDigits,
  type CallJournal,
  type JournalCall,
} from './call-journal.js';

/**
 * Call history for a customer, read from the 3CX XAPI `CallHistoryView`
 * endpoint. The operator workspace asks for the calls of the customer in the
 * open case; the BFF owns the OAuth token so the browser never sees it.
 *
 * 3CX V20 exposes history as OData segments. The raw answer is mapped to a
 * small, stable shape so the frontend does not depend on 3CX field names.
 */
export interface CallHistoryEntry {
  id: string;
  startedAt: string;
  endedAt: string | null;
  direction: 'inbound' | 'outbound';
  phone: string;
  operator: string;
  extension: string;
  durationSeconds: number;
  answered: boolean;
  outcome: string;
  recordingId: number | null;
}

export interface CallHistoryResult {
  /**
   * `3cx`: CallHistoryView; `3cx-report`: CDR report fallback; `journal`: real
   * calls recorded through Call Control; `unavailable`: no real source at all.
   */
  source: '3cx' | '3cx-report' | 'journal' | 'unavailable';
  phone: string;
  calls: CallHistoryEntry[];
  warning?: string;
}

interface RawCallHistoryRow {
  SegmentId?: number;
  SegmentStartTime?: string;
  SegmentEndTime?: string;
  CallTime?: string;
  CallAnswered?: boolean;
  SrcDn?: string;
  DstDn?: string;
  SrcCallerNumber?: string;
  DstCallerNumber?: string;
  SrcDisplayName?: string;
  DstDisplayName?: string;
  SrcExtendedDisplayName?: string;
  DstExtendedDisplayName?: string;
  SrcInternal?: boolean;
  DstInternal?: boolean;
  SrcExternal?: boolean;
  DstExternal?: boolean;
  SrcRecId?: number | null;
  DstRecId?: number | null;
}

/** Subset of Pbx.CallLogData returned by ReportCallLogData. */
interface RawCallLogRow {
  CdrId?: string;
  CallHistoryId?: string;
  SegmentId?: number;
  StartTime?: string;
  Direction?: string;
  Answered?: boolean;
  SourceCallerId?: string;
  DestinationCallerId?: string;
  SourceDn?: string;
  DestinationDn?: string;
  SourceDisplayName?: string;
  DestinationDisplayName?: string;
  SourceType?: number;
  DestinationType?: number;
  TalkingDuration?: string;
  RingingDuration?: string;
  Status?: string;
  Reason?: string;
  SrcRecId?: number | null;
  DstRecId?: number | null;
}

interface ReportResult {
  calls: CallHistoryEntry[];
  warning?: string;
}

const HISTORY_LIMIT = 25;
const HISTORY_TIMEOUT_MS = 8_000;
const REPORT_TIMEOUT_MS = 15_000;
/** The CDR report is heavier than CallHistoryView; avoid repeating it. */
const REPORT_CACHE_MS = 60_000;
/**
 * If XAPI is unavailable, stop retrying on every case open. The operator can
 * still force a refresh from the UI; this avoids hammering the PBX.
 */
const XAPI_COOLDOWN_MS = 5 * 60_000;
const SELECT_FIELDS = [
  'SegmentId',
  'SegmentStartTime',
  'SegmentEndTime',
  'CallTime',
  'CallAnswered',
  'SrcDn',
  'DstDn',
  'SrcCallerNumber',
  'DstCallerNumber',
  'SrcDisplayName',
  'DstDisplayName',
  'SrcExtendedDisplayName',
  'DstExtendedDisplayName',
  'SrcInternal',
  'DstInternal',
  'SrcExternal',
  'DstExternal',
  'SrcRecId',
  'DstRecId',
].join(',');

export class CallHistoryService {
  private xapiCooldownUntil = 0;
  private xapiCooldownWarning = '';
  private readonly reportCache = new Map<
    string,
    ReportResult & { at: number }
  >();

  constructor(
    private readonly config: AppConfig,
    private readonly getToken: () => Promise<string>,
    private readonly journal: CallJournal,
  ) {}

  async byPhone(
    phone: string,
    limit = HISTORY_LIMIT,
    force = false,
  ): Promise<CallHistoryResult> {
    const digits = normalizePhoneDigits(phone);
    const journalCalls = (await this.journal.byPhone(phone, limit)).map(
      journalToHistory,
    );

    if (digits.length < 6) {
      return this.fallback(
        phone,
        journalCalls,
        'Numero non valido per la ricerca nello storico 3CX.',
      );
    }

    if (!force && Date.now() < this.xapiCooldownUntil) {
      return this.fallback(
        phone,
        journalCalls,
        this.xapiCooldownWarning ||
          '3CX XAPI non disponibile; nuovo tentativo automatico tra qualche minuto.',
      );
    }

    let token: string;
    try {
      // Reuse the shared token used by Call Control: issuing another token for
      // the same 3CX client invalidates the previous one.
      token = await this.getToken();
    } catch (error) {
      return this.cooldown(
        phone,
        journalCalls,
        `Token 3CX non disponibile: ${errorText(error)}`,
      );
    }

    try {
      const response = await axios.get(
        `https://${this.config.pbxHost}/xapi/v1/CallHistoryView`,
        {
          headers: {
            Authorization: `Bearer ${token}`,
            Accept: 'application/json',
          },
          params: {
            $filter: buildFilter(digits),
            $orderby: 'SegmentStartTime desc',
            $top: String(Math.max(1, Math.min(limit, 100))),
            $select: SELECT_FIELDS,
          },
          timeout: HISTORY_TIMEOUT_MS,
          validateStatus: () => true,
        },
      );

      if (response.status < 200 || response.status >= 300) {
        const hint =
          response.status === 401 || response.status === 403
            ? ' Abilita la Configuration API (XAPI) per il Service Principal in 3CX.'
            : '';
        return this.cooldown(
          phone,
          journalCalls,
          `3CX CallHistoryView ha risposto ${response.status}.${hint}`,
        );
      }

      this.xapiCooldownUntil = 0;
      this.xapiCooldownWarning = '';

      const rows = extractRows(response.data);
      const xapiCalls = dedupe(rows.map(mapRow)).filter((call) =>
        Boolean(call.startedAt),
      );

      if (xapiCalls.length > 0) {
        return {
          source: '3cx',
          phone,
          calls: mergeCalls(xapiCalls, journalCalls),
        };
      }

      // Empty CallHistoryView is common on some V20 builds. Fall back to the
      // CDR report, which accepts an OData filter on the caller fields.
      const report = await this.reportCalls(digits, limit, force);
      if (report.calls.length > 0) {
        return {
          source: '3cx-report',
          phone,
          calls: mergeCalls(report.calls, journalCalls),
        };
      }

      if (journalCalls.length > 0) {
        return {
          source: 'journal',
          phone,
          calls: journalCalls,
          warning:
            report.warning ??
            '3CX CallHistoryView e report CDR non hanno ancora registrato queste chiamate; mostro il registro Call Control.',
        };
      }

      return {
        source: report.warning ? 'unavailable' : '3cx',
        phone,
        calls: [],
        warning:
          report.warning ??
          'Nessuna chiamata trovata in CallHistoryView né nel report CDR 3CX.',
      };
    } catch (error) {
      return this.cooldown(
        phone,
        journalCalls,
        `Storico 3CX non raggiungibile: ${errorText(error)}`,
      );
    }
  }

  private async reportCalls(
    digits: string,
    limit: number,
    force: boolean,
  ): Promise<ReportResult> {
    const cached = this.reportCache.get(digits);
    if (!force && cached && Date.now() - cached.at < REPORT_CACHE_MS) {
      return { calls: cached.calls, warning: cached.warning };
    }

    let token: string;
    try {
      token = await this.getToken();
    } catch (error) {
      return this.cacheReport(digits, {
        calls: [],
        warning: `Token 3CX non disponibile: ${errorText(error)}`,
      });
    }

    try {
      const response = await axios.get(this.reportUrl(digits, limit), {
        headers: {
          Authorization: `Bearer ${token}`,
          Accept: 'application/json',
        },
        timeout: REPORT_TIMEOUT_MS,
        validateStatus: () => true,
      });

      if (response.status < 200 || response.status >= 300) {
        const hint =
          response.status === 401 || response.status === 403
            ? ' Abilita la Configuration API (XAPI) per il Service Principal in 3CX.'
            : '';
        return this.cacheReport(digits, {
          calls: [],
          warning: `3CX ReportCallLogData ha risposto ${response.status}.${hint}`,
        });
      }

      // Defensive client-side check too: if the PBX ever ignores $filter, we
      // must not show another customer's calls in this case.
      const rows = extractReportRows(response.data).filter(
        (row) =>
          normalizePhoneDigits(row.SourceCallerId ?? '') === digits ||
          normalizePhoneDigits(row.DestinationCallerId ?? '') === digits,
      );
      const calls = dedupe(rows.map(mapReportRow))
        .filter((call) => Boolean(call.startedAt))
        .sort((left, right) => right.startedAt.localeCompare(left.startedAt));

      return this.cacheReport(digits, {
        calls,
        warning: calls.length
          ? undefined
          : 'Report CDR 3CX senza chiamate per questo numero.',
      });
    } catch (error) {
      return this.cacheReport(digits, {
        calls: [],
        warning: `Report CDR 3CX non raggiungibile: ${errorText(error)}`,
      });
    }
  }

  private reportUrl(digits: string, limit: number): string {
    const to = new Date();
    const from = new Date(
      to.getTime() - this.config.callHistoryDays * 86_400_000,
    );
    const parameters = [
      `periodFrom=${from.toISOString()}`,
      `periodTo=${to.toISOString()}`,
      'sourceType=0',
      "sourceFilter=''",
      'destinationType=0',
      "destinationFilter=''",
      'callsType=1',
      'callTimeFilterType=0',
      "callTimeFilterFrom='0:00:0'",
      "callTimeFilterTo='0:00:0'",
      'hidePcalls=false',
    ].join(',');

    // Keep commas/parentheses/quotes as 3CX expects them; only spaces need
    // encoding (the same shape verified with wget).
    const filter = buildReportFilter(digits).replace(/ /g, '%20');
    const query = [
      `$top=${Math.max(1, Math.min(limit, 200))}`,
      '$orderby=StartTime%20desc',
      `$filter=${filter}`,
    ].join('&');

    return `https://${this.config.pbxHost}/xapi/v1/ReportCallLogData/Pbx.GetCallLogData(${parameters})?${query}`;
  }

  private cacheReport(digits: string, result: ReportResult): ReportResult {
    this.reportCache.set(digits, { ...result, at: Date.now() });
    return result;
  }

  private cooldown(
    phone: string,
    journalCalls: CallHistoryEntry[],
    warning: string,
  ): CallHistoryResult {
    this.xapiCooldownUntil = Date.now() + XAPI_COOLDOWN_MS;
    this.xapiCooldownWarning = warning;
    return this.fallback(phone, journalCalls, warning);
  }

  private fallback(
    phone: string,
    journalCalls: CallHistoryEntry[],
    warning: string,
  ): CallHistoryResult {
    if (journalCalls.length > 0) {
      return { source: 'journal', phone, calls: journalCalls, warning };
    }
    return { source: 'unavailable', phone, calls: [], warning };
  }
}

export function journalToHistory(entry: JournalCall): CallHistoryEntry {
  return {
    id: `journal-${entry.id}`,
    startedAt: entry.startedAt,
    endedAt: entry.endedAt,
    direction: entry.direction,
    phone: entry.phone,
    operator: '',
    extension: entry.extension,
    durationSeconds: entry.durationSeconds,
    answered: entry.answered,
    outcome: entry.outcome,
    recordingId: null,
  };
}

/**
 * XAPI and the journal can both contain the same call. Keep the richer XAPI
 * row and drop journal rows that start within two minutes of it.
 */
export function mergeCalls(
  xapiCalls: CallHistoryEntry[],
  journalCalls: CallHistoryEntry[],
): CallHistoryEntry[] {
  const merged = [...xapiCalls];

  for (const entry of journalCalls) {
    const duplicate = merged.some(
      (existing) =>
        existing.direction === entry.direction &&
        normalizeDigits(existing.phone) === normalizeDigits(entry.phone) &&
        Math.abs(
          Date.parse(existing.startedAt) - Date.parse(entry.startedAt),
        ) < 120_000,
    );
    if (!duplicate) merged.push(entry);
  }

  return merged.sort((left, right) =>
    right.startedAt.localeCompare(left.startedAt),
  );
}

/**
 * Italian numbers may be stored as `+39 346…`, `0039…` or `346…`. Matching the
 * last ten digits makes `contains()` work across those spellings.
 */
export function normalizePhoneDigits(value: string): string {
  return value.replace(/\D/g, '').slice(-10);
}

export function buildFilter(digits: string): string {
  return [
    `contains(SrcDn,'${digits}')`,
    `contains(DstDn,'${digits}')`,
    `contains(SrcCallerNumber,'${digits}')`,
    `contains(DstCallerNumber,'${digits}')`,
  ].join(' or ');
}

/**
 * The CDR report accepts an OData filter on the raw caller/destination fields.
 * This was verified against 3CX V20; `SourceDn`/`DestinationDn` are not needed
 * here because the report gives us the caller ids directly.
 */
export function buildReportFilter(digits: string): string {
  return `contains(SourceCallerId,'${digits}') or contains(DestinationCallerId,'${digits}')`;
}

export function parseIsoDuration(value: string | undefined): number | null {
  if (!value) return null;
  const match =
    /^P(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+(?:\.\d+)?)S)?)?$/.exec(value);
  if (!match) return null;

  const days = Number(match[1] ?? 0);
  const hours = Number(match[2] ?? 0);
  const minutes = Number(match[3] ?? 0);
  const seconds = Number(match[4] ?? 0);
  return days * 86_400 + hours * 3_600 + minutes * 60 + seconds;
}

export function mapRow(row: RawCallHistoryRow): CallHistoryEntry {
  const direction = callDirection(row);
  const externalNumber =
    direction === 'inbound'
      ? row.SrcCallerNumber || row.SrcDn || ''
      : row.DstCallerNumber || row.DstDn || '';
  const operator =
    direction === 'inbound'
      ? row.DstDisplayName || row.DstExtendedDisplayName || ''
      : row.SrcDisplayName || row.SrcExtendedDisplayName || '';
  const extension =
    (direction === 'inbound' ? row.DstDn : row.SrcDn) ?? '';
  const answered = row.CallAnswered === true;
  const duration =
    parseIsoDuration(row.CallTime) ?? secondsBetween(row.SegmentStartTime, row.SegmentEndTime);

  return {
    id: String(
      row.SegmentId ?? `${row.SegmentStartTime ?? ''}-${externalNumber}`,
    ),
    startedAt: row.SegmentStartTime ?? '',
    endedAt: row.SegmentEndTime ?? null,
    direction,
    phone: externalNumber,
    operator,
    extension,
    durationSeconds: Math.max(0, duration ?? 0),
    answered,
    outcome: answered ? 'Risposta' : 'Non risposta',
    recordingId: row.SrcRecId ?? row.DstRecId ?? null,
  };
}

function callDirection(row: RawCallHistoryRow): 'inbound' | 'outbound' {
  if (row.SrcExternal && !row.DstExternal) return 'inbound';
  if (row.DstExternal && !row.SrcExternal) return 'outbound';
  if (row.DstInternal && !row.SrcInternal) return 'inbound';
  if (row.SrcInternal && !row.DstInternal) return 'outbound';
  return row.SrcExternal ? 'inbound' : 'outbound';
}

export function mapReportRow(row: RawCallLogRow): CallHistoryEntry {
  const direction = reportDirection(row);
  const phone =
    direction === 'inbound'
      ? row.SourceCallerId || row.SourceDn || ''
      : row.DestinationCallerId || row.DestinationDn || '';
  const operator =
    direction === 'inbound'
      ? row.DestinationDisplayName || row.DestinationDn || ''
      : row.SourceDisplayName || row.SourceDn || '';
  const extension =
    (direction === 'inbound' ? row.DestinationDn : row.SourceDn) ?? '';
  const answered = row.Answered === true;
  const duration = parseIsoDuration(row.TalkingDuration) ?? 0;

  return {
    id: `report-${
      row.CdrId ||
      row.CallHistoryId ||
      row.SegmentId ||
      `${row.StartTime ?? ''}-${phone}`
    }`,
    startedAt: row.StartTime ?? '',
    endedAt: null,
    direction,
    phone,
    operator,
    extension,
    durationSeconds: Math.max(0, duration),
    answered,
    outcome: answered ? 'Risposta' : 'Non risposta',
    recordingId: row.DstRecId ?? row.SrcRecId ?? null,
  };
}

function reportDirection(row: RawCallLogRow): 'inbound' | 'outbound' {
  if (row.SourceType === 1 && row.DestinationType !== 1) return 'inbound';
  if (row.DestinationType === 1 && row.SourceType !== 1) return 'outbound';

  const direction = (row.Direction ?? '').toLowerCase();
  if (direction.includes('out')) return 'outbound';
  if (direction.includes('in')) return 'inbound';

  return row.SourceCallerId && !row.DestinationCallerId
    ? 'inbound'
    : 'outbound';
}

function extractReportRows(payload: unknown): RawCallLogRow[] {
  if (!payload || typeof payload !== 'object') return [];
  const value = (payload as { value?: unknown }).value;
  if (!Array.isArray(value)) return [];
  return value.filter(
    (row): row is RawCallLogRow => Boolean(row) && typeof row === 'object',
  );
}

function extractRows(payload: unknown): RawCallHistoryRow[] {
  if (!payload || typeof payload !== 'object') return [];
  const value = (payload as { value?: unknown }).value;
  if (!Array.isArray(value)) return [];
  return value.filter(
    (row): row is RawCallHistoryRow => Boolean(row) && typeof row === 'object',
  );
}

/** A 3CX call can produce several legs; keep one row per call/customer. */
function dedupe(rows: CallHistoryEntry[]): CallHistoryEntry[] {
  const byKey = new Map<string, CallHistoryEntry>();
  for (const row of rows) {
    const key = `${row.startedAt.slice(0, 19)}:${row.phone}:${row.direction}`;
    const current = byKey.get(key);
    if (!current || (!current.answered && row.answered)) {
      byKey.set(key, row);
    }
  }
  return [...byKey.values()];
}

function secondsBetween(start: string | undefined, end: string | undefined): number | null {
  if (!start || !end) return null;
  const from = Date.parse(start);
  const to = Date.parse(end);
  if (!Number.isFinite(from) || !Number.isFinite(to) || to < from) return null;
  return Math.round((to - from) / 1_000);
}
