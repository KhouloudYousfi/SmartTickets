import { useEffect, useMemo, useRef, useState } from 'react';
import { Bar, Line } from 'react-chartjs-2';
import {
  ArcElement, BarElement, CategoryScale, Chart as ChartJS, Filler, Legend, LineElement,
  LinearScale, PointElement, Tooltip,
} from 'chart.js';
import { AlertCircle, Building2, ChevronLeft, ChevronRight, CircleDot, Clock3, Download, Gauge, RefreshCw, ShieldAlert, Smile, Tags, UserRound } from 'lucide-react';
import { getReport, getSlaRiskTickets } from '../../api/reportApi';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import { ReportNarrativeBlock, ReportNarrativeChart, ReportRequest, ReportResponse } from '../../types/report';
import { ReportPrintView } from './ReportPrintView';
import { getReportChartKind, getReportChartSeriesColors } from './chartSemantics';
import { useTheme } from '../../contexts/ThemeContext';
import { chartOrangePalette, chartSeriesColors, chartSeriesFills } from '../../components/analytics/chartOptions';
import { getEmptyActionPlanMessage, getFindingEvidence, getFindingReferenceLabel, getNextPaginationPage, isVerticalSlaRiskChart } from './reportUtils';
import { buildMethodologyContent, buildPredictedSatisfactionMetricItems, buildReportChartNarratives, composeNarrativeParagraphs, formatClosureRateSummary, formatFrenchNumber, formatFrenchPercent, formatFrenchTopsisSatisfaction, formatFrenchTopsisScore, formatReportDateTime, formatReportPeriod, getReportChartNarrative, humanizeChartLabel, humanizeChartMetric, reportChartsForSection } from './narrativePresentation';
import type { ReportChartNarratives } from './narrativePresentation';
import ClickableTicketTableRow from '../../components/tickets/ClickableTicketTableRow';
import TicketDetailsOverlay, { TicketDetailsFacts, TicketDetailsMetrics } from '../../components/tickets/TicketDetailsOverlay';
import { SmartTicketsWordmark } from '../../components/brand/SmartTicketsWordmark';

async function prepareReportPrint() {
  const printDocument = document.querySelector<HTMLElement>('.report-print-document');
  if (!printDocument) throw new Error('Le document imprimable du rapport est introuvable.');

  document.documentElement.classList.add('report-exporting');
  document.body.classList.add('report-exporting');
  document.querySelectorAll('.report-print-layout header, .report-print-layout aside, #grid-canvas, #sidebar-overlay')
    .forEach((element) => {
      const htmlElement = element as HTMLElement;
      htmlElement.dataset.reportExportPreviousDisplay = htmlElement.style.display;
      htmlElement.style.setProperty('display', 'none', 'important');
    });
  if (document.fonts) await document.fonts.ready;
  await Promise.all([...document.images].map((image) => image.complete
    ? Promise.resolve()
    : new Promise<void>((resolve) => {
      image.addEventListener('load', () => resolve(), { once: true });
      image.addEventListener('error', () => resolve(), { once: true });
    })));
}

function clearReportPrint() {
  document.querySelectorAll('[data-report-export-previous-display]').forEach((element) => {
    const htmlElement = element as HTMLElement;
    const previousDisplay = htmlElement.dataset.reportExportPreviousDisplay ?? '';
    if (previousDisplay) htmlElement.style.display = previousDisplay;
    else htmlElement.style.removeProperty('display');
    delete htmlElement.dataset.reportExportPreviousDisplay;
  });
  document.documentElement.classList.remove('report-exporting');
  document.body.classList.remove('report-exporting');
}

ChartJS.register(ArcElement, BarElement, CategoryScale, Filler, LinearScale, LineElement, PointElement, Tooltip, Legend);

type Section = { id: string; title: string; backendIds: string[] };
const sections: Section[] = [
  { id: 'executive-summary', title: 'Résumé exécutif', backendIds: ['executive-summary'] },
  { id: 'activity', title: 'Activité', backendIds: ['activity'] },
  { id: 'resolution-time', title: 'Temps de résolution', backendIds: ['resolution-time', 'performance'] },
  { id: 'historical-sla', title: 'SLA historique', backendIds: ['historical-sla'] },
  { id: 'current-sla-intelligence', title: 'SLA courant et risques prédits', backendIds: ['current-sla-intelligence', 'sla-intelligence'] },
  { id: 'real-satisfaction-notes', title: 'Notes historiques enregistrées', backendIds: ['real-satisfaction-notes', 'satisfaction-real'] },
  { id: 'predicted-satisfaction', title: 'Satisfaction prédite', backendIds: ['predicted-satisfaction', 'satisfaction-predicted'] },
  { id: 'workload', title: 'Répartition des tickets clôturés par agent', backendIds: ['workload'] },
  { id: 'topsis', title: 'TOPSIS', backendIds: ['topsis'] },
  { id: 'findings-recommendations', title: 'Constats et recommandations', backendIds: ['findings-recommendations', 'recommendations'] },
  { id: 'action-plan', title: 'Plan de revue', backendIds: ['action-plan'] },
  { id: 'methodology-limitations', title: 'Méthodologie et limites', backendIds: ['methodology-limitations', 'methodology', 'limitations'] },
];

function displayChartTitle(chart: ReportNarrativeChart) {
  return chart.chartId === 'workload-by-agent'
    ? 'Répartition des tickets clôturés par agent'
    : chart.title;
}

function isTechnicalNarrativeParagraph(value: string) {
  const normalized = value.toLocaleLowerCase();
  return normalized.includes('action(s) proviennent de recommandations canoniques')
    || normalized.includes('recommandation(s) sont reliées à des constats publiés')
    || normalized.includes('action(s) opérationnelle(s) autorisée(s) sont publiées')
    || normalized.includes('observation(s) analytique(s) sont présentées')
    || normalized.includes('aucune conclusion publiable pour cette population')
    || normalized.includes('evidence ids')
    || normalized.includes('activetickets=')
    || normalized.includes('closedticketsinfilteredcreationcohort')
    || normalized.includes('canonical');
}

function Blocks({ blocks, analytical = false }: { blocks: ReportNarrativeBlock[]; analytical?: boolean }) {
  const primaryBlocks = analytical
    ? blocks.filter((block) => block.templateId === 'SECTION_ANALYSIS')
    : blocks;
  const paragraphs = composeNarrativeParagraphs(primaryBlocks.length > 0 ? primaryBlocks : blocks).filter((paragraph) => !isTechnicalNarrativeParagraph(paragraph));
  return paragraphs.length > 0
    ? <div className="space-y-3 text-[15px] leading-7 text-slate-200">{paragraphs.map((paragraph, index) => <p key={`${paragraph.slice(0, 24)}-${index}`}>{paragraph}</p>)}</div>
    : null;
}

const allowedReviewFindingTypes = new Set([
  'RESOLUTION_TAIL',
  'HISTORICAL_SLA_DEGRADATION',
  'CURRENT_SLA_RISK',
]);

function sanitizeVisibleReportText(value?: string): string | undefined {
  if (!value) return undefined;
  if (/Revue humaine suggérée|Cela ne constitue pas une action métier approuvée|action métier approuvée|non normative|BD-[0-9]+|Pour approfondir ce constat|Revue proposée/i.test(value)) {
    return undefined;
  }
  return value
    .replace(/\bdossiers\b/gi, 'tickets')
    .replace(/\bDossiers\b/g, 'Tickets')
    .replace(/\s{2,}/g, ' ')
    .trim();
}

export function AlertPanel({ alerts }: { alerts: ReportResponse['alerts'] }) {
  const severityLabel = (severity: string) => severity === 'HIGH' ? 'Élevée' : severity === 'MEDIUM' ? 'Modérée' : severity === 'WARNING' ? 'Avertissement' : 'Information';
  const visibleAlerts = alerts.slice(0, 3);
  return <section className="glass-panel report-alert-panel mt-8 p-6">
    <h3 className="text-lg font-semibold text-white">Alertes et points d’attention</h3>
    {visibleAlerts.length === 0
      ? <p className="mt-3 text-base leading-7 text-slate-300">Aucune alerte n’est disponible pour la population et la période sélectionnées.</p>
      : <div className="mt-4 space-y-5">{visibleAlerts.map((alert) => {
        const reason = sanitizeVisibleReportText(alert.reason);
        const action = alert.id === 'ALERT_PREDICTIVE_SLA_RISK'
          ? undefined
          : sanitizeVisibleReportText(alert.recommendedAction);
        return <article key={alert.id} className="border-t border-white/10 pt-4 first:border-t-0 first:pt-0"><p className="text-base font-semibold text-white">{alert.title} <span className="ml-2 text-sm font-normal text-primary">· {severityLabel(alert.severity)}</span></p><p className="mt-2 text-base leading-7 text-slate-200">{sanitizeVisibleReportText(alert.message) ?? ''}</p>{reason && <p className="mt-2 text-sm leading-6 text-slate-400">{reason}</p>}<p className="mt-2 text-xs font-semibold uppercase tracking-wide text-primary">{alert.dataNature === 'OBSERVED' ? 'OBSERVÉ' : 'PRÉDICTION'} · {alert.id === 'ALERT_PREDICTION_FAILURES' ? `Échecs de prédiction constatés : ${formatFrenchNumber(alert.affectedPopulation)}.` : `${formatFrenchNumber(alert.affectedPopulation)} ticket(s) concerné(s)`}</p>{action && <p className="mt-2 text-base leading-7 text-slate-200"><strong>À examiner :</strong> {action}</p>}</article>;
      })}</div>}
  </section>;
}

function MetricGrid({ items }: { items: [string, string][] }) {
  const visibleItems = items.filter(([, value]) => {
    const normalized = value.trim();
    return normalized !== '0'
      && normalized !== '0.0'
      && normalized !== '0 %'
      && normalized !== '0.0 %'
      && normalized !== '—';
  });
  if (visibleItems.length === 0) return null;
  return <div className="grid min-w-0 grid-cols-1 gap-3 min-[420px]:grid-cols-2 lg:grid-cols-4">{visibleItems.map(([label, value]) => <div key={label} className="report-metric-card min-w-0 rounded-xl bg-[#101010] px-3 py-3 sm:px-5 sm:py-4"><p className="text-xs uppercase tracking-[0.14em] text-slate-400">{label}</p><p className="report-metric-value mt-2 text-xl font-semibold tracking-tight text-white sm:text-2xl">{value}</p></div>)}</div>;
}

export function CanonicalItems({ report, kind }: { report: ReportResponse; kind: 'findings' | 'recommendations' | 'actions' }) {
  const blockedRecommendations = report.policyBlockedRecommendations ?? [];

  if (kind === 'findings') {
    return <div className="mt-7 space-y-8">
      <p className="max-w-4xl text-base leading-7 text-slate-300">Constats observés. Seuls les éléments identifiés comme utile à une revue sont proposés ci-dessous.</p>
      {report.findings.length === 0
        ? <p className="text-sm text-slate-400">Aucun constat analytique n’est disponible pour cette population.</p>
        : report.findings.map((finding) => {
          const blockedForFinding = blockedRecommendations.filter((item) => item.findingId === finding.id);
          return <article key={finding.id} className="glass-panel p-5">
            <h3 className="text-xl font-semibold text-white">{finding.title || 'Constat analytique'}</h3>
            <p className="mt-3 text-base leading-7 text-slate-200">{sanitizeVisibleReportText(finding.statement)}</p>
            <p className="mt-2 text-base leading-7 text-slate-300">{sanitizeVisibleReportText(getFindingEvidence(finding, report))}</p>
            {finding.interpretation && <p className="mt-2 text-base leading-7 text-slate-300">{sanitizeVisibleReportText(finding.interpretation)}</p>}
            {blockedForFinding.map((blocked) => <p key={blocked.id} role="status" className="mt-4 border-t border-[#7c2d12] pt-4 text-sm leading-6 text-[#f97316]">
              Le constat descriptif reste disponible.
            </p>)}
          </article>;
        })}
    </div>;
  }
  if (kind === 'recommendations') {
    const recommendations = report.canonicalRecommendations.filter((item) => {
      const finding = report.findings.find((candidate) => candidate.id === item.findingId);
      return finding && allowedReviewFindingTypes.has(finding.findingType);
    });
    return <div className="mt-7 space-y-6">
      {recommendations.length === 0 && blockedRecommendations.length === 0
        ? <p className="text-sm text-slate-400">Aucune recommandation n’est disponible pour cette période.</p>
        : recommendations.length === 0
          ? <p role="status" className="text-sm text-[#f97316]">Aucune revue complémentaire n’est disponible. Les constats restent affichés.</p>
          : null}
      {recommendations.map((item) => {
        const finding = report.findings.find((candidate) => candidate.id === item.findingId);
        const action = sanitizeVisibleReportText(item.action);
        if (!action) return null;
        return <article key={item.id} className="glass-panel p-5">
        <p className="text-xs text-slate-500">Constat associé : {getFindingReferenceLabel(finding)}</p>
        <p className="text-xs font-semibold uppercase tracking-[.2em] text-primary">
          Éléments à examiner
        </p>
        <h3 className="mt-2 text-lg font-semibold text-white">{action}</h3>
        {item.evidence && <p className="mt-2 text-sm leading-6 text-slate-400"><strong>Mesures à l’appui :</strong> {item.evidence}</p>}
      </article>;
      })}
      {blockedRecommendations.map((item) => <article key={item.id} className="rounded-xl border border-[#7c2d12] bg-[#24130c] p-5">
        <p className="text-sm leading-6 text-[#f97316]">Le constat descriptif reste disponible.</p>
      </article>)}
    </div>;
  }
  const actionPlan = report.canonicalActionPlan.filter((item) => {
    const finding = report.findings.find((candidate) => candidate.id === item.findingId);
    return finding && allowedReviewFindingTypes.has(finding.findingType);
  }).filter((item) => sanitizeVisibleReportText(item.recommendedAction) && sanitizeVisibleReportText(item.objective));

  return actionPlan.length === 0
    ? <p role={blockedRecommendations.length > 0 ? 'status' : undefined} className={`mt-7 text-sm ${blockedRecommendations.length > 0 ? 'text-[#f97316]' : 'text-slate-400'}`}>
      {getEmptyActionPlanMessage(report)}
    </p>
    : <div className="mt-7 space-y-4">{actionPlan.map((item, index) => {
      const action = sanitizeVisibleReportText(item.recommendedAction);
      const objective = sanitizeVisibleReportText(item.objective);
      return <article key={item.id} className="glass-panel p-5">
        <p className="text-xs font-semibold uppercase tracking-[.18em] text-primary">Étape {index + 1}</p>
        <dl className="mt-3 grid gap-4">
          {!item.recommendationId && <div><dt className="text-xs uppercase tracking-wide text-slate-500">Étape de revue</dt><dd className="mt-1 text-base leading-7 text-white">{action}</dd></div>}
          <div><dt className="text-xs uppercase tracking-wide text-slate-500">Objectif d’analyse</dt><dd className="mt-1 text-base leading-7 text-slate-300">{objective}</dd></div>
        </dl>
      </article>;
    })}</div>;
}

function splitSeriesLabel(rawLabel: string) {
  const text = rawLabel ?? '';
  const separatorIndex = text.lastIndexOf(':');
  if (separatorIndex === -1) {
    return { baseLabel: text, series: 'value' };
  }

  const baseLabel = text.slice(0, separatorIndex).trim();
  const series = text.slice(separatorIndex + 1).trim();
  return { baseLabel, series };
}

function buildChartSeries(chart: ReportNarrativeChart) {
  const seriesMap = new Map<string, { label: string }>();
  const labels = new Map<string, string>();

  for (const point of chart.dataPoints) {
    const { baseLabel, series } = splitSeriesLabel(String(point.label ?? ''));
    const xLabel = baseLabel || String(point.label ?? '');
    labels.set(xLabel, xLabel);

    const existing = seriesMap.get(series) ?? { label: series };
    seriesMap.set(series, existing);
  }

  const orderedLabels = [...labels.keys()];
  const datasets = [...seriesMap.entries()].map(([seriesKey], index) => {
    const normalized = seriesKey.toLowerCase();
    const label = normalized === 'closed-cohort' ? 'Clôturés (cohorte)'
      : normalized.includes('created') ? 'Créés'
        : normalized.includes('closed') ? 'Clôturés'
          : normalized.includes('average') ? 'Moyenne'
            : normalized.includes('median') ? 'Médiane'
              : humanizeChartMetric(seriesKey) !== seriesKey ? humanizeChartMetric(seriesKey) : humanizeChartLabel(seriesKey);
    const values = orderedLabels.map((xLabel) => {
      const pointIndex = chart.dataPoints.findIndex((point) => {
        const { baseLabel } = splitSeriesLabel(String(point.label ?? ''));
        return baseLabel === xLabel && splitSeriesLabel(String(point.label ?? '')).series === seriesKey;
      });
      return pointIndex >= 0 ? chart.dataPoints[pointIndex].value : null;
    });

    const workloadColors = getReportChartSeriesColors(chart.chartId, seriesKey);
    return {
      label,
      data: values,
      borderColor: workloadColors?.borderColor ?? chartSeriesColors[index % chartSeriesColors.length],
      backgroundColor: workloadColors?.backgroundColor ?? chartSeriesFills[index % chartSeriesFills.length],
      hoverBackgroundColor: workloadColors?.hoverBackgroundColor ?? chartOrangePalette.primary,
      tension: 0.25,
      fill: getReportChartKind(chart.chartId) === 'line',
    };
  });

  return {
    labels: orderedLabels.map(humanizeChartLabel),
    datasets,
  };
}

function chartYAxisTitle(chart: ReportNarrativeChart) {
  if (chart.unit === '%') return '%';
  if (chart.unit === 'minutes') return 'Minutes';
  if (chart.chartId === 'sla-risk-by-category' || chart.chartId === 'sla-risk-by-agent') return 'Tickets à risque';
  if (chart.unit === 'tickets') return 'Tickets';
  return chart.unit === 'tickets' ? 'Nombre de tickets' : chart.unit;
}

function ChartNarrative({ paragraph }: { paragraph: string }) {
  return <p data-chart-narrative className="mt-4 border-t border-white/10 pt-4 text-sm leading-6 text-slate-300">{paragraph}</p>;
}

export function ChartPanel({ chart, narratives }: { chart: ReportNarrativeChart; narratives: ReportChartNarratives }) {
  const { theme } = useTheme();
  const chartKind = getReportChartKind(chart.chartId);
  const isTimeSeries = chartKind === 'line';
  const isMatrix = chartKind === 'matrix';
  const safeData = buildChartSeries(chart);
  const narrative = getReportChartNarrative(narratives, chart.chartId);

  if (chart.dataPoints.length === 0) {
    return <div className="report-chart rounded-xl border border-white/10 bg-[#141414] p-4" data-chart-id={chart.chartId}><div className="mb-3 text-xs text-slate-400"><span className="font-semibold text-slate-200">{displayChartTitle(chart)}</span></div><p className="text-sm text-slate-400">Aucune valeur exploitable n’est disponible pour tracer ce graphique.</p><ChartNarrative paragraph={narrative} /></div>;
  }

  if (isMatrix) {
    const rowLabels = Array.from(new Set(chart.dataPoints.map((point) => humanizeChartLabel(String(point.label).split(':')[0]))));
    const colLabels = Array.from(new Set(chart.dataPoints.map((point) => humanizeChartLabel(String(point.label).split(':')[1] ?? '')))).filter(Boolean);
    const matrix = new Map<string, number>();
    for (const point of chart.dataPoints) {
      const [rawRow, rawCol] = String(point.label).split(':');
      const row = humanizeChartLabel(rawRow);
      const col = humanizeChartLabel(rawCol);
      matrix.set(`${row}|${col}`, point.value);
    }
    const maxValue = Math.max(1, ...chart.dataPoints.map((point) => point.value));

    return (
      <div className="report-chart rounded-xl border border-white/10 bg-[#141414] p-4 lg:col-span-2" data-chart-id={chart.chartId}>
        <div className="mb-3 text-xs text-slate-400">
          <span className="font-semibold text-slate-200">{displayChartTitle(chart)}</span>
        </div>
        <div className="overflow-x-auto">
          <table className="min-w-full border-collapse text-left text-xs text-text-primary">
            <thead>
              <tr>
                <th scope="col" className="border border-white/10 bg-orange-500/10 p-2 text-text-primary">Risque</th>
                {colLabels.map((column) => (
                  <th key={column} scope="col" className="border border-white/10 bg-orange-500/10 p-2 text-text-primary">
                    {column}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rowLabels.map((row) => (
                <tr key={row}>
                  <th scope="row" className="border border-white/10 bg-orange-500/10 p-2 text-left text-text-primary">
                    {row}
                  </th>
                  {colLabels.map((column) => {
                    const value = matrix.get(`${row}|${column}`);
                    const opacity = value == null ? 0 : Math.min(0.9, (value / maxValue) * 0.8 + 0.1);
                    const foregroundColor = theme === 'light' || opacity >= 0.55 ? '#514233' : '#f5e9dd';
                    return (
                      <td
                        key={`${row}-${column}`}
                        className="border border-white/10 p-2 text-center"
                        style={{
                          backgroundColor: value == null ? 'transparent' : `rgba(240, 90, 40, ${opacity})`,
                          color: foregroundColor,
                        }}
                      >
                        {value == null ? '—' : formatFrenchPercent(value)}
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <ChartNarrative paragraph={narrative} />
      </div>
    );
  }

  const data = { labels: safeData.labels, datasets: safeData.datasets.map((dataset) => ({ ...dataset, borderColor: dataset.borderColor, backgroundColor: dataset.backgroundColor, tension: 0.25, fill: Boolean(dataset.fill) })) };
  const isSlaRiskChart = isVerticalSlaRiskChart(chart.chartId);
  const isAgentChart = chart.chartId.includes('by-agent');
  const shouldRotateLabels = isTimeSeries || isAgentChart || isSlaRiskChart && chart.dataPoints.length > 10;
  const labelRotation = isSlaRiskChart ? 45 : 35;
  const chartHeight = isAgentChart
    ? 320
    : isSlaRiskChart
      ? chart.dataPoints.length > 10 ? 576 : 480
      : isTimeSeries ? 416 : 320;
  const options = {
    responsive: true,
    maintainAspectRatio: false,
    indexAxis: 'x' as const,
    transitions: { active: { animation: { duration: 0 } } },
    plugins: {
      legend: { labels: { color: '#e2e8f0', font: { size: 11 } } },
      tooltip: {
        backgroundColor: '#171717',
        titleColor: '#fff',
        bodyColor: '#e2e8f0',
        displayColors: false,
        position: 'nearest' as const,
        yAlign: 'bottom' as const,
        caretPadding: 8,
        callbacks: {
          label: (context: { formattedValue: string }) =>
            `${context.formattedValue}${chart.unit === '%' ? '%' : ''}`,
        },
      },
    },
    scales: {
      x: {
        title: { display: false },
        ticks: { color: '#cbd5e1', autoSkip: !isAgentChart, maxTicksLimit: isAgentChart ? undefined : isTimeSeries ? 12 : undefined, padding: 8, maxRotation: shouldRotateLabels ? labelRotation : 0, minRotation: shouldRotateLabels ? labelRotation : 0, font: { size: 10 } },
        grid: { color: 'rgba(148,163,184,.12)' },
      },
      y: {
        title: { display: true, text: chartYAxisTitle(chart), color: '#cbd5e1' },
        ticks: { color: '#cbd5e1', autoSkip: true, padding: 8, maxRotation: 0, callback: (value: string | number) => String(value), font: { size: 11 } },
        grid: { color: 'rgba(148,163,184,.12)' },
      },
    },
  };
  return <div className={`report-chart min-w-0 rounded-xl bg-[#101010] p-5 ${isSlaRiskChart ? 'report-sla-risk-chart' : ''}`} data-chart-id={chart.chartId}><div className="mb-3 text-sm text-slate-400"><span className="font-semibold text-slate-200">{displayChartTitle(chart)}</span></div><div style={{ height: chartHeight }} className="report-chart-canvas min-w-0 overflow-x-auto"><div className="h-full" style={{ minWidth: isAgentChart ? `${Math.max(720, safeData.labels.length * 52)}px` : '100%' }}>{isTimeSeries ? <Line data={data} options={options} updateMode="none" /> : <Bar data={data} options={options} updateMode="none" />}</div></div><ChartNarrative paragraph={narrative} /></div>;
}

function RiskTable({ predictiveSla, loading, onPage }: { predictiveSla: ReportResponse['predictiveSla']; loading: boolean; onPage: (delta: number) => void }) {
  const [selectedTicket, setSelectedTicket] = useState<ReportResponse['predictiveSla']['riskTickets'][number] | null>(null);
  const totalPages = Math.max(1, Math.ceil(predictiveSla.riskTicketTotalCount / (predictiveSla.riskTicketPageSize || 10)));
  return <>
    <div className="mt-8 overflow-x-auto rounded-xl bg-[#101010]">
      <div className="border-b border-[#202020] p-4"><h3 className="font-semibold">Tickets à risque actuels</h3><p className="mt-1 text-sm text-slate-400">Probabilité et verdict issus de la prédiction courante.</p></div>
      <table className="w-full min-w-[980px] text-left text-sm">
        <thead className="bg-[#141414] text-xs uppercase text-slate-500"><tr><th className="p-3">Ticket</th><th className="p-3">Client</th><th className="p-3">Agent</th><th className="p-3">Priorité</th><th className="p-3">Catégorie</th><th className="p-3">Probabilité</th><th className="p-3">Risque</th></tr></thead>
        <tbody>{predictiveSla.riskTickets.map((ticket) => <ClickableTicketTableRow key={ticket.ticketId} label={`#${ticket.ticketId}: ${ticket.title}`} onActivate={() => setSelectedTicket(ticket)} className="border-t border-[#202020]">
          <td className="p-3"><button type="button" className="text-left hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Ouvrir les détails du ticket #${ticket.ticketId}: ${ticket.title}`} onClick={() => setSelectedTicket(ticket)}>#{ticket.ticketId} · {ticket.title}</button></td>
          <td className="p-3">{ticket.client}</td><td className="p-3">{ticket.agent}</td><td className="p-3">{ticket.priority}</td><td className="p-3">{ticket.category}</td><td className="p-3">{formatFrenchPercent(ticket.probability * 100)}</td><td className="p-3">{ticket.riskLevel}</td>
        </ClickableTicketTableRow>)}</tbody>
      </table>
      <div className="flex items-center justify-end gap-3 p-3 text-sm text-slate-400"><button type="button" aria-label="Page précédente" disabled={loading || predictiveSla.riskTicketPage <= 1} onClick={() => onPage(-1)} className="flex h-9 w-9 items-center justify-center rounded-lg bg-[#141414] text-slate-200 transition hover:text-primary disabled:opacity-30"><ChevronLeft className="h-4 w-4" /></button><span>{loading ? 'Chargement…' : `Page ${predictiveSla.riskTicketPage || 1} / ${totalPages} · ${formatFrenchNumber(predictiveSla.riskTicketTotalCount)} tickets`}</span><button type="button" aria-label="Page suivante" disabled={loading || predictiveSla.riskTicketPage >= totalPages} onClick={() => onPage(1)} className="flex h-9 w-9 items-center justify-center rounded-lg bg-[#141414] text-slate-200 transition hover:text-primary disabled:opacity-30"><ChevronRight className="h-4 w-4" /></button></div>
    </div>
    {selectedTicket && <TicketDetailsOverlay
      ariaLabel="Détails du ticket à risque SLA du rapport"
      kicker={<SmartTicketsWordmark>· Risque SLA courant</SmartTicketsWordmark>}
      title={selectedTicket.title || `Ticket #${selectedTicket.ticketId}`}
      subtitle={`#${selectedTicket.ticketId} · ${selectedTicket.riskLevel}`}
      badge={<><span className="priority-stamp">RISQUE · {selectedTicket.riskLevel}</span><span className="ticket-priority-caption">Priorité · {selectedTicket.priority}</span></>}
      onDismiss={() => setSelectedTicket(null)}
    >
      <TicketDetailsFacts facts={[
        { label: 'Client', value: selectedTicket.client || 'Non renseigné', Icon: Building2 },
        { label: 'Agent responsable', value: selectedTicket.agent || 'Non assigné', Icon: UserRound },
        { label: 'Catégorie', value: selectedTicket.category || 'Non renseignée', Icon: Tags },
        { label: 'Priorité métier', value: selectedTicket.priority || 'Non renseignée', Icon: CircleDot },
        { label: 'Cible SLA', value: selectedTicket.slaTarget || 'Non renseignée', Icon: Clock3 },
        { label: 'Nature des données', value: selectedTicket.dataNature || 'Non renseignée', Icon: CircleDot },
        { label: 'Statut de la prédiction', value: selectedTicket.predictionStatus || 'Non renseigné', Icon: ShieldAlert },
      ]} />
      <TicketDetailsMetrics title="Indicateur SLA" metrics={[{
        Icon: ShieldAlert,
        label: 'Probabilité de dépassement',
        displayValue: Number.isFinite(selectedTicket.probability) && selectedTicket.probability >= 0 && selectedTicket.probability <= 1 ? formatFrenchPercent(selectedTicket.probability * 100) : 'N/A',
        rangeDescription: 'Probabilité issue de la prédiction courante; un verdict observé est une information distincte.',
        value: Number.isFinite(selectedTicket.probability) && selectedTicket.probability >= 0 && selectedTicket.probability <= 1 ? selectedTicket.probability * 100 : null,
      }]} />
      <p className="ticket-receipt-note">Les probabilités et statuts correspondent aux données du rapport courant; ils ne constituent pas une confirmation d’un dépassement réel.</p>
    </TicketDetailsOverlay>}
  </>;
}

function ReportTables({ report, sectionId, topsisPage = 1, topsisPageSize = 10, onTopsisPage = () => undefined, onTopsisPageSize = () => undefined }: { report: ReportResponse; sectionId: string; topsisPage?: number; topsisPageSize?: number; onTopsisPage?: (page: number) => void; onTopsisPageSize?: (size: number) => void }) {
  const [selectedRanking, setSelectedRanking] = useState<ReportResponse['topsis']['rankings'][number] | null>(null);
  if (sectionId === 'workload') return <div className="mt-7 overflow-x-auto"><table className="w-full min-w-[560px] text-left text-sm"><thead className="border-b border-[#2A2A2A] text-xs uppercase text-slate-500"><tr><th className="p-3">Agent / groupe</th><th className="p-3">Actifs (périmètre)</th><th className="p-3">Clôturés (cohorte)</th></tr></thead><tbody>{report.workload.agents.map((item) => <tr key={`${item.agentId}-${item.label}`} className="border-b border-white/5"><td className="p-3">{item.label}</td><td className="p-3">{formatFrenchNumber(item.activeTickets)}</td><td className="p-3">{formatFrenchNumber(item.closedTickets)}</td></tr>)}</tbody></table></div>;
  if (sectionId === 'topsis') {
    const start = (topsisPage - 1) * topsisPageSize;
    const rankings = report.topsis.rankings.slice(start, start + topsisPageSize);
    const totalPages = Math.max(1, Math.ceil(report.topsis.rankings.length / topsisPageSize));
    const first = report.topsis.rankings.length === 0 ? 0 : start + 1;
    const last = Math.min(start + topsisPageSize, report.topsis.rankings.length);
    return <>
      <div className="mt-7 overflow-x-auto rounded-xl bg-[#101010]">
        <table className="w-full min-w-[980px] text-left text-sm">
          <thead className="border-b border-[#202020] text-xs uppercase text-slate-500"><tr><th className="p-3">Rang</th><th className="p-3">Ticket</th><th className="p-3">Client</th><th className="p-3">Catégorie</th><th className="p-3">Priorité</th><th className="p-3">Score</th><th className="p-3">Risque SLA</th><th className="p-3">Satisfaction prédite</th></tr></thead>
          <tbody>{rankings.map((item) => <ClickableTicketTableRow key={item.ticketId} label={`#${item.ticketId}: ${item.title}`} onActivate={() => setSelectedRanking(item)} className="border-b border-[#202020]">
            <td className="p-3">{item.rank}</td>
            <td className="p-3"><button type="button" className="text-left hover:text-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Ouvrir les détails du ticket #${item.ticketId}: ${item.title}`} onClick={() => setSelectedRanking(item)}>#{item.ticketId} · {item.title}</button></td>
            <td className="p-3">{item.client}</td><td className="p-3">{item.category}</td><td className="p-3">{item.priority}</td><td className="p-3">{formatFrenchTopsisScore(item.proximityCoefficient)}</td><td className="p-3">{formatFrenchTopsisScore(item.slaRisk)}</td><td className="p-3">{formatFrenchTopsisSatisfaction(item.predictedSatisfaction)}</td>
          </ClickableTicketTableRow>)}</tbody>
        </table>
        <div className="flex flex-wrap items-center justify-between gap-3 p-3 text-sm text-slate-400"><span>{first}–{last} sur {report.topsis.rankings.length}</span><label className="flex items-center gap-2">Afficher <select value={topsisPageSize} onChange={(event) => onTopsisPageSize(Number(event.target.value))} className="report-list-control rounded-md border-0 bg-[#141414] px-3 py-2 text-sm text-white"><option value={10}>10</option><option value={20}>20</option><option value={50}>50</option></select></label><div className="flex items-center gap-2"><button type="button" aria-label="Page précédente" disabled={topsisPage <= 1} onClick={() => onTopsisPage(topsisPage - 1)} className="flex h-9 w-9 items-center justify-center rounded-lg bg-[#141414] text-slate-200 transition hover:text-primary disabled:opacity-30"><ChevronLeft className="h-4 w-4" /></button><span className="text-xs text-slate-500">{topsisPage}/{totalPages}</span><button type="button" aria-label="Page suivante" disabled={topsisPage >= totalPages} onClick={() => onTopsisPage(topsisPage + 1)} className="flex h-9 w-9 items-center justify-center rounded-lg bg-[#141414] text-slate-200 transition hover:text-primary disabled:opacity-30"><ChevronRight className="h-4 w-4" /></button></div></div>
      </div>
      {report.topsis.unrankedTickets.length > 0 && <div className="mt-7 overflow-x-auto rounded-xl border border-[#7c2d12] bg-[#24130c]">
        <div className="border-b border-[#7c2d12] p-4">
          <h3 className="font-semibold text-white">Tickets non classés</h3>
          <p className="mt-1 text-sm text-slate-300">La durée estimée étant indisponible, aucun rang ni score TOPSIS n’est attribué à ces tickets.</p>
        </div>
        <table className="w-full min-w-[640px] text-left text-sm">
          <thead className="bg-[#1c110c] text-xs uppercase text-slate-400"><tr><th className="p-3">Ticket</th><th className="p-3">Client</th><th className="p-3">Priorité</th><th className="p-3">Motif</th></tr></thead>
          <tbody>{report.topsis.unrankedTickets.map((item) => <tr key={item.ticketId} className="border-t border-[#7c2d12]">
            <td className="p-3">#{item.ticketId} · {item.title}</td>
            <td className="p-3">{item.client}</td>
            <td className="p-3">{item.priority}</td>
            <td className="p-3 text-primary">{item.reason}</td>
          </tr>)}</tbody>
        </table>
      </div>}
      {selectedRanking && <TicketDetailsOverlay
        ariaLabel="Détails du ticket du classement TOPSIS du rapport"
        kicker={<SmartTicketsWordmark>· Reçu de priorisation</SmartTicketsWordmark>}
        title={selectedRanking.title || `Ticket #${selectedRanking.ticketId}`}
        subtitle={`#${selectedRanking.ticketId} · Rang TOPSIS #${selectedRanking.rank}`}
        badge={<><span className="priority-stamp">PRIORITÉ · {selectedRanking.priority}</span><span className="ticket-priority-caption">Priorité métier</span></>}
        onDismiss={() => setSelectedRanking(null)}
      >
        <TicketDetailsFacts facts={[
          { label: 'Client', value: selectedRanking.client || 'Non renseigné', Icon: Building2 },
          { label: 'Catégorie', value: selectedRanking.category || 'Non renseignée', Icon: Tags },
          { label: 'Priorité métier', value: selectedRanking.priority || 'Non renseignée', Icon: CircleDot },
          { label: 'Durée d’intervention estimée', value: Number.isFinite(selectedRanking.estimatedDurationMinutes) ? `${selectedRanking.estimatedDurationMinutes.toLocaleString('fr-FR')} min` : 'N/A', Icon: Clock3 },
          { label: 'Prédiction SLA disponible', value: selectedRanking.slaPredictionAvailable ? 'Oui' : 'Non', Icon: ShieldAlert },
          { label: 'Prédiction de satisfaction disponible', value: selectedRanking.satisfactionPredictionAvailable ? 'Oui' : 'Non', Icon: Smile },
        ]} />
        <TicketDetailsMetrics metrics={[
          { Icon: Gauge, label: 'Score TOPSIS relatif', displayValue: formatFrenchTopsisScore(selectedRanking.proximityCoefficient), rangeDescription: 'Coefficient de proximité pour comparer les tickets, pas une probabilité.', value: selectedRanking.proximityCoefficient >= 0 && selectedRanking.proximityCoefficient <= 1 ? selectedRanking.proximityCoefficient * 100 : null },
          { Icon: ShieldAlert, label: 'Risque SLA estimé', displayValue: selectedRanking.slaPredictionAvailable ? formatFrenchTopsisScore(selectedRanking.slaRisk) : 'N/A', rangeDescription: 'Estimation prédictive du dépassement SLA.', value: selectedRanking.slaPredictionAvailable && selectedRanking.slaRisk >= 0 && selectedRanking.slaRisk <= 1 ? selectedRanking.slaRisk * 100 : null },
          { Icon: Smile, label: 'Satisfaction prédite', displayValue: selectedRanking.satisfactionPredictionAvailable ? formatFrenchTopsisSatisfaction(selectedRanking.predictedSatisfaction) : 'N/A', rangeDescription: 'Note prédite sur 5; distincte d’une note réellement enregistrée.', value: selectedRanking.satisfactionPredictionAvailable && selectedRanking.predictedSatisfaction >= 1 && selectedRanking.predictedSatisfaction <= 5 ? selectedRanking.predictedSatisfaction / 5 * 100 : null },
        ]} />
        <p className="ticket-receipt-note">Les scores sont des estimations relatives ou prédictives selon l’indicateur; ils ne représentent pas tous une probabilité.</p>
      </TicketDetailsOverlay>}
    </>;
  }
  if (sectionId === 'historical-sla') return <div className="mt-7 overflow-x-auto"><table className="w-full text-left text-sm"><thead className="border-b border-white/10 text-xs uppercase text-slate-500"><tr><th className="p-3">Période</th><th className="p-3">Éligibles</th><th className="p-3">Conformes</th><th className="p-3">Dépassements</th><th className="p-3">Conformité</th></tr></thead><tbody>{report.sla.historicalTrends?.map((item) => <tr key={item.period} className="border-b border-white/5"><td className="p-3">{item.period}</td><td className="p-3">{item.eligibleCount}</td><td className="p-3">{item.compliantCount}</td><td className="p-3">{item.breachedCount}</td><td className="p-3">{item.complianceRate == null ? '—' : `${item.complianceRate.toFixed(1)} %`}</td></tr>)}</tbody></table></div>;
  return null;
}

export default function RapportPdf() {
  const [filters, setFilters] = useState<ReportRequest>({ timezone: 'Africa/Tunis', riskTicketPageSize: 10 });
  const [report, setReport] = useState<ReportResponse | null>(null);
  const chartNarratives = useMemo(
    () => report ? buildReportChartNarratives(report) : new Map<string, string>(),
    [report],
  );
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [reportRefreshFailed, setReportRefreshFailed] = useState(false);
  const [topsisPage, setTopsisPage] = useState(1);
  const [topsisPageSize, setTopsisPageSize] = useState(10);
  const [riskTableData, setRiskTableData] = useState<ReportResponse['predictiveSla'] | null>(null);
  const [riskTableLoading, setRiskTableLoading] = useState(false);
  const [printReportData, setPrintReportData] = useState<ReportResponse | null>(null);
  const reportRequestId = useRef(0);
  const reportController = useRef<AbortController | null>(null);
  const lastAppliedFilters = useRef({
    from: filters.from,
    to: filters.to,
  });
  const filtersPending = lastAppliedFilters.current.from !== filters.from
    || lastAppliedFilters.current.to !== filters.to;
  const riskPageRequestId = useRef(0);
  const riskPageController = useRef<AbortController | null>(null);
  const load = async (request = filters) => {
    lastAppliedFilters.current = {
      from: request.from,
      to: request.to,
    };
    const requestId = ++reportRequestId.current;
    reportController.current?.abort();
    const controller = new AbortController();
    reportController.current = controller;
    riskPageRequestId.current += 1;
    riskPageController.current?.abort();
    riskPageController.current = null;
    setRiskTableLoading(false);
    setLoading(true);
    setError(null);
    setReportRefreshFailed(false);
    try {
      const nextReport = await getReport(request, controller.signal);
      if (controller.signal.aborted || reportRequestId.current !== requestId) return;
      setReport(nextReport);
      setRiskTableData(nextReport.predictiveSla);
      setPrintReportData(null);
    } catch (cause: unknown) {
      if (controller.signal.aborted || reportRequestId.current !== requestId) return;
      setError(apiErrorMessage(cause, 'Impossible de charger le rapport.'));
      setReportRefreshFailed(true);
    } finally {
      if (!controller.signal.aborted && reportRequestId.current === requestId) {
        reportController.current = null;
        setLoading(false);
      }
    }
  };
  useEffect(() => {
    void load();
    return () => {
      reportController.current?.abort();
      riskPageController.current?.abort();
    };
  }, []);
  useEffect(() => {
    const previous = lastAppliedFilters.current;
    if (previous.from === filters.from && previous.to === filters.to) return;

    const timeout = window.setTimeout(() => { void load({ ...filters, riskTicketPage: 1 }); }, 0);
    return () => window.clearTimeout(timeout);
  }, [filters]);
  const sectionData = useMemo(() => {
    const source = new Map((report?.narrativeContext.sections ?? []).map((item) => [item.sectionId, item]));
    const blockSource = new Map<string, ReportNarrativeBlock[]>();
    for (const block of report?.narrativeContext.narrativeBlocks ?? []) blockSource.set(block.sectionId, [...(blockSource.get(block.sectionId) ?? []), block]);
    return sections.map((section) => ({ ...section, meta: section.backendIds.map((id) => source.get(id)).find(Boolean), blocks: section.backendIds.flatMap((id) => blockSource.get(id) ?? []).sort((a, b) => a.order - b.order) }));
  }, [report]);
  const resetFilters = () => {
    setFilters((current) => ({
      timezone: current.timezone,
      riskTicketPageSize: current.riskTicketPageSize,
    }));
  };
  const changePage = async (delta: number) => {
    if (!riskTableData) return;
    const current = riskTableData.riskTicketPage || 1;
    const size = riskTableData.riskTicketPageSize || 10;
    const last = Math.max(1, Math.ceil(riskTableData.riskTicketTotalCount / size));
    const page = getNextPaginationPage(current, delta, last);
    if (page === current) return;
    const reportRunId = riskTableData.reportRunId ?? report?.predictiveSla.reportRunId;
    riskPageController.current?.abort();
    const controller = new AbortController();
    riskPageController.current = controller;
    const requestId = ++riskPageRequestId.current;
    setRiskTableLoading(true);
    setError(null);
    try {
      const nextRiskTickets = await getSlaRiskTickets(
        {
          reportRunId: reportRunId ?? undefined,
          riskTicketPage: page,
          riskTicketPageSize: size,
        },
        controller.signal,
      );
      if (nextRiskTickets.reportRunId !== reportRunId) {
        throw new Error('La page SLA reçue ne correspond pas à la génération du rapport affichée.');
      }
      if (!controller.signal.aborted && riskPageRequestId.current === requestId) {
        setRiskTableData(nextRiskTickets);
      }
    } catch (cause: unknown) {
      if (!controller.signal.aborted && riskPageRequestId.current === requestId) {
        setError(apiErrorMessage(cause, 'Impossible de charger la page du tableau SLA.'));
      }
    } finally {
      if (!controller.signal.aborted && riskPageRequestId.current === requestId) {
        riskPageController.current = null;
        setRiskTableLoading(false);
      }
    }
  };
  const printReport = async () => {
    if (!report || loading || reportRefreshFailed || filtersPending) return;
    const requestId = reportRequestId.current;
    const ensureReportIsCurrent = () => {
      if (reportRequestId.current !== requestId) {
        throw new Error('Le rapport a été actualisé pendant la préparation de l’impression. Relancez l’impression avec la nouvelle génération.');
      }
    };
    try {
      const reportRunId = report.predictiveSla.reportRunId;
      if (!reportRunId) {
        throw new Error('La génération du rapport a expiré. Rechargez le rapport avant l’impression.');
      }
      const printPageSize = 500;
      const completeRiskTickets: ReportResponse['predictiveSla']['riskTickets'] = [];
      const seenTicketIds = new Set<number>();
      let printRiskTicketTotalCount = 0;
      let printRiskPage = 1;
      let printRequestCount = 0;

      while (printRequestCount === 0
        || completeRiskTickets.length < printRiskTicketTotalCount) {
        const printRiskPageData = await getSlaRiskTickets({
          reportRunId,
          riskTicketPage: printRiskPage,
          riskTicketPageSize: printPageSize,
        });
        printRequestCount += 1;
        ensureReportIsCurrent();
        if (printRiskPageData.reportRunId !== reportRunId) {
          throw new Error('Les pages SLA ne correspondent pas à la génération du rapport affichée.');
        }
        if (printRequestCount > 1 && printRiskPageData.riskTicketTotalCount !== printRiskTicketTotalCount) {
          throw new Error('Le nombre de tickets SLA a changé pendant la préparation de l’impression.');
        }
        printRiskTicketTotalCount = printRiskPageData.riskTicketTotalCount;

        if (printRequestCount === 1 && printRiskTicketTotalCount === 0) {
          break;
        }

        if (printRiskPageData.riskTickets.length === 0) {
          throw new Error('Impossible de récupérer tous les tickets SLA pour l’impression.');
        }
        for (const ticket of printRiskPageData.riskTickets) {
          if (seenTicketIds.has(ticket.ticketId)) {
            throw new Error('Une page SLA du rapport contient un ticket en double.');
          }
          seenTicketIds.add(ticket.ticketId);
          completeRiskTickets.push(ticket);
        }

        if (completeRiskTickets.length === printRiskTicketTotalCount) {
          break;
        }
        if (completeRiskTickets.length > printRiskTicketTotalCount) {
          throw new Error('Le nombre de tickets SLA dépasse le total annoncé par le rapport.');
        }

        printRiskPage += 1;
      }
      if (completeRiskTickets.length !== printRiskTicketTotalCount) {
        throw new Error('L’impression du rapport n’a pas récupéré tous les tickets SLA.');
      }

      ensureReportIsCurrent();
      setPrintReportData({
        ...report,
        predictiveSla: {
          ...report.predictiveSla,
          riskTickets: completeRiskTickets,
          riskTicketTotalCount: printRiskTicketTotalCount,
          riskTicketPage: 1,
          riskTicketPageSize: printPageSize,
        },
      });
      await new Promise<void>((resolve) => window.requestAnimationFrame(() => resolve()));
      ensureReportIsCurrent();
      await new Promise<void>((resolve) => window.requestAnimationFrame(() => resolve()));
      ensureReportIsCurrent();
      await prepareReportPrint();
      ensureReportIsCurrent();
      window.addEventListener('afterprint', clearReportPrint, { once: true });
      window.print();
    } catch (cause) {
      clearReportPrint();
      setError(cause instanceof Error ? cause.message : 'Impossible de préparer le rapport pour impression.');
    }
  };
  if (loading && !report) return <main role="status" aria-live="polite" className="min-h-screen bg-[#0A0A0A] p-12 text-slate-200"><RefreshCw aria-hidden="true" className="animate-spin" /><p className="mt-4">Chargement du rapport décisionnel…</p></main>;
  return <><main className="report-screen min-h-screen bg-[#0A0A0A] text-slate-100 print:hidden"><div className="report-ticket-frame mx-auto max-w-[1280px] px-3 py-6 sm:px-6 sm:py-8 lg:px-12 lg:py-10">
    <header className="report-ticket-header border-b border-[#202020] bg-[#0A0A0A] pb-8">
      <div className="flex flex-wrap items-start justify-between gap-5">
        <div>
          <p className="report-ticket-kicker text-xs uppercase tracking-[.3em] text-primary">
            <span aria-hidden="true" className="report-ticket-barcode" />
            ITANIS · ANALYSE DÉCISIONNELLE
          </p>
          <h1 className="mt-3 text-4xl font-semibold tracking-tight">Rapport Décisionnel Intelligent</h1>
          <p className="mt-2 text-lg text-slate-400">Performance HelpDesk, analyse prédictive et aide à la décision</p>
        </div>
        <button type="button" onClick={() => { void printReport(); }} disabled={!report || loading || reportRefreshFailed || filtersPending} className="report-action-button report-print-button flex h-11 items-center gap-2 rounded-lg bg-[#141414] px-4 text-sm font-semibold text-white hover:bg-[#1A1A1A] hover:text-primary disabled:cursor-not-allowed disabled:opacity-50">
          <Download size={16} /> Imprimer / Enregistrer en PDF
        </button>
      </div>
      <div className="mt-6 flex flex-wrap items-end justify-between gap-4">
        {report && <p className="text-sm text-slate-400">Généré le {formatReportDateTime(report.metadata.generatedAt, report.metadata.timeZone)}</p>}
        <div id="report-filters" aria-busy={loading || filtersPending} className="report-filter-bar ml-auto flex flex-wrap items-end gap-3 scroll-mt-24">
          <label className="text-xs text-slate-400">
            Du
            <input type="date" value={filters.from ?? ''} onChange={(event) => setFilters({ ...filters, from: event.target.value || undefined })} className="report-filter-control mt-1 block h-11 rounded-lg border-0 bg-[#101010] px-3 text-sm text-white" />
          </label>
          <label className="text-xs text-slate-400">
            Au
            <input type="date" value={filters.to ?? ''} onChange={(event) => setFilters({ ...filters, to: event.target.value || undefined })} className="report-filter-control mt-1 block h-11 rounded-lg border-0 bg-[#101010] px-3 text-sm text-white" />
          </label>
          <button type="button" onClick={resetFilters} className="report-action-button h-11 rounded-lg bg-[#141414] px-5 text-sm font-semibold text-white transition hover:bg-[#1A1A1A] hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#454545]">
            Réinitialiser les filtres
          </button>
        </div>
      </div>
    </header>
    {(loading || filtersPending) && report && <p role="status" className="border border-white/10 bg-white/5 p-4 text-sm text-slate-300">Filtres modifiés ou actualisation en cours; les données affichées proviennent du dernier chargement réussi.</p>}
    {error && <div role="alert" className="flex flex-wrap items-center gap-3 border border-red-400/30 bg-red-500/10 p-5 text-red-200"><AlertCircle aria-hidden="true" />{error}{reportRefreshFailed && report && <p className="basis-full">Le rapport affiché provient du dernier chargement réussi et peut ne pas correspondre aux filtres actuels.</p>}<button type="button" onClick={() => { void load(); }} disabled={loading} className="ml-auto rounded border border-red-200/30 px-3 py-2 text-sm hover:bg-red-200/10 disabled:opacity-50">Réessayer</button></div>}
    {report && sectionData.some((section) => section.meta?.status === 'PARTIAL' || section.meta?.status === 'NOT_AVAILABLE' || section.meta?.status === 'INSUFFICIENT_DATA') && <aside role="status" className="mt-6 rounded border border-[#7c2d12] bg-[#24130c] p-4 text-sm text-[#f97316]"><p className="font-semibold">Disponibilité des données par section</p><ul className="mt-2 list-disc space-y-1 pl-5">{sectionData.filter((section) => section.meta?.status === 'PARTIAL' || section.meta?.status === 'NOT_AVAILABLE' || section.meta?.status === 'INSUFFICIENT_DATA').map((section) => <li key={section.id}><strong>{section.title} :</strong> {section.meta?.status === 'PARTIAL' ? 'données partiellement disponibles.' : section.meta?.status === 'INSUFFICIENT_DATA' ? 'données insuffisantes pour produire une analyse fiable.' : 'données non disponibles dans le périmètre courant.'}</li>)}</ul></aside>}
    {report && <div className="space-y-16">{sectionData.map((section, index) => { const charts = reportChartsForSection(report, section.id); const analyticalSection = !['executive-summary', 'findings-recommendations', 'action-plan', 'methodology-limitations'].includes(section.id); const showNarrativeBlocks = !['findings-recommendations', 'action-plan', 'methodology-limitations', 'real-satisfaction-notes'].includes(section.id); return <section id={`report-${section.id}`} key={section.id} className={`${index === 0 ? 'rounded-xl bg-[#101010] px-6 py-7 lg:px-10' : 'border-t border-[#202020] pt-10'} scroll-mt-24`}><div><p className="text-xs uppercase tracking-[.25em] text-primary">{String(index + 1).padStart(2, '0')} · {section.title}</p><h2 className="mt-2 text-2xl font-semibold">{section.title}</h2></div>{showNarrativeBlocks && <div className="mt-5 max-w-5xl"><Blocks blocks={section.blocks} analytical={analyticalSection} /></div>}
      {section.id === 'executive-summary' && <><div className="mt-8"><MetricGrid items={ [['Tickets créés dans la période', formatFrenchNumber(report.kpis.totalTickets)], ['Clôturés à date', formatFrenchNumber(report.kpis.closedTickets)], ...(report.kpis.activeTickets > 0 ? [['Actifs à date', formatFrenchNumber(report.kpis.activeTickets)] as [string, string]] : []), ['Clôture avant fin de période', formatClosureRateSummary(report)], ['Résolution moyenne', report.resolution.averageMinutes == null ? '—' : `${formatFrenchNumber(report.resolution.averageMinutes)} min`], ['Résolution médiane', report.resolution.medianMinutes == null ? '—' : `${formatFrenchNumber(report.resolution.medianMinutes)} min`], ['SLA historique', report.sla.complianceRate == null ? '—' : formatFrenchPercent(report.sla.complianceRate)], ['Risque SLA courant', report.predictiveSla.riskRate == null ? '—' : formatFrenchPercent(report.predictiveSla.riskRate)]]} />{(() => { const closure = report.kpis.items.find((item) => item.key === 'ClosureRate'); const lateClosures = closure?.numerator == null ? null : report.kpis.closedTickets - closure.numerator; const creationPeriod = formatReportPeriod(report.metadata.from, report.metadata.to, report.metadata.timeZone); return lateClosures != null && lateClosures > 0 ? <p className="mt-4 text-base leading-7 text-slate-300">{formatFrenchNumber(lateClosures)} tickets supplémentaires ont été clôturés après la fin de la période de création historique; ils appartiennent à la cohorte créée sur la période du {creationPeriod}.</p> : null; })()}</div><AlertPanel alerts={report.alerts} /></>}
      {section.id === 'activity' && <><MetricGrid items={[[ 'Tickets créés dans la période', formatFrenchNumber(report.kpis.totalTickets)], ['Clôturés à date', formatFrenchNumber(report.kpis.closedTickets)], ...(report.kpis.activeTickets > 0 ? [['Actifs à date', formatFrenchNumber(report.kpis.activeTickets)] as [string, string]] : []), ['Clôture avant fin de période', formatClosureRateSummary(report)]]} /><ActivityTable report={report} /></>}
      {section.id === 'resolution-time' && <MetricGrid items={[['Durées valides', formatFrenchNumber(report.resolution.validDurationCount)], ['Moyenne', report.resolution.averageMinutes == null ? '—' : `${formatFrenchNumber(report.resolution.averageMinutes)} min`], ['Médiane', report.resolution.medianMinutes == null ? '—' : `${formatFrenchNumber(report.resolution.medianMinutes)} min`], ['P90', report.resolution.p90Minutes == null ? '—' : `${formatFrenchNumber(report.resolution.p90Minutes)} min`]]} />}
      {section.id === 'historical-sla' && <><MetricGrid items={[['Éligibles', formatFrenchNumber(report.sla.totalEligibleTickets)], ['Conformes', formatFrenchNumber(report.sla.compliantCount)], ['Dépassements', formatFrenchNumber(report.sla.breachedCount)], ['Taux', report.sla.complianceRate == null ? '—' : formatFrenchPercent(report.sla.complianceRate)]]} /><ReportTables report={report} sectionId={section.id} /></>}
      {section.id === 'current-sla-intelligence' && <><p role="note" className="mb-4 text-xs font-semibold uppercase tracking-wide text-primary">PRÉDICTION · Risque SLA actuel · Référence : {report.scopes.predictiveAsOf ? formatReportDateTime(report.scopes.predictiveAsOf, report.metadata.timeZone) : '—'}</p>{report.predictiveSla.populationEligible === 0 ? <p role="status" className="rounded border border-[#343434] bg-[#131313] p-4 text-sm text-slate-300">Aucune prédiction SLA disponible pour la population courante.</p> : <MetricGrid items={[[ 'Population ouverte actuelle', report.predictiveSla.populationTotal.toLocaleString()], ['Éligibles aux prédictions', report.predictiveSla.populationEligible.toLocaleString()], ['Prédictions réussies', report.predictiveSla.predictionsSucceeded.toLocaleString()], ['Risques prédits', report.predictiveSla.riskCount.toLocaleString()], ['Taux de risque', report.predictiveSla.riskRate == null ? '—' : `${report.predictiveSla.riskRate.toFixed(1)} %`]]} />}{riskTableData && <RiskTable predictiveSla={riskTableData} loading={riskTableLoading} onPage={changePage} />}</>}
      {section.id === 'real-satisfaction-notes' && report.satisfaction.real.noteCount > 0 && <MetricGrid items={[[ 'Moyenne historique', report.satisfaction.real.average == null ? '—' : report.satisfaction.real.average.toFixed(2)], ['Médiane historique', report.satisfaction.real.median == null ? '—' : report.satisfaction.real.median.toFixed(2)]]} />}
      {section.id === 'predicted-satisfaction' && <><p role="note" className="mb-4 text-xs font-semibold uppercase tracking-wide text-primary">PRÉDICTION · Satisfaction actuelle · Référence : {report.predictiveSatisfaction.predictiveAsOf ? formatReportDateTime(report.predictiveSatisfaction.predictiveAsOf, report.metadata.timeZone) : '—'}</p>{report.predictiveSatisfaction.predictionsSucceeded === 0 ? <p role="status" className="rounded border border-[#7c2d12] bg-[#24130c] p-4 text-sm text-[#f97316]">Aucune prédiction de satisfaction réussie n’est disponible pour cette population.</p> : <MetricGrid items={buildPredictedSatisfactionMetricItems(report.predictiveSatisfaction)} />}</>}
      {section.id === 'workload' && <><MetricGrid items={[['Agents en scope', report.workload.agents.length.toLocaleString()], ...(report.workload.agents.reduce((sum, item) => sum + item.activeTickets, 0) > 0 ? [['Tickets actifs', report.workload.agents.reduce((sum, item) => sum + item.activeTickets, 0).toLocaleString()] as [string, string]] : []), ['Tickets clôturés', report.workload.agents.reduce((sum, item) => sum + item.closedTickets, 0).toLocaleString()]]} /><ReportTables report={report} sectionId={section.id} /></>}
      {section.id === 'topsis' && <><MetricGrid items={[[ 'Population', report.topsis.totalPopulation.toLocaleString()], ['Éligibles', report.topsis.eligibleForRanking.toLocaleString()], ...(report.topsis.excludedCount > 0 ? [['Exclus', report.topsis.excludedCount.toLocaleString()] as [string, string]] : []), ...(report.topsis.exclusions.estimatedDurationUnavailable > 0 ? [['Durée estimée indisponible', report.topsis.exclusions.estimatedDurationUnavailable.toLocaleString()] as [string, string]] : [])]} /><ReportTables report={report} sectionId={section.id} topsisPage={topsisPage} topsisPageSize={topsisPageSize} onTopsisPage={setTopsisPage} onTopsisPageSize={(size) => { setTopsisPageSize(size); setTopsisPage(1); }} /></>}
      {charts.length > 0 && <div className={`mt-8 grid gap-8 ${section.id === 'activity' || charts.length === 1 ? '' : 'lg:grid-cols-2'}`}>{charts.map((chart) => <ChartPanel key={chart.chartId} chart={chart} narratives={chartNarratives} />)}</div>}
      {section.id === 'findings-recommendations' && <>
        <CanonicalItems report={report} kind="findings" />
        <section className="mt-8" aria-labelledby="report-recommendations-title">
          <h3 id="report-recommendations-title" className="text-xl font-semibold text-white">Recommandations de revue</h3>
          <CanonicalItems report={report} kind="recommendations" />
        </section>
      </>}
      {section.id === 'action-plan' && <CanonicalItems report={report} kind="actions" />}
      {section.id === 'methodology-limitations' && <Methodology report={report} />}
    </section>; })}</div>}
  </div></main>{report && <ReportPrintView report={printReportData ?? report} chartNarratives={chartNarratives} />}</>;
}

function ActivityTable({ report }: { report: ReportResponse }) { return <div className="mt-7 overflow-x-auto"><table className="w-full text-left text-sm"><thead className="border-b border-white/10 text-xs uppercase text-slate-500"><tr><th className="p-3">Période</th><th className="p-3">Créations du mois</th><th className="p-3">Clôtures du mois</th></tr></thead><tbody>{report.activity.trends.map((item) => <tr key={item.period} className="border-b border-white/5"><td className="p-3">{item.period}</td><td className="p-3">{formatFrenchNumber(item.createdCount)}</td><td className="p-3">{formatFrenchNumber(item.closedCount)}</td></tr>)}</tbody></table></div>; }
function Methodology({ report }: { report: ReportResponse }) { const content = buildMethodologyContent(report); return <div className="mt-7 space-y-7 text-sm"><p className="text-slate-300">{content.introduction}</p><div><h3 className="font-semibold text-white">12.1 Périmètre des données</h3><p className="mt-3 text-slate-300">{content.scope}</p></div><div><h3 className="font-semibold text-white">12.2 Nature des informations</h3><p className="mt-3 text-slate-300">{content.nature}</p></div><div><h3 className="font-semibold text-white">12.3 Modèles et mécanismes d’aide à la décision</h3><p className="mt-3 text-slate-300">{content.mechanisms}</p></div><div><h3 className="font-semibold text-white">12.4 Limitations et conséquences d’interprétation</h3><ul className="mt-3 list-disc space-y-2 pl-5 text-slate-300">{content.limitations.map((item) => <li key={item}>{item}</li>)}</ul></div></div>; }
