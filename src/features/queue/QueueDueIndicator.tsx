import { useEffect, useId, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { CLOCK_TICK_MS } from '../../shared/lib/constants';
import { formatDue } from '../../shared/lib/labels';

const MS_PER_DAY = 24 * 60 * 60 * 1000;

type DueTone = 'overdue' | 'soon' | 'future' | 'muted';

function dueTone(value: string | null, now: number): DueTone {
  if (!value) {
    return 'muted';
  }
  const due = new Date(value).getTime();
  if (Number.isNaN(due)) {
    return 'muted';
  }
  if (due < now) {
    return 'overdue';
  }
  const nowDate = new Date(now);
  const dueDate = new Date(due);
  const sameDay =
    dueDate.getFullYear() === nowDate.getFullYear() &&
    dueDate.getMonth() === nowDate.getMonth() &&
    dueDate.getDate() === nowDate.getDate();
  return sameDay || due - now <= MS_PER_DAY ? 'soon' : 'future';
}

type TooltipPosition = {
  left: number;
  top: number;
  below: boolean;
};

type Props = {
  value: string | null;
};

/**
 * Compact due indicator for the dense desktop queue table. The full localized
 * due text stays available through title, aria-label and a portal tooltip so it
 * is never clipped by the table wrapper.
 *
 * The tone clock is local to this tiny indicator and only re-renders when the
 * overdue/soon bucket actually changes, so the queue table does not re-render
 * on a timer.
 */
export function QueueDueIndicator({ value }: Props) {
  const [now, setNow] = useState(() => Date.now());
  const label = formatDue(value);
  const tone = dueTone(value, now);
  const [open, setOpen] = useState(false);
  const [position, setPosition] = useState<TooltipPosition | null>(null);
  const anchorRef = useRef<HTMLTimeElement | null>(null);
  const tooltipId = useId();

  useEffect(() => {
    const timer = window.setInterval(() => {
      setNow((current) =>
        dueTone(value, current) === dueTone(value, Date.now()) ? current : Date.now(),
      );
    }, CLOCK_TICK_MS);
    return () => window.clearInterval(timer);
  }, [value]);

  function show() {
    setNow(Date.now());
    const anchor = anchorRef.current;
    if (!anchor) {
      return;
    }
    const rect = anchor.getBoundingClientRect();
    const halfWidth = Math.min(110, Math.max(0, window.innerWidth / 2 - 8));
    const left = Math.min(
      Math.max(rect.left + rect.width / 2, halfWidth),
      window.innerWidth - halfWidth,
    );
    const below = rect.top < 60;
    setPosition({
      left,
      top: below ? rect.bottom + 8 : rect.top - 8,
      below,
    });
    setOpen(true);
  }

  function hide() {
    setOpen(false);
  }

  useEffect(() => {
    if (!open) {
      return;
    }
    const onViewportChange = () => setOpen(false);
    window.addEventListener('scroll', onViewportChange, true);
    window.addEventListener('resize', onViewportChange);
    return () => {
      window.removeEventListener('scroll', onViewportChange, true);
      window.removeEventListener('resize', onViewportChange);
    };
  }, [open]);

  return (
    <>
      <time
        ref={anchorRef}
        className={`cc-due-indicator is-${tone}`}
        dateTime={value ?? undefined}
        tabIndex={0}
        aria-label={label}
        aria-describedby={open ? tooltipId : undefined}
        title={label}
        onMouseEnter={show}
        onMouseLeave={hide}
        onFocus={show}
        onBlur={hide}
        onKeyDown={(event) => {
          if (event.key === 'Escape') {
            hide();
          }
        }}
      >
        <svg
          viewBox="0 0 24 24"
          width="16"
          height="16"
          fill="none"
          stroke="currentColor"
          strokeWidth="2"
          strokeLinecap="round"
          strokeLinejoin="round"
          aria-hidden="true"
          focusable="false"
        >
          <circle cx="12" cy="12" r="9" />
          <path d="M12 7v5l3 2" />
        </svg>
      </time>
      {open && position
        ? createPortal(
            <span
              id={tooltipId}
              role="tooltip"
              className={`cc-due-tooltip${position.below ? ' is-below' : ''}`}
              style={{ left: position.left, top: position.top }}
            >
              {label}
            </span>,
            document.body,
          )
        : null}
    </>
  );
}
