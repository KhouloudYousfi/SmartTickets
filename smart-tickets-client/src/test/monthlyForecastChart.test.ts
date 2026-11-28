import type { TooltipItem } from 'chart.js';
import { describe, expect, it } from 'vitest';
import type { MonthlyForecast } from '../types/monthlyForecast';
import {
  addMonths,
  buildMonthTimeline,
  createMonthlyChartOptions,
  formatMonthKey,
  getValidForecastPoints,
} from '../components/analytics/monthlyForecastChart';

const forecast: MonthlyForecast = {
  isAvailable: true,
  unavailableReason: null,
  lastObservedMonth: '2026-08',
  points: [
    { month: '2026-10', value: 18, horizon: 2, method: 'RecencyWeightedMovingAverage3' },
    { month: '2026-09', value: 20, horizon: 1, method: 'Naive' },
  ],
};

describe('monthly forecast chart helpers', () => {
  it('formats valid canonical month keys in French and safely rejects invalid month keys', () => {
    expect(formatMonthKey('2026-09')).toBe('sept. 2026');
    expect(formatMonthKey('2026-13')).toBe('');
    expect(formatMonthKey('sept. 2026')).toBe('');
    expect(addMonths('2026-12', 1)).toBe('2027-01');
  });

  it('keeps calendar gaps empty and validates both forecast targets against their origin and horizon', () => {
    expect(buildMonthTimeline(['2026-01', '2026-03'])).toEqual([
      '2026-01',
      '2026-02',
      '2026-03',
    ]);
    expect(getValidForecastPoints(forecast, 0, 100)?.map((point) => point.month)).toEqual([
      '2026-09',
      '2026-10',
    ]);
    expect(getValidForecastPoints({
      ...forecast,
      points: [{ ...forecast.points[1], month: '2026-08' }, forecast.points[0]],
    }, 0, 100)).toBeNull();
    expect(getValidForecastPoints({
      ...forecast,
      points: [{ ...forecast.points[1], value: 101 }, forecast.points[0]],
    }, 0, 100)).toBeNull();
  });

  it('uses the actual chart category index for French ticks and target-month metadata for forecast tooltips', () => {
    const forecastPoints = getValidForecastPoints(forecast, 0, 100)!;
    const monthKeys = buildMonthTimeline(['2026-08', ...forecastPoints.map((point) => point.month)]);
    const axisLabels = monthKeys.map(formatMonthKey);
    const options = createMonthlyChartOptions(
      monthKeys,
      axisLabels,
      forecastPoints,
      new Map([['2026-08', 12]]),
      0,
      100,
      (value) => `${new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 1 }).format(value)} %`,
    );

    const tickCallback = options.scales?.x?.ticks?.callback;
    expect(tickCallback?.call(null as never, 1, 0, [])).toBe('sept. 2026');
    expect(tickCallback?.call(null as never, 2, 1, [])).toBe('oct. 2026');
    expect(axisLabels.join('|')).not.toMatch(/Invalid Date|h[12]|Naive|MovingAverage3/i);

    const forecastItem = {
      chart: null!,
      label: 'sept. 2026',
      parsed: { x: 1, y: 20 },
      raw: 20,
      formattedValue: '20',
      dataset: { label: 'Prévision statistique mensuelle', data: [] },
      datasetIndex: 1,
      dataIndex: 1,
      element: null!,
    } as TooltipItem<'line'>;
    const callbacks = options.plugins?.tooltip?.callbacks;
    expect(callbacks?.title?.call(null as never, [forecastItem])).toBe('Mois cible : sept. 2026');
    expect(callbacks?.label?.call(null as never, forecastItem)).toEqual([
      'Horizon : 1 mois',
      'Méthode : Naive',
      'Valeur estimée : 20 %',
    ]);

    const historicalItem = {
      ...forecastItem,
      parsed: { x: 0, y: 16 },
      dataset: { label: 'Historique observé — mois complets', data: [] },
      datasetIndex: 0,
      dataIndex: 0,
    } as TooltipItem<'line'>;
    expect(callbacks?.title?.call(null as never, [historicalItem])).toBe('Mois observé : août 2026');
    expect(callbacks?.label?.call(null as never, historicalItem)).toEqual([
      'Valeur observée : 16 %',
      'Tickets admissibles : 12',
    ]);
  });
});
