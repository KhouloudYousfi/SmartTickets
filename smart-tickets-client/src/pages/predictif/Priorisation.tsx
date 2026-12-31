import { useCallback, useEffect, useMemo, useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { predictionsApi } from '../../api/predictionsApi';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import type { RankingResponse } from '../../types/predictions';
import type { CriticalPriorityNotificationTicket } from '../../types/slaPrediction';
import { AlertCircle, Award, BarChart3, Building2, ChevronDown, ChevronLeft, ChevronRight, CircleDot, Clock3, Filter, Flag, Gauge, MapPin, Search, ShieldAlert, Siren, Smile, Tags, Target, Trophy, UserRound } from 'lucide-react';
import { DASHBOARD_REFRESH_INTERVALS_MS, useDashboardRefresh } from '../../hooks/useDashboardRefresh';
import { formatPriorityLabel } from '../../utils/ticketLabels';
import SectionHeading from '../../components/analytics/SectionHeading';
import ClickableTicketTableRow from '../../components/tickets/ClickableTicketTableRow';
import TicketDetailsOverlay, { TicketDetailsFacts, TicketDetailsMetrics } from '../../components/tickets/TicketDetailsOverlay';
import { SmartTicketsWordmark } from '../../components/brand/SmartTicketsWordmark';

type SortKey = 'score' | 'priority' | 'duration' | 'rank';
type SortDirection = 'asc' | 'desc';

const priorityOrder: Record<string, number> = { Critical: 4, High: 3, Medium: 2, Low: 1 };
const EMPTY_RANKINGS: RankingResponse[] = [];

type TicketSelection =
  | { kind: 'ranking'; ticket: RankingResponse }
  | { kind: 'alert'; ticket: CriticalPriorityNotificationTicket };

function scoreOf(ticket: RankingResponse): number | null {
  const score = ticket.closenessCoefficient;
  if (score === null || score === undefined) return null;
  return Number.isFinite(score) && score >= 0 && score <= 1 ? score : null;
}

function durationLabel(minutes: number): string {
  return Number.isFinite(minutes) && minutes >= 0 ? `${Math.round(minutes)} min` : 'Non disponible';
}

function elapsedDurationLabel(minutes: number | null | undefined): string {
  if (minutes == null || !Number.isFinite(minutes) || minutes < 0) return 'Non disponible';
  const totalMinutes = Math.floor(minutes);
  const days = Math.floor(totalMinutes / 1440);
  const hours = Math.floor((totalMinutes % 1440) / 60);
  const remainingMinutes = totalMinutes % 60;
  const parts = [
    days > 0 ? `${days} j` : '',
    hours > 0 ? `${hours} h` : '',
    remainingMinutes > 0 || totalMinutes === 0 ? `${remainingMinutes} min` : '',
  ].filter(Boolean);
  return parts.join(' ');
}

function remainingSlaLabel(ticket: RankingResponse): string {
  if (ticket.slaAlreadyOverdue) return 'Échéance dépassée; retard réel non établi';
  if (!ticket.slaPredictionAvailable || ticket.slaHeuresRestantes == null || !Number.isFinite(ticket.slaHeuresRestantes) || ticket.slaHeuresRestantes < 0) {
    return 'N/A';
  }
  return elapsedDurationLabel(ticket.slaHeuresRestantes * 60);
}

function slaLabel(ticket: RankingResponse): string {
  if (ticket.slaAlreadyOverdue) return 'Échéance SLA dépassée';
  if (!ticket.slaPredictionAvailable || !Number.isFinite(ticket.risqueSla) || ticket.risqueSla < 0 || ticket.risqueSla > 1) return 'N/A';
  return `${(ticket.risqueSla * 100).toFixed(1)}%`;
}

function satisfactionLabel(ticket: RankingResponse): string {
  if (!ticket.satisfactionPredictionAvailable || !Number.isFinite(ticket.satisfaction) || ticket.satisfaction < 1 || ticket.satisfaction > 5) return 'N/A';
  return `${ticket.satisfaction.toFixed(1)}/5`;
}

function slaGaugeValue(ticket: RankingResponse): number | null {
  if (ticket.slaAlreadyOverdue || !ticket.slaPredictionAvailable || !Number.isFinite(ticket.risqueSla) || ticket.risqueSla < 0 || ticket.risqueSla > 1) {
    return null;
  }
  return ticket.risqueSla * 100;
}

function satisfactionGaugeValue(ticket: RankingResponse): number | null {
  if (!ticket.satisfactionPredictionAvailable || !Number.isFinite(ticket.satisfaction) || ticket.satisfaction < 1 || ticket.satisfaction > 5) {
    return null;
  }
  return ticket.satisfaction / 5 * 100;
}

function formatDateTime(value: string | null | undefined): string {
  if (!value) return 'Non disponible';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return 'Non disponible';
  return new Intl.DateTimeFormat('fr-FR', { dateStyle: 'medium', timeStyle: 'short' }).format(date);
}

function useAnimatedValue(target: number, decimals = 0) {
  const [value, setValue] = useState(0);

  useEffect(() => {
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      setValue(target);
      return;
    }

    const start = performance.now();
    const duration = 450;
    let frame = 0;
    const animate = (now: number) => {
      const progress = Math.min(1, (now - start) / duration);
      const eased = 1 - ((1 - progress) ** 3);
      setValue(Number((target * eased).toFixed(decimals)));
      if (progress < 1) frame = requestAnimationFrame(animate);
    };
    frame = requestAnimationFrame(animate);
    return () => cancelAnimationFrame(frame);
  }, [decimals, target]);

  return value;
}

export default function Priorisation() {
  const location = useLocation();
  const navigate = useNavigate();
  const [search, setSearch] = useState('');
  const [priority, setPriority] = useState('');
  const [client, setClient] = useState('');
  const [sortKey, setSortKey] = useState<SortKey>('score');
  const [sortDirection, setSortDirection] = useState<SortDirection>('desc');
  const [pageSize, setPageSize] = useState(10);
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<TicketSelection | null>(null);
  const loadRanking = useCallback(
    (signal: AbortSignal) => predictionsApi.getRanking(0, signal),
    [],
  );
  const {
    data: summary,
    error,
    isRefreshing: loading,
  } = useDashboardRefresh(loadRanking, {
    refreshIntervalMs: DASHBOARD_REFRESH_INTERVALS_MS.topsis,
    getErrorMessage: (err) => apiErrorMessage(err, 'Erreur lors du chargement du classement des tickets.'),
  });
  const rankings = summary?.rankings ?? EMPTY_RANKINGS;
  const routeNotification = (location.state as { criticalNotification?: CriticalPriorityNotificationTicket } | null)
    ?.criticalNotification;

  const clients = useMemo(() => [...new Set(rankings.map((r) => r.nomClient).filter(Boolean))].sort(), [rankings]);
  const filteredRankings = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return rankings
      .filter((ticket) => !priority || ticket.priorite === priority)
      .filter((ticket) => !client || ticket.nomClient === client)
      .filter((ticket) => {
        if (!needle) return true;
        return [ticket.ticketId, ticket.titreTicket, ticket.nomClient, ticket.priorite, formatPriorityLabel(ticket.priorite), ticket.statut, ticket.categorie, ticket.secteur]
          .some((value) => String(value ?? '').toLowerCase().includes(needle));
      })
      .sort((a, b) => {
        if (sortKey === 'score') {
          const scoreA = scoreOf(a);
          const scoreB = scoreOf(b);
          if (scoreA == null && scoreB != null) return 1;
          if (scoreB == null && scoreA != null) return -1;
        }

        const comparison = sortKey === 'priority'
          ? (priorityOrder[a.priorite] ?? 0) - (priorityOrder[b.priorite] ?? 0)
          : sortKey === 'duration'
            ? Number(a.dureeEstimeeMinutes ?? 0) - Number(b.dureeEstimeeMinutes ?? 0)
            : sortKey === 'rank'
              ? a.rank - b.rank
              : (scoreOf(a) ?? 0) - (scoreOf(b) ?? 0);
        return (sortDirection === 'asc' ? comparison : -comparison) || a.ticketId - b.ticketId;
      });
  }, [client, priority, rankings, search, sortDirection, sortKey]);

  const returnedCount = rankings.length;
  const pageCount = Math.max(1, Math.ceil(filteredRankings.length / pageSize));
  const visibleRankings = filteredRankings.slice((page - 1) * pageSize, page * pageSize);
  const podium = rankings.slice(0, 3);
  const validScores = rankings.map(scoreOf).filter((value): value is number => value !== null);
  const averageScore = validScores.length
    ? validScores.reduce((total, score) => total + score, 0) / validScores.length
    : null;
  const criticalCount = rankings.filter((ticket) => ticket.priorite === 'Critical').length;
  const maximumScore = validScores.length ? Math.max(...validScores) : null;
  const animatedPopulation = useAnimatedValue(summary?.totalPopulation ?? 0);
  const animatedCriticalCount = useAnimatedValue(criticalCount);
  const animatedAverageScore = useAnimatedValue((averageScore ?? 0) * 100, 1);
  const kpis = [
    { Icon: BarChart3, label: 'Population', value: summary ? animatedPopulation.toLocaleString('fr-FR') : 'N/A' },
    { Icon: AlertCircle, label: 'Tickets critiques retournés', value: summary ? animatedCriticalCount.toLocaleString('fr-FR') : 'N/A' },
    { Icon: Gauge, label: 'Score TOPSIS moyen', value: averageScore == null ? 'N/A' : `${animatedAverageScore.toFixed(1)}%` },
    { Icon: Trophy, label: 'Score TOPSIS maximal', value: maximumScore == null ? 'N/A' : `${(maximumScore * 100).toFixed(1)}%` },
  ];
  useEffect(() => { if (page > pageCount) setPage(pageCount); }, [page, pageCount]);
  const resetFilters = () => {
    setSearch('');
    setPriority('');
    setClient('');
    setSortKey('score');
    setSortDirection('desc');
    setPageSize(10);
    setPage(1);
  };
  useEffect(() => {
    if (!routeNotification || (!summary && !error)) return;
    const matchingRanking = rankings.find((ticket) => ticket.ticketId === routeNotification.ticketId);
    setSelected(matchingRanking
      ? { kind: 'ranking', ticket: matchingRanking }
      : { kind: 'alert', ticket: routeNotification });
    navigate(location.pathname, { replace: true, state: null });
  }, [error, location.pathname, navigate, rankings, routeNotification, summary]);

  const openDetails = useCallback((ticket: RankingResponse) => {
    setSelected({ kind: 'ranking', ticket });
  }, []);
  const selectedPriority = !selected
    ? ''
    : selected.kind === 'ranking'
      ? selected.ticket.priorite
      : selected.ticket.priority;
  const selectedRiskValue = selected?.kind === 'ranking' ? slaGaugeValue(selected.ticket) : null;
  const selectedRiskLabel = !selected
    ? 'N/A'
    : selected.kind === 'ranking'
      ? slaLabel(selected.ticket)
      : 'N/A';
  const selectedScore = selected?.kind === 'ranking' ? scoreOf(selected.ticket) : null;

  return (
    <div className="flex flex-col gap-6">
      <div className="flex flex-col md:flex-row items-start md:items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-white flex items-center gap-2">
            <Award className="w-7 h-7 text-primary" /> Priorisation Multi-Critères
          </h1>
          <p className="text-gray-400 text-sm">TOPSIS classe les tickets éligibles par proximité avec le meilleur profil. Un score élevé indique un rang relatif supérieur, pas une probabilité.</p>
        </div>
      </div>

      {error && <div className="bg-red-500/10 border border-red-500/30 text-red-300 p-4 rounded-xl text-sm flex items-center gap-3"><AlertCircle className="w-5 h-5" />{error}</div>}
      <section id="priorisation-kpis" aria-labelledby="priorisation-kpis-title" className="scroll-mt-24">
        <SectionHeading id="priorisation-kpis-title" title="Synthèse de la priorisation" className="mb-3" />
        <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 md:grid-cols-4">
          {kpis.map(({ Icon, label, value }) => (
            <div key={label} className="glass-panel p-4">
              <div className="flex items-center gap-2 text-gray-400">
                <Icon aria-hidden="true" className="h-4 w-4 shrink-0 text-primary" />
                <p className="text-xs uppercase tracking-wider">{label}</p>
              </div>
              <p className="mt-2 text-2xl font-bold text-white">{value}</p>
            </div>
          ))}
        </div>
      </section>
      {summary && summary.excludedCount > 0 && (
        <p role="status" className="rounded-xl border border-[#7c2d12] bg-[#24130c] p-4 text-sm text-[#f97316]">
          {summary.excludedCount} ticket(s) non éligible(s) sur {summary.totalPopulation} évalué(s).
          {' '}Motifs principaux — prédiction SLA non exploitable : {summary.exclusionReasons.slaUnavailable.toLocaleString()} ·
          {' '}prédiction Satisfaction indisponible : {summary.exclusionReasons.satisfactionUnavailable.toLocaleString()} ·
          {' '}probabilité SLA invalide : {summary.exclusionReasons.invalidSlaProbability.toLocaleString()} ·
          {' '}score de satisfaction invalide : {summary.exclusionReasons.invalidSatisfactionScore.toLocaleString()} ·
          {' '}durée estimée indisponible : {summary.exclusionReasons.estimatedDurationUnavailable.toLocaleString()}.
        </p>
      )}
      <section id="priorisation-ranking" aria-labelledby="priorisation-ranking-title" className="scroll-mt-24 flex flex-col gap-4">
        <SectionHeading id="priorisation-ranking-title" title="Ordre de traitement des tickets" />
      {podium.length > 0 && (
        <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
          {podium.map((ticket, index) => {
            const score = scoreOf(ticket);
            const PodiumIcon = [Siren, Target, Flag][index];
            return (
              <button
                key={ticket.ticketId}
                onClick={() => openDetails(ticket)}
                className="glass-panel priority-podium-card text-left p-5 transition-colors"
              >
                <span className="text-xs font-bold uppercase tracking-wider text-orange-300 flex items-center gap-2">
                  <PodiumIcon aria-hidden="true" className="w-5 h-5" />
                  {['1er prioritaire', '2ème prioritaire', '3ème prioritaire'][index]}
                </span>
                <h3 className="text-lg font-bold text-white line-clamp-1 mt-2">{ticket.titreTicket || 'Ticket sans titre'}</h3>
                <p className="text-xs text-gray-400">#{ticket.ticketId} · {ticket.nomClient || 'Général'}</p>
                <p className="text-xl font-bold font-mono text-white mt-3">{score == null ? 'N/A' : `${(score * 100).toFixed(1)}%`}</p>
              </button>
            );
          })}
        </div>
      )}
      <div className="glass-panel p-4 flex flex-col lg:flex-row gap-3">
        <div className="flex items-center gap-2 flex-1 bg-white/5 border border-transparent rounded-lg px-3 transition focus-within:border-orange-500 focus-within:ring-2 focus-within:ring-orange-500/30">
          <Search className="w-4 h-4 text-gray-400" />
          <input
            value={search}
            onChange={(event) => {
              setSearch(event.target.value);
              setPage(1);
            }}
            placeholder="Rechercher ticket, titre, client, priorité, statut, catégorie ou secteur..."
            className="appearance-none bg-transparent text-white text-sm !outline-none !ring-0 focus:!outline-none focus:!ring-0 focus-visible:!outline-none focus-visible:!ring-0 w-full py-2 placeholder:text-gray-500"
            style={{ outline: 'none', boxShadow: 'none', border: 'none' }}
          />
        </div>

        <div className="flex items-center gap-2">
          <Filter className="w-4 h-4 text-gray-400" />
          <div className="relative">
            <select
              value={priority}
              onChange={(event) => {
                setPriority(event.target.value);
                setPage(1);
              }}
              className="appearance-none bg-[#1c1c1c] border border-white/10 text-gray-200 focus:outline-none focus:border-orange-500 focus:ring-2 focus:ring-orange-500/30 rounded-lg pl-3 pr-9 py-2 text-sm"
            >
              <option value="">Toutes les priorités</option>
              {['Critical', 'High', 'Medium', 'Low'].map((value) => (
                <option key={value} value={value}>{formatPriorityLabel(value)}</option>
              ))}
            </select>
            <ChevronDown aria-hidden="true" className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 w-4 h-4 text-gray-400" />
          </div>

          <div className="relative">
            <select
              value={client}
              onChange={(event) => {
                setClient(event.target.value);
                setPage(1);
              }}
              className="appearance-none bg-[#1c1c1c] border border-white/10 text-gray-200 focus:outline-none focus:border-orange-500 focus:ring-2 focus:ring-orange-500/30 rounded-lg pl-3 pr-9 py-2 text-sm"
            >
              <option value="">Tous les clients</option>
              {clients.map((name) => (
                <option key={name} value={name}>{name}</option>
              ))}
            </select>
            <ChevronDown aria-hidden="true" className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 w-4 h-4 text-gray-400" />
          </div>
        </div>

        <div className="relative">
          <select
            aria-label="Trier par"
            value={sortKey}
            onChange={(event) => {
              const nextSortKey = event.target.value as SortKey;
              setSortKey(nextSortKey);
              setSortDirection(nextSortKey === 'rank' ? 'asc' : 'desc');
              setPage(1);
            }}
            className="appearance-none bg-[#1c1c1c] border border-white/10 text-gray-200 focus:outline-none focus:border-orange-500 focus:ring-2 focus:ring-orange-500/30 rounded-lg pl-3 pr-9 py-2 text-sm"
          >
            <option value="score">Score TOPSIS</option>
            <option value="priority">Criticité</option>
            <option value="duration">Durée estimée</option>
            <option value="rank">Rang global</option>
          </select>
          <ChevronDown aria-hidden="true" className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 w-4 h-4 text-gray-400" />
        </div>
        <label className="text-sm text-gray-400">
          Ordre
          <select
            aria-label="Ordre de tri"
            value={sortDirection}
            onChange={(event) => {
              setSortDirection(event.target.value as SortDirection);
              setPage(1);
            }}
            className="ml-2 appearance-none rounded-lg border border-white/10 bg-[#1c1c1c] px-3 py-2 text-sm text-gray-200 focus:border-orange-500 focus:outline-none focus:ring-2 focus:ring-orange-500/30"
          >
            <option value="desc">Décroissant</option>
            <option value="asc">Croissant</option>
          </select>
        </label>
        <button
          type="button"
          onClick={resetFilters}
          className="rounded-lg border border-white/10 px-3 py-2 text-sm text-gray-300 transition hover:bg-white/10"
        >
          Réinitialiser les filtres
        </button>
      </div>

      <label className="flex items-center gap-2 text-sm text-gray-400">
        Affichage
        <select
          aria-label="Taille de page"
          value={pageSize}
          onChange={(event) => {
            setPageSize(Number(event.target.value));
            setPage(1);
          }}
          className="appearance-none bg-[#1c1c1c] border border-white/10 text-gray-200 focus:outline-none focus:border-orange-500 focus:ring-2 focus:ring-orange-500/30 rounded-lg px-3 py-2 text-sm"
        >
          <option value={10}>Top 10</option>
          <option value={20}>Top 20</option>
          <option value={50}>Top 50</option>
        </select>
      </label>

      <div className="glass-panel p-4 md:p-6">
        {loading && summary == null ? (
          <div className="space-y-3 py-4">
            {[1, 2, 3, 4].map((row) => (
              <div key={row} className="h-12 bg-white/5 rounded animate-pulse" />
            ))}
          </div>
        ) : visibleRankings.length === 0 ? (
          <p className="text-gray-500 text-sm text-center py-8">
            {summary == null
              ? 'Classement indisponible ; consultez le message d’erreur ci-dessus.'
              : summary.eligibleForRanking === 0
              ? 'Aucun ticket éligible pour la priorisation.'
              : rankings.length === 0
                ? 'Aucun résultat retourné pour cette population.'
                : 'Aucun ticket correspondant aux filtres.'}
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm text-gray-300">
              <thead className="text-xs uppercase tracking-wider text-gray-400 border-b border-white/5">
                <tr>
                  <th className="py-3 px-3">Rang</th>
                  <th className="py-3 px-3">Ticket</th>
                  <th className="py-3 px-3">Client</th>
                  <th className="py-3 px-3">Priorité</th>
                  <th className="py-3 px-3">Durée d’intervention estimée</th>
                  <th className="py-3 px-3">Risque SLA futur</th>
                  <th className="py-3 px-3">Satisfaction prédite</th>
                  <th className="py-3 px-3">Score TOPSIS</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {visibleRankings.map((ticket) => {
                  const score = scoreOf(ticket);
                  return (
                    <ClickableTicketTableRow
                      key={ticket.ticketId}
                      label={ticket.reference || `#${ticket.ticketId}`}
                      onActivate={() => openDetails(ticket)}
                    >
                      <td className="py-3 px-3 font-bold text-primary">#{ticket.rank}</td>
                      <td className="py-3 px-3">
                        <button
                          type="button"
                          onClick={() => openDetails(ticket)}
                          aria-label={`Ouvrir les détails du ticket ${ticket.reference || `#${ticket.ticketId}`}`}
                          className="cursor-pointer text-left hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
                        >
                          <span className="font-semibold text-white block">{ticket.titreTicket || 'Ticket sans titre'}</span>
                          <span className="text-xs text-gray-500">ID #{ticket.ticketId}{ticket.slaAlreadyOverdue ? ' · Échéance SLA dépassée' : ''}</span>
                        </button>
                      </td>
                      <td className="py-3 px-3 text-gray-400">{ticket.nomClient || 'Non renseigné'}</td>
                      <td className="py-3 px-3">
                        <span className="px-2 py-1 rounded-full text-xs font-semibold bg-primary/20 text-primary">{formatPriorityLabel(ticket.priorite)}</span>
                      </td>
                      <td className="py-3 px-3 font-mono">{durationLabel(ticket.dureeEstimeeMinutes)}</td>
                      <td className="py-3 px-3">{ticket.slaAlreadyOverdue ? <span className="text-primary">{slaLabel(ticket)}</span> : slaLabel(ticket)}</td>
                      <td className="py-3 px-3">{satisfactionLabel(ticket)}</td>
                      <td className="py-3 px-3 min-w-40">
                        <div className="flex items-center gap-2">
                          <div className="flex-1 bg-white/10 rounded-full h-2">
                            <div
                              className="bg-primary h-full rounded-full"
                              style={{ width: `${score == null ? 0 : Math.min(100, score * 100)}%` }}
                            />
                          </div>
                          <span className="font-mono text-xs text-white">{score == null ? 'N/A' : `${(score * 100).toFixed(1)}%`}</span>
                        </div>
                      </td>
                    </ClickableTicketTableRow>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}

        {!loading && filteredRankings.length > 0 && (
          <div className="flex items-center justify-between mt-4 text-xs text-gray-500">
            <span>
              {filteredRankings.length} résultat(s) après filtre · sur {returnedCount} retourné(s) · page {page}/{pageCount}
            </span>
            <div className="flex gap-2">
              <button aria-label="Page précédente" disabled={page === 1} onClick={() => setPage(page - 1)} className="p-2 rounded bg-white/5 disabled:opacity-30">
                <ChevronLeft className="w-4 h-4" />
              </button>
              <button aria-label="Page suivante" disabled={page === pageCount} onClick={() => setPage(page + 1)} className="p-2 rounded bg-white/5 disabled:opacity-30">
                <ChevronRight className="w-4 h-4" />
              </button>
            </div>
          </div>
        )}
      </div>
      </section>

      {summary && summary.unrankedTickets.length > 0 && (
        <section aria-labelledby="priorisation-unranked-title" className="scroll-mt-24 flex flex-col gap-4">
          <SectionHeading id="priorisation-unranked-title" title="Tickets non classés" />
          <p className="text-sm text-gray-400">
            Ces tickets restent visibles, mais ne reçoivent ni rang ni score TOPSIS car leur durée estimée est indisponible.
          </p>
          <div className="glass-panel overflow-x-auto p-4">
            <table className="w-full min-w-[640px] text-left text-sm text-gray-300">
              <thead className="border-b border-white/5 text-xs uppercase tracking-wider text-gray-400">
                <tr>
                  <th className="px-3 py-3">Ticket</th>
                  <th className="px-3 py-3">Client</th>
                  <th className="px-3 py-3">Priorité</th>
                  <th className="px-3 py-3">Motif</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {summary.unrankedTickets.map((ticket) => (
                  <tr key={ticket.ticketId}>
                    <td className="px-3 py-3">
                      <span className="font-semibold text-white">{ticket.titreTicket || 'Ticket sans titre'}</span>
                      <span className="block text-xs text-gray-500">{ticket.reference || `#${ticket.ticketId}`}</span>
                    </td>
                    <td className="px-3 py-3 text-gray-400">{ticket.nomClient || 'Non renseigné'}</td>
                    <td className="px-3 py-3">{formatPriorityLabel(ticket.priorite)}</td>
                    <td className="px-3 py-3 text-primary">{ticket.reason}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {selected && (
        <TicketDetailsOverlay
          ariaLabel="Détails du ticket priorisé"
          kicker={<SmartTicketsWordmark>· {selected.kind === 'ranking' ? 'Reçu de priorisation' : 'Alerte critique'}</SmartTicketsWordmark>}
          title={selected.kind === 'ranking' ? selected.ticket.titreTicket || 'Ticket sans titre' : selected.ticket.ticketTitle || 'Ticket sans titre'}
          subtitle={selected.kind === 'ranking'
            ? `${selected.ticket.reference || `#${selected.ticket.ticketId}`} · Rang TOPSIS #${selected.ticket.rank}`
            : `${selected.ticket.reference} · Créé le ${formatDateTime(selected.ticket.createdAt)}`}
          badge={<><span className="priority-stamp">PRIORITÉ · {formatPriorityLabel(selectedPriority)}</span><span className="ticket-priority-caption">Priorité métier</span></>}
          onDismiss={() => setSelected(null)}
        >
          <TicketDetailsFacts facts={[
            { label: 'État', value: selected.kind === 'ranking' ? selected.ticket.statut || 'Non renseigné' : selected.ticket.status || 'Non renseigné', Icon: CircleDot },
            { label: 'Priorité métier', value: formatPriorityLabel(selectedPriority), Icon: Siren },
            { label: 'Catégorie', value: selected.kind === 'ranking' ? selected.ticket.categorie || 'Non renseignée' : selected.ticket.category || 'Non renseignée', Icon: Tags },
            { label: 'Agent responsable', value: selected.kind === 'ranking' ? selected.ticket.agentPrincipal || 'Non assigné' : selected.ticket.agent || 'Non assigné', Icon: UserRound },
            { label: 'Client', value: selected.kind === 'ranking' ? selected.ticket.nomClient || 'Non renseigné' : selected.ticket.client || 'Non renseigné', Icon: Building2 },
            { label: 'Secteur', value: selected.kind === 'ranking' ? selected.ticket.secteur || 'Non renseigné' : 'Non disponible', Icon: MapPin },
            { label: 'Créé le', value: selected.kind === 'ranking' ? formatDateTime(selected.ticket.dateCreation) : formatDateTime(selected.ticket.createdAt), Icon: Clock3 },
            { label: 'Temps écoulé depuis la création', value: selected.kind === 'ranking' ? elapsedDurationLabel(selected.ticket.tempsEcouleMinutes) : 'Non disponible', Icon: Clock3 },
            { label: 'Temps d’intervention estimé', value: selected.kind === 'ranking' ? durationLabel(selected.ticket.dureeEstimeeMinutes) : 'Non disponible', Icon: Gauge },
            { label: 'Temps agent enregistré', value: selected.kind === 'ranking' ? elapsedDurationLabel(selected.ticket.tempsAgentPrincipalMinutes) : 'Non disponible', Icon: Clock3 },
            { label: 'Temps SLA restant estimé', value: selected.kind === 'ranking' ? remainingSlaLabel(selected.ticket) : 'Non disponible', Icon: ShieldAlert },
          ]} />
          {selected.kind === 'ranking' && (
            <TicketDetailsMetrics metrics={[
              {
                Icon: Gauge,
                label: 'Score TOPSIS relatif',
                displayValue: selectedScore == null ? 'Non disponible' : `${(selectedScore * 100).toFixed(1)}%`,
                rangeDescription: 'Coefficient de proximité pour comparer les tickets, pas une probabilité.',
                value: selectedScore == null ? null : selectedScore * 100,
              },
              {
                Icon: ShieldAlert,
                label: 'Risque SLA estimé',
                displayValue: selectedRiskLabel,
                rangeDescription: selected.ticket.slaAlreadyOverdue
                  ? 'Échéance passée; retard réel non établi.'
                  : selectedRiskValue == null
                    ? 'Prédiction indisponible.'
                    : 'Probabilité estimée de dépassement futur.',
                value: selectedRiskValue,
              },
              {
                Icon: Smile,
                label: 'Satisfaction prédite',
                displayValue: satisfactionLabel(selected.ticket),
                rangeDescription: 'Note prédite sur 5; la jauge représente la part de l’échelle.',
                value: satisfactionGaugeValue(selected.ticket),
              },
            ]} />
          )}
          <p className="ticket-receipt-note">
            {selected.kind === 'ranking'
              ? 'Les estimations dépendent des prédictions disponibles. Une échéance passée ne confirme pas à elle seule un retard constaté.'
              : 'Cette alerte est fondée sur la priorité métier du ticket. Vérifiez son état et son contexte avant d’agir.'}
          </p>
        </TicketDetailsOverlay>
      )}
    </div>
  );
}
