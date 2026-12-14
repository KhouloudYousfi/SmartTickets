import { Chart as ChartJS, type Chart } from 'chart.js';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { updateChartsForTheme } from '../components/analytics/chartOptions';

describe('chart theme synchronization', () => {
  const instanceKey = 'smartTicketsChartThemeTest';
  const previousTheme = document.documentElement.dataset.theme;
  const previousDefaultColor = ChartJS.defaults.color;
  const previousDefaultBorderColor = ChartJS.defaults.borderColor;

  afterEach(() => {
    delete ChartJS.instances[instanceKey];
    if (previousTheme === undefined) delete document.documentElement.dataset.theme;
    else document.documentElement.dataset.theme = previousTheme;
    ChartJS.defaults.color = previousDefaultColor;
    ChartJS.defaults.borderColor = previousDefaultBorderColor;
  });

  it('updates chart labels, grids, tooltips, and separators when the theme changes', () => {
    const chart = {
      options: {
        color: '',
        plugins: {
          legend: { labels: { color: '' } },
          tooltip: { backgroundColor: '', titleColor: '', bodyColor: '' },
        },
        scales: {
          x: {
            ticks: { color: '' },
            grid: { color: '' },
            title: { color: '' },
            pointLabels: { color: '' },
          },
        },
      },
      data: { datasets: [{ borderColor: '#141414' }] },
      update: vi.fn(),
    } as unknown as Chart;
    ChartJS.instances[instanceKey] = chart;

    document.documentElement.dataset.theme = 'light';
    updateChartsForTheme();

    expect(chart.options.scales?.x?.ticks?.color).toBe('#5E544A');
    expect(chart.options.scales?.x?.grid?.color).toBe('rgba(112, 82, 54, 0.16)');
    expect(chart.options.plugins?.tooltip?.backgroundColor).toBe('#FFFEFC');
    expect(chart.data.datasets[0]?.borderColor).toBe('#FBF8F3');

    document.documentElement.dataset.theme = 'dark';
    updateChartsForTheme();

    expect(chart.options.scales?.x?.ticks?.color).toBe('#cbd5e1');
    expect(chart.data.datasets[0]?.borderColor).toBe('#2B2723');
    expect(chart.update).toHaveBeenNthCalledWith(1, 'none');
    expect(chart.update).toHaveBeenNthCalledWith(2, 'none');
  });
});
