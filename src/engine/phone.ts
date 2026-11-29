import { PHONE_MATCH_MIN_DIGITS, PHONE_MATCH_SUFFIX_DIGITS } from './constants';

function digits(value: string | null | undefined): string {
  return (value ?? '').replace(/\D/g, '');
}

/**
 * Matches a caller number to a case phone the same way the backend resolver
 * does: compare the last 10 digits, ignoring country prefix and formatting.
 */
export function samePhoneNumber(
  caller: string | null | undefined,
  casePhone: string | null | undefined,
): boolean {
  const callerDigits = digits(caller);
  const caseDigits = digits(casePhone);

  if (
    callerDigits.length < PHONE_MATCH_MIN_DIGITS ||
    caseDigits.length < PHONE_MATCH_MIN_DIGITS
  ) {
    return false;
  }

  const suffix = callerDigits.length > PHONE_MATCH_SUFFIX_DIGITS
    ? callerDigits.slice(-PHONE_MATCH_SUFFIX_DIGITS)
    : callerDigits;
  return caseDigits.endsWith(suffix);
}
