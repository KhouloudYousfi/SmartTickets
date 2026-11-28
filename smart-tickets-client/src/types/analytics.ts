export type TicketStatus = 1 | 2 | 3 | 4 | 5 | 6 | 7;
export type TicketPriority = 0 | 1 | 2 | 3;
export type TicketCategory = 1 | 2 | 3;

export interface AnalyticsDashboardRequest {
  from?: string;
  to?: string;
  granularity?: 'week' | 'month' | 'quarter' | 'year';
  timezone?: 'UTC' | 'Africa/Tunis';
  status?: TicketStatus[];
  priority?: TicketPriority[];
  category?: TicketCategory[];
  agentId?: number;
  distributionDimension?: 'status' | 'priority' | 'category';
  topN?: number;
  includeOthers?: boolean;
}

export interface AnalyticsDashboardResponse {
  metadata: AnalyticsMetadata;
  kpis: AnalyticsKpis;
  flow: FlowPeriod[];
  workload: WorkloadSection;
  distribution: DistributionSection;
  distributions?: Record<string, DistributionSection>;
  aging: AgingSection;
  clients: ClientSection;
  resolution: ResolutionPeriod[];
  categoryPriority: CategoryPrioritySection;
  insights: AnalyticsInsight[];
  recommendations: AnalyticsRecommendation[];
  dataQualityWarnings: DataQualityWarning[];
  report?: AnalyticsReportSummary | null;
}

export interface AnalyticsReportSummary {
  workload: {
    agents: {
      agentId?: number | null;
      label: string;
      activeTickets: number;
      closedTickets: number;
    }[];
  };
  contributions: {
    category: string;
    count: number;
    contribution: number;
  }[];
  sla: {
    compliantCount: number;
    breachedCount: number;
    totalEligibleTickets: number;
    complianceRate: number | null;
    missingThresholdCount: number;
    invalidThresholdCount: number;
  };
  satisfaction: {
    real: {
      noteCount: number;
      population: number;
      coverage: number | null;
      average: number | null;
      median: number | null;
      distribution: {
        note: number;
        count: number;
      }[];
    };
  };
}

export interface AnalyticsMetadata {
  lastUpdated: string;
  referenceTime: string;
  from?: string | null;
  to?: string | null;
  timezone: string;
  dataScope: string;
  filters: Record<string, string | null>;
}

export interface AnalyticsKpis {
  total: number;
  active: number;
  futureScheduled: number;
  closed: number;
  closureRate: number | null;
  unassignedActive: number;
  criticalActive: number;
  assignedActive: number;
  resolutionMedianMinutes: number | null;
  agingMedianDays: number | null;
}

export interface FlowPeriod {
  period: string;
  createdCount: number;
  closedCount: number;
  netFlow: number;
  closureRate: number | null;
}

export interface WorkloadSection {
  agents: AgentWorkload[];
  unassignedCount: number;
  topNShare: number;
}

export interface AgentWorkload {
  agentId: number | null;
  label: string;
  count: number;
  share: number;
}

export interface DistributionSection {
  dimension: string;
  items: DistributionItem[];
}

export interface DistributionItem {
  label: string;
  count: number;
  percentage: number;
}

export interface AgingSection {
  count: number;
  minDays: number | null;
  medianDays: number | null;
  p75Days: number | null;
  p95Days: number | null;
  maxDays: number | null;
}

export interface ClientSection {
  items: ClientDemand[];
  othersCount: number;
  totalEligible: number;
  topN: number;
}

export interface ClientDemand {
  clientId: number;
  label: string;
  count: number;
  share: number;
}

export interface ResolutionPeriod {
  period: string;
  medianMinutes: number | null;
  meanMinutes: number | null;
  closedCount: number;
}

export interface CategoryPrioritySection {
  categories: string[];
  priorities: string[];
  cells: CategoryPriorityCell[];
}

export interface CategoryPriorityCell {
  category: string;
  priority: string;
  count: number;
  share: number;
}

export interface AnalyticsInsight {
  insightId: string;
  metric: string;
  numerator: number;
  denominator: number | null;
  threshold: string;
  thresholdStatus: string;
  scope: string;
  referenceTime: string;
  severity: string;
  evidence: string;
}

export interface AnalyticsRecommendation {
  recommendationId: string;
  triggeredByInsight: string;
  condition: string;
  recommendation: string;
  priority: string;
  scope: string;
  evidence: string;
}

export interface DataQualityWarning {
  code: string;
  metric: string;
  count: number;
  scope: string;
}
