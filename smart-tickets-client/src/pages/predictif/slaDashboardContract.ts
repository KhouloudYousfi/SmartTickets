import type { SlaPredictionDashboardResponse } from '../../types/slaPrediction';

export interface SlaDashboardDataContract {
  openPopulationCount: number;
  futureSupportedPredictionCount: number;
  overdueCount: number;
  outOfDomainCount: number;
  predictionFailureCount: number;
  riskDistributionTotal: number;
  probabilityBinTotal: number;
  isConsistent: boolean;
}

export function buildSlaDashboardDataContract(
  dashboard: SlaPredictionDashboardResponse,
): SlaDashboardDataContract {
  const riskDistributionTotal = sumCounts(dashboard.riskDistribution);
  const probabilityBinTotal = sumCounts(dashboard.probabilityDistribution);

  return {
    openPopulationCount: dashboard.openPopulationCount,
    futureSupportedPredictionCount: dashboard.futureSupportedPredictionCount,
    overdueCount: dashboard.alreadyOverdueTickets,
    outOfDomainCount: dashboard.outOfDomainTickets,
    predictionFailureCount: dashboard.predictionFailureCount,
    riskDistributionTotal,
    probabilityBinTotal,
    isConsistent:
      dashboard.isPopulationConsistent &&
      dashboard.openPopulationCount ===
        dashboard.futureSupportedPredictionCount +
          dashboard.alreadyOverdueTickets +
          dashboard.outOfDomainTickets +
          dashboard.predictionFailureCount &&
      dashboard.kpis.ticketsAnalyzed === dashboard.futureSupportedPredictionCount &&
      riskDistributionTotal === dashboard.futureSupportedPredictionCount &&
      probabilityBinTotal === dashboard.futureSupportedPredictionCount,
  };
}

export function buildSlaDistributionData(
  items: SlaPredictionDashboardResponse['riskDistribution'],
) {
  return {
    labels: items.map((item) => item.riskLevel),
    values: items.map((item) => item.count),
    total: sumCounts(items),
  };
}

export function buildSlaProbabilityData(
  items: SlaPredictionDashboardResponse['probabilityDistribution'],
) {
  return {
    labels: items.map((item) => `${item.lowerBoundPercentage}-${item.upperBoundPercentage}%`),
    values: items.map((item) => item.count),
    total: sumCounts(items),
  };
}

function sumCounts(items: readonly { count: number }[]): number {
  return items.reduce((total, item) => total + item.count, 0);
}
