import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import InteractivePriorityHeatmap from '../components/analytics/InteractivePriorityHeatmap';
import { ThemeContext } from '../contexts/ThemeContext';

const rows = [{ key: 'high', label: 'Haute' }];
const columns = [{ key: 'sla', label: 'Risque SLA' }];

function renderHeatmap(theme: 'dark' | 'light', count: number, maxCount = count) {
  return render(
    <ThemeContext.Provider value={{ theme, toggleTheme: vi.fn() }}>
      <InteractivePriorityHeatmap
        rows={rows}
        columns={columns}
        cells={[
          { rowKey: 'high', columnKey: 'sla', count },
          ...(maxCount > count ? [{ rowKey: 'other', columnKey: 'sla', count: maxCount }] : []),
        ]}
        rowLabel="Priorité"
      />
    </ThemeContext.Provider>,
  );
}

describe('InteractivePriorityHeatmap theme colors', () => {
  it('uses a warm pale palette and readable warm text in light mode', () => {
    renderHeatmap('light', 10);

    expect(screen.getByRole('button', { name: 'Haute, Risque SLA: 10' })).toHaveStyle({
      backgroundColor: '#e9b18f',
      color: '#514233',
    });
  });

  it('keeps light labels on dark cells and warm dark text on the orange highlight', () => {
    const { rerender } = renderHeatmap('dark', 1, 10);
    expect(screen.getByRole('button', { name: 'Haute, Risque SLA: 1' })).toHaveStyle({
      color: '#f5e9dd',
    });

    rerender(
      <ThemeContext.Provider value={{ theme: 'dark', toggleTheme: vi.fn() }}>
        <InteractivePriorityHeatmap
          rows={rows}
          columns={columns}
          cells={[{ rowKey: 'high', columnKey: 'sla', count: 10 }]}
          rowLabel="Priorité"
        />
      </ThemeContext.Provider>,
    );

    expect(screen.getByRole('button', { name: 'Haute, Risque SLA: 10' })).toHaveStyle({
      backgroundColor: '#f05a28',
      color: '#514233',
    });
  });
});
