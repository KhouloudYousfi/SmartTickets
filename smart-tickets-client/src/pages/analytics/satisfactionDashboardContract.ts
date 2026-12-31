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
      Number.isInteger(dashboard.scoreDiagnostics.rawScoreCount) &&
      dashboard.scoreDiagnostics.rawScoreCount >= 0 &&
      dashboard.scoreDiagnostics.rawScoreCount <= predictionPopulationCount &&
      predictionPopulationCount ===
        dashboard.scoreDiagnostics.countBelow2 +
        dashboard.scoreDiagnostics.count2ToLessThan3 +
        dashboard.scoreDiagnostics.count3ToLessThan4 +
        dashboard.scoreDiagnostics.count4ToLessThan5 +
        dashboard.scoreDiagnostics.countAt5 &&
      riskTicketCount ===
        dashboard.scoreDiagnostics.countBelow2 +
        dashboard.scoreDiagnostics.count2ToLessThan3 &&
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

export function buildPredictedRatingData(
  items: readonly SatisfactionScoreBucket[],
) {
  const countsByBucket = new Map(items.map((item) => [item.label, item.count]));
  const ratings = [
    { label: 'Note 5 : Très satisfait', buckets: ['[5.0,5.0]'] },
    { label: 'Note 4 : Satisfait', buckets: ['[4.0,4.5)', '[4.5,5.0)'] },
    { label: 'Note 3 : Neutre', buckets: ['[3.0,3.5)', '[3.5,4.0)'] },
    { label: 'Note 2 : Insatisfait', buckets: ['[2.0,2.5)', '[2.5,3.0)'] },
    { label: 'Note 1 : Très insatisfait', buckets: ['[1.0,1.5)', '[1.5,2.0)'] },
  ] as const;
  const labels = ratings.map((rating) => rating.label);
  const values = ratings.map((rating) =>
    rating.buckets.reduce((total, bucket) => total + (countsByBucket.get(bucket) ?? 0), 0),
  );

  return {
    labels,
    values,
    total: values.reduce((total, count) => total + count, 0),
  };
}

function sumCounts(items: readonly { count: number }[]): number {
  return items.reduce((total, item) => total + item.count, 0);
}
