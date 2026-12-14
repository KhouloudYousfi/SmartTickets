import type { Chart } from 'chart.js';
import { describe, expect, it, vi } from 'vitest';
import { donutSelectionPlugin, sharedDonutOptions } from '../components/analytics/chartPlugins';

describe('donut center details', () => {
  it('shows selection details without connector lines and animates the selected arc', () => {
    const initialColors = ['#f05a28', '#e87925'];
    const dataset = { data: [3, 7], backgroundColor: initialColors, offset: [] as number[] };
    const fillText = vi.fn();
    const beginPath = vi.fn();
    const moveTo = vi.fn();
    const lineTo = vi.fn();
    const stroke = vi.fn();
    const arc = { getProps: () => ({ x: 100, y: 100, innerRadius: 40 }) };
    const chart = {
      config: { type: 'doughnut' },
      data: { datasets: [dataset], labels: ['Ouvert', 'Clos'] },
      chartArea: { left: 0, right: 200, top: 0, bottom: 200 },
      ctx: {
        save: vi.fn(),
        restore: vi.fn(),
        fillText,
        beginPath,
        moveTo,
        lineTo,
        stroke,
        textAlign: 'left',
        textBaseline: 'alphabetic',
        fillStyle: '',
        font: '',
      },
      getDatasetMeta: () => ({ data: [arc, arc] }),
      getDataVisibility: () => true,
      getElementsAtEventForMode: () => [{ index: 1 }],
      update: vi.fn(),
    } as unknown as Chart<'doughnut'>;

    const legend = sharedDonutOptions.plugins.legend.labels.generateLabels(chart);
    expect(legend.map((item) => item.text)).toEqual(['Ouvert · 3 (30.0%)', 'Clos · 7 (70.0%)']);
    expect(legend.map((item) => item.fontColor)).toEqual(['#ffffff', '#ffffff']);

    donutSelectionPlugin.afterDraw?.(chart, {} as never, {} as never);
    expect(fillText).toHaveBeenNthCalledWith(1, '10', 100, 94, 66);
    expect(fillText).toHaveBeenNthCalledWith(2, 'Tickets', 100, 113, 68);
    expect(beginPath).not.toHaveBeenCalled();
    expect(moveTo).not.toHaveBeenCalled();
    expect(lineTo).not.toHaveBeenCalled();
    expect(stroke).not.toHaveBeenCalled();

    donutSelectionPlugin.afterEvent?.(
      chart,
      { event: { type: 'mousemove', native: {} as Event } } as never,
      {} as never,
    );
    expect(dataset.offset).toEqual([0, 10]);
    expect(dataset.backgroundColor[0]).toBe('rgba(240, 90, 40, 0.28)');
    expect(dataset.backgroundColor[1]).toBe('#f05a28');
    expect(chart.update).toHaveBeenCalledWith('active');
    const hoveredLegend = sharedDonutOptions.plugins.legend.labels.generateLabels(chart);
    expect(hoveredLegend.map((item) => item.fontColor)).toEqual(['#737373', '#ffffff']);

    donutSelectionPlugin.afterDraw?.(chart, {} as never, {} as never);
    expect(fillText).toHaveBeenNthCalledWith(3, '70.0%', 100, 94, 66);
    expect(fillText).toHaveBeenNthCalledWith(4, 'Clos', 100, 113, 68);

    donutSelectionPlugin.afterEvent?.(
      chart,
      { event: { type: 'mouseout', native: {} as Event } } as never,
      {} as never,
    );
    expect(dataset.offset).toEqual([0, 0]);
    expect(dataset.backgroundColor).toEqual(initialColors);
  });

  it('does not draw donut totals or update other chart types on hover', () => {
    const fillText = vi.fn();
    const update = vi.fn();
    const chart = {
      config: { type: 'bar' },
      ctx: { fillText },
      data: { datasets: [{ data: [4], offset: [] }] },
      getDatasetMeta: vi.fn(),
      getElementsAtEventForMode: vi.fn(),
      update,
    } as unknown as Chart<'doughnut'>;

    donutSelectionPlugin.afterDraw?.(chart, {} as never, {} as never);
    donutSelectionPlugin.afterEvent?.(
      chart,
      { event: { type: 'mousemove', native: {} as Event } } as never,
      {} as never,
    );

    expect(fillText).not.toHaveBeenCalled();
    expect(update).not.toHaveBeenCalled();
    expect(chart.getDatasetMeta).not.toHaveBeenCalled();
  });

  it('uses the warm light palette for donut labels and center details', () => {
    const previousTheme = document.documentElement.dataset.theme;
    document.documentElement.dataset.theme = 'light';
    const fillStyles: string[] = [];
    const context = {
      save: vi.fn(),
      restore: vi.fn(),
      fillText: vi.fn(),
      textAlign: 'left',
      textBaseline: 'alphabetic',
      fillStyle: '',
      font: '',
    };
    context.fillText.mockImplementation(() => fillStyles.push(context.fillStyle));
    const arc = { getProps: () => ({ x: 100, y: 100, innerRadius: 40 }) };
    const chart = {
      config: { type: 'doughnut' },
      data: { datasets: [{ data: [4], backgroundColor: ['#f05a28'] }], labels: ['Ouvert'] },
      chartArea: { left: 0, right: 200, top: 0, bottom: 200 },
      ctx: context,
      getDatasetMeta: () => ({ data: [arc] }),
      getDataVisibility: () => true,
    } as unknown as Chart<'doughnut'>;

    try {
      const legend = sharedDonutOptions.plugins.legend.labels.generateLabels(chart);
      expect(legend[0]?.fontColor).toBe('#332B24');

      donutSelectionPlugin.afterDraw?.(chart, {} as never, {} as never);

      expect(fillStyles).toEqual(['#332B24', '#75695E']);
    } finally {
      if (previousTheme === undefined) delete document.documentElement.dataset.theme;
      else document.documentElement.dataset.theme = previousTheme;
    }
  });
});
