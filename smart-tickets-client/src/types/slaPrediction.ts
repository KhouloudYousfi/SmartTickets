import type { MonthlyForecast } from './monthlyForecast';

export type SlaRiskDataType = 'HistoricalActual' | 'CurrentPredicted';
export type SlaTrend = 'Up' | 'Down' | 'Stable' | 'InsufficientData';

export interface SlaPredictionDashboardResponse {
  dashboardRunId?: string | null;
  totalEligible: number;
  successfulPredictions: number;
  failedPredictions: number;
  openPopulationCount: number;
  futureSupportedPredictionCount: number;
  predictionFailureCount: number;
  isPopulationConsistent: boolean;
  alreadyOverdueTickets: number;
  outOfDomainTickets: number;
  isPartialResult?: boolean;
  kpis: SlaPredictionKpis;
  riskDistribution: SlaRiskDistributionItem[];
  riskByCategory: SlaRiskGroupItem[];
  riskByAgent: SlaRiskGroupItem[];
  riskTrend: SlaRiskTrendResponse;
  monthlyForecast: MonthlyForecast;
  probabilityDistribution: SlaProbabilityBucket[];
  riskByPriority: SlaRiskPriorityCell[];
  riskTickets: SlaRiskTicketPage;
  overdueTickets: SlaRiskTicketPage;
  modelPerformance: SlaModelPerformance | null;
}

export interface CriticalPriorityNotificationsResponse {
  weekStartUtc: string;
  tickets: CriticalPriorityNotificationTicket[];
}

export interface CriticalPriorityNotificationTicket {
  ticketId: number;
  reference: string;
  ticketTitle: string;
  createdAt: string;
  client: string;
  category: string;
  priority: string;
  agent: string;
  status: string;
}

export interface SlaPredictionKpis {
  ticketsAnalyzed: number;
  highOrCriticalRiskTickets: number;
  highOrCriticalRiskPercentage: number | null;
  criticalRiskTickets: number;
  averageRiskProbability: number | null;
  historicalSlaCompliancePercentage: number | null;
  trend: SlaTrend;
}

export interface SlaRiskDistributionItem {
  riskLevel: string;
  count: number;
  percentage: number | null;
}

export interface SlaRiskGroupItem {
  name: string;
  analyzedTickets: number;
  highOrCriticalTickets: number;
  riskRate: number | null;
  isSmallSample: boolean;
}

export interface SlaProbabilityBucket {
  lowerBoundPercentage: number;
  upperBoundPercentage: number;
  count: number;
  percentage: number | null;
}

export interface SlaRiskPriorityCell {
  riskLevel: string;
  priority: string;
  count: number;
}

export interface SlaRiskTrendResponse {
  currentMonth: string;
  points: SlaRiskTrendPoint[];
  currentRisk: number | null;
  recentHistoricalAverage: number | null;
  deltaPoints: number | null;
  trend: SlaTrend;
}

export interface SlaRiskTrendPoint {
  month: string;
  dataType: SlaRiskDataType;
  riskPercentage: number | null;
  validTickets: number | null;
  breachedTickets: number | null;
  compliantTickets: number | null;
  eligibleTickets: number | null;
  analyzedTickets: number | null;
  predictedRiskTickets: number | null;
  predictionFailures: number | null;
}

export interface SlaRiskTicketPage {
  items: SlaRiskTicketItem[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export interface SlaRiskTicketItem {
  ticketId: number;
  ticketTitle: string;
  createdAt: string | null;
  client: string;
  category: string;
  priority: 'Low' | 'Medium' | 'High' | 'Critical';
  agent: string;
  operationalStatus: 'FUTURE_BREACH_RISK' | 'ALREADY_OVERDUE';
  actualDurationMinutes: number | null;
  slaBreachObserved: boolean | null;
  slaDurationMinutes: number | null;
  slaDeadline: string | null;
  overdueMinutes: number | null;
  riskLevel: string;
  riskProbability: number | null;
  slaBreachPredicted: boolean | null;
}

export interface SlaRiskTicketQuery {
  dashboardRunId?: string;
  page: number;
  overduePage: number;
  pageSize: number;
  search?: string;
  riskLevel?: string;
  category?: string;
  agent?: string;
  priority?: string;
  minimumProbability?: number;
  sortBy: 'probability' | 'createdAt' | 'riskLevel';
  sortDirection: 'asc' | 'desc';
}

export interface SlaModelPerformance {
  f1Score: number | null;
  precision: number | null;
  recall: number | null;
  rocAuc: number | null;
  decisionThreshold: number | null;
  trueNegative: number | null;
  falsePositive: number | null;
  falseNegative: number | null;
  truePositive: number | null;
}
