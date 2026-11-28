interface DashboardRefreshIndicatorProps {
  isRefreshing: boolean;
}

export default function DashboardRefreshIndicator({
  isRefreshing,
}: DashboardRefreshIndicatorProps) {
  if (!isRefreshing) return null;

  return <p role="status" aria-live="polite" className="min-h-4 text-xs text-gray-400">Actualisation en cours…</p>;
}
