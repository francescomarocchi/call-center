import { useEffect, useState } from 'react';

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

export function useRoute(): Route {
  const [route, setRoute] = useState<Route>(() => parseRoute(window.location.hash));

  useEffect(() => {
    const onChange = () => setRoute(parseRoute(window.location.hash));
    window.addEventListener('hashchange', onChange);
    return () => window.removeEventListener('hashchange', onChange);
  }, []);

  return route;
}
