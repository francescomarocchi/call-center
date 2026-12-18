export type Route =
  | { name: 'cases' }
  | { name: 'case'; id: number }
  | { name: 'calls' }
  | { name: 'settings' };

export function parseRoute(hash: string): Route {
  const path = hash.replace(/^#/, '') || '/';
  const caseMatch = /^\/cases\/(\d+)$/.exec(path);
  if (caseMatch) {
    return { name: 'case', id: Number(caseMatch[1]) };
  }
  if (path === '/calls') {
    return { name: 'calls' };
  }
  if (path === '/settings') {
    return { name: 'settings' };
  }
  return { name: 'cases' };
}

export function routeKey(route: Route): string {
  return route.name === 'case' ? `case:${route.id}` : route.name;
}

export function navigate(route: Route): void {
  window.location.hash =
    route.name === 'case'
      ? `/cases/${route.id}`
      : route.name === 'calls'
        ? '/calls'
        : route.name === 'settings'
          ? '/settings'
          : '/';
}
