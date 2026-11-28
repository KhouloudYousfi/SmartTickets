import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { X, type LucideIcon } from 'lucide-react';

interface TicketDetailsOverlayProps {
  ariaLabel: string;
  kicker: string;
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
          const clampedValue = value == null ? null : Math.max(0, Math.min(100, value));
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

  const close = useCallback(() => {
    if (closingRef.current) return;
    closingRef.current = true;
    setClosing(true);
    closeTimer.current = window.setTimeout(() => onDismissRef.current(), 220);
  }, []);

  useEffect(() => {
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') close();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => {
      window.removeEventListener('keydown', handleKeyDown);
      if (closeTimer.current !== null) window.clearTimeout(closeTimer.current);
    };
  }, [close]);

  if (typeof document === 'undefined') return null;

  return createPortal(
    <div
      className={`ticket-details-backdrop fixed inset-0 z-50 bg-black/70 ${closing ? 'ticket-details-backdrop--closing' : ''}`}
      onClick={close}
    >
      <aside
        role="dialog"
        aria-modal="true"
        aria-label={ariaLabel}
        className={`ticket-details-panel ml-auto flex h-full w-full max-w-xl flex-col overflow-y-auto p-4 sm:p-6 ${closing ? 'ticket-details-panel--closing' : ''}`}
        onClick={(event) => event.stopPropagation()}
      >
        <div className="ticket-receipt">
          <header className="ticket-receipt-header">
            <div className="ticket-receipt-heading">
              <span className="ticket-receipt-kicker">{kicker}</span>
              <h2>{title}</h2>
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
