import type { ChartOptions, TooltipItem } from 'chart.js';
import type { MonthlyForecast, MonthlyForecastPoint } from '../../types/monthlyForecast';
import { sharedLineOptions } from './chartOptions';

export const monthlyObservedColor = '#f05a28';
export const monthlyObservedBackgroundColor = 'rgba(240, 90, 40, 0.45)';
export const monthlyForecastColor = '#e87925';
export const monthlyForecastBackgroundColor = 'rgba(232, 121, 37, 0.4)';

export function isMonthKey(value: string): boolean {
  return /^\d{4}-(0[1-9]|1[0-2])$/.test(value);
}

export function addMonths(monthKey: string, count: number): string | null {
  if (!isMonthKey(monthKey) || !Number.isInteger(count)) return null;
  const [year, month] = monthKey.split('-').map(Number);
  const date = new Date(Date.UTC(year, month - 1 + count, 1));
  return `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}`;
}

export function formatMonthKey(monthKey: string): string {
  if (!isMonthKey(monthKey)) return '';
  const [year, month] = monthKey.split('-').map(Number);
  return new Intl.DateTimeFormat('fr-FR', {
    month: 'short',
    year: 'numeric',
    timeZone: 'UTC',
  }).format(new Date(Date.UTC(year, month - 1, 1)));
}

export function getValidForecastPoints(
  forecast: MonthlyForecast,
  minimum: number,
  maximum: number,
): MonthlyForecastPoint[] | null {
  if (!forecast.isAvailable || !forecast.lastObservedMonth || !isMonthKey(forecast.lastObservedMonth)) {
    return null;
  }
  if (forecast.points.length !== 2) return null;

  const byHorizon = new Map<number, MonthlyForecastPoint>();
  for (const point of forecast.points) {
    if (
      !Number.isInteger(point.horizon)
      || (point.horizon !== 1 && point.horizon !== 2)
      || !isMonthKey(point.month)
      || point.month !== addMonths(forecast.lastObservedMonth, point.horizon)
      || !Number.isFinite(point.value)
      || point.value < minimum
      || point.value > maximum
      || !point.method.trim()
      || byHorizon.has(point.horizon)
    ) {
      return null;
    }
    byHorizon.set(point.horizon, point);
  }

  const first = byHorizon.get(1);
  const second = byHorizon.get(2);
  return first && second ? [first, second] : null;
}

export function buildMonthTimeline(monthKeys: readonly string[]): string[] {
  const validKeys = [...new Set(monthKeys.filter(isMonthKey))].sort();
  if (validKeys.length === 0) return [];

  const timeline: string[] = [];
  let month = validKeys[0];
  const lastMonth = validKeys[validKeys.length - 1];
  while (month <= lastMonth) {
    timeline.push(month);
    const nextMonth = addMonths(month, 1);
    if (!nextMonth || nextMonth <= month) break;
    month = nextMonth;
  }
  return timeline;
}

export function createMonthlyChartOptions(
  monthKeys: readonly string[],
  axisLabels: readonly string[],
  forecastPoints: readonly MonthlyForecastPoint[],
  historicalCounts: ReadonlyMap<string, number>,
  minimum: number,
  maximum: number,
  formatValue: (value: number) => string,
): ChartOptions<'line'> {
  const forecastByMonth = new Map(forecastPoints.map((point) => [point.month, point]));

  return {
    ...sharedLineOptions,
    plugins: {
      ...sharedLineOptions.plugins,
      tooltip: {
        ...sharedLineOptions.plugins.tooltip,
        callbacks: {
          title: (items: TooltipItem<'line'>[]) => {
            const item = items[0];
            const month = item ? formatMonthKey(monthKeys[item.dataIndex] ?? '') : '';
            if (!month) return 'Mois indisponible';
            return item.dataset.label === 'Prévision statistique mensuelle'
              ? `Mois cible : ${month}`
              : `Mois observé : ${month}`;
          },
          label: (item: TooltipItem<'line'>) => {
            const monthKey = monthKeys[item.dataIndex];
            if (!monthKey || item.parsed.y == null) return 'Valeur indisponible';

            if (item.dataset.label === 'Prévision statistique mensuelle') {
              const forecast = forecastByMonth.get(monthKey);
              if (!forecast) return 'Métadonnées de prévision indisponibles';
              return [
                `Horizon : ${forecast.horizon} mois`,
                `Méthode : ${forecast.method}`,
                `Valeur estimée : ${formatValue(forecast.value)}`,
              ];
            }

            const count = historicalCounts.get(monthKey);
            return count == null
              ? `Valeur observée : ${formatValue(item.parsed.y)}`
              : [`Valeur observée : ${formatValue(item.parsed.y)}`, `Tickets admissibles : ${count}`];
          },
        },
      },
    },
    scales: {
      ...sharedLineOptions.scales,
      x: {
        ...sharedLineOptions.scales.x,
        ticks: {
          ...sharedLineOptions.scales.x.ticks,
          callback: (value) => axisLabels[Number(value)] ?? '',
        },
      },
      y: {
        ...sharedLineOptions.scales.y,
        min: minimum,
        max: maximum,
      },
    },
  };
}
