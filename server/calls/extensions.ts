/**
 * Extracts extension DNs from a `GET /callcontrol` response.
 *
 * The response also contains route points (`Wroutepoint`), queues and the
 * service principal's own DN; only `Wextension` is offered to the dialer.
 */
export function extractExtensionDns(value: unknown, appDn: string): string[] {
  if (!Array.isArray(value)) return [];

  const numbers = new Set<string>();
  for (const entry of value) {
    if (!entry || typeof entry !== 'object') continue;

    const dn = (entry as { dn?: unknown }).dn;
    const type = (entry as { type?: unknown }).type;

    if (typeof dn !== 'string' || !dn || dn === appDn) continue;
    if (typeof type !== 'string' || type.toLowerCase() !== 'wextension') continue;

    numbers.add(dn);
  }

  return [...numbers].sort((a, b) =>
    a.localeCompare(b, undefined, { numeric: true }),
  );
}
