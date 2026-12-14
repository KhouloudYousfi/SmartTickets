import { useEffect, useRef, useState } from 'react';
import { AlertTriangle, Bell, Clock3 } from 'lucide-react';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import { predictionsApi } from '../../api/predictionsApi';
import type {
  CriticalPriorityNotificationTicket,
  CriticalPriorityNotificationsResponse,
} from '../../types/slaPrediction';

interface HeaderNotificationsProps {
  onSelectTicket: (ticket: CriticalPriorityNotificationTicket) => void;
}

const NOTIFICATION_POLL_INTERVAL_MS = 15_000;

function getLocalWeekStartUtc(): string {
  const now = new Date();
  const daysSinceMonday = (now.getDay() + 6) % 7;
  return new Date(now.getFullYear(), now.getMonth(), now.getDate() - daysSinceMonday).toISOString();
}

function formatDate(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return 'Date indisponible';
  return new Intl.DateTimeFormat('fr-FR', { dateStyle: 'short', timeStyle: 'short' }).format(date);
}

export default function HeaderNotifications({ onSelectTicket }: HeaderNotificationsProps) {
  const containerRef = useRef<HTMLDivElement>(null);
  const [isOpen, setIsOpen] = useState(false);
  const [notifications, setNotifications] = useState<CriticalPriorityNotificationsResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    let activeController: AbortController | null = null;
    let hasLoaded = false;
    const loadNotifications = () => {
      if (activeController) return;
      const controller = new AbortController();
      activeController = controller;
      if (!hasLoaded) setLoading(true);

      predictionsApi.getCriticalPriorityNotifications(getLocalWeekStartUtc(), controller.signal)
        .then((response) => {
          if (!controller.signal.aborted) {
            setNotifications(response);
            setError(null);
          }
        })
        .catch((requestError: unknown) => {
          if (!controller.signal.aborted) {
            setError(apiErrorMessage(requestError, 'Impossible de charger les alertes critiques.'));
          }
        })
        .finally(() => {
          if (!controller.signal.aborted) {
            hasLoaded = true;
            if (activeController === controller) activeController = null;
            setLoading(false);
          }
        });
    };
    const refreshWhenVisible = () => {
      if (document.visibilityState === 'visible') loadNotifications();
    };

    loadNotifications();
    const intervalId = window.setInterval(loadNotifications, NOTIFICATION_POLL_INTERVAL_MS);
    document.addEventListener('visibilitychange', refreshWhenVisible);
    return () => {
      window.clearInterval(intervalId);
      document.removeEventListener('visibilitychange', refreshWhenVisible);
      activeController?.abort();
    };
  }, []);

  useEffect(() => {
    if (!isOpen) return undefined;

    const closeOnOutsidePointer = (event: PointerEvent) => {
      if (event.target instanceof Node && !containerRef.current?.contains(event.target)) {
        setIsOpen(false);
      }
    };
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setIsOpen(false);
    };

    document.addEventListener('pointerdown', closeOnOutsidePointer);
    document.addEventListener('keydown', closeOnEscape);
    return () => {
      document.removeEventListener('pointerdown', closeOnOutsidePointer);
      document.removeEventListener('keydown', closeOnEscape);
    };
  }, [isOpen]);

  const tickets = notifications?.tickets ?? [];
  const badgeText = notifications
    ? tickets.length > 99 ? '99+' : String(tickets.length)
    : loading ? '…' : error ? '!' : null;

  const selectTicket = (ticket: CriticalPriorityNotificationTicket) => {
    setIsOpen(false);
    onSelectTicket(ticket);
  };

  return (
    <div ref={containerRef} className="relative">
      <button
        type="button"
        onClick={() => setIsOpen((open) => !open)}
        aria-label="Alertes critiques"
        aria-expanded={isOpen}
        aria-controls="header-critical-notifications"
        className="header-tool-button relative flex h-9 w-9 items-center justify-center rounded-full border border-white/10 bg-white/[0.03] text-gray-300 transition-colors hover:border-primary/40 hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      >
        <Bell aria-hidden="true" className="h-4 w-4" />
        {badgeText !== null && (
          <span
            data-testid="critical-alert-count"
            aria-label={notifications ? `${tickets.length} alertes critiques` : loading ? 'Chargement des alertes critiques' : 'Erreur de chargement des alertes critiques'}
            aria-live="polite"
            aria-atomic="true"
            className="absolute -right-1 -top-1 min-w-4 rounded-full bg-orange-700 px-1 text-center text-[10px] font-bold leading-4 text-white ring-1 ring-orange-400/60"
          >
            {badgeText}
          </span>
        )}
      </button>

      {isOpen && (
        <div
          id="header-critical-notifications"
          role="dialog"
          aria-label="Alertes critiques de la semaine"
          className="absolute right-0 top-full z-[70] mt-2 max-h-[min(70vh,34rem)] w-[min(22rem,calc(100vw-1.5rem))] overflow-y-auto rounded-xl border border-white/10 bg-[#111111] p-4 shadow-2xl"
        >
          <div className="mb-3 flex items-start justify-between gap-3">
            <div>
              <h2 className="flex items-center gap-2 text-sm font-semibold text-white">
                <Bell aria-hidden="true" className="h-4 w-4 text-primary" />
                Alertes critiques
              </h2>
            </div>
            {notifications && <span className="rounded-full bg-orange-500/15 px-2 py-1 text-xs font-semibold text-orange-400">{tickets.length}</span>}
          </div>

          {loading && (
            <p role="status" className="flex items-center gap-2 py-3 text-xs text-gray-300">
              <span aria-hidden="true" className="h-3 w-3 animate-spin rounded-full border border-white/30 border-t-primary motion-reduce:animate-none" />
              Chargement des alertes…
            </p>
          )}
          {error && <p role="alert" className="rounded-lg border border-red-500/25 bg-red-500/10 p-3 text-xs text-red-200">{error}</p>}
          {notifications && (
            <section className="border-t border-white/10 pt-3">
              <div className="mb-2 flex items-start gap-2">
                <AlertTriangle aria-hidden="true" className="mt-0.5 h-4 w-4 shrink-0 text-primary" />
                <div>
                  <h3 className="text-xs font-semibold text-white">Priorité métier critique</h3>
                  <p className="text-[11px] text-gray-400">Tickets Critiques créés cette semaine</p>
                </div>
                <span className="ml-auto rounded-full bg-white/10 px-2 py-0.5 text-[10px] text-gray-300">{tickets.length}</span>
              </div>
              {tickets.length === 0 ? (
                <p className="rounded-lg bg-white/[0.03] px-3 py-2 text-xs text-gray-500">Aucun ticket critique créé cette semaine.</p>
              ) : (
                <ul className="flex flex-col gap-1">
                  {tickets.map((ticket) => (
                    <li key={ticket.ticketId}>
                      <button
                        type="button"
                        onClick={() => selectTicket(ticket)}
                        className="w-full rounded-lg px-3 py-2 text-left transition-colors hover:bg-orange-500/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                        aria-label={`Ouvrir les détails du ticket ${ticket.reference}`}
                      >
                        <span className="block truncate text-xs font-medium text-gray-100">{ticket.reference} · {ticket.ticketTitle}</span>
                        <span className="mt-1 block text-[11px] text-gray-400">
                          Créé le {formatDate(ticket.createdAt)} · {ticket.client || 'Client inconnu'}
                        </span>
                      </button>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          )}
          {notifications && (
            <p className="mt-3 flex items-center gap-1 text-[10px] text-gray-500">
              <Clock3 aria-hidden="true" className="h-3 w-3" />
              Début de période : {formatDate(notifications.weekStartUtc)}
            </p>
          )}
        </div>
      )}
    </div>
  );
}
