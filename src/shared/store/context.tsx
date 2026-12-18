import { createContext, useContext, type ReactNode } from 'react';
import { useStore } from 'zustand';
import type { StoreApi } from 'zustand/vanilla';
import type { EngineState } from './engineStore';

const EngineStoreContext = createContext<StoreApi<EngineState> | null>(null);

export function EngineStoreProvider({
  store,
  children,
}: {
  store: StoreApi<EngineState>;
  children: ReactNode;
}) {
  return <EngineStoreContext.Provider value={store}>{children}</EngineStoreContext.Provider>;
}

export function useEngineStore<T>(selector: (state: EngineState) => T): T {
  const store = useContext(EngineStoreContext);
  if (!store) {
    throw new Error('EngineStoreProvider is missing.');
  }
  return useStore(store, selector);
}

export function useEngineStoreApi(): StoreApi<EngineState> {
  const store = useContext(EngineStoreContext);
  if (!store) {
    throw new Error('EngineStoreProvider is missing.');
  }
  return store;
}
