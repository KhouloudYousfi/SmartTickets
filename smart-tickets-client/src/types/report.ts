export type ReportNumber = number | null;

export interface ReportFilters {
  from?: string | null;
  to?: string | null;
  status?: number[] | null;
  priority?: number[] | null;
  category?: number[] | null;
  agentId?: number | null;
}

export interface ReportRequest extends ReportFilters {
  timezone?: string;
  riskTicketPage?: number;
  riskTicketPageSize?: number;
  riskTicketSearch?: string;
  reportRunId?: string;
}

export interface ReportResponse {
  metadata: ReportMetadata;
  scopes: ReportScopes;
  executiveSummaryContext: ReportExecutiveSummaryContext;
  kpis: ReportKpis;
  performance: { periods: ReportPeriod[]; resolutionTrends?: ReportResolutionTrend[] };
  resolution: ReportResolution;
  workload: { agents: ReportAgentWorkload[] };
  sla: ReportSla;
  satisfaction: { real: ReportRealSatisfaction; predicted: ReportPredictedSatisfaction };
  activity: ReportActivity;
  slaIntelligence: { historicalStatus: string; currentStatus: string; historicalMlStatus: string };
  satisfactionAnalytics: { realPopulation: string; predictedPopulation: string; historicalPredictedStatus: string };
  predictiveSla: ReportPredictiveSla;
  predictiveSatisfaction: ReportPredictiveSatisfaction;
  modelMetrics: ReportModelMetrics;
  topsis: ReportTopsis;
  contributions: ReportContribution[];
  trends: { periods: ReportPeriod[] };
  dataQuality: ReportDataQuality[];
  crossDomain: ReportCrossDomain;
  insights: ReportInsight[];
  findings: ReportFinding[];
  canonicalRecommendations: ReportRecommendation[];
  policyBlockedRecommendations?: ReportPolicyBlockedRecommendation[];
  canonicalActionPlan: ReportActionPlanItem[];
  alerts: ReportAlert[];
  recommendations: ReportRecommendation[];
  actionPlan: ReportActionPlanItem[];
  narrativeContext: ReportNarrativeContext;
}

export interface ReportMetadata {
  generatedAt: string;
  referenceTime: string;
  from: string | null;
  to: string | null;
  timeZone: string;
  dataScope: string;
  filters: ReportFilters;
  modelVersions: { sla?: string | null; satisfaction?: string | null };
}

export interface ReportScopes {
  analyticsScope: string;
  predictiveScope: string;
  satisfactionPredictiveScope: string;
  predictiveAsOf: string | null;
  appliedFilters: ReportFilters;
  ignoredPredictiveFilters: string[];
}

export interface ReportKpis {
  totalTickets: number;
  activeTickets: number;
  closedTickets: number;
  closureRate: ReportNumber;
  items: ReportKpi[];
}

export interface ReportKpi {
  key: string;
  label: string;
  value: ReportNumber;
  unit: string;
  previousValue: ReportNumber;
  absoluteChange: ReportNumber;
  relativeChangePercent: ReportNumber;
  direction: string;
  numerator?: number | null;
  populationCount: number;
  dataQualityStatus: string;
}

export interface ReportPeriod {
  period: string;
  createdCount: number;
  closedCount: number;
}

export interface ReportResolution {
  closedCount: number;
  validDurationCount: number;
  averageMinutes: ReportNumber;
  medianMinutes: ReportNumber;
  p25Minutes: ReportNumber;
  p75Minutes: ReportNumber;
  p90Minutes: ReportNumber;
}

export interface ReportResolutionTrend {
  period: string;
  ticketCount: number;
  averageResolutionMinutes: ReportNumber;
  medianResolutionMinutes: ReportNumber;
  dataNature: string;
  status: string;
}

export interface ReportActivity {
  trends: ReportActivityTrend[];
}

export interface ReportActivityTrend {
  period: string;
  createdCount: number;
  closedCount: number;
  dataNature: string;
  status: string;
}

export interface ReportExecutiveSummaryContext {
  dataStatus: string;
  status: string;
  dataNature: string;
}

export interface ReportAgentWorkload {
  agentId: number | null;
  label: string;
  activeTickets: number;
  closedTickets: number;
  loadShare: ReportNumber;
}

export interface ReportSla {
  compliantCount: number;
  breachedCount: number;
  totalEligibleTickets: number;
  complianceRate: ReportNumber;
  missingThresholdCount: number;
  invalidThresholdCount: number;
  breachRate?: ReportNumber;
  historicalTrends: {
    period: string;
    eligibleCount: number;
    compliantCount: number;
    breachedCount: number;
    complianceRate: ReportNumber;
    breachRate?: ReportNumber;
  }[];
}

export interface ReportRealSatisfaction {
  population: number;
  noteCount: number;
  average: ReportNumber;
  median: ReportNumber;
  coverage: ReportNumber;
  distribution: { note: number; count: number; share: number }[];
}

export interface ReportPredictedSatisfaction {
  population: number;
  predictedCount: number;
  notPredictedCount: number;
  average: ReportNumber;
  coverage: ReportNumber;
  modelVersion?: string | null;
}

export interface ReportModelMetrics {
  qualification: string;
  slaRisk: ReportSlaRiskMetrics;
  satisfaction: ReportSatisfactionMetrics;
}

export interface ReportSlaRiskMetrics {
  f1: ReportNumber;
  precision: ReportNumber;
  recall: ReportNumber;
  rocAuc: ReportNumber;
  brierScore: ReportNumber;
  decisionThreshold: ReportNumber;
  modelVersion?: string | null;
  algorithm?: string | null;
  evaluationSet?: string | null;
  finalTestStatus?: string | null;
}

export interface ReportSatisfactionMetrics {
  mae: ReportNumber;
  rmse: ReportNumber;
  r2: ReportNumber;
  modelVersion?: string | null;
  algorithm?: string | null;
  evaluationSet?: string | null;
  finalTestStatus?: string | null;
}

export interface ReportTopsis {
  scope: string;
  totalPopulation: number;
  eligibleForRanking: number;
  excludedCount: number;
  appliedFilters: string[];
  ignoredFilters: string[];
  exclusions: {
    slaUnavailable: number;
    satisfactionUnavailable: number;
    invalidSlaProbability: number;
    invalidSatisfactionScore: number;
    estimatedDurationUnavailable: number | null;
  };
  predictiveAsOf: string | null;
  rankings: ReportTopsisItem[];
  unrankedTickets: ReportTopsisUnrankedTicket[];
}

export interface ReportTopsisUnrankedTicket {
  ticketId: number;
  title: string;
  client: string;
  priority: string;
  reason: string;
}

export interface ReportTopsisItem {
  ticketId: number;
  title: string;
  client: string;
  category: string;
  priority: string;
  rank: number;
  proximityCoefficient: number;
  slaRisk: number;
  predictedSatisfaction: number;
  estimatedDurationMinutes: number;
  slaPredictionAvailable: boolean;
  satisfactionPredictionAvailable: boolean;
}

export interface ReportPredictiveSla {
  populationTotal: number;
  populationEligible: number;
  alreadyOverdueCount: number;
  outOfDomainCount: number;
  missingThresholdCount: number;
  zeroThresholdCount: number;
  negativeThresholdCount: number;
  predictionsSucceeded: number;
  predictionsFailed: number;
  coverage: ReportNumber;
  riskCount: number;
  riskRate: ReportNumber;
  riskDistribution: Record<string, number>;
  predictiveAsOf: string | null;
  modelVersion?: string | null;
  riskDefinition: string;
  riskLevels: string[];
  byCategory?: ReportSlaRiskGroup[];
  byAgent?: ReportSlaRiskGroup[];
  probabilityBuckets?: ReportProbabilityBucket[];
  priorityHeatmap?: ReportSlaPriorityCell[];
  riskTickets: ReportSlaRiskTicket[];
  riskTicketTotalCount: number;
  riskTicketPage: number;
  riskTicketPageSize: number;
  reportRunId?: string | null;
}

export interface ReportSlaRiskGroup {
  categoryId: number | null;
  categoryLabel: string | null;
  agentId: number | null;
  agentLabel: string;
  populationCount: number;
  predictedCount: number;
  low: number;
  moderate: number;
  high: number;
  critical: number;
  riskCount: number;
  riskRate: ReportNumber;
  averageProbability: ReportNumber;
  dataNature: string;
  status: string;
}

export interface ReportProbabilityBucket {
  label: string;
  minProbability: number;
  maxProbability: number;
  count: number;
  percentage: ReportNumber;
  dataNature: string;
  status: string;
}

export interface ReportSlaPriorityCell {
  riskLevel: string;
  priority: string;
  count: number;
  percentage: ReportNumber;
  dataNature: string;
  status: string;
}

export interface ReportSlaRiskTicket {
  ticketId: number;
  title: string;
  client: string;
  category: string;
  agent: string;
  priority: string;
  probability: number;
  riskLevel: string;
  slaTarget: string;
  dataNature: string;
  predictionStatus: string;
}

export interface ReportPredictiveSatisfaction {
  populationTotal: number;
  populationEligible: number;
  predictionsSucceeded: number;
  predictionsFailed: number;
  coverage: ReportNumber;
  averagePredictedScore: ReportNumber;
  distribution: Record<string, number>;
  unfavorableCount: number;
  unfavorableRate: ReportNumber;
  predictiveAsOf: string | null;
  modelVersion?: string | null;
  byCategory?: ReportSatisfactionGroup[];
  byAgent?: ReportSatisfactionGroup[];
}

export interface ReportSatisfactionGroup {
  categoryId: number | null;
  categoryLabel: string | null;
  agentId: number | null;
  agentLabel: string;
  populationCount: number;
  predictedCount: number;
  predictionsFailed: number;
  averagePredictedScore: ReportNumber;
  unfavorableCount: number;
  unfavorableRate: ReportNumber;
  dataNature: string;
  status: string;
}

export interface ReportContribution {
  dimension: string;
  category: string;
  count: number;
  share: number;
  contribution: number;
  rank: number;
}

export interface ReportDataQuality {
  code: string;
  metric: string;
  count: number;
  severity: string;
  message: string;
}

export interface ReportCrossDomainStatus {
  status: string;
  reason: string;
}

export interface ReportCrossDomain extends ReportCrossDomainStatus {
  sla: ReportCrossDomainStatus;
  satisfaction: ReportCrossDomainStatus;
}

export interface ReportInsight {
  id: string;
  family: string;
  type: string;
  title: string;
  description: string;
  priority: string;
  evidence: string;
  population: string;
  currentValue: ReportNumber;
  previousValue: ReportNumber;
  change: ReportNumber;
  severity: string;
  statement: string;
  metric: string;
  sourceSection: string;
  dataNature: "OBSERVED" | "PREDICTED";
  status: string;
  period: string;
  findingType?: string;
  populationCount?: number;
  noteCount?: number;
  numerator?: number;
  compliantCount?: number;
  secondaryCount?: number;
  rate?: ReportNumber;
  category?: string;
  averageMinutes?: ReportNumber;
  medianMinutes?: ReportNumber;
  p25Minutes?: ReportNumber;
  p75Minutes?: ReportNumber;
  p90Minutes?: ReportNumber;
  predictiveAsOf?: string | null;
}

export interface ReportAlert {
  id: string;
  title: string;
  severity: string;
  category: string;
  message: string;
  reason: string;
  evidence: string;
  metric: string;
  currentValue: ReportNumber;
  threshold: ReportNumber;
  source: string;
  dataNature: "OBSERVED" | "PREDICTED";
  affectedPopulation: number;
  recommendedAction: string;
}

export interface ReportRecommendation {
  id: string;
  findingId: string;
  insightId: string;
  origin: string;
  priority: string;
  evidence: string;
  action: string;
  objective: string;
  metricToMonitor: string;
  sourceAlertId?: string | null;
  title: string;
  problem: string;
  rationale: string;
  status: string;
  dataNature: string;
  sourceDataNature: string;
  recommendationClass?: string;
  sourceInsightIds?: string[];
  sourceAlertIds?: string[];
  sourceKpiIds?: string[];
  sourceId?: string;
  evidenceIds: string[];
  state?: string;
  statusReason?: string;
  owner: string;
  horizon: string;
  findingType?: string;
  recommendationState?: string;
  actionPlanState?: string;
}

export interface ReportPolicyBlockedRecommendation {
  id: string;
  findingId: string;
  findingType: string;
  recommendationState: string;
  actionPlanState: string;
  status: string;
  statusReason: string;
  unresolvedPolicyIds: string[];
  evidenceIds: string[];
  sourceInsightIds: string[];
  sourceAlertIds: string[];
  sourceId: string;
}

export interface ReportActionPlanItem {
  id: string;
  findingId: string;
  recommendationId: string;
  origin: string;
  priority: string;
  issue: string;
  evidence: string;
  recommendedAction: string;
  objective: string;
  metricToMonitor: string;
  sourceRecommendationIds: string[];
  sourceInsightIds: string[];
  sourceAlertIds: string[];
  evidenceIds: string[];
  sourceId: string;
  status: string;
  state: string;
  statusReason: string;
  dataNature: string;
  sourceDataNature: string;
  owner: string;
  horizon: string;
  actionPlanState?: string;
}

export interface ReportFinding {
  id: string;
  sourceFactId: string;
  statement: string;
  status: string;
  state?: string;
  statusReason?: string;
  requiredPolicies?: string[];
  dataNature: string;
  sourceId?: string;
  evidenceIds: string[];
  title: string;
  semanticCategory: string;
  findingType: string;
  population?: string;
  category?: string;
  populationCount: number;
  noteCount?: number;
  numerator: number;
  compliantCount?: number;
  secondaryCount?: number;
  rate: number | null;
  comparison: string;
  interpretation: string;
  limitation: string;
  metricToMonitor: string;
  averageMinutes?: ReportNumber;
  medianMinutes?: ReportNumber;
  p25Minutes?: ReportNumber;
  p75Minutes?: ReportNumber;
  p90Minutes?: ReportNumber;
  predictiveAsOf?: string | null;
  historicalPeriodFrom?: string | null;
  historicalPeriodTo?: string | null;
  populationLabel?: string;
  findingState?: string;
}

export interface ReportNarrativeContext {
  metadata: ReportMetadata;
  predictiveAsOf: string | null;
  sections: ReportNarrativeSection[];
  populations: ReportNarrativePopulation[];
  kpis: ReportNarrativeKpi[];
  charts: ReportNarrativeChart[];
  tables: ReportNarrativeTable[];
  insights: ReportInsight[];
  alerts: ReportAlert[];
  recommendations: ReportRecommendation[];
  actionPlan: ReportActionPlanItem[];
  models: ReportModelMetrics;
  topsis: ReportTopsis;
  limitations: ReportNarrativeLimitation[];
  narrativeBlocks: ReportNarrativeBlock[];
}

export interface ReportNarrativeBlock {
  blockId: string;
  sectionId: string;
  role: string;
  semanticState: string;
  templateFamily: string;
  templateId: string;
  variables: Record<string, string>;
  evidenceReferences: string[];
  sourceFactIds: string[];
  dataNature: string;
  claimType: string;
  status: string;
  priority: string;
  order: number;
  renderedText: string;
}

export interface ReportNarrativeSection {
  sectionId: string;
  sectionTitle: string;
  sectionPurpose: string;
  status: string;
  dataNature: string;
}

export interface ReportNarrativePopulation {
  populationType: string;
  populationCount: number;
  dataNature: "OBSERVED" | "PREDICTED";
  eligibleCount: number;
  excludedCount: number;
  coverage: ReportNumber;
  failures: number;
}

export interface ReportNarrativeKpi {
  kpiId: string;
  label: string;
  value: ReportNumber;
  numerator?: number | null;
  populationCount?: number;
  unit: string;
  period: string;
  dataNature: "OBSERVED" | "PREDICTED";
  previousValue: ReportNumber;
  status: string;
  source: string;
}

export interface ReportNarrativeChart {
  chartId: string;
  title: string;
  purpose: string;
  metric: string;
  unit: string;
  dataNature: "OBSERVED" | "DERIVED" | "PREDICTED";
  population?: string;
  dataPoints: { label: string; value: number }[];
  keyFindings: string[];
  status: string;
}

export interface ReportNarrativeTable {
  tableId: string;
  title: string;
  purpose: string;
  rowCount: number;
  displayedRows: number;
  importantColumns: string[];
  filters: string[];
  keyAggregates: string[];
  importantRows: string[];
  dataNature: "OBSERVED" | "PREDICTED";
}

export interface ReportNarrativeLimitation {
  code: string;
  message: string;
  source: string;
  severity: string;
  status: string;
}
