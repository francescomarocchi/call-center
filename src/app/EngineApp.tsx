import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Activation, Login } from '../features/auth';
import { CaseDetail } from '../features/case-detail';
import { CallsScreen } from '../features/calls';
import { CasesScreen } from '../features/queue';
import { SettingsScreen } from '../features/settings';
import { isDevAuth } from '../shared/lib/config';
import { EngineStoreProvider, useEngineStore, useEngineStoreApi } from '../shared/store';
import { startRealtime, stopRealtime } from './realtime/realtime';
import { routeKey, useRoute, type Route } from './routing';
import { Shell } from './Shell';
import { engineStore } from './store';
import { applyTheme } from './theme';
import './styles/index.css';

export function EngineApp() {
  return (
    <EngineStoreProvider store={engineStore}>
      <EngineAppContent />
    </EngineStoreProvider>
  );
}

function EngineAppContent() {
  const { t } = useTranslation();
  const token = useEngineStore((s) => s.token);
  const me = useEngineStore((s) => s.me);
  const meLoaded = useEngineStore((s) => s.meLoaded);
  const loadingMe = useEngineStore((s) => s.loadingMe);
  const theme = useEngineStore((s) => s.theme);
  const init = useEngineStore((s) => s.init);
  const store = useEngineStoreApi();
  const operatorId = me?.id;
  const route = useRoute();

  useEffect(() => {
    void init();
  }, [init]);

  useEffect(() => {
    applyTheme(theme);
  }, [theme]);

  useEffect(() => {
    if (!operatorId) {
      stopRealtime();
      return;
    }

    startRealtime({
      onStatus: (status) => store.getState().setSocketStatus(status),
      onMessage: (message) => store.getState().handleRealtimeMessage(message),
    });

    return () => stopRealtime();
  }, [operatorId, store]);

  if (!isDevAuth && !token) {
    return (
      <div key="login" className="cc-route-fade is-entering">
        <Login />
      </div>
    );
  }

  if (!meLoaded || loadingMe) {
    return (
      <div key="loading" className="cc-route-fade is-entering">
        <div className="cc-centered">
          <div className="cc-spinner" />
          <p>{t('app.loadingStation')}</p>
        </div>
      </div>
    );
  }

  if (!me) {
    return (
      <div key="activation" className="cc-route-fade is-entering">
        <Activation />
      </div>
    );
  }

  return (
    <Shell>
      <RouteFadeContent route={route} />
    </Shell>
  );
}

const ROUTE_FADE_OUT_MS = 100;

function renderRoute(route: Route) {
  return route.name === 'case' ? (
    <CaseDetail key={route.id} id={route.id} />
  ) : route.name === 'calls' ? (
    <CallsScreen />
  ) : route.name === 'settings' ? (
    <SettingsScreen />
  ) : (
    <CasesScreen />
  );
}

/**
 * Crossfades route content: the current page fades out briefly, then the next
 * route mounts and fades in. Keeping the previous route mounted during the
 * fade-out avoids blank frames/layout jumps; reduced-motion switches instantly.
 */
function RouteFadeContent({ route }: { route: Route }) {
  const [displayedRoute, setDisplayedRoute] = useState(route);
  const [leaving, setLeaving] = useState(false);
  const targetKey = routeKey(route);
  const displayedKey = routeKey(displayedRoute);

  useEffect(() => {
    if (targetKey === displayedKey) {
      setLeaving(false);
      return;
    }

    if (document.documentElement.dataset.animations === 'off') {
      setDisplayedRoute(route);
      setLeaving(false);
      return;
    }

    setLeaving(true);
    const timer = window.setTimeout(() => {
      setDisplayedRoute(route);
      setLeaving(false);
    }, ROUTE_FADE_OUT_MS);
    return () => window.clearTimeout(timer);
  }, [route, targetKey, displayedKey]);

  return (
    <div
      key={displayedKey}
      className={`cc-route-fade${leaving ? ' is-leaving' : ' is-entering'}`}
    >
      {renderRoute(displayedRoute)}
    </div>
  );
}
