import { ReactNode, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Bar, Chart, Doughnut } from 'react-chartjs-2';
import {
  ArcElement, BarElement, CategoryScale, Chart as ChartJS, Filler, Legend, LineController,
  LineElement, LinearScale, PointElement, Tooltip, ChartData,
} from 'chart.js';
import {
  Activity, AlertCircle, AlertTriangle, CheckCircle2, Clock3,
  RefreshCw, Ticket, Users,
} from 'lucide-react';
import { getAnalyticsDashboard } from '../../api/analyticsApi';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import { AnalyticsDashboardRequest } from '../../types/analytics';
import { donutSelectionPlugin, sharedDonutOptions } from '../../components/analytics/chartPlugins';
import { chartOrangePalette } from '../../components/analytics/chartOptions';
import InteractivePriorityHeatmap from '../../components/analytics/InteractivePriorityHeatmap';
import SectionHeading from '../../components/analytics/SectionHeading';
import TimelineChart from '../../components/analytics/TimelineChart';
import { useViewportVisible } from '../../components/analytics/useViewportVisible';
import { DASHBOARD_REFRESH_INTERVALS_MS, useDashboardRefresh } from '../../hooks/useDashboardRefresh';
import { formatDateTimeInTimeZone } from '../../utils/dateFormatting';

ChartJS.register(ArcElement, BarElement, CategoryScale, Filler, LinearScale, LineController, LineElement, PointElement, Tooltip, Legend);

const cardClass = 'glass-panel p-5';
const inputClass = 'rounded-lg border border-white/10 bg-[#101010] px-3 py-2 text-sm text-white transition-colors focus:border-orange-500 focus:outline-none focus:ring-2 focus:ring-orange-500/30';
const orange = chartOrangePalette.primary;
const orangeSegment = 'rgba(240, 90, 40, 0.72)';
const distributionColors = [
  chartOrangePalette.primary,
  chartOrangePalette.secondary,
  chartOrangePalette.light,
  chartOrangePalette.deep,
  chartOrangePalette.dark,
  '#6b2612',
  '#a43b18',
] as const;
const distributionColorByLabel: Record<string, string> = {
  Nouveau: chartOrangePalette.primary,
  'En attente': chartOrangePalette.secondary,
  Rejeté: chartOrangePalette.dark,
  Ouvert: '#e15322',
  'En pause': chartOrangePalette.deep,
  Clos: chartOrangePalette.light,
  Réservé: '#6b2612',
  Faible: chartOrangePalette.deep,
  Moyenne: chartOrangePalette.secondary,
  Haute: chartOrangePalette.primary,
  Critique: chartOrangePalette.dark,
  HelpDesk: chartOrangePalette.primary,
  Développement: chartOrangePalette.secondary,
  Infrastructure: chartOrangePalette.deep,
};
const muted = '#cbd5e1';
const grid = 'rgba(203, 213, 225, 0.12)';
const chartOptions = {
  responsive: true,
  maintainAspectRatio: false,
  animation: {
    duration: 900,
    easing: 'easeOutQuart' as const,
    delay: (context: { type: string; mode: string; dataIndex?: number }) =>
      context.type === 'data' && context.mode === 'default' ? (context.dataIndex ?? 0) * 45 : 0,
  },
  animations: { x: { from: 0 } },
  interaction: { mode: 'index' as const, intersect: false },
  transitions: {
    active: { animation: { duration: 0 } },
  },
  plugins: {
    legend: { labels: { color: '#e2e8f0', boxWidth: 12, font: { size: 11 } } },
    tooltip: {
      backgroundColor: '#171717',
      titleColor: '#fff',
      bodyColor: '#e2e8f0',
      displayColors: false,
      position: 'nearest' as const,
      yAlign: 'bottom' as const,
      caretPadding: 8,
      callbacks: {
        label: (context: { formattedValue: string; dataset: { label?: string; yAxisID?: string } }) =>
          `${context.formattedValue}${context.dataset.yAxisID === 'y1' ? '%' : context.dataset.label?.includes('(%)') ? '%' : ''}`,
      },
    },
  },
  scales: {
    x: { ticks: { color: muted, font: { size: 11 }, padding: 6, maxRotation: 35, autoSkip: true, maxTicksLimit: 8 }, grid: { color: grid } },
    y: { ticks: { color: muted, font: { size: 11 }, padding: 6 }, grid: { color: grid } },
  },
};

const lineChartOptions = {
  ...chartOptions,
  animations: { y: { from: 0 } },
};

const agentChartOptions = {
  ...chartOptions,
  interaction: { mode: 'nearest' as const, intersect: true },
  scales: {
    ...chartOptions.scales,
    x: { ...chartOptions.scales.x, ticks: { ...chartOptions.scales.x.ticks, autoSkip: false, maxRotation: 60, minRotation: 45 } },
  },
};

const horizontalChartOptions = {
  ...chartOptions,
  indexAxis: 'y' as const,
  interaction: { mode: 'nearest' as const, intersect: true },
  scales: {
    ...chartOptions.scales,
    y: { ...chartOptions.scales.y, ticks: { ...chartOptions.scales.y.ticks, autoSkip: false } },
  },
};

const contributionChartOptions = {
  ...chartOptions,
  animation: { duration: 650, easing: 'easeOutQuart' as const },
  animations: { y: { from: 0 } },
  scales: {
    ...chartOptions.scales,
    y: {
      ...chartOptions.scales.y,
      beginAtZero: true,
      title: { display: true, text: 'Tickets', color: '#cbd5e1' },
    },
    y1: {
      position: 'right' as const,
      beginAtZero: true,
      max: 100,
      display: false,
      grid: { drawOnChartArea: false },
      ticks: {
        display: false,
        callback: (value: string | number) => `${value}%`,
      },
    },
  },
};

const simpleDonutOptions = {
  ...sharedDonutOptions,
};
const reportDonutOptions = {
  ...simpleDonutOptions,
  plugins: {
    ...simpleDonutOptions.plugins,
    legend: {
      ...simpleDonutOptions.plugins.legend,
      position: 'right' as const,
      labels: {
        ...simpleDonutOptions.plugins.legend.labels,
        boxWidth: 14,
        padding: 12,
        font: { size: 12 },
      },
    },
  },
};
ChartJS.register(donutSelectionPlugin);

const formatValue = (value: number | null, suffix = '') =>
  value == null ? '—' : `${value.toLocaleString(undefined, { maximumFractionDigits: 1 })}${suffix}`;
const formatPercent = (value: number | null) =>
  value == null ? '—' : `${(value * 100).toFixed(1)}%`;

function defaultTrendPeriod(now = new Date()): Pick<AnalyticsDashboardRequest, 'from' | 'to' | 'granularity'> {
  const dateParts = new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Africa/Tunis',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).formatToParts(now);
  const parts = Object.fromEntries(dateParts.map(({ type, value }) => [type, value]));
  const year = Number(parts.year);
  const month = Number(parts.month);
  const start = new Date(Date.UTC(year, month - 12, 1));
  const formatDate = (date: Date) => `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}-${String(date.getUTCDate()).padStart(2, '0')}`;

  return {
    from: formatDate(start),
    to: `${parts.year}-${parts.month}-${parts.day}`,
    granularity: 'month',
  };
}

function initialDashboardFilters(): AnalyticsDashboardRequest {
  return {
    ...defaultTrendPeriod(),
    timezone: 'Africa/Tunis',
    topN: 5,
    includeOthers: true,
    distributionDimension: 'status',
  };
}

export function AnimatedNumber({ value, suffix = '' }: { value: number | null; suffix?: string }) {
  const [displayValue, setDisplayValue] = useState(0);
  const displayValueRef = useRef(0);
  const valueRef = useRef(value);
  valueRef.current = value;
  const displayValueLabel = value?.toLocaleString(undefined, { maximumFractionDigits: 1 }) ?? null;

  useEffect(() => {
    const targetValue = valueRef.current;
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (targetValue == null || reducedMotion) {
      const nextValue = targetValue ?? 0;
      displayValueRef.current = nextValue;
      setDisplayValue(nextValue);
      return undefined;
    }
    const startValue = displayValueRef.current;
    if (startValue === targetValue) return undefined;

    let frame = 0;
    const startedAt = performance.now();
    const duration = 700;
    const animate = (now: number) => {
      const progress = Math.min((now - startedAt) / duration, 1);
      const eased = 1 - ((1 - progress) ** 3);
      const nextValue = startValue + (targetValue - startValue) * eased;
      displayValueRef.current = nextValue;
      setDisplayValue(nextValue);
      if (progress < 1) frame = requestAnimationFrame(animate);
    };
    frame = requestAnimationFrame(animate);
    return () => cancelAnimationFrame(frame);
  }, [displayValueLabel]);

  return <>{value == null ? '—' : `${displayValue.toLocaleString(undefined, { maximumFractionDigits: 1 })}${suffix}`}</>;
}

function ScrollReveal({ children, className = '' }: { children: ReactNode; className?: string }) {
  const { ref, visible } = useViewportVisible<HTMLElement>();
  return <section ref={ref} className={`transition duration-700 ease-out motion-reduce:transform-none motion-reduce:transition-none ${visible ? 'translate-y-0 opacity-100' : 'translate-y-8 opacity-0'} ${className}`}>{children}</section>;
}

function ViewportDonut({ children }: { children: ReactNode }) {
  const { ref, visible } = useViewportVisible(0.2);
  return <div ref={ref} className="h-full">{visible ? children : null}</div>;
}

function ViewportChart({ children }: { children: ReactNode }) {
  const { ref, visible } = useViewportVisible(0.2);
  return <div ref={ref} className="h-full">{visible ? children : null}</div>;
}

function ViewportTrigger({ onVisible }: { onVisible: () => void }) {
  const ref = useRef<HTMLSpanElement>(null);

  useEffect(() => {
    const element = ref.current;
    if (!element) return undefined;
    const observer = new IntersectionObserver(([entry]) => {
      if (entry.isIntersecting) {
        onVisible();
        observer.disconnect();
      }
    }, { threshold: 0.2 });
    observer.observe(element);
    return () => observer.disconnect();
  }, [onVisible]);

  return <span ref={ref} className="pointer-events-none absolute h-px w-px" aria-hidden="true" />;
}

export default function DashboardAnalytics() {
  const [filters, setFilters] = useState<AnalyticsDashboardRequest>(initialDashboardFilters);
  const [requestFilters, setRequestFilters] = useState(filters);
  const [agentOptions, setAgentOptions] = useState<Array<{ agentId: number | null; label: string }>>([]);
  const [rangeVisible, setRangeVisible] = useState(false);
  const loadAnalytics = useCallback(
    (signal: AbortSignal) => getAnalyticsDashboard(requestFilters, signal),
    [requestFilters],
  );
  const {
    data: dashboard,
    error,
    isRefreshing: loading,
  } = useDashboardRefresh(loadAnalytics, {
    refreshIntervalMs: DASHBOARD_REFRESH_INTERVALS_MS.analytics,
    getErrorMessage: (err) => apiErrorMessage(err, 'Impossible de charger les données analytics.'),
  });
  const report = dashboard?.report ?? null;
  const reportWorkloadHasAgentIds = report?.workload.agents.every((item) => item.agentId !== undefined) ?? true;
  const workloadReport = reportWorkloadHasAgentIds ? report : null;
  const reportError = dashboard && !dashboard.report
    ? 'Les indicateurs enrichis sont indisponibles.'
    : report && !reportWorkloadHasAgentIds
      ? 'Certains agents ne peuvent pas être identifiés pour répartir les clôtures.'
    : null;
  const reportLoading = loading && dashboard === null;

  useEffect(() => {
    const timer = window.setTimeout(() => setRequestFilters(filters), 120);
    return () => window.clearTimeout(timer);
  }, [filters]);

  const updateFilter = <K extends keyof AnalyticsDashboardRequest>(
    key: K,
    value: AnalyticsDashboardRequest[K],
  ) => setFilters((current) => ({ ...current, [key]: value }));
  const updateTopN = (value: string) =>
    updateFilter('topN', Math.min(100, Math.max(1, Number(value) || 1)));

  const updatePeriod = (key: 'from' | 'to', value: string | undefined) =>
    setFilters((current) => ({
      ...current,
      [key]: value,
      granularity: 'month',
    }));
  const resetFilters = () => {
    const defaults = initialDashboardFilters();
    setFilters((current) => {
      const currentKeys = Object.keys(current);
      const defaultKeys = Object.keys(defaults) as Array<keyof AnalyticsDashboardRequest>;
      const unchanged = currentKeys.length === defaultKeys.length
        && defaultKeys.every((key) => current[key] === defaults[key]);
      return unchanged ? current : defaults;
    });
  };

  const selectedDistribution = dashboard?.distributions?.[filters.distributionDimension ?? 'status'] ?? dashboard?.distribution;
  const distributionChartData = useMemo(() => ({
    labels: selectedDistribution?.items.map((item) => item.label) ?? [],
    datasets: [{
      label: 'Tickets',
      data: selectedDistribution?.items.map((item) => item.count) ?? [],
      backgroundColor: selectedDistribution?.items.map((item, index) =>
        distributionColorByLabel[item.label] ?? distributionColors[index % distributionColors.length]) ?? [],
      borderColor: '#141414',
      borderWidth: 2,
      hoverOffset: 0,
    }],
  }), [selectedDistribution]);

  const donutOptions = useMemo(() => ({
      ...chartOptions,
      scales: undefined,
      ...sharedDonutOptions,
    plugins: {
      ...chartOptions.plugins,
      tooltip: {
        ...chartOptions.plugins.tooltip,
        displayColors: true,
        callbacks: {
          title: (items: Array<{ dataIndex: number }>) => selectedDistribution?.items[items[0]?.dataIndex]?.label ?? '',
          label: (context: { dataIndex: number }) => {
            const item = selectedDistribution?.items[context.dataIndex];
            return item ? [`${item.count.toLocaleString()} tickets`, `${item.percentage.toFixed(2)} %`] : '';
          },
        },
      },
      legend: {
        ...sharedDonutOptions.plugins.legend,
        position: 'bottom' as const,
      },
    },
    layout: { padding: { top: 12, right: 16, bottom: 8, left: 16 } },
  }), [selectedDistribution]);

  const flowData = useMemo(() => ({
    labels: dashboard?.flow.map((item) => item.period) ?? [],
    datasets: [
      { label: 'Créés', data: dashboard?.flow.map((item) => item.createdCount) ?? [], borderColor: chartOrangePalette.primary, backgroundColor: chartOrangePalette.primary, pointBackgroundColor: chartOrangePalette.primary, tension: 0.25 },
      { label: 'Clôturés', data: dashboard?.flow.map((item) => item.closedCount) ?? [], borderColor: chartOrangePalette.deep, backgroundColor: chartOrangePalette.deep, pointBackgroundColor: chartOrangePalette.deep, tension: 0.25 },
      { label: 'Solde net', data: dashboard?.flow.map((item) => item.netFlow) ?? [], borderColor: '#ff7445', backgroundColor: '#ff7445', pointBackgroundColor: '#ff7445', borderDash: [5, 5], tension: 0.25 },
    ],
  }), [dashboard]);

  const workloadAgents = useMemo(() => {
    const agents = new Map<string, {
      agentId: number | null;
      label: string;
      activeTickets: number;
      closedTickets: number | null;
    }>();

    for (const item of dashboard?.workload.agents ?? []) {
      const key = item.agentId === null ? 'unassigned' : `agent:${item.agentId}`;
      agents.set(key, {
        agentId: item.agentId,
        label: item.label,
        activeTickets: item.count,
        closedTickets: workloadReport ? 0 : null,
      });
    }

    for (const item of workloadReport?.workload.agents ?? []) {
      if (item.agentId === undefined) continue;
      const key = item.agentId === null ? 'unassigned' : `agent:${item.agentId}`;
      const current = agents.get(key);
      agents.set(key, {
        agentId: item.agentId,
        label: current?.label ?? item.label,
        activeTickets: current?.activeTickets ?? 0,
        closedTickets: (current?.closedTickets ?? 0) + item.closedTickets,
      });
    }

    return [...agents.values()].sort((left, right) =>
      (right.activeTickets + (right.closedTickets ?? 0)) -
        (left.activeTickets + (left.closedTickets ?? 0)) ||
      right.activeTickets - left.activeTickets ||
      (right.closedTickets ?? 0) - (left.closedTickets ?? 0) ||
      left.label.localeCompare(right.label));
  }, [dashboard, workloadReport]);
  useEffect(() => {
    const appliedAgentId = dashboard?.metadata.filters.agentId;
    if (appliedAgentId !== undefined && appliedAgentId !== null && appliedAgentId !== '') return;

    setAgentOptions(workloadAgents.map(({ agentId, label }) => ({ agentId, label })));
  }, [dashboard, workloadAgents]);
  const selectableAgents = agentOptions.length > 0 ? agentOptions : workloadAgents;

  const workloadData = useMemo(() => ({
    labels: workloadAgents.slice(0, filters.topN ?? 5).map((item) => item.label),
    datasets: [{
      label: 'Tickets actifs',
      data: workloadAgents.slice(0, filters.topN ?? 5).map((item) => item.activeTickets),
      backgroundColor: chartOrangePalette.secondaryFill,
      hoverBackgroundColor: chartOrangePalette.primary,
      borderColor: orange,
      borderWidth: 1,
      borderRadius: 8,
    }, {
      label: 'Tickets clôturés',
      data: workloadReport ? workloadAgents.slice(0, filters.topN ?? 5).map((item) => item.closedTickets) : [],
      backgroundColor: orangeSegment,
      hoverBackgroundColor: chartOrangePalette.primary,
      borderColor: chartOrangePalette.secondary,
      borderWidth: 1,
      borderRadius: 8,
    }],
  }), [filters.topN, workloadAgents, workloadReport]);

  const contributionData = useMemo<ChartData<'bar' | 'line', number[], string>>(() => ({
    labels: report?.contributions.map((item) => item.category) ?? [],
    datasets: [
      {
        type: 'bar' as const,
        label: 'Tickets',
        data: report?.contributions.map((item) => item.count) ?? [],
        backgroundColor: orangeSegment,
        hoverBackgroundColor: chartOrangePalette.primary,
        borderColor: orange,
        borderWidth: 1,
        borderRadius: 8,
        yAxisID: 'y',
      },
      {
        type: 'line' as const,
        label: 'Contribution cumulative',
        data: report?.contributions.map((item) => item.contribution) ?? [],
        backgroundColor: chartOrangePalette.lightFill,
        borderColor: chartOrangePalette.light,
        pointBackgroundColor: chartOrangePalette.light,
        pointBorderColor: chartOrangePalette.light,
        borderWidth: 2,
        tension: 0.25,
        yAxisID: 'y1',
      },
    ],
  }), [report]);

  const realSlaData = useMemo(() => ({
    labels: ['Conformes', 'Dépassés'],
    datasets: [{
      data: report ? [report.sla.compliantCount, report.sla.breachedCount] : [],
      backgroundColor: ['rgba(240, 90, 40, 0.9)', 'rgba(240, 90, 40, 0.48)'],
      borderColor: '#141414',
      borderWidth: 2,
      hoverOffset: 0,
    }],
  }), [report]);

  const realSatisfactionData = useMemo(() => ({
    labels: report?.satisfaction.real.distribution.map((item) => `Note ${item.note}`) ?? [],
    datasets: [{
      data: report?.satisfaction.real.distribution.map((item) => item.count) ?? [],
      backgroundColor: [
        'rgba(240, 90, 40, 0.38)',
        'rgba(240, 90, 40, 0.52)',
        'rgba(240, 90, 40, 0.66)',
        'rgba(240, 90, 40, 0.8)',
        'rgba(240, 90, 40, 0.94)',
      ],
      borderColor: '#141414',
      borderWidth: 2,
      hoverOffset: 0,
    }],
  }), [report]);

  const resolutionData = useMemo(() => ({
    labels: dashboard?.resolution.map((item) => item.period) ?? [],
    datasets: [
      {
        label: 'Moyenne (minutes)',
        data: dashboard?.resolution.map((item) => item.meanMinutes) ?? [],
        borderColor: chartOrangePalette.light,
        backgroundColor: 'rgba(240, 90, 40, 0.12)',
        fill: true,
        tension: 0.25,
      },
      {
        label: 'Médiane (minutes)',
        data: dashboard?.resolution.map((item) => item.medianMinutes) ?? [],
        borderColor: orange,
        backgroundColor: orange,
        tension: 0.25,
      },
    ],
  }), [dashboard]);

  const clientsData = useMemo(() => ({
    labels: dashboard?.clients.items.map((item) => item.label) ?? [],
    datasets: [{
      label: 'Tickets actifs',
      data: dashboard?.clients.items.map((item) => item.count) ?? [],
      backgroundColor: orangeSegment,
      hoverBackgroundColor: chartOrangePalette.primary,
      borderColor: orange,
      borderWidth: 1,
      borderRadius: 8,
    }],
  }), [dashboard]);
  const agingMarkers = [
    ['Min', dashboard?.aging.minDays ?? null],
    ['Médiane', dashboard?.aging.medianDays ?? null],
    ['P75', dashboard?.aging.p75Days ?? null],
    ['P95', dashboard?.aging.p95Days ?? null],
    ['Max', dashboard?.aging.maxDays ?? null],
  ] as const;

  const hasPeriod = dashboard
    ? dashboard.metadata.from != null || dashboard.metadata.to != null
    : false;
  const kpis = dashboard ? [
    { label: hasPeriod ? 'Tickets créés sur la période' : 'Tickets créés jusqu’à la référence', value: dashboard.kpis.total, icon: Ticket },
    { label: 'Tickets actifs', value: dashboard.kpis.active, icon: Activity },
    { label: hasPeriod ? 'Tickets créés sur la période puis clôturés' : 'Tickets créés puis clôturés avant la référence', value: dashboard.kpis.closed, icon: CheckCircle2 },
    { label: hasPeriod ? 'Taux de clôture de la cohorte créée sur la période' : 'Taux de clôture des tickets créés', value: dashboard.kpis.closureRate, suffix: '%', icon: Ticket },
    { label: 'Tickets actifs non assignés', value: dashboard.kpis.unassignedActive, icon: Users },
    { label: 'Tickets actifs critiques', value: dashboard.kpis.criticalActive, icon: AlertTriangle },
    { label: hasPeriod ? 'Temps médian de résolution des tickets créés sur la période' : 'Temps médian de résolution', value: dashboard.kpis.resolutionMedianMinutes, suffix: ' min', icon: Clock3 },
    { label: 'Âge médian des tickets actifs', value: dashboard.kpis.agingMedianDays, suffix: ' j', icon: Activity },
  ] : [];

  if (loading && !dashboard) {
    return <div className="flex min-h-[400px] items-center justify-center gap-3 text-gray-400"><RefreshCw className="animate-spin" /> Chargement des analytics...</div>;
  }
  if (error && !dashboard) {
    return <div className="flex min-h-[300px] flex-col items-center justify-center gap-4 text-red-300"><AlertCircle /><p>{error}</p></div>;
  }
  if (!dashboard) return null;

  const hasDistributionData = Object.values(
    dashboard.distributions ?? { [dashboard.distribution.dimension]: dashboard.distribution },
  ).some((section) => section.items.some((item) => item.count > 0));
  const hasData = dashboard.kpis.total > 0 ||
    dashboard.kpis.active > 0 ||
    dashboard.flow.length > 0 ||
    dashboard.resolution.length > 0 ||
    hasDistributionData;

  return (
    <div className="flex flex-col gap-6">
      <header className="flex flex-col justify-between gap-4 md:flex-row md:items-center">
        <div>
          <h1 className="flex items-center gap-2 text-2xl font-bold text-white"><Activity className="text-primary" /> Tableau de pilotage HelpDesk</h1>
          <p className="text-sm text-gray-400">Données à la référence du {formatDateTimeInTimeZone(dashboard.metadata.referenceTime, 'Africa/Tunis')}.</p>
        </div>
      </header>

      <section id="analytics-period" aria-labelledby="analytics-period-title" className={`${cardClass} flex flex-wrap items-end gap-3 scroll-mt-24`}>
        <SectionHeading id="analytics-period-title" title="Périmètre temporel" className="basis-full" />
        <div><span className="mb-2 block text-xs text-gray-500">Période des analyses historiques</span><input aria-label="Date de début" type="date" max={filters.to?.slice(0, 10)} value={filters.from?.slice(0, 10) ?? ''} onChange={(event) => updatePeriod('from', event.target.value || undefined)} className={inputClass} /></div>
        <div><span className="mb-2 block text-xs text-gray-500">Jusqu’au</span><input aria-label="Date de fin" type="date" min={filters.from?.slice(0, 10)} value={filters.to?.slice(0, 10) ?? ''} onChange={(event) => updatePeriod('to', event.target.value || undefined)} className={inputClass} /></div>
        <button type="button" aria-label="Réinitialiser les filtres du dashboard" onClick={resetFilters} className="h-10 rounded-lg border border-white/10 px-4 text-sm text-gray-300 transition hover:bg-white/10">Réinitialiser les filtres</button>
      </section>

      {error && <div className="rounded-xl border border-red-500/30 bg-red-500/10 p-4 text-sm text-red-300">{error} Les dernières données valides restent affichées et peuvent ne pas correspondre aux filtres actuellement sélectionnés.</div>}
      {dashboard.dataQualityWarnings.length > 0 && <div role="status" className="rounded-xl border border-[#7c2d12] bg-[#24130c] p-4 text-sm text-[#f97316]"><p className="font-semibold">Avertissements sur la qualité des données</p><p>Certaines lignes ou agrégations sont limitées par les anomalies détectées par l’API.</p><ul className="mt-2 list-disc space-y-1 pl-5">{dashboard.dataQualityWarnings.map((warning) => <li key={`${warning.code}-${warning.metric}-${warning.scope}`}>{warning.code} ({warning.metric}) : {warning.count} · {warning.scope}</li>)}</ul></div>}

      <section id="analytics-kpis" aria-labelledby="analytics-kpis-title" className="scroll-mt-24">
        <SectionHeading id="analytics-kpis-title" title="Synthèse du portefeuille" className="mb-3" />
        <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 sm:gap-4 lg:grid-cols-4">
          {kpis.map(({ label, value, suffix, icon: Icon }) => <div className={cardClass} key={label}><Icon className="mb-3 text-primary" size={20} /><span className="text-xs uppercase tracking-wider text-gray-400">{label}</span><strong className="mt-2 block text-2xl text-white"><AnimatedNumber value={value} suffix={suffix} /></strong></div>)}
        </div>
      </section>

      {reportError && <div role="alert" className="rounded-xl border border-[#7c2d12] bg-[#24130c] p-4 text-sm text-[#f97316]">Les enrichissements du rapport sont temporairement indisponibles : {reportError}</div>}
      {reportLoading && <div className={`${cardClass} animate-pulse text-sm text-gray-400`}>Chargement des indicateurs SLA, satisfaction et contributions…</div>}

      {!hasData ? <section className={`${cardClass} flex flex-col items-center gap-3 py-16 text-center`}><Ticket className="text-gray-600" /><h2 className="font-semibold text-white">Aucune donnée disponible pour les critères sélectionnés.</h2></section> : (
      <section data-testid="dashboard-analytics-chart-grid" className="grid grid-cols-1 gap-4">
        <section id="analytics-activity" aria-labelledby="analytics-activity-title" className="scroll-mt-24 flex flex-col gap-4">
        <SectionHeading id="analytics-activity-title" title="Activité et charge opérationnelle" />
        <ScrollReveal className="h-full xl:col-span-2"><div id="analytics-trends" className={`${cardClass} dashboard-chart-card scroll-mt-24`}><div><h2 className="font-semibold text-white">Flux des tickets : créations et clôtures</h2><p className="text-xs text-gray-500">Solde net = tickets créés − tickets clôturés sur la période. Il indique la variation du stock, pas le nombre total de tickets actifs.</p></div><div className="dashboard-chart-plot mt-3"><ViewportChart><TimelineChart data={flowData} options={lineChartOptions} label="Flux des tickets" periodUnit="month" /></ViewportChart></div></div></ScrollReveal>

        <ScrollReveal className="h-full xl:col-span-2"><div id="analytics-workload" className={`${cardClass} dashboard-chart-card scroll-mt-24`}><div className="flex flex-wrap items-end justify-between gap-3"><div><h2 className="font-semibold text-white">Charge des tickets par agent</h2><p className="text-xs text-gray-500">{workloadReport ? 'Actifs : instantané à la référence. Clôturés : tickets créés pendant la période et fermés avant la référence.' : 'Instantané des tickets actifs à la référence, réparti par agent.'}</p></div><label className="text-xs text-gray-400">Top N <input aria-label="Top N agents" type="number" min="1" max="100" value={filters.topN ?? 5} onChange={(event) => updateTopN(event.target.value)} className={`${inputClass} ml-2 w-20`} /></label></div><div data-testid="workload-agent-chart" data-labels={workloadData.labels.join('|')} data-active-values={workloadData.datasets[0].data.join(',')} data-closed-values={workloadData.datasets[1].data.join(',')} className="dashboard-chart-plot mt-3 overflow-x-auto"><div style={{ minWidth: `${Math.max(300, workloadData.labels.length * 52)}px`, height: '100%' }}><ViewportChart><Bar data={workloadData} options={agentChartOptions} updateMode="none" /></ViewportChart></div></div><div className="mt-4 flex flex-wrap items-center gap-3"><label className="text-xs text-gray-400">Agent <select aria-label="Agent" value={filters.agentId ?? ''} onChange={(event) => updateFilter('agentId', event.target.value ? Number(event.target.value) : undefined)} className={`${inputClass} ml-2 w-auto`}><option value="">Tous</option>{selectableAgents.map((item) => item.agentId === null ? null : <option key={item.agentId} value={item.agentId}>{item.label}</option>)}</select></label><span className="text-xs text-gray-400">Non assignés : {dashboard.workload.unassignedCount} · Top N : {formatPercent(dashboard.workload.topNShare)}{reportLoading ? ' · Enrichissement des clôtures en cours…' : ''}</span></div></div></ScrollReveal>

        </section>
        <section id="analytics-portfolio-profile" aria-labelledby="analytics-portfolio-profile-title" className="scroll-mt-24 grid grid-cols-1 gap-4 xl:grid-cols-2">
        <SectionHeading id="analytics-portfolio-profile-title" title="Composition et performance du portefeuille" className="col-span-full" />
        <div id="analytics-category-priority" className="col-span-full grid grid-cols-1 gap-4 scroll-mt-24 xl:grid-cols-2">
          <ScrollReveal className="h-full xl:col-span-2">
            <div className={`${cardClass} dashboard-chart-card h-full`}>
              <h2 className="font-semibold text-white">Concentration des tickets par catégorie et priorité</h2>
              <p className="mb-3 text-xs text-gray-500">Quelles combinaisons concentrent le plus de tickets actifs ?</p>
              <div className="dashboard-chart-plot mt-3">
                <InteractivePriorityHeatmap
                  rowLabel="Catégorie"
                  rows={dashboard.categoryPriority.categories.map((category) => ({ key: category, label: category }))}
                  columns={dashboard.categoryPriority.priorities.map((priority) => ({ key: priority, label: priority }))}
                  cells={dashboard.categoryPriority.cells.map((cell) => ({ rowKey: cell.category, columnKey: cell.priority, count: cell.count, share: cell.share }))}
                />
              </div>
            </div>
          </ScrollReveal>
          {report && <ScrollReveal className="h-full">
            <div className={`${cardClass} dashboard-chart-card h-full`}>
              <h2 className="font-semibold text-white">Contribution des catégories</h2>
              <p className="text-xs text-gray-500">Tickets créés dans le périmètre historique sélectionné : quelles catégories expliquent la majorité du volume ?</p>
              <div className="dashboard-chart-plot mt-3">
                <ViewportChart><Chart
                  type="bar"
                  data={contributionData}
                  options={contributionChartOptions}
                  updateMode="none"
                /></ViewportChart>
              </div>
            </div>
          </ScrollReveal>}
          {report && <ScrollReveal className="h-full"><div id="analytics-distribution" className={`${cardClass} dashboard-chart-card scroll-mt-24`}><div className="flex flex-wrap items-end justify-between gap-3"><div><h2 className="font-semibold text-white">Répartition des tickets</h2><p className="text-xs text-gray-500">Quelle est la composition actuelle du portefeuille ?</p></div><select aria-label="Dimension" value={filters.distributionDimension ?? 'status'} onChange={(event) => updateFilter('distributionDimension', event.target.value as AnalyticsDashboardRequest['distributionDimension'])} className={inputClass}><option className="bg-[#101010] text-white" value="status">Statut</option><option className="bg-[#101010] text-white" value="priority">Priorité</option><option className="bg-[#101010] text-white" value="category">Catégorie</option></select></div><div className="dashboard-chart-plot mt-3"><ViewportDonut><div className="h-full w-full" data-testid="distribution-chart-data" data-labels={distributionChartData.labels.join('|')} data-values={distributionChartData.datasets[0].data.join(',')} data-total={distributionChartData.datasets[0].data.reduce((sum, value) => sum + Number(value ?? 0), 0)}><Doughnut data={distributionChartData} options={donutOptions} updateMode="none" /></div></ViewportDonut></div></div></ScrollReveal>}
        </div>

        <ScrollReveal className="h-full xl:col-span-2"><div id="analytics-resolution-time" className={`${cardClass} dashboard-chart-card scroll-mt-24`}><div><h2 className="font-semibold text-white">Évolution du temps nécessaire pour résoudre les tickets</h2><p className="text-xs text-gray-500">DateFermeture - DateCreation, groupé par date de clôture.</p></div><div className="dashboard-chart-plot mt-3"><ViewportChart><TimelineChart data={resolutionData} options={lineChartOptions} label="Temps de résolution" periodUnit="month" /></ViewportChart></div></div></ScrollReveal>

        <div id="analytics-portfolio-sla-satisfaction" aria-labelledby="analytics-service-quality-title" className="col-span-full scroll-mt-24">
        <SectionHeading id="analytics-service-quality-title" title="Qualité de service" level="h3" className="mb-3" />
        {report && <ScrollReveal className="h-full">
          <section className="grid grid-cols-1 gap-4 xl:grid-cols-2">
            <div id="analytics-real-sla" className={`${cardClass} dashboard-chart-card scroll-mt-24`}>
              <h2 className="text-base font-semibold text-white">SLA réel</h2>
              <p className="text-xs text-gray-500">Quelle proportion des tickets éligibles respecte le SLA dans la cohorte historique sélectionnée ?</p>
              <div className="mt-3 flex flex-1 flex-col items-center justify-center gap-3">
                <div className="h-[220px] w-full max-w-[420px]">
                  <ViewportDonut><Doughnut data={realSlaData} options={reportDonutOptions} updateMode="none" /></ViewportDonut>
                </div>
                <div className="space-y-1 text-center text-sm text-gray-200">
                  <p>Conformité : <strong className="text-primary">{report.sla.complianceRate == null ? '—' : `${report.sla.complianceRate.toFixed(1)}%`}</strong></p>
                  <p>Éligibles : {report.sla.totalEligibleTickets.toLocaleString()}</p>
                  <p className="text-xs text-gray-400">Seuils manquants : {report.sla.missingThresholdCount} · invalides : {report.sla.invalidThresholdCount}</p>
                </div>
              </div>
            </div>
            <div id="analytics-real-satisfaction" className={`${cardClass} dashboard-chart-card scroll-mt-24`}>
              <h2 className="text-base font-semibold text-white">Satisfaction historique enregistrée</h2>
              <p className="text-xs text-gray-500">Comment les notes historiques enregistrées se répartissent-elles entre les niveaux 1 à 5 ?</p>
              <div className="mt-3 flex flex-1 flex-col items-center justify-center gap-3">
                {report.satisfaction.real.noteCount > 0 && report.satisfaction.real.distribution.length > 0
                  ? <div className="h-[220px] w-full max-w-[420px]"><ViewportDonut><Doughnut data={realSatisfactionData} options={reportDonutOptions} updateMode="none" /></ViewportDonut></div>
                  : <p role="status" className="rounded border border-[#7c2d12] bg-[#24130c] p-4 text-center text-sm text-[#f97316]">
                      Aucune note réelle valide (1–5) n’est disponible pour les tickets clôturés de cette cohorte.
                    </p>}
                <div className="space-y-1 text-center text-sm text-gray-200">
                  <p>Notes enregistrées : {report.satisfaction.real.noteCount.toLocaleString()}</p>
                  <p>Moyenne : <strong className="text-primary">{formatValue(report.satisfaction.real.average, '/5')}</strong> · Médiane : <strong className="text-primary">{formatValue(report.satisfaction.real.median, '/5')}</strong></p>
                </div>
              </div>
            </div>
          </section>
        </ScrollReveal>}
        </div>
        </section>

        <section id="analytics-active-portfolio" aria-labelledby="analytics-active-portfolio-title" className="scroll-mt-24 grid grid-cols-1 gap-4 xl:grid-cols-2">
        <SectionHeading id="analytics-active-portfolio-title" title="Surveillance du portefeuille actif" className="col-span-full" />
        <ScrollReveal className="h-full"><div id="analytics-active-tickets" className={`${cardClass} dashboard-chart-card h-full scroll-mt-24`}><ViewportTrigger onVisible={() => setRangeVisible(true)} /><h2 className="font-semibold text-white">Ancienneté des tickets actifs</h2><p className="mb-3 text-xs text-gray-500">Depuis combien de temps les tickets actuellement actifs sont-ils ouverts ?</p><div className="relative mt-10 h-16 rounded-full bg-white/10"><div className="absolute inset-y-0 left-0 rounded-full bg-primary/50 transition-[width] duration-900 ease-out motion-reduce:transition-none" style={{ width: `${rangeVisible ? Math.min((dashboard.aging.p95Days ?? 0) / Math.max(dashboard.aging.maxDays ?? 1, 1) * 100, 100) : 0}%` }} />{agingMarkers.map(([label, value]) => <div key={label} className="absolute top-0 h-full border-l-2 border-primary/70 transition-[left] duration-700 motion-reduce:transition-none" style={{ left: `${rangeVisible ? Math.min(Number(value ?? 0) / Math.max(dashboard.aging.maxDays ?? 1, 1) * 100, 100) : 0}%` }} title={`${label} : ${formatValue(value, ' jours')}`}><span className="absolute -top-7 -translate-x-1/2 whitespace-nowrap text-[10px] text-gray-300">{label}</span><span className="absolute top-full mt-2 -translate-x-1/2 text-xs text-white">{formatValue(value)}</span></div>)}</div><p className="mt-10 text-xs text-gray-500">{dashboard.aging.count} tickets actifs : minimum {formatValue(dashboard.aging.minDays, ' jours')}, médiane {formatValue(dashboard.aging.medianDays, ' jours')}, P75 {formatValue(dashboard.aging.p75Days, ' jours')}, P95 {formatValue(dashboard.aging.p95Days, ' jours')}, maximum {formatValue(dashboard.aging.maxDays, ' jours')}.</p></div></ScrollReveal>

        <ScrollReveal className="h-full"><div id="analytics-clients" className={`${cardClass} dashboard-chart-card h-full scroll-mt-24`}><div className="flex flex-wrap items-end justify-between gap-3"><div><h2 className="font-semibold text-white">Principaux clients par nombre de tickets actifs</h2><p className="text-xs text-gray-500">Quels clients concentrent le plus de tickets actifs ?</p></div><label className="text-xs text-gray-400">Top N <input aria-label="Top N clients" type="number" min="1" max="100" value={filters.topN ?? 5} onChange={(event) => updateTopN(event.target.value)} className={`${inputClass} ml-2 w-20`} /></label></div><div className="dashboard-chart-plot mt-3"><ViewportChart><Bar data={clientsData} options={horizontalChartOptions} updateMode="none" /></ViewportChart></div></div></ScrollReveal>
        </section>

      </section>
      )}

    </div>
  );
}
