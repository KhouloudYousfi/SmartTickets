import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import DashboardRefreshIndicator from '../components/analytics/DashboardRefreshIndicator';
import {
  DASHBOARD_REFRESH_INTERVALS_MS,
  useDashboardRefresh,
  type DashboardRefreshReason,
} from '../hooks/useDashboardRefresh';

function Probe({
  load,
  interval = 60_000,
}: {
  load: (signal: AbortSignal, reason: DashboardRefreshReason) => Promise<string>;
  interval?: number;
}) {
  const refresh = useDashboardRefresh(load, {
    refreshIntervalMs: interval,
    getErrorMessage: () => 'Réseau indisponible',
  });
  return (
    <div>
      <span data-testid="value">{refresh.data ?? 'aucune donnée'}</span>
      <span data-testid="stale">{refresh.isStale ? 'périmée' : 'à jour'}</span>
      <span data-testid="last-updated">{refresh.lastUpdated ?? 'jamais'}</span>
      <DashboardRefreshIndicator isRefreshing={refresh.isRefreshing} />
      {refresh.error && <span>{refresh.error}</span>}
      <button onClick={refresh.refresh}>Actualiser</button>
    </div>
  );
}

function RenderCountProbe({
  load,
  onRender,
}: {
  load: (signal: AbortSignal, reason: DashboardRefreshReason) => Promise<string>;
  onRender: () => void;
}) {
  onRender();
  const refresh = useDashboardRefresh(load, {
    refreshIntervalMs: 60_000,
    staleAfterMs: 20_000,
    getErrorMessage: () => 'Réseau indisponible',
  });
  return (
    <div>
      <span data-testid="stale">{refresh.isStale ? 'périmée' : 'à jour'}</span>
      <DashboardRefreshIndicator isRefreshing={refresh.isRefreshing} />
    </div>
  );
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((resolvePromise, rejectPromise) => {
    resolve = resolvePromise;
    reject = rejectPromise;
  });
  return { promise, resolve, reject };
}

describe('useDashboardRefresh', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
    Object.defineProperty(document, 'visibilityState', {
      configurable: true,
      value: 'visible',
    });
  });

  it('uses intervals that meet the dashboard freshness targets with their response-cache TTLs', () => {
    expect(DASHBOARD_REFRESH_INTERVALS_MS.analytics + 10_000).toBe(25_000);
    expect(DASHBOARD_REFRESH_INTERVALS_MS.predictive + 5_000).toBe(20_000);
    expect(DASHBOARD_REFRESH_INTERVALS_MS.sla).toBe(15_000);
    expect(DASHBOARD_REFRESH_INTERVALS_MS.satisfaction).toBe(15_000);
    expect(DASHBOARD_REFRESH_INTERVALS_MS.topsis).toBe(30_000);
  });

  it('identifies initial, periodic and manual snapshot loads', async () => {
    vi.useFakeTimers();
    const load = vi.fn(async (_signal: AbortSignal, reason: DashboardRefreshReason) => reason);
    render(<Probe load={load} interval={100} />);

    await act(async () => Promise.resolve());
    expect(load).toHaveBeenLastCalledWith(expect.any(AbortSignal), 'load');

    await act(async () => {
      vi.advanceTimersByTime(100);
      await Promise.resolve();
    });
    expect(load).toHaveBeenLastCalledWith(expect.any(AbortSignal), 'interval');

    fireEvent.click(screen.getByRole('button', { name: 'Actualiser' }));
    await act(async () => Promise.resolve());
    expect(load).toHaveBeenLastCalledWith(expect.any(AbortSignal), 'manual');
  });

  it('keeps the last successful data visible and marks it stale after a failed refresh', async () => {
    vi.useFakeTimers();
    const load = vi.fn()
      .mockResolvedValueOnce('initial')
      .mockRejectedValueOnce(new Error('offline'));
    render(<Probe load={load} interval={100} />);

    await act(async () => Promise.resolve());
    expect(screen.getByTestId('value')).toHaveTextContent('initial');
    expect(screen.getByTestId('stale')).toHaveTextContent('à jour');
    expect(screen.queryByText(/Dernière actualisation réussie/)).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Actualiser' }));
    await act(async () => Promise.resolve());
    expect(screen.getByTestId('value')).toHaveTextContent('initial');
    expect(screen.getByTestId('stale')).toHaveTextContent('périmée');
    expect(screen.queryByText('Données potentiellement périmées')).not.toBeInTheDocument();
    expect(screen.getByText('Réseau indisponible')).toBeInTheDocument();
  });

  it('does not overlap requests and preserves the old result during refresh', async () => {
    vi.useFakeTimers();
    const first = deferred<string>();
    const second = deferred<string>();
    let active = 0;
    let maximumActive = 0;
    const load = vi.fn()
      .mockImplementationOnce(async () => {
        active += 1;
        maximumActive = Math.max(maximumActive, active);
        const result = await first.promise;
        active -= 1;
        return result;
      })
      .mockImplementationOnce(async () => {
        active += 1;
        maximumActive = Math.max(maximumActive, active);
        const result = await second.promise;
        active -= 1;
        return result;
      });
    render(<Probe load={load} interval={100} />);

    await act(async () => first.resolve('ancienne'));
    expect(screen.getByTestId('value')).toHaveTextContent('ancienne');
    act(() => { vi.advanceTimersByTime(100); });
    expect(load).toHaveBeenCalledTimes(2);
    expect(screen.getByTestId('value')).toHaveTextContent('ancienne');
    expect(screen.getByRole('status')).toHaveTextContent('Actualisation en cours');
    act(() => { vi.advanceTimersByTime(100); });
    expect(load).toHaveBeenCalledTimes(2);
    await act(async () => second.resolve('nouvelle'));

    expect(screen.getByTestId('value')).toHaveTextContent('nouvelle');
    expect(maximumActive).toBe(1);
  });

  it('queues repeated forced refreshes until the active request settles without aborting it', async () => {
    vi.useFakeTimers();
    const first = deferred<string>();
    const second = deferred<string>();
    let firstSignal: AbortSignal | undefined;
    const load = vi.fn()
      .mockImplementationOnce((signal: AbortSignal) => {
        firstSignal = signal;
        return first.promise;
      })
      .mockReturnValueOnce(second.promise);
    render(<Probe load={load} />);

    fireEvent.click(screen.getByRole('button', { name: 'Actualiser' }));
    fireEvent.click(screen.getByRole('button', { name: 'Actualiser' }));

    expect(load).toHaveBeenCalledTimes(1);
    expect(firstSignal?.aborted).toBe(false);
    await act(async () => first.resolve('ancienne'));

    expect(screen.getByTestId('value')).toHaveTextContent('ancienne');
    expect(load).toHaveBeenCalledTimes(2);
    await act(async () => second.resolve('nouvelle'));

    expect(screen.getByTestId('value')).toHaveTextContent('nouvelle');
  });

  it('does not start requests while hidden and refreshes stale data on return', async () => {
    vi.useFakeTimers();
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' });
    const load = vi.fn().mockResolvedValue('loaded');
    render(<Probe load={load} interval={100} />);

    expect(load).not.toHaveBeenCalled();
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'visible' });
    await act(async () => {
      document.dispatchEvent(new Event('visibilitychange'));
      await Promise.resolve();
    });
    expect(screen.getByTestId('value')).toHaveTextContent('loaded');
    expect(load).toHaveBeenCalledTimes(1);
  });

  it('suspends polling and age timers while hidden and restores them when visible', async () => {
    vi.useFakeTimers();
    const load = vi.fn().mockResolvedValue('loaded');
    render(<Probe load={load} interval={100} />);
    await act(async () => Promise.resolve());
    expect(load).toHaveBeenCalledTimes(1);
    const visibleTimerCount = vi.getTimerCount();

    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' });
    act(() => document.dispatchEvent(new Event('visibilitychange')));
    expect(vi.getTimerCount()).toBeLessThan(visibleTimerCount);
    act(() => { vi.advanceTimersByTime(1_000); });
    expect(load).toHaveBeenCalledTimes(1);

    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'visible' });
    await act(async () => {
      document.dispatchEvent(new Event('visibilitychange'));
      await Promise.resolve();
    });
    expect(load).toHaveBeenCalledTimes(2);
    expect(vi.getTimerCount()).toBe(visibleTimerCount);
  });

  it('keeps freshness-age ticks inside the indicator and updates stale state at its boundary', async () => {
    vi.useFakeTimers();
    const load = vi.fn().mockResolvedValue('loaded');
    const onRender = vi.fn();
    render(<RenderCountProbe load={load} onRender={onRender} />);
    await act(async () => Promise.resolve());

    const settledRenderCount = onRender.mock.calls.length;
    act(() => { vi.advanceTimersByTime(10_000); });
    expect(onRender).toHaveBeenCalledTimes(settledRenderCount);
    expect(screen.getByTestId('stale')).toHaveTextContent('à jour');

    act(() => { vi.advanceTimersByTime(10_000); });
    expect(screen.getByTestId('stale')).toHaveTextContent('périmée');
    expect(onRender.mock.calls.length).toBeGreaterThan(settledRenderCount);
  });

  it('aborts an obsolete request and starts the new loader immediately', async () => {
    vi.useFakeTimers();
    const oldResponse = deferred<string>();
    const newResponse = deferred<string>();
    let oldSignal: AbortSignal | undefined;
    const oldLoader = vi.fn((signal: AbortSignal) => {
      oldSignal = signal;
      return oldResponse.promise;
    });
    const newLoader = vi.fn().mockReturnValue(newResponse.promise);
    const { rerender } = render(<Probe load={oldLoader} />);

    rerender(<Probe load={newLoader} />);
    expect(oldSignal?.aborted).toBe(true);
    expect(newLoader).toHaveBeenCalledTimes(1);
    expect(screen.getByTestId('value')).toHaveTextContent('aucune donnée');

    await act(async () => oldResponse.resolve('obsolète'));
    expect(screen.getByTestId('value')).toHaveTextContent('aucune donnée');
    await act(async () => newResponse.resolve('courante'));

    expect(screen.getByTestId('value')).toHaveTextContent('courante');
  });
});
