export const chartOrangePalette = {
  primary: '#f05a28',
  secondary: '#d9481b',
  light: '#bd3e15',
  deep: '#9a3412',
  dark: '#7c2d12',
  primaryFill: 'rgba(240, 90, 40, 0.72)',
  secondaryFill: 'rgba(217, 72, 27, 0.64)',
  lightFill: 'rgba(189, 62, 21, 0.58)',
} as const;

export const chartSeriesColors = [
  chartOrangePalette.primary,
  chartOrangePalette.secondary,
  chartOrangePalette.light,
  chartOrangePalette.deep,
  chartOrangePalette.dark,
] as const;

export const chartSeriesFills = [
  chartOrangePalette.primaryFill,
  chartOrangePalette.secondaryFill,
  chartOrangePalette.lightFill,
  'rgba(194, 65, 12, 0.55)',
  'rgba(154, 52, 18, 0.5)',
] as const;

const axis = {
  ticks: {
    color: '#cbd5e1',
    font: { size: 11 },
    padding: 6,
    maxRotation: 0,
  },
  grid: { color: 'rgba(203, 213, 225, 0.12)' },
};

const sharedCartesianOptions = {
  responsive: true,
  maintainAspectRatio: false,
  animation: { duration: 750, easing: 'easeOutQuart' as const },
  transitions: { active: { animation: { duration: 0 } } },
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
        label: (context: { formattedValue: string; dataset: { label?: string } }) =>
          `${context.formattedValue}${context.dataset.label?.includes('(%)') ? '%' : ''}`,
      },
    },
  },
  scales: {
    x: { ...axis, ticks: { ...axis.ticks, autoSkip: true, maxTicksLimit: 8 } },
    y: axis,
  },
};

export const sharedVerticalBarOptions = {
  ...sharedCartesianOptions,
  animations: { y: { from: 0 } },
};

export const sharedAgentVerticalBarOptions = {
  ...sharedVerticalBarOptions,
  scales: {
    ...sharedVerticalBarOptions.scales,
    x: {
      ...sharedVerticalBarOptions.scales.x,
      ticks: {
        ...sharedVerticalBarOptions.scales.x.ticks,
        autoSkip: false,
        maxRotation: 60,
        minRotation: 45,
        font: { size: 10 },
      },
    },
  },
};

export const sharedHorizontalBarOptions = {
  ...sharedCartesianOptions,
  scales: {
    ...sharedCartesianOptions.scales,
    y: { ...axis, ticks: { ...axis.ticks, autoSkip: false } },
  },
  animations: { x: { from: 0 } },
};

export const sharedLineOptions = {
  ...sharedCartesianOptions,
  animations: { y: { from: 0 } },
};
