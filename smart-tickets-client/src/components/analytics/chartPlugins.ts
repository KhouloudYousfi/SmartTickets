import type { ArcElement, Chart, ChartEvent, LegendItem, Plugin } from 'chart.js';
import { chartOrangePalette } from './chartOptions';

const selectedDonutIndexes = new WeakMap<Chart<'doughnut'>, number>();
const donutBaseColors = new WeakMap<Chart<'doughnut'>, {
  source: unknown[];
  colors: string[];
  applied: unknown[];
}>();

function isDoughnutChart(chart: Chart): chart is Chart<'doughnut'> {
  return 'type' in chart.config && chart.config.type === 'doughnut';
}

function rgbChannels(color: string): [number, number, number] | null {
  const hex = color.match(/^#([0-9a-f]{3}|[0-9a-f]{6})$/i)?.[1];
  if (hex) {
    const expanded = hex.length === 3 ? [...hex].map((channel) => `${channel}${channel}`).join('') : hex;
    return [
      Number.parseInt(expanded.slice(0, 2), 16),
      Number.parseInt(expanded.slice(2, 4), 16),
      Number.parseInt(expanded.slice(4, 6), 16),
    ];
  }
  const rgb = color.match(/^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
  return rgb ? [Number(rgb[1]), Number(rgb[2]), Number(rgb[3])] : null;
}

function emphasizeColor(): string {
  return chartOrangePalette.primary;
}

function chartTextColors() {
  return document.documentElement.dataset.theme === 'light'
    ? {
      primary: '#332B24',
      muted: '#75695E',
      legendPrimary: '#332B24',
      legendMuted: '#75695E',
      surface: '#FFFEFC',
    }
    : {
      primary: '#f5f5f5',
      muted: '#a3a3a3',
      legendPrimary: '#ffffff',
      legendMuted: '#737373',
      surface: '#2b2723',
    };
}

function muteColor(color: string): string {
  const channels = rgbChannels(color);
  return channels ? `rgba(${channels.join(', ')}, 0.28)` : color;
}

function setDonutHighlight(chart: Chart<'doughnut'>, selectedIndex: number) {
  const dataset = chart.data.datasets[0];
  if (!dataset || !Array.isArray(dataset.backgroundColor)) return;

  const currentColors = dataset.backgroundColor as unknown[];
  let state = donutBaseColors.get(chart);
  if (!state || (currentColors !== state.applied && currentColors !== state.source)) {
    state = {
      source: currentColors,
      colors: currentColors.map((color) => typeof color === 'string' ? color : '#f05a28'),
      applied: currentColors,
    };
    donutBaseColors.set(chart, state);
  }

  if (selectedIndex < 0) {
    dataset.backgroundColor = state.colors;
    state.applied = state.colors;
  } else {
    const colors = state.colors.map((color, index) =>
      index === selectedIndex ? emphasizeColor() : muteColor(color));
    dataset.backgroundColor = colors;
    state.applied = colors;
  }
}

export const sharedDonutOptions = {
  responsive: true,
  maintainAspectRatio: false,
  cutout: '52%',
  rotation: -90,
  circumference: 360,
  animation: {
    duration: 1400,
    easing: 'easeOutQuart' as const,
    animateRotate: true,
    animateScale: true,
    delay: (context: { type: string; dataIndex?: number }) =>
      context.type === 'data' ? (context.dataIndex ?? 0) * 70 : 0,
  },
  // Doughnut slices must stay anchored at the chart center while they animate.
  animations: {
    x: { duration: 0 },
    y: { duration: 0 },
    offset: { duration: 260, easing: 'easeOutQuart' as const },
  },
  transitions: {
    active: { animation: { duration: 260, easing: 'easeOutQuart' as const } },
  },
  hoverOffset: 0,
  plugins: {
    legend: {
      position: 'bottom' as const,
      labels: {
        color: '#ffffff',
        boxWidth: 12,
        generateLabels: (chart: Chart<'doughnut'>): LegendItem[] => {
          const dataset = chart.data.datasets[0];
          const values = (dataset?.data ?? []).map((value) => Number(value));
          const total = values.reduce((sum, value) => sum + (Number.isFinite(value) ? value : 0), 0);
          const colors = Array.isArray(dataset?.backgroundColor) ? dataset.backgroundColor : [];
          const textColors = chartTextColors();
          return (chart.data.labels ?? []).map((label, index) => {
            const count = Number.isFinite(values[index]) ? values[index] : 0;
            const percentage = total > 0 ? ` (${((count / total) * 100).toFixed(1)}%)` : '';
            return {
              text: `${String(label)} · ${count.toLocaleString('fr-FR')}${percentage}`,
              fillStyle: typeof colors[index] === 'string' ? colors[index] : '#f05a28',
              strokeStyle: textColors.surface,
              lineWidth: 2,
              fontColor: (selectedDonutIndexes.get(chart) ?? -1) < 0 || selectedDonutIndexes.get(chart) === index
                ? textColors.legendPrimary
                : textColors.legendMuted,
              hidden: !chart.getDataVisibility(index),
              index,
            };
          });
        },
      },
    },
    tooltip: { backgroundColor: '#171717' },
  },
};

export const donutSelectionPlugin: Plugin<'doughnut'> = {
  id: 'smartTicketsDonutCenterDetails',
  afterEvent: (chart, args) => {
    if (!isDoughnutChart(chart)) return;
    const event = args.event as ChartEvent;
    if (!['mousemove', 'mouseout'].includes(event.type)) return;
    if (!event.native) return;
    const previousIndex = selectedDonutIndexes.get(chart) ?? -1;
    const selectedIndex = event.type === 'mouseout'
      ? -1
      : chart.getElementsAtEventForMode(event.native, 'nearest', { intersect: true }, false)[0]?.index
        ?? previousIndex;
    if (selectedIndex === previousIndex) return;
    selectedDonutIndexes.set(chart, selectedIndex);
    const dataset = chart.data.datasets[0];
    if (!dataset) return;
    dataset.offset = Array.from({ length: dataset.data?.length ?? 0 }, (_, index) => index === selectedIndex ? 10 : 0);
    setDonutHighlight(chart, selectedIndex);
    chart.update('active');
  },
  afterDraw: (chart) => {
    if (!isDoughnutChart(chart)) return;
    const meta = chart.getDatasetMeta(0);
    const dataset = chart.data.datasets[0];
    const values = (dataset?.data ?? []).map((value) => Number(value)).map((value) => Number.isFinite(value) ? value : 0);
    const total = values.reduce((sum, value) => sum + value, 0);
    if (!total || meta.data.length === 0) return;

    const area = chart.chartArea;
    const firstArc = meta.data[0] as ArcElement;
    const arcProps = firstArc.getProps(['x', 'y', 'innerRadius'], true);
    const centerX = typeof arcProps.x === 'number' ? arcProps.x : (area.left + area.right) / 2;
    const centerY = typeof arcProps.y === 'number' ? arcProps.y : (area.top + area.bottom) / 2;
    const innerRadius = typeof arcProps.innerRadius === 'number'
      ? arcProps.innerRadius
      : Math.min(area.right - area.left, area.bottom - area.top) * 0.24;
    const selectedIndex = selectedDonutIndexes.get(chart) ?? -1;
    const hasSelection = selectedIndex >= 0 && selectedIndex < values.length;
    const displayedValue = hasSelection ? values[selectedIndex] : total;
    const displayedLabel = hasSelection ? String(chart.data.labels?.[selectedIndex] ?? '') : 'Tickets';
    const percentage = hasSelection ? `${((displayedValue / total) * 100).toFixed(1)}%` : displayedValue.toLocaleString('fr-FR');
    const textColors = chartTextColors();

    const context = chart.ctx;
    context.save();
    context.textAlign = 'center';
    context.textBaseline = 'middle';
    context.fillStyle = textColors.primary;
    context.font = '600 16px Inter, sans-serif';
    context.fillText(percentage, centerX, centerY - 6, innerRadius * 1.65);
    context.fillStyle = textColors.muted;
    context.font = '11px Inter, sans-serif';
    context.fillText(displayedLabel, centerX, centerY + 13, innerRadius * 1.7);
    context.restore();
  },
};
