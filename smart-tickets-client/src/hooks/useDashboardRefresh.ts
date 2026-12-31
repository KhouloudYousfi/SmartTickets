import { useCallback, useEffect, useRef, useState } from 'react';

export type DashboardRefreshReason = 'load' | 'interval' | 'visibility' | 'manual';
export type DashboardLoader<T> = (signal: AbortSignal, reason: DashboardRefreshReason) => Promise<T>;

export const DASHBOARD_REFRESH_INTERVALS_MS = {
  analytics: 15_000,
  predictive: 15_000,
  sla: 15_000,
  satisfaction: 15_000,
  topsis: 30_000,
} as const;

export interface DashboardRefreshState<T> {
  data: T | null;
  error: string | null;
  isRefreshing: boolean;
  isStale: boolean;
  lastUpdated: number | null;
  refresh: () => void;
}

interface DashboardRefreshOptions {
  refreshIntervalMs: number;
  staleAfterMs?: number;
  getErrorMessage: (error: unknown) => string;
}

export function useDashboardRefresh<T>(
  loader: DashboardLoader<T>,
  { refreshIntervalMs, staleAfterMs = refreshIntervalMs, getErrorMessage }: DashboardRefreshOptions,
): DashboardRefreshState<T> {
  const loaderRef = useRef(loader);
  const errorMessageRef = useRef(getErrorMessage);
  loaderRef.current = loader;
  errorMessageRef.current = getErrorMessage;

  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [isRefreshing, setIsRefreshing] = useState(true);
  const [lastUpdated, setLastUpdated] = useState<number | null>(null);
  const [now, setNow] = useState(Date.now());
  const mountedRef = useRef(false);
  const inFlightRef = useRef(false);
  const pendingRef = useRef(false);
  const requestVersionRef = useRef(0);
  const lastUpdatedRef = useRef<number | null>(null);
  const controllerRef = useRef<AbortController | null>(null);
  const pendingReasonRef = useRef<DashboardRefreshReason>('load');
  const runRef = useRef<(queueIfBusy: boolean, reason: DashboardRefreshReason) => void>(() => undefined);

  const run = useCallback((queueIfBusy: boolean, reason: DashboardRefreshReason) => {
    if (!mountedRef.current || document.visibilityState === 'hidden') return;
    if (inFlightRef.current) {
      if (queueIfBusy) {
        pendingRef.current = true;
        pendingReasonRef.current = reason;
      }
      return;
    }

    inFlightRef.current = true;
    pendingRef.current = false;
    const requestVersion = ++requestVersionRef.current;
    const controller = new AbortController();
    controllerRef.current = controller;
    setIsRefreshing(true);
    setError(null);

    void loaderRef.current(controller.signal, reason)
      .then((result) => {
        if (!mountedRef.current || requestVersion !== requestVersionRef.current) return;
        const updatedAt = Date.now();
        lastUpdatedRef.current = updatedAt;
        setData(result);
        setLastUpdated(updatedAt);
        setNow(updatedAt);
      })
      .catch((loadError: unknown) => {
        if (
          !mountedRef.current ||
          controller.signal.aborted ||
          requestVersion !== requestVersionRef.current
        ) return;
        setError(errorMessageRef.current(loadError));
      })
      .finally(() => {
        if (!mountedRef.current) return;
        if (controllerRef.current !== controller) return;
        controllerRef.current = null;
        inFlightRef.current = false;
        if (requestVersion === requestVersionRef.current) setIsRefreshing(false);
        if (pendingRef.current) {
          pendingRef.current = false;
          runRef.current(true, pendingReasonRef.current);
        }
      });
  }, []);
  runRef.current = run;

  useEffect(() => {
    mountedRef.current = true;
    let interval: number | undefined;

    const stopTimers = () => {
      if (interval !== undefined) window.clearInterval(interval);
      interval = undefined;
    };
    const startTimers = () => {
      if (interval !== undefined || document.visibilityState === 'hidden') return;
      interval = window.setInterval(() => {
        runRef.current(false, 'interval');
      }, refreshIntervalMs);
    };

    const onVisibilityChange = () => {
      const currentTime = Date.now();
      setNow(currentTime);
      if (document.visibilityState === 'hidden') {
        stopTimers();
        return;
      }

      startTimers();
      if (lastUpdatedRef.current === null || currentTime - lastUpdatedRef.current >= staleAfterMs) {
        runRef.current(true, 'visibility');
      }
    };
    startTimers();
    document.addEventListener('visibilitychange', onVisibilityChange);

    return () => {
      mountedRef.current = false;
      requestVersionRef.current += 1;
      pendingRef.current = false;
      controllerRef.current?.abort();
      controllerRef.current = null;
      stopTimers();
      document.removeEventListener('visibilitychange', onVisibilityChange);
    };
  }, [refreshIntervalMs, staleAfterMs]);

  useEffect(() => {
    let staleTimeout: number | undefined;

    const clearStaleTimeout = () => {
      if (staleTimeout !== undefined) window.clearTimeout(staleTimeout);
      staleTimeout = undefined;
    };
    const scheduleStaleCheck = () => {
      clearStaleTimeout();
      if (lastUpdated === null || document.visibilityState === 'hidden') return;

      const delay = lastUpdated + staleAfterMs - Date.now();
      if (delay <= 0) {
        setNow(Date.now());
        return;
      }

      staleTimeout = window.setTimeout(() => {
        staleTimeout = undefined;
        setNow(Date.now());
      }, delay);
    };
    const onVisibilityChange = () => {
      if (document.visibilityState === 'hidden') {
        clearStaleTimeout();
        return;
      }

      setNow(Date.now());
      scheduleStaleCheck();
    };

    scheduleStaleCheck();
    document.addEventListener('visibilitychange', onVisibilityChange);
    return () => {
      clearStaleTimeout();
      document.removeEventListener('visibilitychange', onVisibilityChange);
    };
  }, [lastUpdated, staleAfterMs]);

  useEffect(() => {
    requestVersionRef.current += 1;
    controllerRef.current?.abort();
    controllerRef.current = null;
    inFlightRef.current = false;
    pendingRef.current = false;
    runRef.current(true, 'load');
  }, [loader]);

  const refresh = useCallback(() => runRef.current(true, 'manual'), []);
  const isStale = lastUpdated === null || error !== null || now - lastUpdated >= staleAfterMs;

  return { data, error, isRefreshing, isStale, lastUpdated, refresh };
}
