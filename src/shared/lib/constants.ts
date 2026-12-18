export const API_TIMEOUT_MS = 15_000;
export const API_LONG_TIMEOUT_MS = 30_000;

export const DEFAULT_PAGE_SIZE = 10;
export const MAX_FETCH_LIMIT = 500;
export const DEFAULT_MAX_ATTEMPTS = 5;
export const RECENT_CALLS_LIMIT = 3;
export const JOB_NUMBER_PAD = 6;

export const SEARCH_DEBOUNCE_MS = 250;
export const CLOCK_TICK_MS = 30_000;

export const MS_PER_MINUTE = 60_000;
export const MS_PER_HOUR = 3_600_000;
export const MS_PER_DAY = 86_400_000;
export const MINUTES_PER_HOUR = 60;
export const DAYS_IN_WEEK = 7;

export const DEFAULT_CALLBACK_REFRESH_SECONDS = 60;
export const DEFAULT_AGENDA_REFRESH_SECONDS = 30;
export const MIN_REFRESH_SECONDS = 5;

export const DEFAULT_CALLBACK_WARNING_MINUTES = 60;
export const DEFAULT_CALLBACK_URGENT_MINUTES = 10;
export const DEFAULT_REMINDER_MINUTES = 5;

export const DEFAULT_WORKSHOP_MAX_DISTANCE_KM = 20;
export const DEFAULT_SEARCH_MIN_CHARS = 2;
export const MAX_SEARCH_INPUT_LENGTH = 40;
export const MAX_NOTE_LENGTH = 2_000;
export const MAX_CLAIM_NUMBER_LENGTH = 64;
export const MAX_PHONE_LENGTH = 32;
export const MAX_EXTENSION_LENGTH = 6;
export const PHONE_MATCH_MIN_DIGITS = 6;
export const PHONE_MATCH_SUFFIX_DIGITS = 10;

export const SETTINGS_LIMITS = {
  maxAttemptsMin: 1,
  maxAttemptsMax: 20,
  reminderMinutesMin: 0,
  reminderMinutesMax: 120,
  thresholdMinutesMin: 0,
  thresholdMinutesMax: 1_440,
  refreshSecondsMin: 5,
  refreshSecondsMax: 3_600,
  wrapUpSecondsMin: 0,
  wrapUpSecondsMax: 3_600,
  horizonHoursMin: 1,
  horizonHoursMax: 168,
  callbackListLimitMin: 1,
  callbackListLimitMax: 50,
  pageSizeMin: 1,
  pageSizeMax: 2_000,
  searchMinCharsMin: 1,
  searchMinCharsMax: 10,
  searchLimitMin: 1,
  searchLimitMax: 100,
  notesLimitMin: 1,
  notesLimitMax: 5_000,
  workshopMaxDistanceKmMin: 1,
  workshopMaxDistanceKmMax: 500,
  hoursInDay: 24,
} as const;

export const REALTIME_RECONNECT_MAX_DELAY_MS = 10_000;
export const REALTIME_RECONNECT_BASE_DELAY_MS = 1_000;
export const REALTIME_RECONNECT_MAX_EXPONENT = 4;
export const REALTIME_PING_INTERVAL_MS = 20_000;
export const ENDED_CALL_KEYS_LIMIT = 50;
