import { ReactNode, useCallback, useMemo, useState } from 'react';
import { Bar, Doughnut, Line, PolarArea, Scatter } from 'react-chartjs-2';
import {
  ArcElement, BarElement, CategoryScale, Chart as ChartJS, Filler, Legend, LineElement,
  LinearScale, PointElement, RadialLinearScale, Tooltip,
} from 'chart.js';
import { AlertTriangle, Award, Building2, CheckCircle2, CircleDot, Gauge, RefreshCw, ShieldAlert, Smile, Tags, UserRound, Zap } from 'lucide-react';
import { predictionsApi } from '../../api/predictionsApi';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import type {
  ModelTrainingSummaryDTO, PredictiveSatisfactionTicketDTO, SatisfactionLevelLabel,
  PredictiveSlaTicketDTO, RankingResponse, UnrankedTicketResponse,
} from '../../types/predictions';
import { donutSelectionPlugin, sharedDonutOptions } from '../../components/analytics/chartPlugins';
import SectionHeading from '../../components/analytics/SectionHeading';
import { useViewportVisible } from '../../components/analytics/useViewportVisible';
import { chartOrangePalette, sharedAgentVerticalBarOptions, sharedLineOptions, sharedVerticalBarOptions } from '../../components/analytics/chartOptions';
import { DASHBOARD_REFRESH_INTERVALS_MS, useDashboardRefresh } from '../../hooks/useDashboardRefresh';
import { formatPriorityLabel } from '../../utils/ticketLabels';
import { formatDateTimeInTimeZone } from '../../utils/dateFormatting';
import ClickableTicketTableRow from '../../components/tickets/ClickableTicketTableRow';
import TicketDetailsOverlay, { TicketDetailsFacts, TicketDetailsMetrics } from '../../components/tickets/TicketDetailsOverlay';
import { SmartTicketsWordmark } from '../../components/brand/SmartTicketsWordmark';

ChartJS.register(ArcElement, BarElement, CategoryScale, Filler, Legend, LineElement, LinearScale, PointElement, RadialLinearScale, Tooltip, donutSelectionPlugin);

const orange = chartOrangePalette.primary;
const orangeSoft = chartOrangePalette.primary;
const orangeMuted = '#7c2d12';
const riskDistributionColors = [
  chartOrangePalette.primary,
  chartOrangePalette.secondary,
  chartOrangePalette.deep,
  chartOrangePalette.dark,
  '#5f1f0b',
] as const;
const satisfactionDistributionColorByLabel: Record<SatisfactionLevelLabel, string> = {
  Satisfait: chartOrangePalette.primary,
  Neutre: chartOrangePalette.light,
  Insatisfait: chartOrangePalette.deep,
};
const cardClass = 'glass-panel p-5';
const donutOptions = sharedDonutOptions;
const agentRiskOptions = sharedAgentVerticalBarOptions;
const agentSatisfactionOptions = sharedAgentVerticalBarOptions;
const categoryRiskOptions = {
  ...donutOptions,
  scales: {
    r: {
      min: 0,
      max: 100,
      ticks: {
        color: '#e5e7eb',
        stepSize: 20,
        showLabelBackdrop: false,
        callback: (value: string | number) => `${value}%`,
      },
      pointLabels: { color: '#e5e7eb' },
      grid: { color: 'rgba(255,255,255,.16)' },
    },
  },
};
const categorySatisfactionOptions = {
  ...sharedLineOptions,
  scales: { ...sharedLineOptions.scales, y: { ...sharedLineOptions.scales.y, min: 0, max: 5 } },
};
const scatterOptions = {
  ...sharedLineOptions,
  scales: {
    x: { min: 0, max: 5, title: { display: true, text: 'Satisfaction prédite', color: '#9ca3af' }, ticks: { color: '#9ca3af' } },
    y: { min: 0, max: 1, title: { display: true, text: 'Risque SLA', color: '#9ca3af' }, ticks: { color: '#9ca3af' } },
  },
};

function Reveal({ children, className = '' }: { children: ReactNode; className?: string }) {
  const { ref, visible } = useViewportVisible();
  return <div ref={ref} className={`transition duration-700 ease-out motion-reduce:transition-none ${visible ? 'translate-y-0 opacity-100' : 'translate-y-8 opacity-0'} ${className}`}>{children}</div>;
}

function KpiNumber({ value, suffix = '', decimals = 0 }: { value: number | null; suffix?: string; decimals?: number }) {
  return <span>{value == null || !Number.isFinite(value) ? 'N/A' : `${value.toFixed(decimals)}${suffix}`}</span>;
}

function EmptyState({ text = 'Données insuffisantes' }: { text?: string }) {
  return <p className="flex h-40 items-center justify-center text-sm text-gray-500">{text}</p>;
}

function modelQualityLabel(status: ModelTrainingSummaryDTO['qualityStatus']): string {
  switch (status) {
    case 'ready': return 'Qualité validée';
    case 'warning': return 'Qualité à surveiller';
    case 'blocked': return 'Qualité bloquante';
    case 'unknown': return 'Qualité non renseignée';
  }
}

function ChartCard({ id, title, subtitle, children, smallSample = false, controls }: { id: string; title: string; subtitle: string; children: ReactNode; smallSample?: boolean; controls?: ReactNode }) {
  return <Reveal className="h-full"><div id={id} className={`${cardClass} dashboard-chart-card scroll-mt-24`}><div className="flex min-w-0 items-start justify-between gap-3"><div className="min-w-0"><h2 className="break-words font-semibold text-white">{title}</h2><p className="mt-1 text-xs text-gray-400">{subtitle}</p></div><div className="flex shrink-0 items-center gap-3">{controls}{smallSample && <span className="rounded-full border border-[#7c2d12] bg-[#24130c] px-2 py-1 text-[10px] text-primary">Échantillon faible</span>}</div></div><div className="dashboard-chart-plot mt-4 overflow-x-auto">{children}</div></div></Reveal>;
}

function ViewportChart({ children }: { children: ReactNode }) {
  const { ref, visible } = useViewportVisible();
  return <div ref={ref} className="h-full">{visible ? children : <div className="h-full" aria-hidden="true" />}</div>;
}

function SlaTable({ items }: { items: PredictiveSlaTicketDTO[] }) {
  const [selected, setSelected] = useState<PredictiveSlaTicketDTO | null>(null);
  return <>
    <TicketTable title="Top 10 SLA — risques futurs et échéances dépassées" empty="Aucune prédiction future ni échéance SLA dépassée." note="« Échéance dépassée » indique une date calculée passée; cela ne confirme pas un retard réel." headers={['Rang', 'Ticket', 'Client', 'État SLA', 'Probabilité future']} rowLabels={items.map((item) => item.titreTicket || `#${item.ticketId}`)} onRowSelect={(index) => { const ticket = items[index]; if (ticket) setSelected(ticket); }} items={items.map((item) => [
      item.rank,
      <button key={`sla-ticket-${item.ticketId}`} type="button" className="text-left font-semibold text-white hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Ouvrir les détails du ticket : ${item.titreTicket || `#${item.ticketId}`}`} onClick={() => setSelected(item)}>{item.titreTicket || `#${item.ticketId}`}</button>,
      item.nomClient || 'N/A',
      item.slaAlreadyOverdue ? 'Échéance dépassée' : String(item.niveauRisque),
      item.slaAlreadyOverdue || item.risqueSla == null ? 'Non applicable' : `${(item.risqueSla * 100).toFixed(1)}%`,
    ])} />
    {selected && <TicketDetailsOverlay
      ariaLabel="Détails du ticket à risque SLA"
      kicker={<SmartTicketsWordmark>· Analyse du risque SLA</SmartTicketsWordmark>}
      title={selected.titreTicket || `Ticket #${selected.ticketId}`}
      subtitle={`#${selected.ticketId} · Rang SLA #${selected.rank}`}
      badge={<><span className="priority-stamp">{selected.slaAlreadyOverdue ? 'ÉCHÉANCE DÉPASSÉE' : `RISQUE · ${selected.niveauRisque ?? 'N/A'}`}</span><span className="ticket-priority-caption">Évaluation SLA</span></>}
      onDismiss={() => setSelected(null)}
    >
      <TicketDetailsFacts facts={[
        { label: 'Client', value: selected.nomClient || 'Non renseigné', Icon: Building2 },
        { label: 'Catégorie', value: selected.categorie || 'Non renseignée', Icon: Tags },
        { label: 'Échéance SLA', value: selected.slaAlreadyOverdue ? 'Dépassée (retard réel non établi)' : 'Risque futur estimé', Icon: ShieldAlert },
        { label: 'Dépassement observé', value: selected.slaBreachObserved == null ? 'Non renseigné' : selected.slaBreachObserved ? 'Oui' : 'Non', Icon: CircleDot },
      ]} />
      <TicketDetailsMetrics title="Indicateur SLA" metrics={[{
        Icon: ShieldAlert,
        label: 'Probabilité de dépassement futur',
        displayValue: selected.slaAlreadyOverdue || selected.risqueSla == null || !Number.isFinite(selected.risqueSla) || selected.risqueSla < 0 || selected.risqueSla > 1 ? 'N/A' : `${(selected.risqueSla * 100).toFixed(1)}%`,
        rangeDescription: selected.slaAlreadyOverdue ? 'L’échéance est passée; ce statut ne constitue pas une probabilité ni un retard observé.' : 'Estimation du modèle pour un dépassement futur.',
        value: selected.slaAlreadyOverdue || selected.risqueSla == null || !Number.isFinite(selected.risqueSla) || selected.risqueSla < 0 || selected.risqueSla > 1 ? null : selected.risqueSla * 100,
      }]} />
      <p className="ticket-receipt-note">Le niveau de risque et la probabilité sont des estimations prédictives; ils ne remplacent pas un dépassement SLA réellement constaté.</p>
    </TicketDetailsOverlay>}
  </>;
}

function SatisfactionTable({ items }: { items: PredictiveSatisfactionTicketDTO[] }) {
  const [selected, setSelected] = useState<PredictiveSatisfactionTicketDTO | null>(null);
  return <>
    <TicketTable title="Top 10 — scores prédits de satisfaction les plus faibles" empty="Aucune prédiction de satisfaction valide disponible." headers={['Rang', 'Ticket', 'Client', 'Satisfaction prédite', 'Niveau prédit']} rowLabels={items.map((item) => item.titreTicket || `#${item.ticketId}`)} onRowSelect={(index) => { const ticket = items[index]; if (ticket) setSelected(ticket); }} items={items.map((item) => [
      item.rank,
      <button key={`satisfaction-ticket-${item.ticketId}`} type="button" className="text-left font-semibold text-white hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Ouvrir les détails du ticket : ${item.titreTicket || `#${item.ticketId}`}`} onClick={() => setSelected(item)}>{item.titreTicket || `#${item.ticketId}`}</button>,
      item.nomClient || 'N/A',
      `${item.satisfactionPredite.toFixed(1)}/5`,
      String(item.niveauSatisfaction),
    ])} />
    {selected && <TicketDetailsOverlay
      ariaLabel="Détails du ticket à risque d'insatisfaction"
      kicker={<SmartTicketsWordmark>· Satisfaction prédite</SmartTicketsWordmark>}
      title={selected.titreTicket || `Ticket #${selected.ticketId}`}
      subtitle={`#${selected.ticketId} · Rang de risque #${selected.rank}`}
      badge={<><span className="priority-stamp">SATISFACTION · {selected.niveauSatisfaction}</span><span className="ticket-priority-caption">Estimation du modèle</span></>}
      onDismiss={() => setSelected(null)}
    >
      <TicketDetailsFacts facts={[
        { label: 'Client', value: selected.nomClient || 'Non renseigné', Icon: Building2 },
        { label: 'Catégorie', value: selected.categorie || 'Non renseignée', Icon: Tags },
      ]} />
      <TicketDetailsMetrics title="Indicateur de satisfaction" metrics={[{
        Icon: Smile,
        label: 'Satisfaction prédite',
        displayValue: Number.isFinite(selected.satisfactionPredite) && selected.satisfactionPredite >= 0 && selected.satisfactionPredite <= 5 ? `${selected.satisfactionPredite.toFixed(1)} / 5` : 'N/A',
        rangeDescription: 'Score prédit sur une échelle de 1 à 5; la jauge montre la part de l’échelle.',
        value: Number.isFinite(selected.satisfactionPredite) && selected.satisfactionPredite >= 0 && selected.satisfactionPredite <= 5 ? selected.satisfactionPredite / 5 * 100 : null,
      }]} />
      <p className="ticket-receipt-note">Ce score est une prédiction et ne doit pas être interprété comme une note de satisfaction effectivement enregistrée.</p>
    </TicketDetailsOverlay>}
  </>;
}

function TopsisTable({ items, unrankedItems }: { items: RankingResponse[]; unrankedItems: UnrankedTicketResponse[] }) {
  const [selected, setSelected] = useState<RankingResponse | null>(null);
  return <>
    <TicketTable
    title="Top 10 Priorisation TOPSIS"
    empty="Aucun ticket éligible au classement TOPSIS."
    headers={['Rang', 'Ticket', 'Client', 'Priorité', 'Score TOPSIS']}
    rowLabels={items.map((item) => item.titreTicket || `#${item.ticketId}`)}
    onRowSelect={(index) => { const ticket = items[index]; if (ticket) setSelected(ticket); }}
    items={items.map((item) => [
      item.rank,
      <button key={`topsis-ticket-${item.ticketId}`} type="button" className="text-left font-semibold text-white hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Ouvrir les détails du ticket : ${item.titreTicket || `#${item.ticketId}`}`} onClick={() => setSelected(item)}>{item.titreTicket || `#${item.ticketId}`}</button>,
      item.nomClient || 'N/A',
      formatPriorityLabel(item.priorite),
      Number.isFinite(item.closenessCoefficient) && item.closenessCoefficient >= 0 && item.closenessCoefficient <= 1 ? `${(item.closenessCoefficient * 100).toFixed(1)}%` : 'N/A',
    ])}
    />
    {unrankedItems.length > 0 && <TicketTable
      title="Tickets non classés — durée estimée indisponible"
      empty="Aucun ticket non classé pour ce motif."
      headers={['Ticket', 'Client', 'Priorité', 'Motif']}
      rowLabels={unrankedItems.map((item) => item.titreTicket || `#${item.ticketId}`)}
      onRowSelect={() => undefined}
      note="Ces tickets restent visibles, sans rang ni score TOPSIS."
      items={unrankedItems.map((item) => [
        `${item.reference || `#${item.ticketId}`} · ${item.titreTicket || 'Ticket sans titre'}`,
        item.nomClient || 'N/A',
        formatPriorityLabel(item.priorite),
        item.reason,
      ])}
    />}
    {selected && <TicketDetailsOverlay
      ariaLabel="Détails du ticket priorisé"
      kicker={<SmartTicketsWordmark>· Reçu de priorisation</SmartTicketsWordmark>}
      title={selected.titreTicket || 'Ticket sans titre'}
      subtitle={`${selected.reference || `#${selected.ticketId}`} · Rang TOPSIS #${selected.rank}`}
      badge={<><span className="priority-stamp">PRIORITÉ · {formatPriorityLabel(selected.priorite)}</span><span className="ticket-priority-caption">Priorité métier</span></>}
      onDismiss={() => setSelected(null)}
    >
      <TicketDetailsFacts facts={[
        { label: 'État', value: selected.statut || 'Non renseigné', Icon: CircleDot },
        { label: 'Priorité métier', value: formatPriorityLabel(selected.priorite), Icon: Award },
        { label: 'Catégorie', value: selected.categorie || 'Non renseignée', Icon: Tags },
        { label: 'Agent responsable', value: selected.agentPrincipal || 'Non assigné', Icon: UserRound },
        { label: 'Client', value: selected.nomClient || 'Non renseigné', Icon: Building2 },
      ]} />
      <TicketDetailsMetrics metrics={[
        { Icon: Gauge, label: 'Score TOPSIS relatif', displayValue: Number.isFinite(selected.closenessCoefficient) && selected.closenessCoefficient >= 0 && selected.closenessCoefficient <= 1 ? `${(selected.closenessCoefficient * 100).toFixed(1)}%` : 'N/A', rangeDescription: 'Coefficient de proximité pour comparer les tickets, pas une probabilité.', value: Number.isFinite(selected.closenessCoefficient) && selected.closenessCoefficient >= 0 && selected.closenessCoefficient <= 1 ? selected.closenessCoefficient * 100 : null },
        { Icon: ShieldAlert, label: 'Risque SLA estimé', displayValue: selected.slaAlreadyOverdue ? 'Échéance dépassée' : Number.isFinite(selected.risqueSla) && selected.risqueSla >= 0 && selected.risqueSla <= 1 ? `${(selected.risqueSla * 100).toFixed(1)}%` : 'N/A', rangeDescription: selected.slaAlreadyOverdue ? 'Échéance passée; retard réel non établi.' : 'Probabilité estimée de dépassement futur.', value: selected.slaAlreadyOverdue || !Number.isFinite(selected.risqueSla) || selected.risqueSla < 0 || selected.risqueSla > 1 ? null : selected.risqueSla * 100 },
        { Icon: Smile, label: 'Satisfaction prédite', displayValue: Number.isFinite(selected.satisfaction) && selected.satisfaction >= 1 && selected.satisfaction <= 5 ? `${selected.satisfaction.toFixed(1)} / 5` : 'N/A', rangeDescription: 'Note prédite sur 5; distincte d’une note réellement enregistrée.', value: Number.isFinite(selected.satisfaction) && selected.satisfaction >= 1 && selected.satisfaction <= 5 ? selected.satisfaction / 5 * 100 : null },
      ]} />
    </TicketDetailsOverlay>}
  </>;
}

function TicketTable({ title, empty, headers, items, rowLabels, onRowSelect, note }: { title: string; empty: string; headers: string[]; items: Array<Array<ReactNode>>; rowLabels: string[]; onRowSelect: (index: number) => void; note?: string }) {
  return <Reveal><section className={cardClass}><h2 className="font-semibold text-white">{title}</h2>{items.length ? <div className="mt-4 overflow-x-auto"><table className="w-full min-w-[560px] text-left text-sm text-gray-300"><thead className="border-b border-white/5 text-xs uppercase text-gray-400"><tr>{headers.map((header) => <th className="px-3 py-2" key={header}>{header}</th>)}</tr></thead><tbody className="divide-y divide-white/5">{items.map((row, index) => <ClickableTicketTableRow key={`${title}-${index}`} label={rowLabels[index] ?? 'sans titre'} onActivate={() => onRowSelect(index)}>{row.map((cell, cellIndex) => <td className={`px-3 py-2 ${cellIndex === 0 ? 'text-primary' : ''}`} key={`${index}-${cellIndex}`}>{cell}</td>)}</ClickableTicketTableRow>)}</tbody></table></div> : <EmptyState text={empty} />}{note && <p className="mt-3 text-xs text-gray-400">{note}</p>}</section></Reveal>;
}

export default function DashboardPredictif() {
  const [agentTopN, setAgentTopN] = useState(5);
  const loadDashboard = useCallback(
    (signal: AbortSignal) => predictionsApi.getDashboard(signal),
    [],
  );
  const {
    data: dashboard,
    error,
    isRefreshing,
    refresh,
  } = useDashboardRefresh(loadDashboard, {
    refreshIntervalMs: DASHBOARD_REFRESH_INTERVALS_MS.predictive,
    getErrorMessage: (err) => apiErrorMessage(err, 'Erreur lors du chargement du tableau de bord prédictif.'),
  });

  const chartData = useMemo(() => {
    if (!dashboard) return null;

    return {
      riskData: { labels: dashboard.slaDistribution.map((item) => item.label), datasets: [{ data: dashboard.slaDistribution.map((item) => item.count), backgroundColor: dashboard.slaDistribution.map((_, index) => riskDistributionColors[index % riskDistributionColors.length]), borderColor: '#141414', borderWidth: 2, hoverOffset: 12 }] },
      satisfactionData: { labels: dashboard.satisfactionDistribution.map((item) => item.label), datasets: [{ data: dashboard.satisfactionDistribution.map((item) => item.count), backgroundColor: dashboard.satisfactionDistribution.map((item) => satisfactionDistributionColorByLabel[item.label]), borderColor: '#141414', borderWidth: 2, hoverOffset: 12 }] },
      agentRiskData: (() => {
        const items = [...dashboard.agentRiskAggregations]
          .sort((left, right) => (right.slaExposureRate ?? 0) - (left.slaExposureRate ?? 0) || left.agentName.localeCompare(right.agentName))
          .slice(0, agentTopN);
        return { labels: items.map((item) => item.agentName), datasets: [{ label: 'Tickets avec signal SLA (%)', data: items.map((item) => item.slaExposureRate), backgroundColor: orangeSoft, hoverBackgroundColor: chartOrangePalette.primary }] };
      })(),
      agentSatisfactionData: (() => {
        const items = [...dashboard.agentSatisfactionAggregations]
          .sort((left, right) => right.unfavorableRate - left.unfavorableRate || left.agentName.localeCompare(right.agentName))
          .slice(0, agentTopN);
        return { labels: items.map((item) => item.agentName), datasets: [{ label: 'Taux d’insatisfaction prédit (%)', data: items.map((item) => item.unfavorableRate), backgroundColor: orangeSoft, hoverBackgroundColor: chartOrangePalette.primary, borderColor: orange, borderRadius: 6 }] };
      })(),
      categoryRiskData: { labels: dashboard.categoryRiskAggregations.map((item) => item.categoryName), datasets: [{ label: 'Tickets avec signal SLA (%)', data: dashboard.categoryRiskAggregations.map((item) => item.slaExposureRate), backgroundColor: orangeSoft, hoverBackgroundColor: chartOrangePalette.primary, borderRadius: 6 }] },
      categorySatisfactionData: { labels: dashboard.categorySatisfactionAggregations.map((item) => item.categoryName), datasets: [{ label: 'Satisfaction moyenne prédite', data: dashboard.categorySatisfactionAggregations.map((item) => item.averagePredictedSatisfaction), borderColor: orange, backgroundColor: orangeMuted, fill: true, tension: .35 }] },
      scatterData: { datasets: [{ label: 'Tickets', data: dashboard.scatter.points.map((point) => ({ x: point.predictedSatisfaction, y: point.slaRiskScore })), backgroundColor: dashboard.scatter.points.map((point) => point.isDoubleRisk ? chartOrangePalette.dark : orange), pointRadius: 6 }] },
      combinationsData: { labels: dashboard.riskCombinations.map((item) => item.label), datasets: [{ label: 'Tickets', data: dashboard.riskCombinations.map((item) => item.count), backgroundColor: orangeSoft, hoverBackgroundColor: chartOrangePalette.primary, borderColor: orange, borderWidth: 1 }] },
    };
  }, [agentTopN, dashboard]);

  if (!dashboard && isRefreshing) return <div className="flex min-h-[400px] flex-col items-center justify-center gap-4"><RefreshCw className="h-10 w-10 animate-spin text-primary" /><p className="text-gray-400">Chargement des données prédictives...</p></div>;
  if (!dashboard) return <div className="flex flex-col gap-4"><div role="alert" className="rounded-2xl border border-red-500/30 bg-red-500/10 p-5 text-red-200">{error ?? 'Aucune donnée disponible.'}</div><button onClick={refresh} className="w-fit rounded-xl bg-primary px-4 py-2 text-sm text-white">Réessayer</button></div>;
  if (!chartData) return null;

  const { population, kpis } = dashboard;
  const {
    riskData,
    satisfactionData,
    agentRiskData,
    agentSatisfactionData,
    categoryRiskData,
    categorySatisfactionData,
    scatterData,
    combinationsData,
  } = chartData;
  const slaDistributionTotal = dashboard.slaDistribution.reduce((total, item) => total + item.count, 0);
  const satisfactionDistributionTotal = dashboard.satisfactionDistribution.reduce((total, item) => total + item.count, 0);
  const metrics = dashboard.modelMetrics;
  const modelEntries = Object.entries(metrics.models ?? {}) as [string, ModelTrainingSummaryDTO][];
  const successfulSlaPredictions = population.slaPredictionsSucceeded;
  const highRiskShare = successfulSlaPredictions > 0
    ? `${((kpis.highOrCriticalSlaRisk / successfulSlaPredictions) * 100).toLocaleString('fr-FR', { maximumFractionDigits: 1 })}% des ${successfulSlaPredictions.toLocaleString('fr-FR')} prédictions futures réussies`
    : 'Aucune prédiction future réussie';
  const kpiCards: Array<{
    label: string;
    value: number | null;
    suffix: string;
    decimals: number;
    Icon: typeof CheckCircle2;
    detail?: string;
  }> = [
    { label: 'Tickets ouverts évalués', value: kpis.ticketsAnalyzed, suffix: '', decimals: 0, Icon: CheckCircle2 },
    { label: 'Risque élevé/critique', value: kpis.highOrCriticalSlaRisk, suffix: '', decimals: 0, Icon: AlertTriangle, detail: highRiskShare },
    { label: 'Risque critique', value: kpis.criticalSlaRisk, suffix: '', decimals: 0, Icon: AlertTriangle, detail: 'Inclus dans les risques élevés/critique' },
    { label: 'Échéances SLA dépassées', value: kpis.alreadyOverdueSlaTickets, suffix: '', decimals: 0, Icon: AlertTriangle },
    { label: 'Satisfaction moyenne prédite', value: kpis.averagePredictedSatisfaction, suffix: '/5', decimals: 1, Icon: Award },
    { label: 'Insatisfaction prédite', value: kpis.predictedUnfavorableSatisfaction, suffix: '', decimals: 0, Icon: AlertTriangle },
  ];
  return <div className="flex flex-col gap-6">
    <Reveal><header className="flex flex-col items-start justify-between gap-4 md:flex-row md:items-center"><div><h1 className="flex items-center gap-2 text-2xl font-bold text-white"><Zap className="h-7 w-7 text-primary" />Tableau de bord décisionnel</h1><p className="text-sm text-gray-400">Repérez les risques SLA futurs, les échéances dépassées et les risques d’insatisfaction.</p></div></header></Reveal>
    {error && <div role="alert" className="rounded-xl border border-red-500/30 bg-red-500/10 p-4 text-sm text-red-200">{error}; les données précédentes sont conservées.</div>}
    {population.slaPredictionsOutOfDomain > 0 && <Reveal><div role="status" className="rounded-xl border border-[#7c2d12] bg-[#24130c] p-4 text-sm text-[#f97316]"><strong>Hors domaine du modèle.</strong> {population.slaPredictionsOutOfDomain} ticket(s) ouvert(s) ont un SLA hors du domaine SlaRisk validé (4 à 70 h); aucune probabilité SLA ni aucun classement TOPSIS combiné n’est fourni pour eux.</div></Reveal>}
    <div
      data-testid="predictive-population-contract"
      data-open={population.totalOpenTickets}
      data-sla-predictions={population.slaPredictionsSucceeded}
      data-overdue={kpis.alreadyOverdueSlaTickets}
      data-sla-out-of-domain={population.slaPredictionsOutOfDomain}
      data-satisfaction-predictions={population.satisfactionPredictionsSucceeded}
      data-sla-chart-total={slaDistributionTotal}
      data-sla-chart-label-count={riskData.labels.length}
      data-sla-chart-value-count={riskData.datasets[0].data.length}
      data-sla-chart-values={riskData.datasets[0].data.join(',')}
      data-satisfaction-chart-total={satisfactionDistributionTotal}
      data-satisfaction-chart-label-count={satisfactionData.labels.length}
      data-satisfaction-chart-value-count={satisfactionData.datasets[0].data.length}
      data-satisfaction-chart-values={satisfactionData.datasets[0].data.join(',')}
      data-satisfaction-chart-colors={satisfactionData.datasets[0].backgroundColor.join(',')}
      data-sla-coverage={population.slaCoverage}
      data-satisfaction-coverage={population.satisfactionCoverage}
      data-combined-coverage={population.combinedCoverage}
      className="hidden"
      aria-hidden="true"
    />
    <section id="predictive-kpis" aria-labelledby="predictive-kpis-title" className="scroll-mt-24">
      <SectionHeading id="predictive-kpis-title" title="Synthèse des indicateurs" className="mb-3" />
      <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 sm:gap-4 lg:grid-cols-3 xl:grid-cols-6">{kpiCards.map(({ label, value, suffix, decimals, Icon, detail }) => <Reveal className="h-full min-w-0" key={label}><div className={`${cardClass} flex h-full min-h-[112px] flex-col justify-between p-3 sm:min-h-[130px] sm:p-5`}><span className="break-words text-xs font-semibold uppercase tracking-wider text-gray-400">{label}</span><div className="mt-2 flex min-w-0 items-center justify-between gap-2"><strong className="!text-2xl !text-white"><KpiNumber value={value} suffix={suffix} decimals={decimals} /></strong><Icon className="h-5 w-5 shrink-0 text-primary" /></div>{detail && <p className="mt-2 text-[10px] leading-4 text-gray-400">{detail}</p>}</div></Reveal>)}</div>
    </section>
    <section id="predictive-analysis" aria-labelledby="predictive-analysis-title" className="scroll-mt-24">
      <SectionHeading id="predictive-analysis-title" title="Analyses prédictives" className="mb-3" />
      <div className="flex flex-col gap-6">
      <section id="predictive-sla-group" aria-labelledby="predictive-sla-title">
        <SectionHeading id="predictive-sla-title" title="Risque SLA futur" level="h3" className="mb-3" />
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
      <ChartCard id="predictive-sla-distribution" title="Distribution du risque futur SLA" subtitle="Quel niveau de risque SLA est le plus fréquent ?">{slaDistributionTotal > 0 ? <ViewportChart><div className="h-full w-full" data-testid="dashboard-sla-chart-data" data-total={slaDistributionTotal} data-source-count={population.slaPredictionsSucceeded} data-label-count={riskData.labels.length} data-value-count={riskData.datasets[0].data.length} data-labels={riskData.labels.join('|')} data-values={riskData.datasets[0].data.join(',')}><Doughnut data={riskData} options={donutOptions} updateMode="none" /></div></ViewportChart> : <EmptyState text="Aucune prédiction SLA future disponible." />}</ChartCard>
      <ChartCard id="predictive-sla-category" title="Signal SLA par catégorie (%)" subtitle="Part du groupe avec un risque futur élevé/critique ou une échéance dépassée; une échéance passée ne confirme pas un retard réel." smallSample={dashboard.categoryRiskAggregations.some((item) => item.isSmallSample)}>{dashboard.categoryRiskAggregations.length ? <ViewportChart><PolarArea data={categoryRiskData} options={categoryRiskOptions} updateMode="none" /></ViewportChart> : <EmptyState />}</ChartCard>
      <div className="xl:col-span-2"><ChartCard id="predictive-sla-agent" title="Signal SLA par agent (%)" subtitle="Part du groupe avec un risque futur élevé/critique ou une échéance dépassée; une échéance passée ne confirme pas un retard réel." controls={<label className="text-xs text-gray-400">Top N <input aria-label="Top N risque SLA par agent" type="number" min="1" max="100" value={agentTopN} onChange={(event) => setAgentTopN(Math.min(100, Math.max(1, Number(event.target.value) || 1)))} className="ml-1 w-16 rounded-lg border border-white/10 bg-[#101010] px-2 py-1 text-sm text-white focus:border-orange-500 focus:outline-none" /></label>}>{agentRiskData.labels.length ? <div data-testid="predictive-agent-risk-chart" data-labels={agentRiskData.labels.join('|')} style={{ minWidth: `${Math.max(300, agentRiskData.labels.length * 52)}px`, height: '100%' }}><ViewportChart><Bar data={agentRiskData} options={agentRiskOptions} updateMode="none" /></ViewportChart></div> : <EmptyState />}</ChartCard></div>
        </div>
      </section>
      <section id="predictive-satisfaction-group" aria-labelledby="predictive-satisfaction-title">
        <SectionHeading id="predictive-satisfaction-title" title="Satisfaction prévisionnelle" level="h3" className="mb-3" />
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
          <ChartCard id="predictive-satisfaction-distribution" title="Distribution des niveaux de satisfaction prédits" subtitle="Quel niveau est le plus souvent prédit ?">{satisfactionDistributionTotal > 0 ? <ViewportChart><div className="h-full w-full" data-testid="dashboard-satisfaction-chart-data" data-total={satisfactionDistributionTotal} data-source-count={population.satisfactionPredictionsSucceeded} data-label-count={satisfactionData.labels.length} data-value-count={satisfactionData.datasets[0].data.length} data-labels={satisfactionData.labels.join('|')} data-values={satisfactionData.datasets[0].data.join(',')}><Doughnut data={satisfactionData} options={donutOptions} updateMode="none" /></div></ViewportChart> : <EmptyState text="Aucune prédiction de satisfaction disponible." />}</ChartCard>
          <ChartCard id="predictive-satisfaction-category" title="Satisfaction moyenne prédite par catégorie" subtitle="Moyenne des scores ML prédits, non des notes enregistrées." smallSample={dashboard.categorySatisfactionAggregations.some((item) => item.isSmallSample)}>{dashboard.categorySatisfactionAggregations.length ? <ViewportChart><Line data={categorySatisfactionData} options={categorySatisfactionOptions} updateMode="none" /></ViewportChart> : <EmptyState />}</ChartCard>
          <div className="xl:col-span-2"><ChartCard id="predictive-satisfaction-agent" title="Taux d'insatisfaction prédit par agent" subtitle="Part des prédictions de score inférieur à 2,5 parmi les tickets évalués par agent." controls={<label className="text-xs text-gray-400">Top N <input aria-label="Top N satisfaction prédite par agent" type="number" min="1" max="100" value={agentTopN} onChange={(event) => setAgentTopN(Math.min(100, Math.max(1, Number(event.target.value) || 1)))} className="ml-1 w-16 rounded-lg border border-white/10 bg-[#101010] px-2 py-1 text-sm text-white focus:border-orange-500 focus:outline-none" /></label>}>{agentSatisfactionData.labels.length ? <div data-testid="predictive-agent-satisfaction-chart" data-labels={agentSatisfactionData.labels.join('|')} style={{ minWidth: `${Math.max(300, agentSatisfactionData.labels.length * 52)}px`, height: '100%' }}><ViewportChart><Bar data={agentSatisfactionData} options={agentSatisfactionOptions} updateMode="none" /></ViewportChart></div> : <EmptyState />}</ChartCard></div>
        </div>
      </section>
      <section id="predictive-cross-risk-group" aria-labelledby="predictive-cross-risk-title">
        <SectionHeading id="predictive-cross-risk-title" title="Interactions entre risques" level="h3" className="mb-3" />
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
      <ChartCard id="predictive-satisfaction-sla" title="Satisfaction prédite × risque SLA" subtitle="Le score ML de satisfaction et le risque SLA sont deux dimensions affichées séparément; ce graphique ne représente pas des notes réelles.">{dashboard.scatter.points.length ? <><ViewportChart><Scatter data={scatterData} options={scatterOptions} updateMode="none" /></ViewportChart>{dashboard.scatter.returnedCount < dashboard.scatter.totalAvailable && <p className="mt-1 text-xs text-primary">Dataset tronqué : {dashboard.scatter.returnedCount} / {dashboard.scatter.totalAvailable} points affichés.</p>}</> : <EmptyState text="Aucun score de risque futur. Les tickets à échéance passée ne sont pas des probabilités ML." />}</ChartCard>
      <ChartCard id="predictive-risk-combinations" title="Combinaisons de risques" subtitle="Comptages combinant le risque SLA et les scores de satisfaction prédits, sans notes réelles.">{dashboard.riskCombinations.length ? <ViewportChart><Bar data={combinationsData} options={sharedVerticalBarOptions} updateMode="none" /></ViewportChart> : <EmptyState />}</ChartCard>
      </div>
      </section>
      </div>
    </section>
    <section id="predictive-tickets" aria-labelledby="predictive-tickets-title" className="scroll-mt-24 flex flex-col gap-6">
      <SectionHeading id="predictive-tickets-title" title="Tickets à examiner" />
      <SlaTable items={dashboard.topSlaTickets} />
      <SatisfactionTable items={dashboard.topSatisfactionTickets} />
      <TopsisTable items={dashboard.topPrioritaires} unrankedItems={dashboard.topPrioritairesNonClasses ?? []} />
    </section>
    <Reveal>
      <section id="predictive-models" aria-labelledby="predictive-models-title" className={`${cardClass} scroll-mt-24`}>
        <SectionHeading id="predictive-models-title" title="Fiabilité des modèles" className="mb-4" />
        <p className="mt-1 text-xs text-gray-400">Ces indicateurs décrivent les modèles chargés; cette page ne lance aucun entraînement.</p>
        <div className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-2">
          {modelEntries.map(([name, model]) => (
            <div className="rounded-xl border border-white/5 bg-white/5 p-4" key={name}>
              <div className="flex items-center justify-between">
                <span className="font-medium text-white">{name}</span>
                {model.isLoaded ? <CheckCircle2 className="h-4 w-4 text-primary" /> : <AlertTriangle className="h-4 w-4 text-primary" />}
              </div>
              <p className="mt-1 text-xs text-gray-300">{model.isLoaded ? 'Modèle chargé' : 'Modèle non chargé'} · {modelQualityLabel(model.qualityStatus)}</p>
              <p className="mt-1 text-xs text-gray-400">{model.isStale ? 'Version obsolète' : 'Version à jour'}</p>
            </div>
          ))}
        </div>
      </section>
    </Reveal>
    <p className="text-right text-xs text-gray-400">Généré le {formatDateTimeInTimeZone(dashboard.generatedAt)}</p>
  </div>;
}
