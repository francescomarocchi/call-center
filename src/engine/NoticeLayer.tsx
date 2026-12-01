import {
  createContext,
  useContext,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { createPortal } from 'react-dom';

const NoticeHostContext = createContext<HTMLElement | null>(null);

type Props = {
  notices: ReactNode;
  children: ReactNode;
};

/**
 * Hosts transient notifications (alerts, call banners) outside the page flow.
 * On the case detail screen the layer is absolutely positioned over the page,
 * so notifications never push or clip the cockpit. Pages that need to surface
 * their own notices render them through NoticePortal.
 */
export function NoticeLayer({ notices, children }: Props) {
  const hostRef = useRef<HTMLDivElement>(null);
  const [host, setHost] = useState<HTMLElement | null>(null);

  useEffect(() => {
    setHost(hostRef.current);
  }, []);

  return (
    <NoticeHostContext.Provider value={host}>
      <div ref={hostRef} className="cc-notice-layer">
        {notices}
      </div>
      {children}
    </NoticeHostContext.Provider>
  );
}

export function NoticePortal({ children }: { children: ReactNode }) {
  const host = useContext(NoticeHostContext);
  return host ? createPortal(children, host) : null;
}
