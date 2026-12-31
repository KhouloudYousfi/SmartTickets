import type { MonthlyForecast, SatisfactionPartialMonthObservation } from './monthlyForecast';

export interface ModelMetricsDTO {
  slaModelLoaded: boolean;
  satisfactionModelLoaded: boolean;
  lastTrainingDate?: string | null;
  totalPredictions: number;
  models: Record<string, ModelTrainingSummaryDTO>;
}

export interface DatasetQualitySummaryDTO {
  sampleCount: number;
  duplicateRatio: number;
  positiveLabelRatio?: number | null;
  warningCount: number;
  blockingIssueCount: number;
}

export interface ModelTrainingSummaryDTO {
  isLoaded: boolean;
  qualityStatus: 'ready' | 'warning' | 'blocked' | 'unknown';
  isStale: boolean;
  promotionDecision: string;
  version?: number | null;
  trainedOn?: string | null;
  trainingSamples?: number | null;
  testSamples?: number | null;
  r2?: number | null;
  mae?: number | null;
  rmse?: number | null;
  medianAbsoluteError?: number | null;
  p90AbsoluteError?: number | null;
  p95AbsoluteError?: number | null;
  meanBias?: number | null;
  auc?: number | null;
  auPrc?: number | null;
  f1?: number | null;
  recall?: number | null;
  brierScore?: number | null;
  precisionAtK?: Record<string, number> | null;
  groundTruthStatus: 'available' | 'not_available';
  datasetFingerprint?: string | null;
  datasetQuality?: DatasetQualitySummaryDTO | null;
  statisticalEvaluation?: StatisticalEvaluationSummaryDTO | null;
}

export interface StatisticalEvaluationSummaryDTO {
  repetitions: number;
  isStable: boolean;
  maximumRelativeStandardDeviation: number;
  metrics: Record<string, MetricStatisticsDTO>;
}

export interface MetricStatisticsDTO {
  mean: number;
  standardDeviation: number;
  confidenceInterval95Lower: number;
  confidenceInterval95Upper: number;
}


export type NiveauRisque = 0 | 1 | 2 | 3;
export const NiveauRisque = {
  Faible: 0,
  Moyen: 1,
  Eleve: 2,
  Critique: 3,
} as const;

export interface SlaPredictionResponse {
  ticketId: number;
  probabiliteDepassement: number;
  niveauRisque: NiveauRisque;
  heuresRestantes: number;
  heuresEstimeesFormatees: string;
  facteursInfluents: string[];
  recommendation: string;
  timestamp: string;
  fromCache: boolean;
}

export interface TempsPredictionResponse {
  ticketId: number;
  dureePrediteMinutes: number;
  dureeEstimeeMinutes: number;
  ecartPourcentage: number;
  niveauConfiance: string;
  intervalleMinMinutes?: number;
  intervalleMaxMinutes?: number;
  timestamp: string;
  fromCache: boolean;
}

export type NiveauSatisfaction = 0 | 1 | 2 | 3 | 4;
export const NiveauSatisfaction = {
  TresInsatisfait: 0,
  Insatisfait: 1,
  Neutre: 2,
  Satisfait: 3,
  TresSatisfait: 4,
} as const;

export interface SatisfactionPredictionResponse {
  notePredite: number;
  niveau: NiveauSatisfaction;
  noteReelle?: number | null;
  facteursInfluents: string[];
  intervalleMin?: number;
  intervalleMax?: number;
  timestamp: string;
  fromCache: boolean;
}

export interface RankingResponse {
  ticketId: number;
  reference?: string;
  titreTicket: string;
  statut: string;
  priorite: string;
  nomClient: string;
  agentPrincipal?: string | null;
  dureeEstimeeMinutes: number;
  tempsEcouleMinutes?: number;
  tempsAgentPrincipalMinutes?: number;
  slaHeuresRestantes?: number | null;
  risqueSla: number;
  satisfaction: number;
  slaPredictionAvailable: boolean;
  satisfactionPredictionAvailable: boolean;
  slaAlreadyOverdue: boolean;
  categorie: string;
  secteur: string;
  closenessCoefficient: number;
  rank: number;
  dateCreation: string;
  timestamp: string;
}

export interface RankingExclusionReasons {
  slaUnavailable: number;
  satisfactionUnavailable: number;
  invalidSlaProbability: number;
  invalidSatisfactionScore: number;
  estimatedDurationUnavailable: number;
}

export interface UnrankedTicketResponse {
  ticketId: number;
  reference: string;
  titreTicket: string;
  nomClient: string;
  priorite: string;
  reason: string;
}

export interface RankingSummaryResponse {
  rankings: RankingResponse[];
  unrankedTickets: UnrankedTicketResponse[];
  totalPopulation: number;
  eligibleForRanking: number;
  excludedCount: number;
  exclusionReasons: RankingExclusionReasons;
}

export interface PredictivePopulationDTO {
  totalOpenTickets: number;
  fullyAnalyzedTickets: number;
  slaPredictionsSucceeded: number;
  slaPredictionsFailed: number;
  slaPredictionsOutOfDomain: number;
  satisfactionPredictionsSucceeded: number;
  satisfactionPredictionsFailed: number;
  incompletePredictionTickets: number;
  slaCoverage: number;
  satisfactionCoverage: number;
  combinedCoverage: number;
}

export interface PredictiveKpisDTO {
  ticketsAnalyzed: number;
  highOrCriticalSlaRisk: number;
  criticalSlaRisk: number;
  alreadyOverdueSlaTickets: number;
  averagePredictedSatisfaction: number | null;
  predictedUnfavorableSatisfaction: number;
  combinedPredictionCoverage: number;
}

export interface PredictionDistributionDTO {
  label: string;
  count: number;
  percentage: number;
}

export interface SatisfactionPredictionDistributionDTO extends Omit<PredictionDistributionDTO, 'label'> {
  label: SatisfactionLevelLabel;
}

export interface AgentRiskAggregationDTO {
  agentName: string;
  analyzedCount: number;
  riskCount: number;
  alreadyOverdueCount: number;
  riskRate: number | null;
  slaExposureRate: number | null;
  criticalCount: number;
  isSmallSample: boolean;
}

export interface AgentSatisfactionAggregationDTO {
  agentName: string;
  analyzedCount: number;
  unfavorableCount: number;
  unfavorableRate: number;
  averagePredictedSatisfaction: number | null;
  isSmallSample: boolean;
}

export interface CategoryRiskAggregationDTO {
  categoryName: string;
  analyzedCount: number;
  slaRiskCount: number;
  alreadyOverdueCount: number;
  slaRiskRate: number | null;
  slaExposureRate: number | null;
  criticalCount: number;
  averagePredictedSatisfaction: number | null;
  unfavorableCount: number;
  isSmallSample: boolean;
}

export interface UrgencyBucketDTO {
  label: string;
  count: number;
  percentage: number;
}

export interface CategorySatisfactionAggregationDTO {
  categoryName: string;
  averagePredictedSatisfaction: number;
  analyzedCount: number;
  unfavorableCount: number;
  isSmallSample: boolean;
}

export interface AgentDoubleRiskAggregationDTO {
  agentName: string;
  analyzedCount: number;
  doubleRiskCount: number;
  doubleRiskRate: number;
  criticalCount: number;
  isSmallSample: boolean;
}

export interface RiskCombinationDTO {
  label: string;
  count: number;
  percentage: number;
}

export interface PredictiveScatterPointDTO {
  ticketId: number;
  clientName: string;
  agentName: string;
  slaRiskScore: number;
  slaRiskLevel: NiveauRisque;
  predictedSatisfaction: number;
  predictedSatisfactionLevel: NiveauSatisfaction;
  isDoubleRisk: boolean;
}

export interface PredictiveScatterDTO {
  totalAvailable: number;
  returnedCount: number;
  points: PredictiveScatterPointDTO[];
}

export interface PredictiveSlaTicketDTO {
  ticketId: number;
  titreTicket: string;
  nomClient: string;
  categorie: string;
  risqueSla: number | null;
  niveauRisque: NiveauRisque | null;
  slaAlreadyOverdue: boolean;
  slaBreachObserved: boolean | null;
  rank: number;
}

export interface PredictiveSatisfactionTicketDTO {
  ticketId: number;
  titreTicket: string;
  nomClient: string;
  categorie: string;
  satisfactionPredite: number;
  niveauSatisfaction: NiveauSatisfaction;
  rank: number;
}

export interface SlaRiskTrendPointDTO {
  period: string;
  riskRate: number | null;
}

export interface SlaRiskTrendDTO {
  historicalPoints: SlaRiskTrendPointDTO[];
  currentPoint: SlaRiskTrendPointDTO | null;
  recentAverage: number | null;
  currentValue: number | null;
  delta: number | null;
  trend: string | null;
}

export interface DashboardPredictifDTO {
  population: PredictivePopulationDTO;
  kpis: PredictiveKpisDTO;
  slaDistribution: PredictionDistributionDTO[];
  satisfactionDistribution: SatisfactionPredictionDistributionDTO[];
  agentRiskAggregations: AgentRiskAggregationDTO[];
  agentSatisfactionAggregations: AgentSatisfactionAggregationDTO[];
  categoryRiskAggregations: CategoryRiskAggregationDTO[];
  urgencyBuckets: UrgencyBucketDTO[];
  categorySatisfactionAggregations: CategorySatisfactionAggregationDTO[];
  doubleRiskAggregations: AgentDoubleRiskAggregationDTO[];
  riskCombinations: RiskCombinationDTO[];
  scatter: PredictiveScatterDTO;
  topSlaTickets: PredictiveSlaTicketDTO[];
  topSatisfactionTickets: PredictiveSatisfactionTicketDTO[];
  topPrioritaires: RankingResponse[];
  topPrioritairesNonClasses: UnrankedTicketResponse[];
  modelMetrics: ModelMetricsDTO;
  generatedAt: string;
  // Legacy fields remain typed because other screens may still consume them.
  ticketsOuverts: number;
  ticketsRisqueSlaEleve: number;
  satisfactionMoyennePredite: number | null;
  ticketsAnalysesPourSla: number;
  couvertureSla: number;
  echantillonSlaTronque: boolean;
  report?: import('./report').ReportResponse | null;
}

export type SatisfactionLevelLabel =
  | 'Très insatisfait'
  | 'Insatisfait'
  | 'Neutre'
  | 'Satisfait'
  | 'Très satisfait';

export interface SatisfactionDashboardKpis {
  ticketsAnalyzed: number;
  averagePredictedSatisfaction: number | null;
  lowSatisfactionTickets: number;
  lowSatisfactionRate: number | null;
  atRiskTickets: number;
  meanSatisfactionGap: number | null;
  trend: string;
}

export interface SatisfactionDistributionItem {
  level: SatisfactionLevelLabel;
  count: number;
  percentage: number | null;
}

export interface SatisfactionGroupItem {
  name: string;
  analyzedTickets: number;
  averagePredictedSatisfaction: number | null;
  lowSatisfactionTickets: number;
  lowSatisfactionRate: number | null;
}

export interface SatisfactionTrendPoint {
  period: string;
  actualSatisfaction: number | null;
  averagePredictedSatisfaction: number | null;
}

export interface SatisfactionScoreBucket {
  label: string;
  count: number;
  percentage: number | null;
}

export interface SatisfactionPriorityCell {
  satisfactionLevel: SatisfactionLevelLabel;
  priority: string;
  count: number;
}

export interface SatisfactionTicketItem {
  ticketId: number;
  ticketReference: string;
  date?: string | null;
  client: string;
  category: string;
  agent: string;
  priority: string;
  predictedSatisfaction: number | null;
  satisfactionLevel: SatisfactionLevelLabel;
  threshold: number;
  distanceToThreshold: number | null;
  actualSatisfaction: number | null;
}

export interface SatisfactionRiskTicketPage {
  items: SatisfactionTicketItem[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export interface SatisfactionModelPerformance {
  mae: number | null;
  rmse: number | null;
  r2: number | null;
  validationSamples: number | null;
  mse: number | null;
}

export interface SatisfactionHistoryPoint {
  period: string;
  actual: number | null;
  predicted: number | null;
  actualCount: number;
  predictedCount: number;
}

export interface SatisfactionDashboardResponse {
  dashboardRunId?: string | null;
  totalEligible: number;
  successfulPredictions: number;
  failedPredictions: number;
  predictionPopulationCount: number;
  predictionDistribution: SatisfactionDistributionItem[];
  riskTicketCount: number;
  isPartialResult: boolean;
  kpis: SatisfactionDashboardKpis;
  distribution: SatisfactionDistributionItem[];
  byCategory: SatisfactionGroupItem[];
  byAgent: SatisfactionGroupItem[];
  trendPoints: SatisfactionTrendPoint[];
  scoreDistribution: SatisfactionScoreBucket[];
  satisfactionByPriority: SatisfactionPriorityCell[];
  riskTickets: SatisfactionRiskTicketPage;
  scoreDiagnostics: SatisfactionPredictionScoreDiagnostics;
  modelPerformance: SatisfactionModelPerformance | null;
  clientTrends: SatisfactionClientTrendAnalysis;
  actualVsPredicted: SatisfactionHistoryPoint[];
  monthlyForecast: MonthlyForecast;
  currentMonthRecordedObservation: SatisfactionPartialMonthObservation | null;
  recordedNoteCount: number;
  averageRecordedSatisfaction: number | null;
  medianRecordedSatisfaction: number | null;
  recordedScoreDistribution: { note: number; count: number; percentage: number }[];
}

export interface SatisfactionClientTrendAnalysis {
  previousPeriodStart: string;
  recentPeriodStart: string;
  periodMonths: number;
  minimumNotesPerPeriod: number;
  clients: SatisfactionClientTrendItem[];
}

export interface SatisfactionClientTrendItem {
  clientId: number;
  clientName: string;
  previousAverage: number;
  previousNoteCount: number;
  recentAverage: number;
  recentNoteCount: number;
  changeInAverage: number;
}

export interface SatisfactionPredictionScoreDiagnostics {
  predictionCount: number;
  rawScoreCount: number;
  minimumRawScore: number | null;
  maximumRawScore: number | null;
  meanRawScore: number | null;
  minimumDisplayedScore: number | null;
  maximumDisplayedScore: number | null;
  meanDisplayedScore: number | null;
  countBelow2: number;
  count2ToLessThan3: number;
  count3ToLessThan4: number;
  count4ToLessThan5: number;
  countAt5: number;
}

export interface SatisfactionTicketQuery {
  dashboardRunId?: string;
  page?: number;
  pageSize?: number;
  search?: string;
  satisfactionLevel?: string;
  category?: string;
  agent?: string;
  priority?: string;
  sort?: 'predictedSatisfaction' | 'date';
  sortDirection?: 'asc' | 'desc';
}

export interface TicketPredictionsDto {
  ticketId: number;
  tempsResolution: TempsPredictionResponse;
  risqueSla: SlaPredictionResponse;
  satisfaction: SatisfactionPredictionResponse;
  priorisation?: RankingResponse | null;
}

export interface PipelineMetadataDTO {
  modelName: string;
  taskType: string;
  algorithmName: string;
  modelFileName: string;
}
