import { chartOrangePalette } from '../../components/analytics/chartOptions';

export type ReportChartKind = 'line' | 'bar' | 'matrix';
export type ReportChartNarrativeKind = 'time-series' | 'distribution' | 'categorical' | 'heatmap' | 'probability-buckets' | 'top-n';

export type ReportChartSeriesColors = {
  borderColor: string;
  backgroundColor: string;
  hoverBackgroundColor: string;
};

const lineCharts = new Set([
  'activity-trends',
  'resolution-trends',
  'historical-sla-trends',
]);

const matrixCharts = new Set(['sla-risk-priority-heatmap']);

export function getReportChartKind(chartId: string): ReportChartKind {
  if (lineCharts.has(chartId)) return 'line';
  if (matrixCharts.has(chartId)) return 'matrix';
  return 'bar';
}

export function getReportChartSeriesColors(chartId: string, seriesKey: string): ReportChartSeriesColors | null {
  if (chartId !== 'workload-by-agent') return null;

  const series = seriesKey.toLowerCase();
  if (series === 'active') {
    return {
      borderColor: chartOrangePalette.secondary,
      backgroundColor: chartOrangePalette.secondaryFill,
      hoverBackgroundColor: chartOrangePalette.primary,
    };
  }
  if (series === 'closed-cohort') {
    return {
      borderColor: chartOrangePalette.primary,
      backgroundColor: chartOrangePalette.primaryFill,
      hoverBackgroundColor: chartOrangePalette.primary,
    };
  }
  return null;
}

export function getReportChartSection(chartId: string): string {
  if (chartId.startsWith('activity') || chartId === 'category-distribution') return 'activity';
  if (chartId.startsWith('resolution')) return 'resolution-time';
  if (chartId.startsWith('historical')) return 'historical-sla';
  if (chartId.startsWith('sla-')) return 'current-sla-intelligence';
  if (chartId.startsWith('satisfaction-real')) return 'real-satisfaction-notes';
  if (chartId.startsWith('satisfaction-current')) return 'predicted-satisfaction';
  if (chartId.startsWith('workload')) return 'workload';
  return '';
}

export function getReportChartNarrativeKind(chartId: string): ReportChartNarrativeKind {
  if (matrixCharts.has(chartId)) return 'heatmap';
  if (chartId.includes('probability-buckets')) return 'probability-buckets';
  if (chartId.includes('distribution')) return 'distribution';
  if (chartId.includes('by-category') || chartId.includes('by-agent')) return 'categorical';
  if (chartId.includes('workload')) return 'top-n';
  if (lineCharts.has(chartId)) return 'time-series';
  return 'categorical';
}
