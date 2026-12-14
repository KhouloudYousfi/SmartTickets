import { ReactNode, useCallback, useEffect, useMemo, useState } from 'react';
import { Bar, Doughnut } from 'react-chartjs-2';
import {
  ArcElement,
  BarElement,
  CategoryScale,
  Chart as ChartJS,
  type ChartData,
  type ChartOptions,
  Filler,
  Legend,
  LinearScale,
  LineElement,
  PointElement,
  Tooltip,
} from 'chart.js';
import {
  AlertCircle,
  ArrowUpRight,
  BarChart3,
  Building2,
  CalendarDays,
  ChevronLeft,
  ChevronRight,
  CircleDot,
  Gauge,
  Frown,
  Heart,
  Meh,
  ShieldAlert,
  Smile,
  Tags,
  Star,
  TrendingDown,
  TrendingUp,
  Users,
  UserRound,
} from 'lucide-react';
import { predictionsApi } from '../../api/predictionsApi';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import type { SatisfactionDashboardResponse, SatisfactionTicketItem, SatisfactionTicketQuery } from '../../types/predictions';
import InteractivePriorityHeatmap from '../../components/analytics/InteractivePriorityHeatmap';
import SectionHeading from '../../components/analytics/SectionHeading';
import TimelineChart from '../../components/analytics/TimelineChart';
import { chartOrangePalette, sharedAgentVerticalBarOptions, sharedHorizontalBarOptions } from '../../components/analytics/chartOptions';
import { donutSelectionPlugin, sharedDonutOptions } from '../../components/analytics/chartPlugins';
import {
  buildMonthTimeline,
  addMonths,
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
import AnimatedGauge from '../../components/analytics/AnimatedGauge';
import {
  buildSatisfactionDashboardDataContract,
  buildSatisfactionDistributionData,
  buildSatisfactionScoreData,
} from './satisfactionDashboardContract';
import { formatPriorityLabel } from '../../utils/ticketLabels';
import { formatDateInTimeZone } from '../../utils/dateFormatting';
import ClickableTicketTableRow from '../../components/tickets/ClickableTicketTableRow';
import TicketDetailsOverlay, { TicketDetailsFacts, TicketDetailsMetrics } from '../../components/tickets/TicketDetailsOverlay';

ChartJS.register(ArcElement, BarElement, CategoryScale, Filler, Legend, LinearScale, LineElement, PointElement, Tooltip, donutSelectionPlugin);

const cardClass = 'glass-panel p-5';
const filterControlClass = 'mt-1 h-9 w-full rounded-lg border border-white/10 bg-[#101010] px-3 text-sm text-white transition-colors focus:border-orange-500 focus:outline-none focus:ring-2 focus:ring-orange-500/30';
const satisfactionLevelOrder = ['Très satisfait', 'Satisfait', 'Neutre', 'Insatisfait', 'Très insatisfait'];
const priorityOrder = ['Low', 'Medium', 'High', 'Critical'] as const;
const satisfactionLevelColors: Record<string, string> = {
  'Très satisfait': '#a94f25',
  Satisfait: '#cf7440',
  Neutre: '#a99a88',
  Insatisfait: '#c98258',
  'Très insatisfait': '#8f4c35',
};
const scoreDistributionColors = [
  chartOrangePalette.dark,
  chartOrangePalette.deep,
  chartOrangePalette.primary,
  chartOrangePalette.secondary,
  chartOrangePalette.light,
  chartOrangePalette.primaryFill,
  chartOrangePalette.secondaryFill,
  chartOrangePalette.lightFill,
];
const categoryChartOptions = { ...sharedHorizontalBarOptions, indexAxis: 'y' as const };
const agentChartOptions = sharedAgentVerticalBarOptions;
const finiteOrNull = (value: number | null) => value != null && Number.isFinite(value) ? value : null;
const formatScore = (value: number | null) => {
  const finiteValue = finiteOrNull(value);
  return finiteValue == null ? 'N/A' : `${finiteValue.toFixed(1)} / 5`;
};
const formatPercent = (value: number | null) => {
  const finiteValue = finiteOrNull(value);
  return finiteValue == null ? 'N/A' : `${(finiteValue * 100).toFixed(1)}%`;
};
const trendLabelMap: Record<string, string> = {
  Improving: 'En hausse',
  Declining: 'En baisse',
  Stable: 'Stable',
  InsufficientData: 'Données insuffisantes',
};

function formatMonthWindow(start: string, periodMonths: number): string {
  const end = addMonths(start, periodMonths - 1);
  return end
    ? `${formatMonthKey(start)} – ${formatMonthKey(end)}`
    : 'Période indisponible';
}

function Reveal({ children, className = '' }: { children: ReactNode; className?: string }) {
  const { ref, visible } = useViewportVisible();
  return (
    <div ref={ref} className={`${className} transition duration-700 ease-out motion-reduce:transition-none ${visible ? 'translate-y-0 opacity-100' : 'translate-y-8 opacity-0'}`}>
      {children}
    </div>
  );
}

function ChartCard({
  id,
  title,
  question,
  children,
  delay = 0,
  placeholder,
  deferContent = true,
  footer,
  controls,
}: {
  id: string;
  title: string;
  question: string;
  children: ReactNode;
  delay?: number;
  placeholder?: ReactNode;
  deferContent?: boolean;
  footer?: ReactNode;
  controls?: ReactNode;
}) {
  const { ref, visible } = useViewportVisible();
  const [contentReady, setContentReady] = useState(false);
  useEffect(() => {
    if (!visible) return undefined;
    const frame = requestAnimationFrame(() => setContentReady(true));
    return () => cancelAnimationFrame(frame);
  }, [visible]);
  return (
    <div
      ref={ref}
      className={`h-full transition duration-700 ease-out motion-reduce:transition-none ${visible ? 'translate-y-0 opacity-100' : 'translate-y-8 opacity-0'}`}
    >
      <section id={id} className={`${cardClass} dashboard-chart-card scroll-mt-24`} style={{ transitionDelay: `${delay}ms` }}>
          <div className="flex items-start justify-between gap-3">
            <div className="min-w-0">
              <h2 className="text-sm font-bold text-white">{title}</h2>
              <p className="mt-1 text-xs text-gray-400">{question}</p>
            </div>
            {controls}
          </div>
          <div className="dashboard-chart-plot mt-3 overflow-x-auto">{!deferContent || contentReady ? children : placeholder ?? null}</div>
          {footer && <div className="mt-2 text-xs text-gray-500">{footer}</div>}
      </section>
    </div>
  );
}

function Kpi({ label, value, detail, Icon }: { label: string; value: ReactNode; detail?: string; Icon: typeof BarChart3 }) {
  return (
    <div className={`${cardClass} flex min-h-[132px] flex-col items-center justify-center text-center`}>
      <div className="flex items-center justify-center gap-2 text-gray-400">
        <Icon className="h-5 w-5 shrink-0 text-primary" />
        <span className="text-[11px] uppercase tracking-wider">{label}</span>
      </div>
      <p className="mt-2 text-2xl font-bold text-white">{value}</p>
      {detail && <p className="mt-1 text-xs text-gray-500">{detail}</p>}
    </div>
  );
}

function AnimatedKpiValue({ value, formatter }: { value: number | null; formatter: (value: number) => string }) {
  const [displayValue, setDisplayValue] = useState(0);
  useEffect(() => {
    if (value == null || !Number.isFinite(value)) {
      setDisplayValue(0);
      return undefined;
    }
    const startedAt = performance.now();
    let frame = 0;
    const animate = (now: number) => {
      const progress = Math.max(0, Math.min((now - startedAt) / 850, 1));
      setDisplayValue(value * (1 - Math.pow(1 - progress, 3)));
      if (progress < 1) frame = requestAnimationFrame(animate);
    };
    frame = requestAnimationFrame(animate);
    return () => cancelAnimationFrame(frame);
  }, [value]);
  return value == null || !Number.isFinite(value) ? 'N/A' : formatter(displayValue);
}

function SatisfactionLevels({
  items,
  sourcePopulation,
}: {
  items: SatisfactionDashboardResponse['predictionDistribution'];
  sourcePopulation: number;
}) {
  const styles: Record<string, { color: string; Icon: typeof Smile }> = {
    'Très satisfait': { color: satisfactionLevelColors['Très satisfait'], Icon: Smile },
    Satisfait: { color: satisfactionLevelColors.Satisfait, Icon: Smile },
    Neutre: { color: satisfactionLevelColors.Neutre, Icon: Meh },
    Insatisfait: { color: satisfactionLevelColors.Insatisfait, Icon: Frown },
    'Très insatisfait': { color: satisfactionLevelColors['Très insatisfait'], Icon: Frown },
  };
  const orderedItems = [...items].sort((left, right) =>
    satisfactionLevelOrder.indexOf(left.level) - satisfactionLevelOrder.indexOf(right.level),
  );
  const distributionData = buildSatisfactionDistributionData(orderedItems);
  const total = distributionData.total;
  if (total === 0) return <div className="flex h-full items-center justify-center text-sm text-gray-500">Aucune prédiction valide</div>;
  return (
    <div
      className="flex h-full flex-col justify-center gap-3"
      data-testid="satisfaction-distribution-data"
      data-source-population={sourcePopulation}
      data-label-count={distributionData.labels.length}
      data-value-count={distributionData.values.length}
      data-labels={distributionData.labels.join('|')}
      data-values={distributionData.values.join(',')}
      data-total={distributionData.total}
    >
      {orderedItems.map((item) => {
        const percentage = (item.count / total) * 100;
        const { color, Icon } = styles[item.level] ?? styles.Neutre;
        return (
          <div key={item.level} className="grid grid-cols-[2.75rem_1fr_auto] items-center gap-3">
            <div className="flex h-10 w-10 items-center justify-center rounded-lg border" style={{ backgroundColor: 'var(--theme-elevated)', borderColor: 'var(--theme-border)' }}>
              <Icon className="h-6 w-6" style={{ color }} aria-hidden="true" />
            </div>
            <div className="min-w-0">
              <div className="flex items-center justify-between gap-2 text-sm">
                <span className="truncate text-gray-300">{item.level}</span>
                <span className="font-medium" style={{ color }}>{percentage.toFixed(0)}%</span>
              </div>
              <div className="mt-1 h-3 overflow-hidden rounded-full" style={{ backgroundColor: 'var(--theme-chart-track)' }}>
                <div className="h-full rounded-full transition-all duration-1000" style={{ width: `${percentage}%`, backgroundColor: color }} />
              </div>
            </div>
            <span className="text-xs text-gray-500">{item.count}</span>
          </div>
        );
      })}
    </div>
  );
}

export default function Satisfaction() {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [search, setSearch] = useState('');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const [satisfactionLevel, setSatisfactionLevel] = useState('');
  const [category, setCategory] = useState('');
  const [agent, setAgent] = useState('');
  const [priority, setPriority] = useState('');
  const [agentTopN, setAgentTopN] = useState(5);
  const [clientTopN, setClientTopN] = useState(5);
  const [sort, setSort] = useState<SatisfactionTicketQuery['sort']>('predictedSatisfaction');
  const [sortDirection, setSortDirection] = useState<SatisfactionTicketQuery['sortDirection']>('asc');
  const [selectedTicket, setSelectedTicket] = useState<SatisfactionTicketItem | null>(null);
  const [dashboardRunId, setDashboardRunId] = useState<string | undefined>(undefined);

  const loadDashboard = useCallback(
    (signal: AbortSignal, reason: 'load' | 'interval' | 'visibility' | 'manual') => {
      const refreshRun = reason !== 'load';
      return predictionsApi.getSatisfactionDashboard({
        page: refreshRun ? 1 : page,
        pageSize,
        search: debouncedSearch || undefined,
        satisfactionLevel: satisfactionLevel || undefined,
        category: category || undefined,
        agent: agent || undefined,
        priority: priority || undefined,
        sort,
        sortDirection,
        dashboardRunId: refreshRun ? undefined : dashboardRunId,
      }, signal);
    },
    [agent, category, dashboardRunId, debouncedSearch, page, pageSize, priority, satisfactionLevel, sort, sortDirection],
  );
  const {
    data: dashboard,
    error,
    isRefreshing: loading,
  } = useDashboardRefresh(loadDashboard, {
    refreshIntervalMs: DASHBOARD_REFRESH_INTERVALS_MS.satisfaction,
    getErrorMessage: (err) => apiErrorMessage(err, 'Erreur lors du chargement du dashboard Satisfaction.'),
  });

  useEffect(() => {
    if (dashboard?.dashboardRunId && dashboard.dashboardRunId !== dashboardRunId) {
      setDashboardRunId(dashboard.dashboardRunId);
    }
  }, [dashboard, dashboardRunId]);

  useEffect(() => {
    if (dashboard) {
      setPage((current) => current === dashboard.riskTickets.page ? current : dashboard.riskTickets.page);
    }
  }, [dashboard]);

  useEffect(() => {
    const nextSearch = search.trim();
    if (nextSearch === debouncedSearch) return undefined;

    const timer = window.setTimeout(() => {
      setDashboardRunId(undefined);
      setDebouncedSearch(nextSearch);
      setPage(1);
    }, 300);
    return () => window.clearTimeout(timer);
  }, [debouncedSearch, search]);

  const updateFilter = (setter: (value: string) => void, value: string) => {
    setter(value);
    setDashboardRunId(undefined);
    setPage(1);
  };

  const categoryData = useMemo(() => {
    const items = dashboard?.byCategory ?? [];
    return {
      labels: items.map((item) => item.name),
      datasets: [{
        label: 'Satisfaction moyenne prédite',
        data: items.map((item) => finiteOrNull(item.averagePredictedSatisfaction)),
        borderColor: chartOrangePalette.primary,
        backgroundColor: 'rgba(240, 90, 40, 0.25)',
        hoverBackgroundColor: chartOrangePalette.primary,
        borderWidth: 2,
        fill: true,
      }],
    };
  }, [dashboard]);

  const agentData = useMemo(() => {
    const items = [...(dashboard?.byAgent ?? [])]
      .sort((left, right) =>
        (right.averagePredictedSatisfaction ?? 0) - (left.averagePredictedSatisfaction ?? 0)
        || left.name.localeCompare(right.name),
      )
      .slice(0, agentTopN);
    return {
      labels: items.map((item) => item.name),
      datasets: [{
        label: 'Satisfaction moyenne prédite',
        data: items.map((item) => finiteOrNull(item.averagePredictedSatisfaction)),
        backgroundColor: chartOrangePalette.primary,
        hoverBackgroundColor: chartOrangePalette.primary,
        borderRadius: 8,
      }],
    };
  }, [agentTopN, dashboard]);

  const clientTrendItems = useMemo(
    () => [...(dashboard?.clientTrends.clients ?? [])]
      .sort((left, right) =>
        Math.abs(right.changeInAverage) - Math.abs(left.changeInAverage)
        || left.clientName.localeCompare(right.clientName, 'fr-FR', { sensitivity: 'base' }),
      )
      .slice(0, clientTopN),
    [clientTopN, dashboard],
  );
  const clientTrendData = useMemo<ChartData<'bar'>>(() => ({
    labels: clientTrendItems.map((client) => client.clientName),
    datasets: [{
      label: 'Évolution moyenne (points)',
      data: clientTrendItems.map((client) => finiteOrNull(client.changeInAverage)),
      backgroundColor: clientTrendItems.map((client) => client.changeInAverage < 0 ? chartOrangePalette.dark : chartOrangePalette.primary),
      borderRadius: 6,
    }],
  }), [clientTrendItems]);
  const clientTrendOptions = useMemo<ChartOptions<'bar'>>(() => ({
    ...sharedHorizontalBarOptions,
    indexAxis: 'y',
    plugins: {
      ...sharedHorizontalBarOptions.plugins,
      legend: { display: false },
      tooltip: {
        ...sharedHorizontalBarOptions.plugins.tooltip,
        callbacks: {
          ...sharedHorizontalBarOptions.plugins.tooltip.callbacks,
          title: (items) => items[0] ? clientTrendItems[items[0].dataIndex]?.clientName ?? '' : '',
          label: (context) => {
            const client = clientTrendItems[context.dataIndex];
            if (!client) return '';
            const change = client.changeInAverage;
            return [
              `Évolution : ${change > 0 ? '+' : ''}${change.toFixed(2)} pts`,
              `Moyenne : ${client.previousAverage.toFixed(2)} → ${client.recentAverage.toFixed(2)} / 5`,
              `Notes : ${client.previousNoteCount} précédentes · ${client.recentNoteCount} récentes`,
            ];
          },
        },
      },
    },
    scales: {
      ...sharedHorizontalBarOptions.scales,
      x: {
        ...sharedHorizontalBarOptions.scales.x,
        title: { display: true, text: 'Évolution moyenne (points)', color: '#9ca3af' },
        ticks: {
          ...sharedHorizontalBarOptions.scales.x.ticks,
          callback: (value) => `${Number(value) > 0 ? '+' : ''}${Number(value).toFixed(1)}`,
        },
        grid: {
          ...sharedHorizontalBarOptions.scales.x.grid,
          color: (context) => Number(context.tick.value) === 0 ? 'rgba(255,255,255,.55)' : 'rgba(203, 213, 225, 0.12)',
        },
      },
    },
  }), [clientTrendItems]);

  const monthlyForecastData = useMemo(() => {
    const historyByMonth = new Map(
      (dashboard?.actualVsPredicted ?? [])
        .filter((point) => {
          const actual = finiteOrNull(point.actual);
          return isMonthKey(point.period) && actual !== null && actual >= 1 && actual <= 5;
        })
        .map((point) => [point.period, point]),
    );
    const candidateForecastPoints = dashboard
      ? getValidForecastPoints(dashboard.monthlyForecast, 1, 5)
      : null;
    const lastHistoricalMonth = [...historyByMonth.keys()].sort().pop();
    const forecastPoints = candidateForecastPoints
      && (!lastHistoricalMonth || dashboard?.monthlyForecast.lastObservedMonth === lastHistoricalMonth)
      && candidateForecastPoints.every((point) => !historyByMonth.has(point.month))
      ? candidateForecastPoints
      : null;
    const monthKeys = buildMonthTimeline([
      ...historyByMonth.keys(),
      ...(forecastPoints ?? []).map((point) => point.month),
    ]);
    const labels = monthKeys.map(formatMonthKey);
    const historicalCounts = new Map(
      [...historyByMonth]
        .filter(([, point]) => point.actualCount > 0)
        .map(([month, point]) => [month, point.actualCount]),
    );
    const monthlyOptions = createMonthlyChartOptions(
      monthKeys,
      labels,
      forecastPoints ?? [],
      historicalCounts,
      1,
      5,
      (value) => `${new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 1 }).format(value)} / 5`,
    );
    const forecastByMonth = new Map((forecastPoints ?? []).map((point) => [point.month, point]));
    return {
      labels,
      datasets: [
        {
          label: 'Historique observé — mois complets',
          data: monthKeys.map((month) => historyByMonth.get(month)?.actual ?? null),
          borderColor: monthlyObservedColor,
          backgroundColor: monthlyObservedBackgroundColor,
          pointBackgroundColor: monthlyObservedColor,
          tension: 0.25,
          fill: false,
          spanGaps: false,
        },
        ...(forecastPoints ? [{
          label: 'Prévision statistique mensuelle',
          data: monthKeys.map((month) => forecastByMonth.get(month)?.value ?? null),
          borderColor: monthlyForecastColor,
          backgroundColor: monthlyForecastBackgroundColor,
          pointBackgroundColor: monthlyForecastColor,
          pointRadius: 5,
          borderDash: [6, 5],
          tension: 0,
          fill: false,
          spanGaps: false,
        }] : []),
      ],
      options: monthlyOptions,
      forecastAvailable: forecastPoints !== null,
      hasHistorical: historyByMonth.size > 0,
    };
  }, [dashboard]);
  const matrixRows = useMemo(() => {
    const rows = ['Très insatisfait', 'Insatisfait', 'Neutre', 'Satisfait', 'Très satisfait'];
    const map = new Map<string, number>();
    for (const item of dashboard?.satisfactionByPriority ?? []) {
      map.set(`${item.satisfactionLevel}|${item.priority}`, item.count);
    }
    return rows.map((level) => ({
      level,
      values: priorityOrder.map((priority) => map.get(`${level}|${priority}`) ?? 0),
    }));
  }, [dashboard]);
  const trend = dashboard?.kpis?.trend ?? 'InsufficientData';
  const levels = dashboard?.distribution.map((item) => item.level) ?? [];
  const categories = dashboard?.byCategory.map((item) => item.name) ?? [];
  const agents = dashboard?.byAgent.map((item) => item.name) ?? [];
  const riskPage = dashboard?.riskTickets;
  const hasDashboardData = dashboard != null && dashboard.kpis.ticketsAnalyzed > 0;
  const dataContract = dashboard
    ? buildSatisfactionDashboardDataContract(dashboard)
    : null;
  const distributionData = dashboard
    ? buildSatisfactionDistributionData([...dashboard.predictionDistribution].sort((left, right) =>
      satisfactionLevelOrder.indexOf(left.level) - satisfactionLevelOrder.indexOf(right.level),
    ))
    : null;
  const scoreBinData = useMemo(
    () => dashboard ? buildSatisfactionScoreData(dashboard.scoreDistribution) : null,
    [dashboard],
  );
  const scoreDistributionChartData = useMemo<ChartData<'doughnut'>>(() => ({
    labels: scoreBinData?.labels ?? [],
    datasets: [{
      label: 'Tickets',
      data: scoreBinData?.values ?? [],
      backgroundColor: (scoreBinData?.labels ?? []).map((_, index) =>
        scoreDistributionColors[index % scoreDistributionColors.length],
      ),
      borderColor: '#141414',
      borderWidth: 2,
      hoverOffset: 8,
    }],
  }), [scoreBinData]);
  const initialLoading = loading && dashboard == null;
  const monthlyForecastEmptyState = (
    <div role="status" className="flex h-full items-center justify-center px-4 text-center text-sm text-gray-500">
      {dashboard?.monthlyForecast.isAvailable
        ? 'Aucune observation historique valide à afficher. Prévision indisponible : mois cible ou métadonnées invalides.'
        : `Aucune observation historique valide à afficher. ${dashboard?.monthlyForecast.unavailableReason ?? 'Prévision statistique mensuelle indisponible.'}`}
    </div>
  );

  return (
    <div className="flex flex-col gap-6">
      {dashboard?.isPartialResult && <div role="status" className="bg-[#24130c] border border-[#7c2d12] text-[#f97316] p-4 rounded-xl text-sm">Résultat partiel : {dashboard.failedPredictions} prédiction(s) n’ont pas abouti sur {dashboard.totalEligible} ticket(s) éligible(s).</div>}
      <div className="flex flex-col md:flex-row items-start md:items-center justify-between gap-4">
        <div>
          <h1 className="flex items-center gap-2 text-2xl font-bold text-white">
            <Heart className="h-7 w-7 text-orange-400" /> Satisfaction historique et prédictive
          </h1>
          <p className="text-sm text-gray-400">Notes historiques enregistrées et analyse prédictive des tickets ouverts.</p>
        </div>

      </div>

      {error && (
        <div className="flex items-center gap-3 rounded-xl border border-red-500/30 bg-red-500/10 p-4 text-sm text-red-200">
          <AlertCircle className="h-5 w-5 shrink-0" />
          <span>{error}{dashboard ? ' Les données précédentes sont conservées.' : ''}</span>
        </div>
      )}
      {dataContract && (
        <div
          data-testid="satisfaction-population-contract"
          data-predictions={dataContract.predictionPopulationCount}
          data-risk-tickets={dataContract.riskTicketCount}
          data-distribution-total={dataContract.predictionDistributionTotal}
          data-distribution-label-count={distributionData?.labels.length}
          data-distribution-values={distributionData?.values.join(',')}
          data-score-bin-total={dataContract.scoreBinTotal}
          data-score-label-count={scoreBinData?.labels.length}
          data-score-bin-values={scoreBinData?.values.join(',')}
          data-prediction-rows={dataContract.predictionRowsCount}
          data-risk-table-rows={dataContract.riskTableRowsCount}
          hidden={dataContract.isConsistent}
          aria-hidden={dataContract.isConsistent ? 'true' : undefined}
          role={dataContract.isConsistent ? undefined : 'alert'}
          className={dataContract.isConsistent
            ? 'hidden'
            : 'rounded-xl border border-red-500/30 bg-red-500/10 p-4 text-sm text-red-200'}
        >
          {!dataContract.isConsistent &&
            'Incohérence du contrat Satisfaction : les totaux de population, distribution, scores ou table à risque ne concordent pas.'}
        </div>
      )}

      {initialLoading ? (
        <div className="glass-panel p-8 text-sm text-gray-400">Chargement du dashboard de satisfaction…</div>
      ) : dashboard ? (
        <div className="flex flex-col gap-6">
          <Reveal className="order-1">
          <section id="satisfaction-kpis" aria-labelledby="satisfaction-kpis-title" className="scroll-mt-24">
          <SectionHeading id="satisfaction-kpis-title" title="Synthèse de satisfaction" className="mb-3" />
          <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 md:grid-cols-3 xl:grid-cols-6">
            <Kpi Icon={Gauge} label="Prédictions de satisfaction" value={<AnimatedKpiValue value={dataContract?.predictionPopulationCount ?? null} formatter={(value) => Math.round(value).toLocaleString('fr-FR')} />} detail={`${dashboard.successfulPredictions} résultat(s) valide(s) sur ${dashboard.totalEligible} ticket(s) ouvert(s)`} />
            <Kpi Icon={Star} label="Satisfaction moyenne prédite" value={<AnimatedKpiValue value={dashboard.kpis.averagePredictedSatisfaction} formatter={(value) => `${value.toFixed(1)} / 5`} />} detail="Score moyen sur 5" />
            <Kpi Icon={ShieldAlert} label="Satisfaction faible prédite" value={<AnimatedKpiValue value={dashboard.kpis.lowSatisfactionTickets} formatter={(value) => Math.round(value).toLocaleString('fr-FR')} />} detail={formatPercent(dashboard.kpis.lowSatisfactionRate)} />
            <Kpi Icon={AlertCircle} label="Tickets prédits à risque d'insatisfaction" value={<AnimatedKpiValue value={dashboard.kpis.atRiskTickets} formatter={(value) => Math.round(value).toLocaleString('fr-FR')} />} detail="Sous le seuil métier appliqué aux scores prédits" />
            <Kpi
              Icon={TrendingUp}
              label="Écart prédiction - historique réel"
              value={<AnimatedKpiValue value={dashboard.kpis.meanSatisfactionGap} formatter={(value) => `${value >= 0 ? '+' : ''}${value.toFixed(2)} pts`} />}
              detail="Moyenne prédite - notes réelles valides des 3 derniers mois clôturés"
            />
            <Kpi Icon={trend === 'Improving' ? ArrowUpRight : trend === 'Declining' ? TrendingDown : Users} label="Tendance prédite vs historique réel" value={trendLabelMap[trend] ?? 'Données insuffisantes'} detail="Comparaison du score prédit aux notes réelles valides des trois derniers mois clôturés" />
          </div>
          </section>
          </Reveal>

          <Reveal className="order-3">
          <section id="satisfaction-predictions" aria-labelledby="satisfaction-predictions-title" className="scroll-mt-24">
          <SectionHeading id="satisfaction-predictions-title" title="Portrait de satisfaction prévisionnelle" className="mb-3" />
          <div className="grid grid-cols-1 gap-5 xl:grid-cols-2">
            {dataContract?.isConsistent && (
              <>
                <ChartCard id="satisfaction-level-distribution" delay={0} title="Distribution des niveaux de satisfaction prédits" question="Quel niveau est le plus souvent prédit ?">
                  <SatisfactionLevels items={dashboard.predictionDistribution} sourcePopulation={dataContract.predictionPopulationCount} />
                </ChartCard>
                <ChartCard
                  id="satisfaction-score-distribution"
                  delay={120}
                  title="Distribution des scores prédits"
                  question="Comment se répartissent les scores du modèle sur l’échelle de satisfaction de 1 à 5 ?"
                >
                  {scoreBinData && scoreBinData.total > 0 ? (
                    <div
                      className="h-full w-full"
                      data-testid="satisfaction-score-chart-data"
                      data-labels={scoreBinData.labels.join('|')}
                      data-values={scoreBinData.values.join(',')}
                      data-total={scoreBinData.total}
                    >
                      <Doughnut data={scoreDistributionChartData} options={sharedDonutOptions} updateMode="none" />
                    </div>
                  ) : (
                    <p role="status" className="flex h-[240px] items-center justify-center text-sm text-gray-400">
                      Aucune distribution de scores prédits disponible.
                    </p>
                  )}
                </ChartCard>
                <ChartCard id="satisfaction-category" delay={240} title="Satisfaction prédite par catégorie" question="Quelles catégories ont la meilleure satisfaction ?">
                  <Bar data={categoryData} options={categoryChartOptions} updateMode="none" />
                </ChartCard>
                <ChartCard
                  id="satisfaction-agent"
                  delay={360}
                  title="Satisfaction prédite par agent"
                  question="Quels agents ont les meilleurs ou les plus faibles scores ?"
                  controls={<label className="shrink-0 text-xs text-gray-400">Top N <input aria-label="Top N satisfaction par agent" type="number" min="1" max="100" value={agentTopN} onChange={(event) => setAgentTopN(Math.min(100, Math.max(1, Number(event.target.value) || 1)))} className="ml-1 w-16 rounded-lg border border-white/10 bg-[#101010] px-2 py-1 text-sm text-white focus:border-orange-500 focus:outline-none" /></label>}
                >
                  <div className="h-full" style={{ minWidth: `${Math.max(300, agentData.labels.length * 52)}px` }}>
                    <Bar data={agentData} options={agentChartOptions} updateMode="none" />
                  </div>
                </ChartCard>
              </>
            )}
          </div>
          </section>
          </Reveal>

          <Reveal className="order-4">
          <section id="satisfaction-prediction-analysis" aria-labelledby="satisfaction-prediction-analysis-title" className="scroll-mt-24">
          <SectionHeading id="satisfaction-prediction-analysis-title" title="Interactions et comparaison des résultats" className="mb-3" />
          <div className="grid grid-cols-1 gap-5 xl:grid-cols-2">
            {dataContract?.isConsistent ? (
              <>
                <ChartCard
                  id="satisfaction-priority"
                  title="Satisfaction prédite × priorité"
                  question="Quelles priorités concentrent les tickets avec les scores prédits les plus faibles ?"
                  deferContent={false}
                >
                  <InteractivePriorityHeatmap
                    rowLabel="Satisfaction prédite"
                    rows={satisfactionLevelOrder.map((label) => ({ key: label, label }))}
                    columns={priorityOrder.map((key) => ({ key, label: formatPriorityLabel(key) }))}
                    cells={matrixRows.flatMap((row) => row.values.map((count, index) => ({ rowKey: row.level, columnKey: priorityOrder[index], count })))}
                  />
                </ChartCard>
                <ChartCard
                  id="satisfaction-client-trends"
                  delay={120}
                  title="Évolution des notes par client"
                  question="Quelles moyennes ont le plus évolué ? Une valeur négative indique une baisse, une positive une hausse."
                  controls={<label className="shrink-0 text-xs text-gray-400">Top N <input aria-label="Top N évolution par client" type="number" min="1" max="20" value={clientTopN} onChange={(event) => setClientTopN(Math.min(20, Math.max(1, Number(event.target.value) || 1)))} className="ml-1 w-16 rounded-lg border border-white/10 bg-[#101010] px-2 py-1 text-sm text-white focus:border-orange-500 focus:outline-none" /></label>}
                  footer={`Notes réelles de tickets clôturés : ${formatMonthWindow(dashboard.clientTrends.previousPeriodStart, dashboard.clientTrends.periodMonths)} comparé à ${formatMonthWindow(dashboard.clientTrends.recentPeriodStart, dashboard.clientTrends.periodMonths)}. ${dashboard.clientTrends.clients.length} client(s) comparé(s), avec au moins ${dashboard.clientTrends.minimumNotesPerPeriod} notes valides par période. Comparaison descriptive, non causale.`}
                >
                  {dashboard.clientTrends.clients.length > 0 ? (
                    <div
                      className="h-full w-full"
                      data-testid="satisfaction-client-trends-data"
                      data-previous-period={formatMonthWindow(dashboard.clientTrends.previousPeriodStart, dashboard.clientTrends.periodMonths)}
                      data-recent-period={formatMonthWindow(dashboard.clientTrends.recentPeriodStart, dashboard.clientTrends.periodMonths)}
                      data-minimum-notes={dashboard.clientTrends.minimumNotesPerPeriod}
                      data-client-count={dashboard.clientTrends.clients.length}
                    >
                      <Bar data={clientTrendData} options={clientTrendOptions} updateMode="none" />
                    </div>
                  ) : (
                    <p role="status" className="flex h-[240px] items-center justify-center text-center text-sm text-gray-400">
                      Aucun client ne dispose d’au moins {dashboard.clientTrends.minimumNotesPerPeriod} notes valides dans chacune des deux périodes de trois mois.
                    </p>
                  )}
                </ChartCard>
              </>
            ) : (
              <div className={`${cardClass} scroll-mt-24`}>
                <h3 className="text-lg font-semibold text-white">Analyse indisponible</h3>
                <p className="mt-2 text-sm text-gray-400">Cette section sera disponible lorsque les données de prédiction seront cohérentes.</p>
              </div>
            )}
          </div>
          </section>
          </Reveal>

          <Reveal className="order-5">
          <section id="satisfaction-history" aria-labelledby="satisfaction-history-title" className="scroll-mt-24">
          <SectionHeading id="satisfaction-history-title" title="Tendances historiques" className="mb-3" />
          <div className="grid grid-cols-1 gap-5">
            <ChartCard
              id="satisfaction-monthly-history"
              delay={0}
              title="Historique complet et prévision statistique mensuelle"
              question="Ligne pleine : notes des mois civils terminés, groupées par mois de fermeture. Ligne pointillée : prévision statistique du mois cible."
              placeholder={!monthlyForecastData.forecastAvailable && !monthlyForecastData.hasHistorical
                ? monthlyForecastEmptyState
                : undefined}
            >
              {(monthlyForecastData.forecastAvailable || monthlyForecastData.hasHistorical) && (
                <div className="flex h-full min-h-0 flex-col">
                  <TimelineChart data={monthlyForecastData} options={monthlyForecastData.options} label="Tendance de satisfaction" periodUnit="month" />
                  {!monthlyForecastData.forecastAvailable && <p role="status" className="mt-2 shrink-0 text-xs text-primary">{dashboard.monthlyForecast.isAvailable ? 'Prévision indisponible : mois cible ou métadonnées invalides.' : dashboard.monthlyForecast.unavailableReason ?? 'Prévision mensuelle indisponible.'}</p>}
                </div>
              ) || monthlyForecastEmptyState}
            </ChartCard>
          </div>
          </section>
          </Reveal>

          <section id="satisfaction-ticket-review" aria-labelledby="satisfaction-ticket-review-title" className="order-6 scroll-mt-24 flex flex-col gap-4">
          <SectionHeading id="satisfaction-ticket-review-title" title="Tickets à examiner" />
          <Reveal className="order-6">
          <div id="satisfaction-filters" className={`${cardClass} mt-0 scroll-mt-24`} aria-busy={loading}>
            <div className="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-4">
              <label className="text-xs text-gray-400">
                Recherche ticket/client
                <input
                  aria-label="Recherche des tickets de satisfaction"
                  value={search}
                  onChange={(event) => updateFilter(setSearch, event.target.value)}
                  className={filterControlClass}
                  placeholder="Référence, n° de ticket ou client"
                />
              </label>
              <label className="text-xs text-gray-400">
                Niveau
                <select value={satisfactionLevel} onChange={(event) => updateFilter(setSatisfactionLevel, event.target.value)} className={filterControlClass}>
                  <option value="">Tous les niveaux</option>
                  {levels.map((level) => <option key={level} value={level}>{level}</option>)}
                </select>
              </label>
              <label className="text-xs text-gray-400">
                Catégorie
                <select value={category} onChange={(event) => updateFilter(setCategory, event.target.value)} className={filterControlClass}>
                  <option value="">Toutes les catégories</option>
                  {categories.map((value) => <option key={value} value={value}>{value}</option>)}
                </select>
              </label>
              <label className="text-xs text-gray-400">
                Agent
                <select value={agent} onChange={(event) => updateFilter(setAgent, event.target.value)} className={filterControlClass}>
                  <option value="">Tous les agents</option>
                  {agents.map((value) => <option key={value} value={value}>{value}</option>)}
                </select>
              </label>
              <label className="text-xs text-gray-400">
                Priorité
                <select value={priority} onChange={(event) => updateFilter(setPriority, event.target.value)} className={filterControlClass}>
                  <option value="">Toutes les priorités</option>
                  {['Low', 'Medium', 'High', 'Critical'].map((value) => <option key={value} value={value}>{formatPriorityLabel(value)}</option>)}
                </select>
              </label>
              <label className="text-xs text-gray-400">
                Trier par
                <select value={sort} onChange={(event) => { setDashboardRunId(undefined); setSort(event.target.value as SatisfactionTicketQuery['sort']); setPage(1); }} className={filterControlClass}>
                  <option value="predictedSatisfaction">Satisfaction prédite</option>
                  <option value="date">Date</option>
                </select>
              </label>
              <label className="text-xs text-gray-400">
                Ordre
                <select value={sortDirection} onChange={(event) => { setDashboardRunId(undefined); setSortDirection(event.target.value as SatisfactionTicketQuery['sortDirection']); setPage(1); }} className={filterControlClass}>
                  <option value="asc">Croissant</option>
                  <option value="desc">Décroissant</option>
                </select>
              </label>
              <label className="text-xs text-gray-400">
                Taille de page
                <select value={pageSize} onChange={(event) => { setDashboardRunId(undefined); setPageSize(Number(event.target.value)); setPage(1); }} className={filterControlClass}>
                  {[10, 20, 50, 100].map((value) => <option key={value} value={value}>{value}</option>)}
                </select>
              </label>
            </div>
          </div>
          </Reveal>

          <div id="satisfaction-risk-tickets" className="order-7 scroll-mt-24">
          {dataContract?.isConsistent && <Reveal className="order-7">
          <div
            className="glass-panel p-5"
            data-testid="satisfaction-risk-table"
            data-population="riskTickets"
            data-total-count={dashboard.riskTickets.totalCount}
            data-row-count={dashboard.riskTickets.items.length}
          >
            <div className="mb-4 flex items-center justify-between gap-3">
              <h2 className="text-lg font-semibold text-white">Tickets prédits à risque d'insatisfaction</h2>
              <span className="text-xs uppercase tracking-[0.12em] text-gray-400">{dashboard.riskTickets.totalCount} tickets</span>
            </div>
            {!hasDashboardData ? (
              <p className="text-sm text-gray-500">Aucune prédiction valide disponible.</p>
            ) : dashboard.riskTickets.items.length === 0 ? (
              <p className="text-sm text-gray-500">Aucun ticket à risque parmi les prédictions actuelles.</p>
            ) : (
              <div className="overflow-auto">
                <table className="min-w-full text-left text-sm text-gray-300">
                  <thead>
                    <tr className="border-b border-white/10 text-xs uppercase tracking-wider text-gray-400">
                      <th className="pb-2 pr-4">Ticket</th>
                      <th className="pb-2 pr-4">Date</th>
                      <th className="pb-2 pr-4">Client</th>
                      <th className="pb-2 pr-4">Catégorie</th>
                      <th className="pb-2 pr-4">Agent</th>
                      <th className="pb-2 pr-4">Priorité</th>
                      <th className="pb-2 pr-4">Prédiction</th>
                      <th className="pb-2 pr-4">Niveau</th>
                      <th className="pb-2 pr-4">Seuil</th>
                      <th className="pb-2 pr-4">Distance</th>
                    </tr>
                  </thead>
                  <tbody>
                    {dashboard.riskTickets.items.map((item: SatisfactionTicketItem) => (
                      <ClickableTicketTableRow
                        key={item.ticketId}
                        label={item.ticketReference || `#${item.ticketId}`}
                        onActivate={() => setSelectedTicket(item)}
                        className="border-b border-white/5 align-top"
                      >
                        <td className="py-2 pr-4 font-medium text-white">
                          <button
                            type="button"
                            className="text-left hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
                            aria-label={`Ouvrir les détails du ticket ${item.ticketReference || `#${item.ticketId}`}`}
                            onClick={() => setSelectedTicket(item)}
                          >
                            {item.ticketReference || `#${item.ticketId}`}
                          </button>
                        </td>
                        <td className="py-2 pr-4">{item.date ? formatDateInTimeZone(item.date) : 'N/A'}</td>
                        <td className="py-2 pr-4">{item.client}</td>
                        <td className="py-2 pr-4">{item.category}</td>
                        <td className="py-2 pr-4">{item.agent}</td>
                        <td className="py-2 pr-4">{formatPriorityLabel(item.priority)}</td>
                        <td className="py-2 pr-4">{formatScore(item.predictedSatisfaction)}</td>
                        <td className="py-2 pr-4">{item.satisfactionLevel}</td>
                        <td className="py-2 pr-4">{item.threshold.toFixed(1)}</td>
                        <td className="py-2 pr-4">{item.distanceToThreshold == null ? 'N/A' : item.distanceToThreshold.toFixed(2)}</td>
                      </ClickableTicketTableRow>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            {riskPage && riskPage.totalPages > 0 && (
              <div className="mt-4 flex flex-wrap items-center justify-between gap-3 text-sm text-gray-400">
                <span>Page {riskPage.page} / {riskPage.totalPages} — {riskPage.totalCount} tickets à risque</span>
                <div className="flex gap-2">
                  <button type="button" aria-label="Page précédente" onClick={() => setPage((current) => Math.max(1, current - 1))} disabled={riskPage.page <= 1 || loading} className="rounded-lg border border-white/10 p-2 transition hover:bg-white/10 disabled:opacity-40"><ChevronLeft className="h-4 w-4" /></button>
                  <span className="rounded-lg bg-white/5 px-3 py-2 text-xs text-gray-300">{riskPage.page} / {riskPage.totalPages}</span>
                  <button type="button" aria-label="Page suivante" onClick={() => setPage((current) => Math.min(riskPage.totalPages, current + 1))} disabled={riskPage.page >= riskPage.totalPages || loading} className="rounded-lg border border-white/10 p-2 transition hover:bg-white/10 disabled:opacity-40"><ChevronRight className="h-4 w-4" /></button>
                </div>
              </div>
            )}
          </div>
          </Reveal>}
          {!dataContract?.isConsistent && <Reveal className="order-7">
            <div className="glass-panel p-5">
              <h2 className="text-lg font-semibold text-white">Tickets prédits à risque d'insatisfaction</h2>
              <p className="mt-2 text-sm text-gray-400">Cette section sera disponible lorsque les données de prédiction seront cohérentes.</p>
            </div>
          </Reveal>}
          </div>
          </section>

          {selectedTicket && <TicketDetailsOverlay
            ariaLabel="Détails du ticket à risque d'insatisfaction"
            kicker="SmartTickets · Satisfaction prédite"
            title={selectedTicket.ticketReference || `Ticket #${selectedTicket.ticketId}`}
            subtitle={`#${selectedTicket.ticketId} · ${selectedTicket.satisfactionLevel}`}
            badge={<><span className="priority-stamp">RISQUE · {selectedTicket.satisfactionLevel}</span><span className="ticket-priority-caption">Priorité · {formatPriorityLabel(selectedTicket.priority)}</span></>}
            onDismiss={() => setSelectedTicket(null)}
          >
            <TicketDetailsFacts facts={[
              { label: 'Client', value: selectedTicket.client || 'Non renseigné', Icon: Building2 },
              { label: 'Catégorie', value: selectedTicket.category || 'Non renseignée', Icon: Tags },
              { label: 'Agent responsable', value: selectedTicket.agent || 'Non assigné', Icon: UserRound },
              { label: 'Priorité métier', value: formatPriorityLabel(selectedTicket.priority), Icon: CircleDot },
              { label: 'Date du ticket', value: selectedTicket.date ? formatDateInTimeZone(selectedTicket.date) : 'N/A', Icon: CalendarDays },
              { label: 'Note réellement enregistrée', value: formatScore(selectedTicket.actualSatisfaction), Icon: Smile },
              { label: 'Seuil de satisfaction', value: Number.isFinite(selectedTicket.threshold) ? `${selectedTicket.threshold.toFixed(1)} / 5` : 'N/A', Icon: ShieldAlert },
              { label: 'Distance au seuil', value: selectedTicket.distanceToThreshold == null || !Number.isFinite(selectedTicket.distanceToThreshold) ? 'N/A' : selectedTicket.distanceToThreshold.toFixed(2), Icon: Gauge },
            ]} />
            <TicketDetailsMetrics title="Indicateur de satisfaction" metrics={[{
              Icon: Smile,
              label: 'Satisfaction prédite',
              displayValue: formatScore(selectedTicket.predictedSatisfaction),
              rangeDescription: 'Score du modèle sur une échelle de 1 à 5; distinct de la note enregistrée.',
              value: selectedTicket.predictedSatisfaction == null || !Number.isFinite(selectedTicket.predictedSatisfaction) || selectedTicket.predictedSatisfaction < 1 || selectedTicket.predictedSatisfaction > 5 ? null : selectedTicket.predictedSatisfaction / 5 * 100,
            }]} />
            <p className="ticket-receipt-note">La prédiction décrit une estimation du modèle. La note enregistrée, lorsqu’elle existe, est affichée séparément et n’est pas calculée à partir de cette prédiction.</p>
          </TicketDetailsOverlay>}

          <Reveal className="order-8">
          <section id="satisfaction-model" aria-labelledby="satisfaction-model-title" className={`${cardClass} scroll-mt-24`}>
            <SectionHeading id="satisfaction-model-title" title="Performance du modèle" className="mb-4" />
            <div className="grid grid-cols-2 gap-4 md:grid-cols-4">
              <AnimatedGauge label="MAE" value={dashboard.modelPerformance?.mae ?? null} maximum={5} decimals={3} percentage={false} />
              <AnimatedGauge label="RMSE" value={dashboard.modelPerformance?.rmse ?? null} maximum={5} decimals={3} percentage={false} />
              <AnimatedGauge label="R²" value={dashboard.modelPerformance?.r2 ?? null} maximum={1} decimals={3} percentage={false} />
              <AnimatedGauge label="ValidationSamples" value={dashboard.modelPerformance?.validationSamples ?? null} maximum={Math.max(1, dashboard.modelPerformance?.validationSamples ?? 1)} decimals={0} percentage={false} />
            </div>
          </section>
          </Reveal>
        </div>
      ) : (
        <div className="glass-panel p-8 text-sm text-gray-500">Aucune donnée satisfaisante disponible.</div>
      )}
    </div>
  );
}
