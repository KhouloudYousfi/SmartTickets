import { ReactNode, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertCircle, BarChart3, Building2, CheckCircle2, ChevronLeft, ChevronRight, CircleDot, Clock3, Gauge, RefreshCw, ShieldAlert, Tags, UserRound } from 'lucide-react';
import { Bar, Doughnut } from 'react-chartjs-2';
import {
  ArcElement,
  BarElement,
  CategoryScale,
  Chart as ChartJS,
  Legend,
  LinearScale,
  LineElement,
  PointElement,
  Tooltip,
  type ChartOptions,
} from 'chart.js';
import { predictionsApi } from '../../api/predictionsApi';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import type {
  SlaRiskTicketQuery,
  SlaRiskTicketItem,
  SlaRiskTrendPoint,
} from '../../types/slaPrediction';
import InteractivePriorityHeatmap from '../../components/analytics/InteractivePriorityHeatmap';
import SectionHeading from '../../components/analytics/SectionHeading';
import TimelineChart from '../../components/analytics/TimelineChart';
import { donutSelectionPlugin, sharedDonutOptions } from '../../components/analytics/chartPlugins';
import { chartOrangePalette, sharedAgentVerticalBarOptions, sharedHorizontalBarOptions, sharedVerticalBarOptions } from '../../components/analytics/chartOptions';
import {
  buildMonthTimeline,
  createMonthlyChartOptions,
  formatMonthKey,
  getValidForecastPoints,
  isMonthKey,
  monthlyForecastBackgroundColor,
  monthlyForecastColor,
  monthlyObservedBackgroundColor,
  monthlyObservedColor,
} from '../../components/analytics/monthlyForecastChart';
import { useViewportVisible } from '../../components/analytics/useViewportVisible';
import { DASHBOARD_REFRESH_INTERVALS_MS, useDashboardRefresh } from '../../hooks/useDashboardRefresh';
import { formatPriorityLabel } from '../../utils/ticketLabels';
import { formatDateInTimeZone, formatDateTimeInTimeZone } from '../../utils/dateFormatting';
import AnimatedGauge from '../../components/analytics/AnimatedGauge';
import ClickableTicketTableRow from '../../components/tickets/ClickableTicketTableRow';
import {
  buildSlaDashboardDataContract,
  buildSlaDistributionData,
  buildSlaProbabilityData,
} from './slaDashboardContract';
import TicketDetailsOverlay, { TicketDetailsFacts, TicketDetailsMetrics } from '../../components/tickets/TicketDetailsOverlay';
import { SmartTicketsWordmark } from '../../components/brand/SmartTicketsWordmark';

ChartJS.register(ArcElement, BarElement, CategoryScale, LinearScale, LineElement, PointElement, Tooltip, Legend, donutSelectionPlugin);

const PAGE_SIZE = 20;
const riskLevels = ['Low', 'Moderate', 'High', 'Critical'];
const priorities = ['Low', 'Medium', 'High', 'Critical'];
const orange = chartOrangePalette.primary;
const orangeSoft = chartOrangePalette.secondaryFill;
const donutOrangeColors = [
  chartOrangePalette.primary,
  chartOrangePalette.secondary,
  chartOrangePalette.light,
  chartOrangePalette.deep,
  chartOrangePalette.dark,
];
const filterControlClass = 'mt-1 h-9 w-full rounded-lg border border-white/10 bg-[#101010] px-3 text-sm text-white transition-colors focus:border-orange-500 focus:outline-none focus:ring-2 focus:ring-orange-500/30';
const finite = (value: number | null | undefined, fallback = 0) =>
  value !== null && value !== undefined && Number.isFinite(value) ? value : fallback;
const percent = (value: number | null | undefined, digits = 0) =>
  value === null || value === undefined || !Number.isFinite(value) ? 'N/A' : `${value.toFixed(digits)}%`;
const probabilityPercent = (value: number | null | undefined) => value === null || value === undefined || !Number.isFinite(value) ? 'N/A' : percent(value * 100);
const averageRiskProbabilityPercent = (value: number) => `${(value * 100).toFixed(0)}%`;
const labelRisk = (value: string) => ({ Low: 'Faible', Moderate: 'Modéré', High: 'Élevé', Critical: 'Critique' }[value] ?? value);
const labelTrend = (value: string) => ({ Up: 'Hausse', Down: 'Baisse', Stable: 'Stable', InsufficientData: 'Données insuffisantes' }[value] ?? 'N/A');
const agentRiskChartOptions = sharedAgentVerticalBarOptions;

function Reveal({ children, className = '' }: { children: ReactNode; className?: string }) {
  const { ref, visible } = useViewportVisible();
  return <div ref={ref} className={`${className} transition duration-700 ease-out motion-reduce:transition-none ${visible ? 'translate-y-0 opacity-100' : 'translate-y-8 opacity-0'}`}>{children}</div>;
}

function ChartCard({ id, title, question, children, delay = 0, deferContent = true, controls, gridClassName = '' }: { id: string; title: string; question: string; children: React.ReactNode; delay?: number; deferContent?: boolean; controls?: ReactNode; gridClassName?: string }) {
  const { ref, visible } = useViewportVisible();
  const [contentReady, setContentReady] = useState(false);
  useEffect(() => {
    if (!visible) return undefined;
    const frame = requestAnimationFrame(() => setContentReady(true));
    return () => cancelAnimationFrame(frame);
  }, [visible]);
  return <div ref={ref} className={`h-full transition duration-700 ease-out motion-reduce:transition-none ${visible ? 'translate-y-0 opacity-100' : 'translate-y-8 opacity-0'} ${gridClassName}`}>
    <section id={id} className="glass-panel dashboard-chart-card scroll-mt-24 p-5" style={{ transitionDelay: `${delay}ms` }}>
      <div className="flex items-start justify-between gap-3"><div className="min-w-0"><h2 className="text-sm font-bold text-white">{title}</h2><p className="mt-1 text-xs text-gray-400">{question}</p></div>{controls}</div>
      <div className="dashboard-chart-plot mt-3 overflow-x-auto">{!deferContent || contentReady ? children : null}</div>
    </section>
  </div>;
}

function AnimatedKpiValue({
  value,
  formatter,
  animationIdentity,
}: {
  value: number | null;
  formatter: (value: number) => string;
  animationIdentity?: string | number | null;
}) {
  const [displayValue, setDisplayValue] = useState(0);
  const valueRef = useRef(value);
  valueRef.current = value;
  const animationIdentityValue = animationIdentity ?? (
    value == null || !Number.isFinite(value)
      ? 'N/A'
      : formatter(value)
  );
  useEffect(() => {
    const targetValue = valueRef.current;
    if (targetValue == null || !Number.isFinite(targetValue)) {
      setDisplayValue(0);
      return undefined;
    }
    const startedAt = performance.now();
    let frame = 0;
    const animate = (now: number) => {
      const progress = Math.max(0, Math.min((now - startedAt) / 850, 1));
      setDisplayValue(targetValue * (1 - Math.pow(1 - progress, 3)));
      if (progress < 1) frame = requestAnimationFrame(animate);
    };
    frame = requestAnimationFrame(animate);
    return () => cancelAnimationFrame(frame);
  }, [animationIdentityValue]);
  return value == null || !Number.isFinite(value) ? 'N/A' : formatter(displayValue);
}

function Kpi({ label, value, detail, Icon }: { label: string; value: ReactNode; detail?: string; Icon: typeof BarChart3 }) {
  return <div className="glass-panel p-4 flex min-h-[132px] flex-col items-center justify-center text-center">
    <div className="flex items-center justify-center gap-2 text-gray-400"><Icon className="w-5 h-5 shrink-0 text-primary" /><span className="text-[11px] uppercase tracking-wider">{label}</span></div>
    <p className="text-2xl font-bold text-white mt-2">{value}</p>
    {detail && <p className="text-xs text-gray-500 mt-1">{detail}</p>}
  </div>;
}

export default function PredictionSLA() {
  const [query, setQuery] = useState<SlaRiskTicketQuery>({ page: 1, overduePage: 1, pageSize: PAGE_SIZE, sortBy: 'probability', sortDirection: 'desc' });
  const [searchInput, setSearchInput] = useState('');
  const [agentTopN, setAgentTopN] = useState(5);
  const [selectedTicket, setSelectedTicket] = useState<SlaRiskTicketItem | null>(null);

  const loadDashboard = useCallback(
    (signal: AbortSignal, reason: 'load' | 'interval' | 'visibility' | 'manual') => {
      const refreshRun = reason !== 'load';
      const requestQuery = refreshRun
        ? { ...query, dashboardRunId: undefined, page: 1, overduePage: 1 }
        : query;
      return predictionsApi.getSlaDashboard(requestQuery, signal);
    },
    [query],
  );
  const {
    data: dashboard,
    error,
    isRefreshing: loading,
    refresh,
  } = useDashboardRefresh(loadDashboard, {
    refreshIntervalMs: DASHBOARD_REFRESH_INTERVALS_MS.sla,
    getErrorMessage: (err) => apiErrorMessage(err, 'Impossible de charger le dashboard SLA.'),
  });

  useEffect(() => {
    if (dashboard?.dashboardRunId) {
      setQuery((current) => current.dashboardRunId === dashboard.dashboardRunId
        && current.page === dashboard.riskTickets.page
        && current.overduePage === dashboard.overdueTickets.page
        ? current
        : {
          ...current,
          dashboardRunId: dashboard.dashboardRunId ?? undefined,
          page: dashboard.riskTickets.page,
          overduePage: dashboard.overdueTickets.page,
        });
    }
  }, [dashboard]);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      const search = searchInput.trim() || undefined;
      setQuery((current) => current.search === search
        ? current
        : { ...current, dashboardRunId: undefined, search, page: 1, overduePage: 1 });
    }, 300);
    return () => window.clearTimeout(timer);
  }, [searchInput]);

  const categories = useMemo(() => dashboard?.riskByCategory.map((item) => item.name) ?? [], [dashboard]);
  const agents = useMemo(() => dashboard?.riskByAgent.map((item) => item.name) ?? [], [dashboard]);
  const agentRiskGroups = useMemo(
    () => [...(dashboard?.riskByAgent ?? [])].sort((left, right) =>
      right.highOrCriticalTickets - left.highOrCriticalTickets ||
      left.name.localeCompare(right.name, 'fr-FR', { sensitivity: 'base' }) ||
      left.name.localeCompare(right.name)),
    [dashboard],
  );
  const setQueryValue = <K extends keyof SlaRiskTicketQuery>(key: K, value: SlaRiskTicketQuery[K]) =>
    setQuery((current) => ({
      ...current,
      [key]: value,
      dashboardRunId: key === 'page' || key === 'overduePage'
        ? current.dashboardRunId
        : undefined,
      page: key === 'page' ? (value as number) : key === 'overduePage' ? current.page : 1,
      overduePage: key === 'overduePage' ? (value as number) : key === 'page' ? current.overduePage : 1,
    }));
  if (!dashboard) {
    return (
      <div className="flex flex-col gap-6">
        {error && <div role="alert" className="bg-red-500/10 border border-red-500/30 text-red-200 p-4 rounded-xl flex items-center gap-3"><AlertCircle className="w-5 h-5" />{error}</div>}
        {loading && <div role="status" className="text-gray-400 bg-white/5 rounded-xl p-4">Chargement du dashboard SLA…</div>}
        {!loading && error && <button onClick={refresh} className="self-start flex items-center gap-2 bg-white/5 hover:bg-white/10 text-white border border-white/10 px-4 py-2 rounded-xl text-sm"><RefreshCw className="w-4 h-4" /> Réessayer</button>}
      </div>
    );
  }

  const points = dashboard.riskTrend.points.filter((point: SlaRiskTrendPoint) => point.riskPercentage !== null && Number.isFinite(point.riskPercentage));
  const forecast = dashboard.monthlyForecast;
  const historicalRiskByMonth = new Map<string, SlaRiskTrendPoint>(
    points
      .filter((point) =>
        point.dataType === 'HistoricalActual'
        && isMonthKey(point.month)
        && point.riskPercentage !== null
        && point.riskPercentage >= 0
        && point.riskPercentage <= 100)
      .map((point) => [point.month, point]),
  );
  const candidateForecastPoints = getValidForecastPoints(forecast, 0, 100);
  const lastHistoricalMonth = [...historicalRiskByMonth.keys()].sort().pop();
  const forecastPoints = candidateForecastPoints
    && forecast.lastObservedMonth === lastHistoricalMonth
    && candidateForecastPoints.every((point) => !historicalRiskByMonth.has(point.month))
    ? candidateForecastPoints
    : null;
  const trendMonthKeys = buildMonthTimeline([
    ...historicalRiskByMonth.keys(),
    ...(forecastPoints ?? []).map((point) => point.month),
  ]);
  const trendLabels = trendMonthKeys.map(formatMonthKey);
  const historicalCounts = new Map<string, number>();
  for (const [month, point] of historicalRiskByMonth) {
    const count = point.eligibleTickets ?? point.validTickets;
    if (count !== null && count !== undefined) historicalCounts.set(month, count);
  }
  const monthlyChartOptions = createMonthlyChartOptions(
    trendMonthKeys,
    trendLabels,
    forecastPoints ?? [],
    historicalCounts,
    0,
    100,
    (value) => `${new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 1 }).format(value)} %`,
  );
  const matrixCells = dashboard.riskByPriority.map((cell) => ({ rowKey: cell.riskLevel, columnKey: cell.priority, count: cell.count }));
  const performance = dashboard.modelPerformance;
  const dataContract = buildSlaDashboardDataContract(dashboard);
  const hasCurrentSlaPredictions = dataContract.isConsistent && dataContract.futureSupportedPredictionCount > 0;
  const predictionAttempts = dashboard.successfulPredictions + dashboard.failedPredictions;
  const predictionCoverage = predictionAttempts === 0
    ? null
    : dashboard.successfulPredictions / predictionAttempts * 100;
  const riskDistributionData = buildSlaDistributionData(dashboard.riskDistribution);
  const probabilityDistributionData = buildSlaProbabilityData(dashboard.probabilityDistribution);
  const partialResultNotice = dashboard.isPartialResult && (
    <div role="status" className="bg-[#24130c] border border-[#7c2d12] text-[#f97316] p-4 rounded-xl text-sm">
      Résultat partiel : {dataContract.predictionFailureCount} prédiction(s) n’ont pas abouti sur {dataContract.openPopulationCount} ticket(s) éligible(s).
    </div>
  );
  const highOrCriticalRiskDetail = dashboard.successfulPredictions > 0
    ? `${percent(dashboard.kpis.highOrCriticalRiskPercentage)} des ${dashboard.successfulPredictions.toLocaleString('fr-FR')} prédictions futures réussies`
    : 'Aucune prédiction future réussie';

  const riskChart = {
    labels: riskDistributionData.labels.map(labelRisk),
    datasets: [{ label: 'Tickets', data: riskDistributionData.values, backgroundColor: riskDistributionData.values.map((_, index) => donutOrangeColors[index % donutOrangeColors.length]), borderColor: '#141414', borderWidth: 2, hoverOffset: 10 }],
  };
  const categoryChart = {
    labels: dashboard.riskByCategory.map((item) => item.name),
    datasets: [{ label: 'Risque élevé/critique', data: dashboard.riskByCategory.map((item) => finite(item.highOrCriticalTickets)), backgroundColor: orange, hoverBackgroundColor: chartOrangePalette.primary }],
  };
  const agentChart = {
    labels: agentRiskGroups.slice(0, agentTopN).map((item) => item.name),
    datasets: [{ label: 'Prédictions à risque élevé/critique', data: agentRiskGroups.slice(0, agentTopN).map((item) => finite(item.highOrCriticalTickets)), backgroundColor: orangeSoft, hoverBackgroundColor: chartOrangePalette.primary }],
  };
  const trendChart = {
    labels: trendLabels,
    datasets: [
      { label: 'Historique observé — mois complets', data: trendMonthKeys.map((month) => historicalRiskByMonth.get(month)?.riskPercentage ?? null), borderColor: monthlyObservedColor, backgroundColor: monthlyObservedBackgroundColor, pointBackgroundColor: monthlyObservedColor, tension: .25, spanGaps: false },
      ...(forecastPoints ? [{
        label: 'Prévision statistique mensuelle',
        data: trendMonthKeys.map((month) => forecastPoints.find((point) => point.month === month)?.value ?? null),
        borderColor: monthlyForecastColor,
        backgroundColor: monthlyForecastBackgroundColor,
        pointBackgroundColor: monthlyForecastColor,
        pointRadius: 5,
        borderDash: [6, 5],
        tension: 0,
        spanGaps: false,
      }] : []),
    ],
  };
  const probabilityChart = {
    labels: probabilityDistributionData.labels,
    datasets: [{
      label: 'Tickets',
      data: probabilityDistributionData.values,
      backgroundColor: chartOrangePalette.primary,
      hoverBackgroundColor: chartOrangePalette.primary,
      borderRadius: 6,
    }],
  };
  const probabilityChartOptions: ChartOptions<'bar'> = {
    ...sharedHorizontalBarOptions,
    indexAxis: 'y',
    plugins: {
      ...sharedHorizontalBarOptions.plugins,
      legend: { display: false },
      tooltip: {
        ...sharedHorizontalBarOptions.plugins.tooltip,
        callbacks: {
          ...sharedHorizontalBarOptions.plugins.tooltip.callbacks,
          label: (context) => {
            const count = probabilityDistributionData.values[context.dataIndex] ?? 0;
            const share = probabilityDistributionData.total > 0
              ? count / probabilityDistributionData.total * 100
              : 0;
            return `${count.toLocaleString('fr-FR')} ticket(s) · ${share.toLocaleString('fr-FR', { maximumFractionDigits: 1 })} %`;
          },
        },
      },
    },
    scales: {
      ...sharedHorizontalBarOptions.scales,
      x: {
        ...sharedHorizontalBarOptions.scales.x,
        beginAtZero: true,
        title: { display: true, text: 'Nombre de tickets', color: '#9ca3af' },
        ticks: { ...sharedHorizontalBarOptions.scales.x.ticks, precision: 0 },
      },
      y: {
        ...sharedHorizontalBarOptions.scales.y,
        ticks: { ...sharedHorizontalBarOptions.scales.y.ticks, autoSkip: false },
      },
    },
  };
  return <div className="flex flex-col gap-6">
    <header className="flex flex-col md:flex-row md:items-center justify-between gap-4">
      <div><h1 className="text-2xl font-bold text-white flex items-center gap-2"><ShieldAlert className="w-7 h-7 text-primary" /> Risque SLA</h1><p className="text-gray-400 text-sm">Risque SLA : estimation future du modèle. Priorité : criticité métier du ticket. Les échéances déjà dépassées sont suivies séparément.</p></div>
      <button type="button" onClick={refresh} disabled={loading} aria-label="Actualiser le dashboard SLA" className="flex items-center justify-center gap-2 rounded-xl border border-white/10 bg-white/5 px-4 py-2 text-sm text-white transition hover:bg-white/10 disabled:cursor-wait disabled:opacity-50"><RefreshCw className={`h-4 w-4 ${loading ? 'animate-spin' : ''}`} />Actualiser</button>
    </header>

    {error && <div role="alert" className="bg-red-500/10 border border-red-500/30 text-red-200 p-4 rounded-xl flex items-center gap-3"><AlertCircle className="w-5 h-5" />{error}; les données précédentes sont conservées.</div>}
    <div
      data-testid="sla-population-contract"
      data-open={dataContract.openPopulationCount}
      data-future-predictions={dataContract.futureSupportedPredictionCount}
      data-overdue={dataContract.overdueCount}
      data-out-of-domain={dataContract.outOfDomainCount}
      data-failed={dataContract.predictionFailureCount}
      data-risk-distribution={dataContract.riskDistributionTotal}
      data-probability-bins={dataContract.probabilityBinTotal}
      data-risk-label-count={riskDistributionData.labels.length}
      data-risk-value-count={riskDistributionData.values.length}
      data-risk-values={riskDistributionData.values.join(',')}
      data-probability-label-count={probabilityDistributionData.labels.length}
      data-probability-value-count={probabilityDistributionData.values.length}
      data-probability-values={probabilityDistributionData.values.join(',')}
      hidden={dataContract.isConsistent}
      aria-hidden={dataContract.isConsistent ? 'true' : undefined}
      role={dataContract.isConsistent ? undefined : 'alert'}
      className={dataContract.isConsistent
        ? 'hidden'
        : 'rounded-xl border border-red-500/30 bg-red-500/10 p-4 text-sm text-red-200'}
    >
      {!dataContract.isConsistent &&
        'Incohérence du contrat SLA : la population ouverte ne correspond pas aux prédictions, échéances passées, tickets hors domaine et échecs.'}
    </div>
    {partialResultNotice}
    {dashboard.outOfDomainTickets > 0 && <div role="status" className="bg-[#24130c] border border-[#7c2d12] text-[#f97316] p-4 rounded-xl text-sm"><strong>Hors domaine du modèle.</strong> {dashboard.outOfDomainTickets} ticket(s) ouvert(s) futur(s) ont un SLA hors du domaine SlaRisk validé (4 à 70 h); aucune probabilité n’est produite pour eux. Population courante : {dataContract.openPopulationCount} tickets ouverts, dont {dataContract.overdueCount} avec une échéance déjà dépassée et {dataContract.futureSupportedPredictionCount} prédictions futures dans le domaine.</div>}

    <section id="sla-kpis" aria-labelledby="sla-kpis-title" className="scroll-mt-24">
      <SectionHeading id="sla-kpis-title" title="Synthèse du risque SLA" className="mb-3" />
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-7">
      <Kpi Icon={BarChart3} label="Prédictions futures" value={<AnimatedKpiValue value={dashboard.kpis.ticketsAnalyzed} formatter={(value) => Math.round(value).toLocaleString('fr-FR')} />} />
      <Kpi Icon={ShieldAlert} label="Échéances SLA dépassées" value={<AnimatedKpiValue value={dashboard.alreadyOverdueTickets} formatter={(value) => Math.round(value).toLocaleString('fr-FR')} />} detail="Date calculée dépassée; issue réelle non établie" />
      <Kpi Icon={ShieldAlert} label="Risque élevé / critique" value={<AnimatedKpiValue value={dashboard.kpis.highOrCriticalRiskTickets} formatter={(value) => Math.round(value).toLocaleString('fr-FR')} />} detail={highOrCriticalRiskDetail} />
      <Kpi Icon={AlertCircle} label="Risque critique" value={<AnimatedKpiValue value={dashboard.kpis.criticalRiskTickets} formatter={(value) => Math.round(value).toLocaleString('fr-FR')} />} />
      <Kpi Icon={BarChart3} label="Probabilité moyenne" value={<AnimatedKpiValue
        value={dashboard.kpis.averageRiskProbability}
        animationIdentity={dashboard.kpis.averageRiskProbability == null
          ? null
          : averageRiskProbabilityPercent(dashboard.kpis.averageRiskProbability)}
        formatter={averageRiskProbabilityPercent}
      />} />
      <Kpi Icon={CheckCircle2} label="SLA compliance historique" value={percent(dashboard.kpis.historicalSlaCompliancePercentage)} />
      <Kpi Icon={RefreshCw} label="Tendance du risque" value={labelTrend(dashboard.kpis.trend)} detail={probabilityPercent(dashboard.riskTrend.deltaPoints === null ? null : dashboard.riskTrend.deltaPoints / 100)} />
      </div>
    </section>

    <section id="sla-risk-analysis" aria-labelledby="sla-risk-analysis-title" className="scroll-mt-24">
    <SectionHeading id="sla-risk-analysis-title" title="Exposition et facteurs de risque" className="mb-3" />
    <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
      <ChartCard id="sla-risk-distribution" delay={0} title="Distribution du risque SLA" question="Quel niveau de risque SLA est le plus fréquent ?">{hasCurrentSlaPredictions ? <div className="h-full w-full" data-testid="sla-risk-chart-data" data-source-population={dataContract.futureSupportedPredictionCount} data-total={riskDistributionData.total} data-label-count={riskDistributionData.labels.length} data-value-count={riskDistributionData.values.length} data-labels={riskDistributionData.labels.map(labelRisk).join('|')} data-values={riskDistributionData.values.join(',')}><Doughnut data={riskChart} options={sharedDonutOptions} updateMode="none" /></div> : <div className="flex h-full items-center justify-center px-4 text-center text-sm text-gray-400">{dataContract.isConsistent ? 'Aucune probabilité future disponible. Les tickets dont l’échéance est passée sont comptés séparément ci-dessus.' : 'Graphique indisponible : contrat de population SLA incohérent.'}</div>}</ChartCard>
      <ChartCard id="sla-risk-category" delay={120} title="Risque SLA par catégorie" question="Quelles catégories sont les plus exposées au risque SLA ?">{hasCurrentSlaPredictions ? <Bar data={categoryChart} options={sharedVerticalBarOptions} updateMode="none" /> : <div className="flex h-full items-center justify-center px-4 text-center text-sm text-gray-400">Pas de score de risque futur à regrouper par catégorie.</div>}</ChartCard>
      <ChartCard id="sla-risk-agent" delay={240} title="Répartition des risques SLA par agent" question="Statistiques descriptives des prédictions réussies; elles ne constituent pas une évaluation individuelle." controls={<label className="shrink-0 text-xs text-gray-400">Top N <input aria-label="Top N risque SLA par agent" type="number" min="1" max="100" value={agentTopN} onChange={(event) => setAgentTopN(Math.min(100, Math.max(1, Number(event.target.value) || 1)))} className="ml-1 w-16 rounded-lg border border-white/10 bg-[#101010] px-2 py-1 text-sm text-white focus:border-orange-500 focus:outline-none" /></label>}>
        {!dataContract.isConsistent
          ? <div className="flex h-full items-center justify-center px-4 text-center text-sm text-gray-400">Graphique indisponible : contrat de population SLA incohérent.</div>
          : dashboard.successfulPredictions === 0
            ? <div data-testid="sla-agent-risk-empty" className="flex h-full flex-col items-center justify-center px-4 text-center text-sm text-gray-400">
              <p>Aucune prédiction réussie à présenter par agent.</p>
              <p>{dashboard.failedPredictions.toLocaleString('fr-FR')} échec(s) parmi {predictionAttempts.toLocaleString('fr-FR')} tentatives; couverture des prédictions réussies : {percent(predictionCoverage, 1)}.</p>
            </div>
            : agentRiskGroups.length === 0
              ? <div className="flex h-full items-center justify-center px-4 text-center text-sm text-gray-400">Aucun groupe d’agent disponible pour les prédictions réussies.</div>
              : <div className="flex h-full flex-col">
                <p className="text-[11px] text-gray-400">
                  {dashboard.successfulPredictions.toLocaleString('fr-FR')} prédictions réussies · {dashboard.failedPredictions.toLocaleString('fr-FR')} échecs · couverture {percent(predictionCoverage, 1)}
                </p>
                <div
                  data-testid="sla-agent-risk-chart"
                  data-labels={agentChart.labels.join('|')}
                  data-values={agentChart.datasets[0].data.join(',')}
                  style={{ height: 200, minWidth: `${Math.max(300, agentChart.labels.length * 52)}px` }}
                  className="min-w-0 shrink-0"
                >
                  <Bar data={agentChart} options={agentRiskChartOptions} updateMode="none" />
                </div>
              </div>}
      </ChartCard>
      <ChartCard id="sla-risk-priority" delay={360} deferContent={false} title="Risque SLA selon la priorité du ticket" question="Le risque est une estimation du modèle; la priorité indique la criticité métier.">{hasCurrentSlaPredictions ? <InteractivePriorityHeatmap rowLabel="Risque SLA" rows={riskLevels.map((key) => ({ key, label: labelRisk(key) }))} columns={priorities.map((key) => ({ key, label: formatPriorityLabel(key) }))} cells={matrixCells} /> : <div className="flex h-full items-center justify-center px-4 text-center text-sm text-gray-400">Les tickets dont l’échéance est dépassée sont affichés séparément; cela ne confirme pas un dépassement réellement observé.</div>}</ChartCard>
    </div>
    </section>

    <section id="sla-trend-analysis" aria-labelledby="sla-trend-analysis-title" className="scroll-mt-24">
    <SectionHeading id="sla-trend-analysis-title" title="Évolution et projections" className="mb-3" />
    <div className="grid grid-cols-1 gap-4">
      <ChartCard id="sla-breach-trend" delay={480} gridClassName="lg:col-span-2" title="Historique et prévision statistique du taux de dépassement SLA" question="Ligne pleine : taux réel des mois complets. Ligne pointillée : prévision statistique du mois courant et du suivant.">
        <div className="flex h-full min-h-0 flex-col">
          <TimelineChart data={trendChart} options={monthlyChartOptions} label="Tendance SLA" periodUnit="month" />
          {!forecastPoints && <p role="status" className="mt-2 shrink-0 text-xs text-primary">{forecast.isAvailable ? 'Prévision indisponible : mois cible ou métadonnées invalides.' : forecast.unavailableReason ?? 'Prévision mensuelle indisponible.'}</p>}
        </div>
      </ChartCard>
      <ChartCard id="sla-probability-distribution" delay={600} gridClassName="lg:col-span-2" title="Probabilité de dépassement SLA par plage" question="Combien de tickets sont estimés dans chaque plage de probabilité de dépassement SLA ?">{hasCurrentSlaPredictions ? <div className="h-full w-full" data-testid="sla-probability-chart-data" data-chart-type="horizontal-bars" data-source-population={dataContract.futureSupportedPredictionCount} data-total={probabilityDistributionData.total} data-label-count={probabilityDistributionData.labels.length} data-value-count={probabilityDistributionData.values.length} data-labels={probabilityDistributionData.labels.join('|')} data-values={probabilityDistributionData.values.join(',')}><Bar data={probabilityChart} options={probabilityChartOptions} updateMode="none" /></div> : <div className="flex h-full items-center justify-center px-4 text-center text-sm text-gray-400">{dataContract.isConsistent ? 'Aucune probabilité future disponible.' : 'Graphique indisponible : contrat de population SLA incohérent.'}</div>}</ChartCard>
    </div>
    </section>

    <section id="sla-tickets" aria-labelledby="sla-tickets-title" className="scroll-mt-24">
    <SectionHeading id="sla-tickets-title" title="Tickets à examiner" className="mb-3" />
    <Reveal className="min-h-[520px]">
      <section className="glass-panel p-5">
      <div className="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-4">
        <label className="text-xs text-gray-400">Recherche<input aria-label="Recherche des tickets SLA" placeholder="Ticket, client, catégorie ou agent" value={searchInput} onChange={(event) => setSearchInput(event.target.value)} className={filterControlClass} /></label>
        <label className="text-xs text-gray-400">Risque<select value={query.riskLevel ?? ''} onChange={(event) => setQueryValue('riskLevel', event.target.value || undefined)} className={filterControlClass}><option value="">Élevé / critique</option>{riskLevels.map((value) => <option key={value} value={value}>{labelRisk(value)}</option>)}</select></label>
        <label className="text-xs text-gray-400">Catégorie<select value={query.category ?? ''} onChange={(event) => setQueryValue('category', event.target.value || undefined)} className={filterControlClass}><option value="">Toutes</option>{categories.map((value) => <option key={value}>{value}</option>)}</select></label>
        <label className="text-xs text-gray-400">Agent<select value={query.agent ?? ''} onChange={(event) => setQueryValue('agent', event.target.value || undefined)} className={filterControlClass}><option value="">Tous</option>{agents.map((value) => <option key={value}>{value}</option>)}</select></label>
        <label className="text-xs text-gray-400">Priorité<select aria-label="Priorité" value={query.priority ?? ''} onChange={(event) => setQueryValue('priority', event.target.value || undefined)} className={filterControlClass}><option value="">Toutes</option>{priorities.map((value) => <option key={value} value={value}>{formatPriorityLabel(value)}</option>)}</select></label>
        <label className="text-xs text-gray-400">Trier par<select aria-label="Trier par" value={query.sortBy} onChange={(event) => setQueryValue('sortBy', event.target.value as SlaRiskTicketQuery['sortBy'])} className={filterControlClass}><option value="probability">Probabilité</option><option value="riskLevel">Risque</option><option value="createdAt">Date</option></select></label>
        <label className="text-xs text-gray-400">Ordre<select aria-label="Ordre" value={query.sortDirection} onChange={(event) => setQueryValue('sortDirection', event.target.value as SlaRiskTicketQuery['sortDirection'])} className={filterControlClass}><option value="asc">Croissant</option><option value="desc">Décroissant</option></select></label>
        <label className="text-xs text-gray-400">Taille de page<select aria-label="Taille de page" value={query.pageSize} onChange={(event) => setQueryValue('pageSize', Number(event.target.value))} className={filterControlClass}><option value="10">10</option><option value="20">20</option><option value="50">50</option><option value="100">100</option></select></label>
      </div>
      </section>
      <section className="glass-panel mt-4 p-5">
      <h2 className="text-lg font-bold text-white mb-3">Tickets à risque SLA</h2>
      <div className="overflow-x-auto"><table className="w-full text-left text-sm"><thead className="text-xs uppercase text-gray-500 border-b border-white/10"><tr>{['Ticket', 'Priorité', 'Probabilité', 'Risque', 'Date', 'Agent', 'Client'].map((heading) => <th key={heading} className="py-3 px-2">{heading}</th>)}</tr></thead><tbody>{dashboard.riskTickets.items.map((ticket) => <ClickableTicketTableRow key={ticket.ticketId} label={`#${ticket.ticketId}: ${ticket.ticketTitle}`} onActivate={() => setSelectedTicket(ticket)} className="border-b border-white/5 text-gray-300"><td className="py-3 px-2"><button type="button" className="text-left hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Ouvrir les détails du ticket #${ticket.ticketId}: ${ticket.ticketTitle}`} onClick={() => setSelectedTicket(ticket)}><strong className="text-white">#{ticket.ticketId}</strong><br /><span className="text-xs text-gray-500">{ticket.ticketTitle}</span></button></td><td className="py-3 px-2">{formatPriorityLabel(ticket.priority)}</td><td className="py-3 px-2">{probabilityPercent(ticket.riskProbability)}</td><td className="py-3 px-2">{labelRisk(ticket.riskLevel)}</td><td className="py-3 px-2">{ticket.createdAt ? formatDateInTimeZone(ticket.createdAt) : 'N/A'}</td><td className="py-3 px-2">{ticket.agent || 'Non assigné'}</td><td className="py-3 px-2">{ticket.client || 'N/A'}</td></ClickableTicketTableRow>)}</tbody></table>{dashboard.riskTickets.items.length === 0 && <p className="text-center text-gray-500 py-8">{dashboard.alreadyOverdueTickets > 0 ? 'Aucun risque futur classable : les tickets ouverts ont déjà dépassé leur échéance SLA.' : 'Aucun ticket à risque.'}</p>}</div>
      <div className="flex items-center justify-between mt-4 text-sm text-gray-400"><span>{dashboard.riskTickets.totalCount} ticket(s)</span><div className="flex items-center gap-2"><button aria-label="Page précédente" disabled={query.page <= 1} onClick={() => setQueryValue('page', query.page - 1)} className="p-2 rounded-lg bg-white/5 disabled:opacity-30"><ChevronLeft className="w-4 h-4" /></button><span>Page {dashboard.riskTickets.page} / {Math.max(1, dashboard.riskTickets.totalPages)}</span><button aria-label="Page suivante" disabled={query.page >= dashboard.riskTickets.totalPages} onClick={() => setQueryValue('page', query.page + 1)} className="p-2 rounded-lg bg-white/5 disabled:opacity-30"><ChevronRight className="w-4 h-4" /></button></div></div>
      </section>
      {dashboard.alreadyOverdueTickets > 0 && <section className="mt-4 bg-red-950/20 border border-red-500/20 rounded-2xl p-5">
        <h2 className="text-lg font-bold text-white mb-1">Échéances SLA dépassées</h2>
        <p className="text-sm text-red-200/80 mb-3">{dashboard.overdueTickets.totalCount} ticket(s) ouvert(s) ont dépassé la date calculée à partir de leur création et de la durée SLA. Cela ne confirme pas un retard réellement constaté; le résultat réel n’est pas établi.</p>
        <div className="overflow-x-auto"><table className="w-full text-left text-sm"><thead className="text-xs uppercase text-gray-500 border-b border-white/10"><tr>{['Ticket', 'Priorité', 'Échéance SLA', 'Minutes depuis échéance', 'Agent', 'Client'].map((heading) => <th key={heading} className="py-3 px-2">{heading}</th>)}</tr></thead><tbody>{dashboard.overdueTickets.items.map((ticket) => <ClickableTicketTableRow key={ticket.ticketId} label={`#${ticket.ticketId}: ${ticket.ticketTitle}`} onActivate={() => setSelectedTicket(ticket)} className="border-b border-white/5 text-gray-300"><td className="py-3 px-2"><button type="button" className="text-left hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Ouvrir les détails du ticket #${ticket.ticketId}: ${ticket.ticketTitle}`} onClick={() => setSelectedTicket(ticket)}><strong className="text-white">#{ticket.ticketId}</strong><br /><span className="text-xs text-gray-500">{ticket.ticketTitle}</span></button></td><td className="py-3 px-2">{formatPriorityLabel(ticket.priority)}</td><td className="py-3 px-2">{ticket.slaDeadline ? formatDateTimeInTimeZone(ticket.slaDeadline) : 'N/A'}</td><td className="py-3 px-2">{ticket.overdueMinutes === null ? 'N/A' : `${Math.ceil(ticket.overdueMinutes).toLocaleString('fr-FR')} min`}</td><td className="py-3 px-2">{ticket.agent || 'Non assigné'}</td><td className="py-3 px-2">{ticket.client || 'N/A'}</td></ClickableTicketTableRow>)}</tbody></table>{dashboard.overdueTickets.items.length === 0 && <p className="text-center text-gray-500 py-8">Aucun ticket avec échéance SLA dépassée ne correspond aux filtres actuels.</p>}</div>
        <div className="flex items-center justify-between mt-4 text-sm text-gray-400"><span>{dashboard.overdueTickets.totalCount} échéance(s) SLA dépassée(s)</span><div className="flex items-center gap-2"><button aria-label="Page précédente des tickets hors SLA" disabled={dashboard.overdueTickets.page <= 1} onClick={() => setQueryValue('overduePage', dashboard.overdueTickets.page - 1)} className="p-2 rounded-lg bg-white/5 disabled:opacity-30"><ChevronLeft className="w-4 h-4" /></button><span>Page {dashboard.overdueTickets.page} / {Math.max(1, dashboard.overdueTickets.totalPages)}</span><button aria-label="Page suivante des tickets hors SLA" disabled={dashboard.overdueTickets.page >= dashboard.overdueTickets.totalPages} onClick={() => setQueryValue('overduePage', dashboard.overdueTickets.page + 1)} className="p-2 rounded-lg bg-white/5 disabled:opacity-30"><ChevronRight className="w-4 h-4" /></button></div></div>
      </section>}
    </Reveal>
    </section>

    {selectedTicket && <TicketDetailsOverlay
      ariaLabel={selectedTicket.operationalStatus === 'ALREADY_OVERDUE' ? 'Détails du ticket avec échéance SLA dépassée' : 'Détails du ticket à risque SLA'}
      kicker={<SmartTicketsWordmark>· {selectedTicket.operationalStatus === 'ALREADY_OVERDUE' ? 'Échéance SLA dépassée' : 'Analyse du risque SLA'}</SmartTicketsWordmark>}
      title={selectedTicket.ticketTitle || `Ticket #${selectedTicket.ticketId}`}
      subtitle={`#${selectedTicket.ticketId} · ${selectedTicket.operationalStatus === 'ALREADY_OVERDUE' ? 'Retard réel non établi' : 'Risque futur estimé'}`}
      badge={<><span className="priority-stamp">{selectedTicket.operationalStatus === 'ALREADY_OVERDUE' ? 'ÉCHÉANCE DÉPASSÉE' : `RISQUE · ${labelRisk(selectedTicket.riskLevel)}`}</span><span className="ticket-priority-caption">Priorité · {formatPriorityLabel(selectedTicket.priority)}</span></>}
      onDismiss={() => setSelectedTicket(null)}
    >
      <TicketDetailsFacts facts={[
        { label: 'Client', value: selectedTicket.client || 'Non renseigné', Icon: Building2 },
        { label: 'Catégorie', value: selectedTicket.category || 'Non renseignée', Icon: Tags },
        { label: 'Agent responsable', value: selectedTicket.agent || 'Non assigné', Icon: UserRound },
        { label: 'Priorité métier', value: formatPriorityLabel(selectedTicket.priority), Icon: Gauge },
        { label: 'État SLA', value: selectedTicket.operationalStatus === 'ALREADY_OVERDUE' ? 'Échéance passée; retard réel non établi' : 'Risque futur estimé', Icon: CircleDot },
        { label: 'Créé le', value: selectedTicket.createdAt ? formatDateTimeInTimeZone(selectedTicket.createdAt) : 'N/A', Icon: Clock3 },
        { label: 'Durée SLA', value: selectedTicket.slaDurationMinutes == null ? 'N/A' : `${selectedTicket.slaDurationMinutes.toLocaleString('fr-FR')} min`, Icon: Clock3 },
        { label: 'Échéance calculée', value: selectedTicket.slaDeadline ? formatDateTimeInTimeZone(selectedTicket.slaDeadline) : 'N/A', Icon: ShieldAlert },
        { label: 'Durée écoulée enregistrée', value: selectedTicket.actualDurationMinutes == null ? 'N/A' : `${selectedTicket.actualDurationMinutes.toLocaleString('fr-FR')} min`, Icon: Clock3 },
        { label: 'Minutes depuis échéance', value: selectedTicket.overdueMinutes == null ? 'N/A' : `${Math.ceil(selectedTicket.overdueMinutes).toLocaleString('fr-FR')} min`, Icon: Clock3 },
        { label: 'Dépassement observé', value: selectedTicket.slaBreachObserved == null ? 'Non renseigné' : selectedTicket.slaBreachObserved ? 'Oui' : 'Non', Icon: CircleDot },
        { label: 'Dépassement prédit', value: selectedTicket.slaBreachPredicted == null ? 'Non renseigné' : selectedTicket.slaBreachPredicted ? 'Oui' : 'Non', Icon: ShieldAlert },
      ]} />
      <TicketDetailsMetrics title="Indicateur SLA" metrics={[{
        Icon: ShieldAlert,
        label: 'Probabilité de dépassement futur',
        displayValue: selectedTicket.operationalStatus === 'ALREADY_OVERDUE' ? 'N/A' : probabilityPercent(selectedTicket.riskProbability),
        rangeDescription: selectedTicket.operationalStatus === 'ALREADY_OVERDUE' ? 'Échéance passée; aucune probabilité future n’est affichée.' : 'Probabilité estimée par le modèle, distincte d’un dépassement observé.',
        value: selectedTicket.operationalStatus === 'ALREADY_OVERDUE' || selectedTicket.riskProbability == null || !Number.isFinite(selectedTicket.riskProbability) || selectedTicket.riskProbability < 0 || selectedTicket.riskProbability > 1 ? null : selectedTicket.riskProbability * 100,
      }]} />
      <p className="ticket-receipt-note">Une échéance calculée dépassée ne prouve pas qu’un dépassement réel a été observé. Les statuts observé et prédit sont présentés séparément.</p>
    </TicketDetailsOverlay>}

    <Reveal className="min-h-[220px]"><section id="sla-model" aria-labelledby="sla-model-title" className="glass-panel scroll-mt-24 p-5">
      <SectionHeading id="sla-model-title" title="Fiabilité du modèle SLA" className="mb-4" />
      <div className="grid grid-cols-2 gap-3 xl:grid-cols-4">{[
        ['F1-Score', performance?.f1Score],
        ['Precision', performance?.precision],
        ['Recall', performance?.recall],
        ['ROC-AUC', performance?.rocAuc],
      ].map(([label, value]) => <AnimatedGauge key={String(label)} label={String(label)} value={typeof value === 'number' ? value : null} />)}</div>
    </section></Reveal>
  </div>;
}
