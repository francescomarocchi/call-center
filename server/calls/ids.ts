/** Returns the distinct numeric ids, preserving the original priority order. */
export function uniqueIds(...values: Array<number | undefined>): number[] {
  return [
    ...new Set(
      values.filter((value): value is number => typeof value === 'number'),
    ),
  ];
}
