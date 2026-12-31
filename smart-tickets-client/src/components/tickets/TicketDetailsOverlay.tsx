import { useCallback, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { X, type LucideIcon } from 'lucide-react';

const FOCUSABLE_SELECTOR = [
  'a[href]',
  'area[href]',
  'button',
  'input:not([type="hidden"])',
  'select',
  'textarea',
  'iframe',
  'object',
  'embed',
  'audio[controls]',
  'video[controls]',
  'summary',
  '[contenteditable]:not([contenteditable="false"])',
  '[tabindex]',
].join(',');

function isUsableFocusTarget(element: HTMLElement): boolean {
  if (!element.isConnected
    || element.matches(':disabled')
    || element.getAttribute('aria-disabled') === 'true'
    || element.closest('[hidden], [inert], [aria-hidden="true"]')) {
    return false;
  }

  for (let ancestor: HTMLElement | null = element; ancestor; ancestor = ancestor.parentElement) {
    const style = window.getComputedStyle(ancestor);
    if (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse') {
      return false;
    }
  }

  return true;
}

function getTabbableElements(dialog: HTMLElement): HTMLElement[] {
  return Array.from(dialog.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR))
    .filter((element) => element.tabIndex >= 0 && isUsableFocusTarget(element));
}

function isTopmostDialog(dialog: HTMLElement): boolean {
  const dialogs = document.querySelectorAll<HTMLElement>('[role="dialog"][aria-modal="true"]');
  return dialogs[dialogs.length - 1] === dialog;
}

interface TicketDetailsOverlayProps {
  ariaLabel: string;
  kicker: ReactNode;
  title: string;
  subtitle: string;
  badge?: ReactNode;
  onDismiss: () => void;
  children: ReactNode;
}

export interface TicketDetailFact {
  label: string;
  value: ReactNode;
  Icon: LucideIcon;
}

export interface TicketDetailMetric {
  label: string;
  displayValue: string;
  rangeDescription: string;
  value: number | null;
  Icon: LucideIcon;
}

export function TicketDetailsFacts({
  title = 'Informations du ticket',
  facts,
}: {
  title?: string;
  facts: TicketDetailFact[];
}) {
  return (
    <section className="ticket-receipt-section">
      <h3>{title}</h3>
      <dl className="ticket-receipt-facts">
        {facts.map(({ label, value, Icon }) => (
          <div className="ticket-fact" key={label}>
            <dt><Icon aria-hidden="true" />{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}

export function TicketDetailsMetrics({
  title = 'Scores et estimations',
  metrics,
}: {
  title?: string;
  metrics: TicketDetailMetric[];
}) {
  return (
    <section className="ticket-receipt-section ticket-receipt-metrics-section">
      <h3>{title}</h3>
      <div className="ticket-receipt-metrics">
        {metrics.map(({ label, displayValue, rangeDescription, value, Icon }) => {
          const clampedValue = value == null
            ? null
            : Math.round(Math.max(0, Math.min(100, value)) * 10) / 10;
          return (
            <div className="ticket-metric" key={label}>
              <div className="ticket-metric-heading">
                <Icon aria-hidden="true" className="ticket-metric-icon" />
                <span>{label}</span>
                <strong>{displayValue}</strong>
              </div>
              <p className="ticket-metric-description">{rangeDescription}</p>
              <div
                className="ticket-meter"
                role="progressbar"
                aria-label={label}
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={clampedValue ?? undefined}
                aria-valuetext={clampedValue == null ? displayValue : `${clampedValue.toFixed(1)} %`}
              >
                <span style={{ width: `${clampedValue ?? 0}%` }} />
              </div>
            </div>
          );
        })}
      </div>
    </section>
  );
}

export default function TicketDetailsOverlay({
  ariaLabel,
  kicker,
  title,
  subtitle,
  badge,
  onDismiss,
  children,
}: TicketDetailsOverlayProps) {
  const [closing, setClosing] = useState(false);
  const closeTimer = useRef<number | null>(null);
  const closingRef = useRef(false);
  const onDismissRef = useRef(onDismiss);
  onDismissRef.current = onDismiss;

  const dialogRef = useRef<HTMLElement | null>(null);
  const headingRef = useRef<HTMLHeadingElement | null>(null);
  const restoreFocusRef = useRef<HTMLElement | null>(null);

  const close = useCallback(() => {
    if (closingRef.current) return;
    closingRef.current = true;
    setClosing(true);
    closeTimer.current = window.setTimeout(() => onDismissRef.current(), 220);
  }, []);

  useLayoutEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;

    const activeElement = document.activeElement;
    restoreFocusRef.current = activeElement instanceof HTMLElement
      && activeElement !== document.body
      && isUsableFocusTarget(activeElement)
      ? activeElement
      : null;

    if (isTopmostDialog(dialog)) {
      const initialFocus = headingRef.current
        ?? getTabbableElements(dialog)[0]
        ?? dialog;
      initialFocus.focus({ preventScroll: true });
    }

    const handleTabKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Tab' || !isTopmostDialog(dialog)) return;

      const tabbableElements = getTabbableElements(dialog);
      if (tabbableElements.length === 0) {
        event.preventDefault();
        dialog.focus({ preventScroll: true });
        return;
      }

      const activeIndex = tabbableElements.indexOf(document.activeElement as HTMLElement);
      if (event.shiftKey && activeIndex <= 0) {
        event.preventDefault();
        tabbableElements[tabbableElements.length - 1].focus({ preventScroll: true });
      } else if (!event.shiftKey && (activeIndex < 0 || activeIndex === tabbableElements.length - 1)) {
        event.preventDefault();
        tabbableElements[0].focus({ preventScroll: true });
      }
    };

    const handleEscapeKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && isTopmostDialog(dialog)) {
        close();
      }
    };

    window.addEventListener('keydown', handleTabKeyDown, true);
    window.addEventListener('keydown', handleEscapeKeyDown);

    return () => {
      window.removeEventListener('keydown', handleTabKeyDown, true);
      window.removeEventListener('keydown', handleEscapeKeyDown);
      if (closeTimer.current !== null) window.clearTimeout(closeTimer.current);

      const restoreTarget = restoreFocusRef.current;
      const canReceiveFocus = restoreTarget
        && (restoreTarget.tabIndex >= 0
          || restoreTarget.hasAttribute('tabindex')
          || restoreTarget.matches(FOCUSABLE_SELECTOR));
      if (restoreTarget && canReceiveFocus && isUsableFocusTarget(restoreTarget)) {
        restoreTarget.focus({ preventScroll: true });
      }
    };
  }, [close]);

  if (typeof document === 'undefined') return null;

  return createPortal(
    <div
      className={`ticket-details-backdrop fixed inset-0 z-50 bg-black/70 ${closing ? 'ticket-details-backdrop--closing' : ''}`}
      onClick={close}
    >
      <aside
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-label={ariaLabel}
        tabIndex={-1}
        className={`ticket-details-panel ml-auto flex h-full w-full max-w-xl flex-col overflow-y-auto p-4 sm:p-6 ${closing ? 'ticket-details-panel--closing' : ''}`}
        onClick={(event) => event.stopPropagation()}
      >
        <div className="ticket-receipt">
          <header className="ticket-receipt-header">
            <div className="ticket-receipt-heading">
              <span className="ticket-receipt-kicker">{kicker}</span>
              <h2 ref={headingRef} tabIndex={-1}>{title}</h2>
              <p>{subtitle}</p>
            </div>
            <button type="button" onClick={close} className="ticket-close-button" aria-label="Fermer les détails">
              <X aria-hidden="true" className="h-5 w-5" />
            </button>
          </header>
          {badge && <div className="ticket-stamp-row">{badge}</div>}
          {children}
        </div>
      </aside>
    </div>,
    document.body,
  );
}
