import { useEffect, useState } from 'react';
import { parseRoute, type Route } from '../shared/lib/routing';

export { navigate, parseRoute, routeKey } from '../shared/lib/routing';
export type { Route } from '../shared/lib/routing';

export function useRoute(): Route {
  const [route, setRoute] = useState<Route>(() => parseRoute(window.location.hash));

  useEffect(() => {
    const onChange = () => setRoute(parseRoute(window.location.hash));
    window.addEventListener('hashchange', onChange);
    return () => window.removeEventListener('hashchange', onChange);
  }, []);

  return route;
}
