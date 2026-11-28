import { ReportFinding, ReportResponse } from '../../types/report';
import { BUSINESS_TIME_ZONE } from '../../utils/dateFormatting';
import { formatReportDateTime, formatReportPeriod } from './narrativePresentation';

export function isVerticalSlaRiskChart(chartId: string) {
  return chartId === 'sla-risk-by-agent' || chartId === 'sla-risk-by-category';
}

export function getNextPaginationPage(currentPage: number, delta: number, totalPages: number) {
  return Math.min(Math.max(1, totalPages), Math.max(1, currentPage + delta));
}

export interface ReportReviewIndicator {
  label: string;
  value: string;
}

const frenchNumber = new Intl.NumberFormat('fr-FR', {
  maximumFractionDigits: 2,
});
const frenchPercent = new Intl.NumberFormat('fr-FR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
const frenchRatio = new Intl.NumberFormat('fr-FR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

function isValidNonNegative(value: number | null | undefined): value is number {
  return value != null && Number.isFinite(value) && value >= 0;
}

function percent(value: number): string {
  return `${frenchPercent.format(value)} %`;
}

function count(value: number): string {
  return frenchNumber.format(value);
}

function rateFromCounts(numerator: number, denominator: number): number | null {
  if (!Number.isInteger(numerator) || !Number.isInteger(denominator)
    || numerator < 0 || denominator <= 0 || numerator > denominator) return null;
  return numerator / denominator * 100;
}

export function getFindingReferenceLabel(finding?: ReportFinding): string {
  if (!finding) return 'Constat non disponible';
  if (finding.findingType === 'CATEGORY_CONCENTRATION' && finding.category?.trim()) {
    return `Catégorie : ${finding.category}`;
  }
  const titles: Record<string, string> = {
    CURRENT_SLA_RISK: 'Risque SLA prédictif courant',
    HISTORICAL_SLA_DEGRADATION: 'Conformité SLA historique',
    RESOLUTION_TAIL: 'Durées de résolution',
    CATEGORY_CONCENTRATION: 'Contribution par catégorie',
    ACTIVITY_BACKLOG_GAP: 'Écart entre créations et clôtures',
    REAL_SATISFACTION_ISSUE: 'Notes de satisfaction enregistrées',
    PREDICTED_SATISFACTION_SIGNAL: 'Signal prédictif de satisfaction',
  };
  const title = finding.title?.trim();
  const isTechnicalIdentifier = title != null
    && /^(?:FINDING_|RECOMMENDATION_|evidence\.insight\.)/i.test(title);
  return title && !isTechnicalIdentifier ? title : titles[finding.findingType] || 'Constat analytique';
}

export function getFindingContext(finding: ReportFinding, report: ReportResponse): string[] {
  const context: string[] = [];
  if (finding.populationLabel?.trim()) {
    context.push(`Population analysée : ${finding.populationLabel}`);
  }
  if (finding.historicalPeriodFrom && finding.historicalPeriodTo) {
    context.push(`Période analysée : ${formatReportPeriod(finding.historicalPeriodFrom, finding.historicalPeriodTo, report.metadata.timeZone || BUSINESS_TIME_ZONE)}`);
  } else if (finding.predictiveAsOf) {
    context.push(`Évaluation prédictive : ${formatReportDateTime(finding.predictiveAsOf, report.metadata.timeZone || BUSINESS_TIME_ZONE)}`);
  }
  return context;
}

export function getFindingEvidence(finding: ReportFinding, report: ReportResponse): string {
  switch (finding.findingType) {
    case 'RESOLUTION_TAIL': {
      const facts: string[] = [];
      const addDuration = (label: string, value: number | null) => {
        if (isValidNonNegative(value)) facts.push(`${label} : ${frenchNumber.format(value)} min`);
      };
      addDuration('Durée moyenne', report.resolution.averageMinutes);
      addDuration('Durée médiane', report.resolution.medianMinutes);
      addDuration('25e percentile', report.resolution.p25Minutes);
      addDuration('75e percentile', report.resolution.p75Minutes);
      addDuration('90e percentile', report.resolution.p90Minutes);
      if (report.resolution.validDurationCount > 0) {
        facts.push(`${count(report.resolution.validDurationCount)} durées valides`);
      }
      return facts.join(' · ') || 'Mesures de durée non disponibles';
    }
    case 'HISTORICAL_SLA_DEGRADATION': {
      const { compliantCount, breachedCount, totalEligibleTickets } = report.sla;
      if (totalEligibleTickets <= 0 || compliantCount < 0 || breachedCount < 0
        || compliantCount + breachedCount !== totalEligibleTickets) {
        return 'Comptes SLA historiques non disponibles ou incohérents';
      }
      const compliance = rateFromCounts(compliantCount, totalEligibleTickets);
      const breach = rateFromCounts(breachedCount, totalEligibleTickets);
      if (compliance == null || breach == null) return 'Taux SLA historiques non disponibles';
      return `${count(compliantCount)} conformes sur ${count(totalEligibleTickets)} (${percent(compliance)}) · ${count(breachedCount)} dépassements observés (${percent(breach)})`;
    }
    case 'CATEGORY_CONCENTRATION': {
      const category = report.contributions.find((item) => item.rank === 1)
        ?? report.contributions.find((item) => item.category === finding.category);
      const total = report.kpis.totalTickets;
      if (!category || total <= 0 || category.count < 0 || category.count > total) {
        return 'Mesures de contribution par catégorie non disponibles';
      }
      const share = Number.isFinite(category.share) && category.share >= 0 && category.share <= 100
        ? category.share
        : category.count / total * 100;
      return `${category.category} : ${count(category.count)} sur ${count(total)} tickets (${percent(share)}) · rang observé : ${count(category.rank)}`;
    }
    case 'CURRENT_SLA_RISK': {
      const { riskCount, predictionsSucceeded, predictiveAsOf } = report.predictiveSla;
      const rate = rateFromCounts(riskCount, predictionsSucceeded);
      if (rate == null) return 'Prédictions SLA réussies et verdicts positifs non disponibles';
      const asOf = predictiveAsOf
        ? formatReportDateTime(predictiveAsOf, report.metadata.timeZone || BUSINESS_TIME_ZONE)
        : 'date de référence non disponible';
      const critical = isValidNonNegative(finding.secondaryCount)
        && finding.secondaryCount > 0
        ? ` · ${count(finding.secondaryCount)} classées Critique`
        : '';
      return `${count(riskCount)} verdicts positifs sur ${count(predictionsSucceeded)} prédictions réussies (${percent(rate)})${critical} · évaluation au ${asOf}`;
    }
    case 'REAL_SATISFACTION_ISSUE': {
      const { noteCount, distribution } = report.satisfaction.real;
      const unfavorable = distribution
        .filter((item) => item.note <= 2)
        .reduce((sum, item) => sum + item.count, 0);
      const rate = rateFromCounts(unfavorable, noteCount);
      return rate == null
        ? 'Notes de satisfaction enregistrées non disponibles'
        : `${count(unfavorable)} notes défavorables sur ${count(noteCount)} notes enregistrées (${percent(rate)})`;
    }
    case 'PREDICTED_SATISFACTION_SIGNAL': {
      const rate = rateFromCounts(
        report.predictiveSatisfaction.unfavorableCount,
        report.predictiveSatisfaction.predictionsSucceeded,
      );
      return rate == null
        ? 'Prédictions de satisfaction non disponibles'
        : `${count(report.predictiveSatisfaction.unfavorableCount)} prédictions défavorables sur ${count(report.predictiveSatisfaction.predictionsSucceeded)} prédictions réussies (${percent(rate)})`;
    }
    case 'ACTIVITY_BACKLOG_GAP':
      return isValidNonNegative(finding.rate)
        ? `${count(finding.numerator)} tickets d’écart · taux observé : ${percent(finding.rate)}`
        : 'Mesures de flux non disponibles';
    default:
      return 'Mesures non disponibles';
  }
}

export function getReviewIndicator(finding: ReportFinding, report: ReportResponse): ReportReviewIndicator {
  switch (finding.findingType) {
    case 'RESOLUTION_TAIL': {
      const { medianMinutes, p90Minutes } = report.resolution;
      const ratio = isValidNonNegative(medianMinutes) && medianMinutes > 0 && isValidNonNegative(p90Minutes)
        ? p90Minutes / medianMinutes
        : null;
      return {
        label: 'Rapport 90e percentile / médiane',
        value: ratio != null && Number.isFinite(ratio) ? frenchRatio.format(ratio) : 'Non disponible',
      };
    }
    case 'HISTORICAL_SLA_DEGRADATION': {
      const rate = rateFromCounts(report.sla.compliantCount, report.sla.totalEligibleTickets);
      return { label: 'Taux de conformité SLA historique', value: rate == null ? 'Non disponible' : percent(rate) };
    }
    case 'CATEGORY_CONCENTRATION': {
      const category = report.contributions.find((item) => item.rank === 1)
        ?? report.contributions.find((item) => item.category === finding.category);
      const total = report.kpis.totalTickets;
      const share = category && total > 0 && category.count >= 0 && category.count <= total
        ? Number.isFinite(category.share) && category.share >= 0 && category.share <= 100
          ? category.share
          : category.count / total * 100
        : null;
      return { label: 'Part de la catégorie la plus représentée', value: share == null ? 'Non disponible' : percent(share) };
    }
    case 'CURRENT_SLA_RISK': {
      const rate = rateFromCounts(report.predictiveSla.riskCount, report.predictiveSla.predictionsSucceeded);
      return { label: 'Verdicts positifs parmi les prédictions SLA réussies', value: rate == null ? 'Non disponible' : percent(rate) };
    }
    case 'REAL_SATISFACTION_ISSUE':
      return { label: 'Part des notes enregistrées défavorables', value: finding.rate == null || !Number.isFinite(finding.rate) ? 'Non disponible' : percent(finding.rate) };
    case 'PREDICTED_SATISFACTION_SIGNAL':
      return { label: 'Part des prédictions de satisfaction défavorables', value: finding.rate == null || !Number.isFinite(finding.rate) ? 'Non disponible' : percent(finding.rate) };
    case 'ACTIVITY_BACKLOG_GAP':
      return { label: 'Écart de flux observé', value: isValidNonNegative(finding.rate) ? percent(finding.rate) : 'Non disponible' };
    default:
      return { label: 'Indicateur', value: 'Non disponible' };
  }
}

export function getEmptyActionPlanMessage(report: {
  findings: Array<{ status?: string; state?: string; findingState?: string }>;
  canonicalRecommendations: Array<{ recommendationClass?: string }>;
  policyBlockedRecommendations?: Array<{ unresolvedPolicyIds: string[] }>;
}) {
  const blocked = report.policyBlockedRecommendations ?? [];
  if (blocked.length > 0) {
    return 'Aucune étape de revue n’est disponible pour cette période.';
  }

  if (report.canonicalRecommendations.some((item) => item.recommendationClass === 'HUMAN_REVIEW')) {
    return 'Aucune revue complémentaire ne peut être établie à partir des éléments disponibles.';
  }

  if (report.findings.some((finding) =>
    finding.status === 'INSUFFICIENT_DATA'
    || finding.state === 'INSUFFICIENT_DATA'
    || finding.findingState === 'INSUFFICIENT_DATA')) {
    return 'Aucune revue complémentaire n’est proposée : les données disponibles sont insuffisantes.';
  }

  if (report.findings.length === 0) {
    return 'Aucune revue complémentaire n’est proposée : aucun constat exploitable n’est disponible pour cette période.';
  }

  return 'Aucune revue ou analyse n’est justifiée par les constats disponibles pour cette période.';
}
