import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { ChartData, ChartOptions } from 'chart.js';
import TimelineChart from '../components/analytics/TimelineChart';

vi.mock('react-chartjs-2', () => ({
  Line: () => <div data-testid="mock-line-chart" />,
}));

const months = Array.from({ length: 15 }, (_, index) => {
  const date = new Date(Date.UTC(2025, index, 1));
  return `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}`;
});

const chartData: ChartData<'line'> = {
  labels: months,
  datasets: [{ label: 'Tickets', data: months.map((_, index) => index) }],
};

const chartOptions: ChartOptions<'line'> = { responsive: true };

describe('TimelineChart', () => {
  it('limits the monthly view to twelve points and supports dragging the selected window backward', () => {
    render(<TimelineChart data={chartData} options={chartOptions} label="Flux des tickets" periodUnit="month" />);

    const range = screen.getByTestId('timeline-range-chart');
    expect(range).toHaveAttribute('data-start-index', '3');
    expect(range).toHaveAttribute('data-end-index', '14');
    expect(screen.queryByRole('button', { name: 'Tout' })).not.toBeInTheDocument();

    const selection = range.querySelector('.timeline-navigator-selection');
    if (!selection || !selection.parentElement) throw new Error('The timeline selection handle is missing.');
    vi.spyOn(selection.parentElement, 'getBoundingClientRect').mockReturnValue({
      width: 100,
      height: 32,
      top: 0,
      right: 100,
      bottom: 32,
      left: 0,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    });

    fireEvent.pointerDown(selection, { pointerId: 1, clientX: 80 });
    fireEvent.pointerMove(selection, { pointerId: 1, clientX: 70 });
    fireEvent.pointerUp(selection, { pointerId: 1, clientX: 70 });

    expect(range).toHaveAttribute('data-start-index', '2');
    expect(range).toHaveAttribute('data-end-index', '13');
  });

  it('keeps the resize handles within the twelve-month maximum', () => {
    render(<TimelineChart data={chartData} options={chartOptions} label="Flux des tickets" periodUnit="month" />);
    const range = screen.getByTestId('timeline-range-chart');
    const startHandle = screen.getByRole('slider', { name: 'Début de période Flux des tickets' });

    fireEvent.change(startHandle, { target: { value: '0' } });

    expect(range).toHaveAttribute('data-start-index', '3');
    expect(range).toHaveAttribute('data-end-index', '14');
  });
});
