import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { Activation } from './Activation';
import { CaseDetail } from './CaseDetail';
import { CasesScreen } from './CasesScreen';
import { CallsScreen } from './CallsScreen';
import { SettingsScreen } from './SettingsScreen';
import { isDevAuth } from './config';
import { Login } from './Login';
import { startRealtime, stopRealtime } from './realtime';
import { useRoute } from './routing';
import { Shell } from './Shell';
import { useEngineStore } from './store';
import { applyTheme } from './theme';
import './engine.css';

export function EngineApp() {
  const { t } = useTranslation();
  const token = useEngineStore((s) => s.token);
  const me = useEngineStore((s) => s.me);
  const meLoaded = useEngineStore((s) => s.meLoaded);
  const loadingMe = useEngineStore((s) => s.loadingMe);
  const theme = useEngineStore((s) => s.theme);
  const init = useEngineStore((s) => s.init);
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
      onStatus: (status) => useEngineStore.getState().setSocketStatus(status),
      onMessage: (message) => useEngineStore.getState().handleRealtimeMessage(message),
    });

    return () => stopRealtime();
  }, [operatorId]);

  if (!isDevAuth && !token) {
    return <Login />;
  }

  if (!meLoaded || loadingMe) {
    return (
      <div className="cc-centered">
        <div className="cc-spinner" />
        <p>{t('app.loadingStation')}</p>
      </div>
    );
  }

  if (!me) {
    return <Activation />;
  }

  return (
    <Shell>
      {route.name === 'case' ? (
        <CaseDetail key={route.id} id={route.id} />
      ) : route.name === 'calls' ? (
        <CallsScreen />
      ) : route.name === 'settings' ? (
        <SettingsScreen />
      ) : (
        <CasesScreen />
      )}
    </Shell>
  );
}
