import type {
  SatisfactionDashboardResponse,
  SatisfactionDistributionItem,
  SatisfactionScoreBucket,
} from '../../types/predictions';

export interface SatisfactionDashboardDataContract {
  predictionPopulationCount: number;
  riskTicketCount: number;
  predictionDistributionTotal: number;
  scoreBinTotal: number;
  predictionRowsCount: number;
  riskTableRowsCount: number;
  riskTableTotalCount: number;
  isConsistent: boolean;
}

export function buildSatisfactionDashboardDataContract(
  dashboard: SatisfactionDashboardResponse,
): SatisfactionDashboardDataContract {
  const predictionPopulationCount = dashboard.predictionPopulationCount;
  const predictionDistributionTotal = sumCounts(dashboard.predictionDistribution);
  const scoreBinTotal = sumCounts(dashboard.scoreDistribution);
  const riskTicketCount = dashboard.riskTicketCount;
  const predictionRowsCount = dashboard.predictionPopulationCount;
  const riskTableRowsCount = dashboard.riskTickets.items.length;
  const riskTableTotalCount = dashboard.riskTickets.totalCount;

  return {
    predictionPopulationCount,
    riskTicketCount,
    predictionDistributionTotal,
    scoreBinTotal,
    predictionRowsCount,
    riskTableRowsCount,
    riskTableTotalCount,
    isConsistent:
      predictionPopulationCount === dashboard.kpis.ticketsAnalyzed &&
      predictionPopulationCount === dashboard.scoreDiagnostics.predictionCount &&
      predictionPopulationCount === dashboard.scoreDiagnostics.rawScoreCount &&
      predictionPopulationCount ===
        dashboard.scoreDiagnostics.countBelow3 +
          dashboard.scoreDiagnostics.count3ToLessThan4 +
          dashboard.scoreDiagnostics.count4ToLessThan5 +
          dashboard.scoreDiagnostics.countAtLeast5 &&
      riskTicketCount === dashboard.scoreDiagnostics.countBelow3 &&
      predictionPopulationCount + dashboard.failedPredictions === dashboard.totalEligible &&
      predictionDistributionTotal === predictionPopulationCount &&
      scoreBinTotal === predictionPopulationCount &&
      riskTicketCount <= predictionPopulationCount &&
      riskTableRowsCount <= riskTableTotalCount &&
      riskTableTotalCount <= riskTicketCount,
  };
}

export function buildSatisfactionDistributionData(
  items: readonly SatisfactionDistributionItem[],
) {
  return {
    labels: items.map((item) => item.level),
    values: items.map((item) => item.count),
    total: sumCounts(items),
  };
}

export function buildSatisfactionScoreData(
  items: readonly SatisfactionScoreBucket[],
) {
  return {
    labels: items.map((item) => item.label),
    values: items.map((item) => item.count),
    total: sumCounts(items),
  };
}

function sumCounts(items: readonly { count: number }[]): number {
  return items.reduce((total, item) => total + item.count, 0);
}
