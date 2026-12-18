import { useLayoutEffect, useRef, useState } from 'react';

/**
 * Tracks the rendered content width of an element. Used for container-driven
 * responsive decisions (e.g. table vs card fallback) so the choice follows the
 * actual available width after docks/sidebars/zoom, not just the window width.
 */
export function useElementWidth<T extends HTMLElement>() {
  const ref = useRef<T | null>(null);
  // `null` means "not measured yet" so callers can avoid rendering a fallback
  // representation for one frame before the real container width is known.
  const [width, setWidth] = useState<number | null>(null);

  useLayoutEffect(() => {
    const element = ref.current;
    if (!element) {
      return;
    }

    const measure = () => {
      const next = Math.floor(element.getBoundingClientRect().width);
      setWidth((current) => (current === next ? current : next));
    };

    measure();

    if (typeof ResizeObserver !== 'undefined') {
      const observer = new ResizeObserver(measure);
      observer.observe(element);
      return () => observer.disconnect();
    }

    window.addEventListener('resize', measure);
    return () => window.removeEventListener('resize', measure);
  }, []);

  return [ref, width] as const;
}
