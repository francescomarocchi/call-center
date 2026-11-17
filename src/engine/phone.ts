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

  if (callerDigits.length < 6 || caseDigits.length < 6) {
    return false;
  }

  const suffix = callerDigits.length > 10 ? callerDigits.slice(-10) : callerDigits;
  return caseDigits.endsWith(suffix);
}
