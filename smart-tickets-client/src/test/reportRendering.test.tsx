import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { AlertPanel, CanonicalItems, ChartPanel } from '../pages/analytics/RapportPdf';
import {
  getEmptyActionPlanMessage,
  getFindingEvidence,
  getFindingReferenceLabel,
  getFindingContext,
  getNextPaginationPage,
  getReviewIndicator,
  isVerticalSlaRiskChart,
} from '../pages/analytics/reportUtils';
import { ReportPrintView } from '../pages/analytics/ReportPrintView';
import { buildMethodologyContent, buildReportChartNarratives, formatReportPeriod } from '../pages/analytics/narrativePresentation';
import { ReportResponse } from '../types/report';
import { ThemeContext } from '../contexts/ThemeContext';

const finding = {
  id: 'finding-1',
  sourceFactId: 'fact-1',
  statement: 'Le délai de résolution est élevé.',
  status: 'AVAILABLE',
  dataNature: 'DERIVED',
  evidenceIds: ['evidence-1'],
  title: 'Délai de résolution',
  semanticCategory: 'MATERIAL_ANALYTICAL_FINDING',
  findingType: 'RESOLUTION_TAIL',
  populationCount: 10,
  numerator: 2,
  rate: 1.5,
  comparison: '',
  interpretation: 'Le délai dépasse la cible.',
  limitation: '',
  metricToMonitor: 'resolution_time',
};

const recommendation = (id: string, action: string) => ({
  id,
  findingId: 'finding-1',
  insightId: '',
  origin: 'finding',
  priority: 'HIGH',
  evidence: 'Durée médiane : 25 minutes; P90 : 60 minutes.',
  action,
  objective: 'Comparer les éléments disponibles dans les dossiers.',
  metricToMonitor: 'resolution_time',
  sourceInsightIds: [],
  sourceAlertIds: [],
  sourceKpiIds: [],
  sourceId: `report.recommendation.${id}`,
  title: action,
  problem: '',
  rationale: '',
  status: 'AVAILABLE',
  dataNature: 'DERIVED',
  sourceDataNature: 'DERIVED',
  recommendationClass: 'HUMAN_REVIEW',
  evidenceIds: ['evidence-1'],
  owner: 'Support',
  horizon: 'Current reporting cycle',
});

const actionPlan = (id: string, recommendationId: string) => ({
  id,
  findingId: 'finding-1',
  recommendationId,
  origin: 'recommendation',
  priority: '',
  issue: '',
  evidence: 'Durée médiane : 25 minutes; P90 : 60 minutes.',
  recommendedAction: `Action ${id}`,
  objective: `Objectif ${id}`,
  metricToMonitor: 'resolution_time',
  sourceRecommendationIds: [recommendationId],
  sourceInsightIds: [],
  sourceAlertIds: [],
  evidenceIds: ['evidence-1'],
  sourceId: `report.action-plan.${id}`,
  status: 'AVAILABLE',
  state: 'HUMAN_REVIEW',
  statusReason: 'HUMAN_REVIEW_NON_OPERATIONAL',
  dataNature: 'DERIVED',
  sourceDataNature: 'DERIVED',
  owner: '',
  horizon: '',
  actionPlanState: 'HUMAN_REVIEW',
});

function createReport(): ReportResponse {
  return {
    findings: [{ ...finding }],
    canonicalRecommendations: [recommendation('recommendation-1', 'Réduire le délai.'), recommendation('recommendation-2', 'Renforcer le triage.')],
    canonicalActionPlan: [
      actionPlan('action-1', 'recommendation-1'),
      actionPlan('action-2', 'recommendation-1'),
      actionPlan('action-3', 'recommendation-2'),
    ],
    narrativeContext: {
      narrativeBlocks: [{
        blockId: 'finding-block',
        sectionId: 'findings-recommendations',
        role: 'Finding',
        semanticState: 'MATERIAL_TAIL',
        templateFamily: 'Finding',
        templateId: 'FINDING_DETAIL',
        variables: {},
        evidenceReferences: [],
        sourceFactIds: ['fact-1'],
        dataNature: 'DERIVED',
        claimType: 'DerivedClaim',
        status: 'AVAILABLE',
        priority: 'HIGH',
        order: 1,
        renderedText: 'Le délai de résolution présente une queue élevée.',
      }],
      charts: [],
      limitations: [],
    },
    metadata: {
      from: '2026-01-01',
      to: '2026-01-31',
      generatedAt: '2026-02-01',
      referenceTime: '2026-02-01T00:00:00Z',
      timeZone: 'UTC',
      modelVersions: {},
    },
    scopes: { analyticsScope: 'all', predictiveScope: 'all', satisfactionPredictiveScope: 'CURRENT_OPEN_TICKET_PREDICTIVE_POPULATION', predictiveAsOf: null },
    kpis: { totalTickets: 10, closedTickets: 8, activeTickets: 2, closureRate: 80, items: [] },
    performance: { periods: [], resolutionTrends: [] },
    workload: { agents: [] },
    resolution: { closedCount: 8, validDurationCount: 8, averageMinutes: 30, medianMinutes: 25, p25Minutes: 15, p75Minutes: 40, p90Minutes: 60 },
    sla: { totalEligibleTickets: 8, compliantCount: 6, breachedCount: 2, complianceRate: 75, historicalTrends: [] },
    satisfaction: {
      real: { population: 8, noteCount: 4, average: 4, median: 4, coverage: 50, distribution: [{ note: 4, count: 4, share: 100 }] },
      predicted: { population: 2, predictedCount: 2, notPredictedCount: 0, average: 3.5, coverage: 100 },
    },
    activity: { trends: [{ period: '2026-01', createdCount: 10, closedCount: 8 }] },
    contributions: [],
    predictiveSatisfaction: {
      populationTotal: 2,
      populationEligible: 2,
      predictionsSucceeded: 2,
      predictionsFailed: 0,
      coverage: 100,
      averagePredictedScore: 3.5,
      distribution: {},
      unfavorableCount: 0,
      unfavorableRate: 0,
      predictiveAsOf: '2026-02-01T00:00:00Z',
    },
    topsis: { totalPopulation: 10, eligibleForRanking: 8, excludedCount: 2, appliedFilters: [], ignoredFilters: ['From', 'To', 'Status'], exclusions: { slaUnavailable: 0, satisfactionUnavailable: 0, invalidSlaProbability: 0, invalidSatisfactionScore: 0, estimatedDurationUnavailable: 0 }, predictiveAsOf: null, rankings: [], unrankedTickets: [] },
    predictiveSla: {
      populationTotal: 2,
      populationEligible: 2,
      alreadyOverdueCount: 0,
      outOfDomainCount: 0,
      missingThresholdCount: 0,
      zeroThresholdCount: 0,
      negativeThresholdCount: 0,
      predictionsSucceeded: 2,
      predictionsFailed: 0,
      coverage: 100,
      riskCount: 1,
      riskRate: 50,
      riskDistribution: {},
      predictiveAsOf: '2026-02-01T00:00:00Z',
      riskDefinition: '',
      riskLevels: [],
      riskTickets: [],
      riskTicketTotalCount: 0,
      riskTicketPage: 1,
      riskTicketPageSize: 10,
    },
    alerts: [],
  } as unknown as ReportResponse;
}

function renderPrintView(report: ReportResponse) {
  return render(<ReportPrintView report={report} chartNarratives={buildReportChartNarratives(report)} />);
}

describe('canonical report rendering', () => {
  it('uses the report period and observed populations in the print summary and methodology', () => {
    const report = createReport();
    report.metadata.from = '2026-01-01';
    report.metadata.to = '2026-02-01';
    report.kpis.closedTickets = 8;
    report.kpis.items = [{
      key: 'ClosureRate',
      label: 'Taux de clôture avant fin de période',
      value: 60,
      unit: '%',
      previousValue: null,
      absoluteChange: null,
      relativeChangePercent: null,
      direction: 'NEUTRAL',
      numerator: 6,
      populationCount: 10,
      dataQualityStatus: 'VALID',
    }];
    report.resolution.validDurationCount = 5;
    report.satisfaction.real = {
      population: 8,
      noteCount: 4,
      average: 3.5,
      median: 3.5,
      coverage: 50,
      distribution: [{ note: 3, count: 4, share: 100 }],
    };
    const creationPeriod = formatReportPeriod(
      report.metadata.from,
      report.metadata.to,
      report.metadata.timeZone,
    );

    const methodology = buildMethodologyContent(report);
    const { container } = renderPrintView(report);
    const executiveSummary = container.querySelector('#report-section-executive-summary');
    const resolutionSummary = container.querySelector('#report-section-resolution-time');

    expect(methodology.scope).toContain(creationPeriod);
    expect(methodology.scope).not.toContain('août');
    expect(methodology.scope).not.toContain('novembre');
    expect(methodology.limitations).toContain(
      'La population éligible au relevé de satisfaction comprend 8 tickets clôturés : 4 ont une note valide de 1 à 5 et 4 n’en ont pas.',
    );
    expect(methodology.limitations.join(' ')).not.toContain('2 044');
    expect(executiveSummary).toHaveTextContent(`cohorte créée sur la période du ${creationPeriod}`);
    expect(executiveSummary).not.toHaveTextContent('août et octobre');
    expect(resolutionSummary).toHaveTextContent('Durées valides : 5');
    expect(resolutionSummary).not.toHaveTextContent('Population clôturée valide : 8');
  });

  it('keeps report pagination client-side and bounded to the table dataset', () => {
    expect(getNextPaginationPage(1, 1, 3)).toBe(2);
    expect(getNextPaginationPage(2, -1, 3)).toBe(1);
    expect(getNextPaginationPage(1, -1, 3)).toBe(1);
    expect(getNextPaginationPage(3, 1, 3)).toBe(3);
  });

  it('uses vertical bars only for the SLA risk agent/category charts', () => {
    expect(isVerticalSlaRiskChart('sla-risk-by-agent')).toBe(true);
    expect(isVerticalSlaRiskChart('sla-risk-by-category')).toBe(true);
    expect(isVerticalSlaRiskChart('workload-by-agent')).toBe(false);
    expect(isVerticalSlaRiskChart('activity-trends')).toBe(false);
  });

  it('does not render chart limitation blocks in the print report', () => {
    const report = createReport();
    report.narrativeContext.charts = [{
      chartId: 'satisfaction-current-distribution',
      title: 'Distribution de satisfaction prédite',
      purpose: 'Répartition des scores prédits.',
      metric: 'PredictedRating',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      dataPoints: [
        { label: 'Très insatisfait', value: 10 },
        { label: 'Insatisfait', value: 5 },
        { label: 'Neutre', value: 15 },
        { label: 'Satisfait', value: 8 },
        { label: 'Très satisfait', value: 2 },
      ],
      keyFindings: [],
      status: 'AVAILABLE',
    }];

    const { container } = renderPrintView(report);

    expect(container.innerHTML).toContain('Très insatisfait');
    expect(screen.getAllByText('Résumé exécutif').length).toBeGreaterThan(0);
    expect(container.innerHTML).not.toContain('Limitation :');
  });

  it('prints the API chart unit on the PDF value axis', () => {
    const report = createReport();
    report.narrativeContext.charts = [{
      chartId: 'sla-risk-distribution',
      title: 'Taux de risque SLA',
      purpose: 'Répartition des taux prédits.',
      metric: 'RiskRate',
      unit: '%',
      dataNature: 'PREDICTED',
      dataPoints: [{ label: 'Élevé', value: 25 }],
      keyFindings: [],
      status: 'AVAILABLE',
    }];

    const { container } = renderPrintView(report);
    const chart = container.querySelector('.print-chart[data-chart-id="sla-risk-distribution"] svg');

    expect(chart).toHaveTextContent('%');
  });

  it('prints section KPIs alongside charts without duplicating dedicated metric grids', () => {
    const report = createReport();
    report.workload.agents = [
      { agentId: 1, label: 'Amina', activeTickets: 3, closedTickets: 2, loadShare: null },
      { agentId: 2, label: 'Sami', activeTickets: 4, closedTickets: 5, loadShare: null },
    ];
    report.topsis.eligibleForRanking = 2;
    report.topsis.rankings = [1, 2].map((ticketId, index) => ({
      ticketId,
      title: `Ticket ${ticketId}`,
      client: 'Client',
      category: 'Support',
      priority: 'High',
      rank: index + 1,
      proximityCoefficient: 0.8 - index * 0.1,
      slaRisk: 0.5,
      predictedSatisfaction: 3,
      estimatedDurationMinutes: 30,
      slaPredictionAvailable: true,
      satisfactionPredictionAvailable: true,
    }));

    const chart = (chartId: string, dataNature: 'OBSERVED' | 'PREDICTED', dataPoints: { label: string; value: number; period?: string }[]) => ({
      chartId,
      title: chartId,
      purpose: 'Comparaison de données du rapport.',
      metric: 'TicketCount',
      unit: 'tickets',
      dataNature,
      population: 'REPORT_SNAPSHOT',
      status: 'AVAILABLE',
      dataPoints,
      keyFindings: [],
    });

    report.narrativeContext.charts = [
      chart('activity-trends', 'OBSERVED', [
        { label: '2026-01: created', value: 10, period: '2026-01' },
        { label: '2026-01: closed', value: 8, period: '2026-01' },
      ]),
      chart('resolution-trends', 'OBSERVED', [
        { label: '2026-01: average', value: 30, period: '2026-01' },
        { label: '2026-01: median', value: 25, period: '2026-01' },
      ]),
      chart('historical-sla-trends', 'OBSERVED', [
        { label: '2026-01', value: 75, period: '2026-01' },
      ]),
      chart('sla-risk-distribution', 'PREDICTED', [
        { label: 'Élevé', value: 1 },
      ]),
      chart('workload-by-agent', 'OBSERVED', [
        { label: 'Amina: active', value: 3 },
        { label: 'Sami: active', value: 4 },
      ]),
      chart('satisfaction-current-distribution', 'PREDICTED', [
        { label: 'Satisfait', value: 2 },
      ]),
    ];

    const { container } = renderPrintView(report);

    const sectionsWithChartKpis = [
      ['activity', 'activity-trends', '10 tickets créés dans la période'],
      ['resolution-time', 'resolution-trends', 'Durées valides : 8'],
      ['historical-sla', 'historical-sla-trends', '8 tickets éligibles'],
      ['current-sla-intelligence', 'sla-risk-distribution', '2 prédictions réussies'],
      ['workload', 'workload-by-agent', '2 agents en scope'],
    ] as const;

    for (const [sectionId, chartId, summary] of sectionsWithChartKpis) {
      const section = container.querySelector(`#report-section-${sectionId}`);
      expect(section?.querySelector(`.print-chart[data-chart-id="${chartId}"]`)).not.toBeNull();
      expect(section).toHaveTextContent(summary);
    }

    const satisfaction = container.querySelector('#report-section-predicted-satisfaction');
    expect(satisfaction?.querySelector('.print-chart[data-chart-id="satisfaction-current-distribution"]')).not.toBeNull();
    expect(satisfaction?.querySelectorAll('[data-report-metric="Éligibles prédictifs"]')).toHaveLength(1);
    expect(satisfaction).toHaveTextContent('Les scores prédits ne sont pas des notes enregistrées par les clients');

    const topsis = container.querySelector('#report-section-topsis');
    expect(topsis).toHaveTextContent('Tickets classés présentés : 2.');
    expect(topsis?.querySelector('table tbody')?.querySelectorAll('tr')).toHaveLength(2);
    expect(topsis?.querySelector('.report-callout')?.textContent).not.toContain('éligibles');
  });

  it('prints missing-duration tickets separately without a rank or score', () => {
    const report = createReport();
    report.topsis.unrankedTickets = [{
      ticketId: 99,
      title: 'Durée inconnue',
      client: 'Client',
      priority: 'High',
      reason: 'Durée estimée indisponible',
    }];

    const { container } = renderPrintView(report);
    const topsis = container.querySelector('#report-section-topsis');

    expect(topsis).toHaveTextContent('Tickets non classés');
    expect(topsis).toHaveTextContent('Durée estimée indisponible');
    const unrankedTable = topsis?.querySelector('div.report-callout table');
    expect(unrankedTable).not.toBeNull();
    expect(unrankedTable?.textContent).toContain('Durée inconnue');
    expect(unrankedTable?.querySelector('th')?.textContent).toBe('Ticket');
    expect(unrankedTable?.textContent).not.toContain('Rang');
    expect(unrankedTable?.textContent).not.toContain('Score');
  });

  it('renders the same single snapshot narrative for all twelve charts, including empty states', () => {
    const report = createReport();
    const chartIds = [
      'activity-trends',
      'category-distribution',
      'resolution-trends',
      'historical-sla-trends',
      'sla-risk-distribution',
      'sla-risk-probability-buckets',
      'sla-risk-priority-heatmap',
      'satisfaction-real-distribution',
      'satisfaction-current-distribution',
      'sla-risk-by-category',
      'sla-risk-by-agent',
      'workload-by-agent',
    ];
    report.narrativeContext.charts = chartIds.map((chartId) => ({
      chartId,
      title: chartId,
      purpose: 'Définition obsolète.',
      metric: chartId,
      unit: 'tickets',
      dataNature: chartId.startsWith('sla-') || chartId === 'satisfaction-current-distribution' ? 'PREDICTED' : 'OBSERVED',
      status: 'INSUFFICIENT_DATA',
      dataPoints: [],
      keyFindings: [],
    }));

    const narratives = buildReportChartNarratives(report);
    const { container } = render(<ReportPrintView report={report} chartNarratives={narratives} />);
    const cards = container.querySelectorAll('.print-chart[data-chart-id]');

    expect(cards).toHaveLength(12);
    for (const chartId of chartIds) {
      const card = container.querySelector(`.print-chart[data-chart-id="${chartId}"]`);
      expect(card?.querySelectorAll('[data-chart-narrative]')).toHaveLength(1);
      expect(card?.querySelector('[data-chart-narrative]')?.textContent).toBe(narratives.get(chartId));
      expect(card?.querySelector('dl')).toBeNull();
      expect(card?.textContent).not.toMatch(/Définition|Population\s*:|Observation\s*:/);
    }
    expect(container.textContent).toContain('OBSERVÉ · Activité HelpDesk');
    expect(container.textContent).toContain('OBSERVÉ · Résolution');
    expect(container.textContent).toContain('OBSERVÉ · SLA historique');
    expect(container.textContent).toContain('PRÉDICTION · Risque SLA actuel');
    expect(container.textContent).toContain('OBSERVÉ · Notes enregistrées');
    expect(container.textContent).toContain('PRÉDICTION · Satisfaction actuelle');
    expect(container.textContent).toContain('OBSERVÉ · Volumes par agent');
  });

  it('prints methodology dates, distinct populations, model limitations, and the scoped SLA alert rule', () => {
    const report = createReport();
    report.metadata = {
      ...report.metadata,
      from: '2026-01-01T00:00:00Z',
      to: '2026-02-01T00:00:00Z',
      referenceTime: '2026-01-31T23:59:00Z',
      timeZone: 'UTC',
    };
    report.scopes = {
      ...report.scopes,
      analyticsScope: 'FILTERED_CREATION_POPULATION',
      predictiveScope: 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS',
      satisfactionPredictiveScope: 'CURRENT_PREDICTED_SATISFACTION_POPULATION',
      predictiveAsOf: '2026-02-01T04:30:00Z',
    };

    const narratives = buildReportChartNarratives(report);
    const { container } = render(<ReportPrintView report={report} chartNarratives={narratives} />);
    const methodology = container.querySelector('#report-section-methodology-limitations');

    expect(methodology?.textContent).toContain('01 janvier 2026 au 31 janvier 2026');
    expect(methodology?.textContent).toContain('31 janvier 2026 à 23:59 (fuseau UTC)');
    expect(methodology?.textContent).toContain('calculées au 01 février 2026 à 04:30');
    expect(methodology?.textContent).toContain('les tickets créés dans la période sélectionnée');
    expect(methodology?.textContent).toContain('les tickets éligibles au signal SLA courant');
    expect(methodology?.textContent).toContain('les tickets ouverts admissibles à la prédiction de satisfaction');
    expect(methodology?.textContent).toContain('leur authenticité comme avis client n’est pas vérifiée');
    expect(methodology?.textContent).not.toContain('règle provisoire du code');
    expect(methodology?.textContent).not.toContain('au moins 60 %');
    expect(methodology?.textContent).not.toContain('18.Œ');
  });

  it('does not present a missing heatmap cell as a zero in the print report', () => {
    const report = createReport();
    report.narrativeContext.charts = [{
      chartId: 'sla-risk-priority-heatmap',
      title: 'Risque SLA par priorité',
      purpose: 'Présenter les cellules du croisement risque-priorité.',
      metric: 'Count',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      dataPoints: [
        { label: 'Low:Urgent', value: 1 },
        { label: 'High:Urgent', value: 2 },
        { label: 'Low:Normal', value: 3 },
      ],
      keyFindings: [],
      status: 'AVAILABLE',
    }];

    const { container } = renderPrintView(report);
    const rows = container.querySelectorAll('.print-chart table tbody tr');

    expect(rows[1]?.lastElementChild?.textContent).toBe('—');
  });

  it('uses readable semantic text colors for the screen heatmap in light mode', () => {
    const chart = {
      chartId: 'sla-risk-priority-heatmap',
      title: 'Risque SLA par priorité',
      purpose: 'Présenter les cellules du croisement risque-priorité.',
      metric: 'Count',
      unit: 'tickets',
      dataNature: 'PREDICTED' as const,
      dataPoints: [
        { label: 'Low:Urgent', value: 1 },
        { label: 'High:Urgent', value: 3 },
        { label: 'Low:Normal', value: 2 },
      ],
      keyFindings: [],
      status: 'AVAILABLE',
    };
    const { container } = render(
      <ThemeContext.Provider value={{ theme: 'light', toggleTheme: () => undefined }}>
        <ChartPanel chart={chart} narratives={new Map([[chart.chartId, 'Résumé du graphique.']])} />
      </ThemeContext.Provider>,
    );
    const headers = container.querySelectorAll('th');
    const valueCells = container.querySelectorAll('td');

    expect(headers.length).toBeGreaterThan(0);
    headers.forEach((header) => {
      expect(header).toHaveClass('text-text-primary');
      expect(header).not.toHaveClass('text-black');
    });
    expect(valueCells[1]?.style.color).toBe('rgb(81, 66, 51)');
    expect(valueCells[0]?.style.color).toBe('rgb(81, 66, 51)');
  });

  it('renders every recommendation for one finding and every action plan item in the screen view', () => {
    const report = createReport();
    const { container } = render(<>
      <CanonicalItems report={report} kind="findings" />
      <section aria-labelledby="report-recommendations-title">
        <h3 id="report-recommendations-title">Recommandations de revue</h3>
        <CanonicalItems report={report} kind="recommendations" />
      </section>
      <CanonicalItems report={report} kind="actions" />
    </>);

    expect(screen.getByText('Réduire le délai.')).toBeInTheDocument();
    expect(screen.getByText('Renforcer le triage.')).toBeInTheDocument();
    expect(container.textContent).toContain('Éléments à examiner');
    expect(container.textContent).not.toContain('Action action-1');
    expect(container.textContent).not.toContain('Action action-2');
    expect(container.textContent).not.toContain('Action action-3');
    expect(container.textContent).not.toContain('evidence-1');
    expect(container.querySelector('table')).toBeNull();
    expect(container.textContent).toContain('Recommandations de revue');
    expect(container.textContent).toContain('Objectif d’analyse');
    expect(container.textContent).not.toContain('Constat concerné');
    expect(container.textContent).not.toContain('Indicateur');
    expect(container.textContent).not.toMatch(/Responsable|Horizon/);
  });

  it('presents the critical SLA review once while retaining historical findings and alert signals', () => {
    const report = createReport();
    const historicalFinding = {
      ...finding,
      id: 'finding-historical-sla',
      title: 'SLA historique',
      statement: 'Deux dépassements SLA ont été observés dans la cohorte historique.',
      findingType: 'HISTORICAL_SLA_DEGRADATION',
    };
    const predictiveFinding = {
      ...finding,
      id: 'finding-predictive-sla',
      title: 'Risque SLA prédictif',
      statement: 'Trois verdicts prédictifs SLA positifs sont classés Critique.',
      findingType: 'CURRENT_SLA_RISK',
      dataNature: 'PREDICTED',
    };
    const reviewAction = 'Examiner les tickets associés aux prédictions classées Critique.';
    const reviewObjective = 'Vérifier le niveau de risque et les éléments déjà enregistrés.';
    const criticalRecommendation = {
      ...recommendation('recommendation-critical-sla', reviewAction),
      findingId: predictiveFinding.id,
      objective: reviewObjective,
      evidenceIds: predictiveFinding.evidenceIds,
    };
    report.findings = [historicalFinding, predictiveFinding];
    report.canonicalRecommendations = [criticalRecommendation];
    report.canonicalActionPlan = [{
      ...actionPlan('action-critical-sla', criticalRecommendation.id),
      findingId: predictiveFinding.id,
      recommendationId: criticalRecommendation.id,
      recommendedAction: reviewAction,
      objective: reviewObjective,
      evidenceIds: predictiveFinding.evidenceIds,
    }];
    report.alerts = [{
      id: 'ALERT_PREDICTIVE_SLA_RISK',
      title: 'Risque SLA actuel à examiner',
      severity: 'HIGH',
      category: 'SLA',
      message: 'Trois tickets ont un verdict prédictif SLA positif.',
      reason: 'Signal prédictif, distinct des dépassements historiques.',
      evidence: '',
      metric: '',
      currentValue: 3,
      threshold: null,
      source: 'PredictiveSla',
      dataNature: 'PREDICTED',
      affectedPopulation: 3,
      recommendedAction: reviewAction,
    }];

    const screenView = render(<>
      <CanonicalItems report={report} kind="findings" />
      <section aria-labelledby="report-recommendations-title">
        <h3 id="report-recommendations-title">Recommandations de revue</h3>
        <CanonicalItems report={report} kind="recommendations" />
      </section>
      <CanonicalItems report={report} kind="actions" />
      <AlertPanel alerts={report.alerts} />
    </>);
    const screenText = screenView.container.textContent ?? '';
    expect(screenText.split(reviewAction).length - 1).toBe(1);
    expect(screenText).toContain(historicalFinding.statement);
    expect(screenText).toContain(predictiveFinding.statement);
    expect(screenText).toContain('Trois tickets ont un verdict prédictif SLA positif.');
    expect(screenText).toContain('Signal prédictif, distinct des dépassements historiques.');
    expect(screenView.container.querySelector('.report-alert-panel')?.textContent).not.toContain(reviewAction);
    expect(screenText.split(reviewObjective).length - 1).toBe(1);
    screenView.unmount();

    const printView = renderPrintView(report);
    const printText = printView.container.textContent ?? '';
    expect(printText.split(reviewAction).length - 1).toBe(1);
    expect(printText).toContain(historicalFinding.statement);
    expect(printText).toContain(predictiveFinding.statement);
    expect(printText).toContain('Trois tickets ont un verdict prédictif SLA positif.');
    expect(printView.container.querySelector('.report-alert-panel')?.textContent).not.toContain(reviewAction);
    expect(printText.split(reviewObjective).length - 1).toBe(1);
  });

  it('distinguishes descriptive findings from retained reviews', () => {
    const report = createReport();
    report.findings = [{
      ...finding,
      id: 'finding-category',
      title: 'Catégorie la plus représentée',
      findingType: 'CATEGORY_CONCENTRATION',
      statement: 'HelpDeskSupport représente 716 tickets.',
      interpretation: 'Cette part ne démontre pas une surcharge.',
    }];
    report.canonicalRecommendations = [];
    report.canonicalActionPlan = [];

    const { container } = render(<><CanonicalItems report={report} kind="findings" /><CanonicalItems report={report} kind="actions" /></>);

    expect(container.textContent).toContain('Constats observés');
    expect(container.textContent).not.toContain('aucune revue automatique retenue');
    expect(container.textContent).not.toContain('Statut : constat descriptif');
    expect(container.textContent).not.toContain('Éléments à examiner');

    const printView = renderPrintView(report);
    expect(printView.container.textContent).not.toContain('aucune revue automatique retenue');
    expect(printView.container.textContent).not.toContain('Statut : constat descriptif');
  });

  it('explains blocked operational recommendations without presenting them as actions', () => {
    const report = createReport();
    report.canonicalRecommendations = [];
    report.canonicalActionPlan = [];
    report.policyBlockedRecommendations = [{
      id: 'blocked-category',
      findingId: 'finding-1',
      findingType: 'CATEGORY_CONCENTRATION',
      recommendationState: 'SEVERE_CONCENTRATION',
      actionPlanState: 'CATEGORY_CORRECTIVE_ACTION',
      status: 'NOT_AUTHORIZED',
      statusReason: 'POLICY_UNRESOLVED:BD-05',
      unresolvedPolicyIds: ['BD-05'],
      evidenceIds: ['evidence-1'],
      sourceInsightIds: [],
      sourceAlertIds: [],
      sourceId: 'report.recommendation.blocked-category',
    }];

    const { container } = render(<><CanonicalItems report={report} kind="findings" /><CanonicalItems report={report} kind="actions" /></>);

    expect(container.textContent).toContain('Le constat descriptif reste disponible');
    expect(container.textContent).toContain('Aucune étape de revue n’est disponible');
    expect(container.textContent).not.toContain('BD-05');
    expect(container.textContent).not.toContain('Aucune action opérationnelle');
    expect(container.textContent).not.toContain('Réduire la concentration sur la catégorie dominante');
  });

  it('keeps policy diagnostics out of the action-plan empty state', () => {
    expect(getEmptyActionPlanMessage({
      findings: [finding],
      canonicalRecommendations: [],
      policyBlockedRecommendations: [{
        unresolvedPolicyIds: ['BD-06'],
      }],
    })).toContain('Aucune étape de revue');

    expect(getEmptyActionPlanMessage({
      findings: [finding],
      canonicalRecommendations: [{
        recommendationClass: 'HUMAN_REVIEW',
      }],
      policyBlockedRecommendations: [],
    })).toContain('Aucune revue complémentaire');
  });

  it('formats insufficient-data and no-finding action plan empty states', () => {
    expect(getEmptyActionPlanMessage({
      findings: [{ status: 'INSUFFICIENT_DATA' }],
      canonicalRecommendations: [],
      policyBlockedRecommendations: [],
    })).toContain('données disponibles sont insuffisantes');

    expect(getEmptyActionPlanMessage({
      findings: [],
      canonicalRecommendations: [],
      policyBlockedRecommendations: [],
    })).toContain('aucun constat exploitable');
  });

  it('keeps all recommendations and action plan items in the print view', () => {
    const { container } = renderPrintView(createReport());

    expect(screen.getByText('Réduire le délai.')).toBeInTheDocument();
    expect(screen.getByText('Renforcer le triage.')).toBeInTheDocument();
    expect(container.textContent).not.toContain('Action action-1');
    expect(container.textContent).not.toContain('Action action-2');
    expect(container.textContent).not.toContain('Action action-3');
    expect(container.textContent).not.toContain('evidence-1');
    expect(screen.getAllByText('Le délai de résolution est élevé.')).toHaveLength(1);
    const actionPlanCards = container.querySelectorAll('#report-section-action-plan .report-review-card');
    expect(actionPlanCards.length).toBe(3);
    expect(actionPlanCards[0]).not.toHaveTextContent('Étape de revue');
    expect(actionPlanCards[0]).toHaveTextContent('Objectif d’analyse');
    expect(actionPlanCards[0]).not.toHaveTextContent('Constat concerné');
    expect(actionPlanCards[0]).not.toHaveTextContent('Indicateur');
  });

  it('prints the policy reason when operational recommendations are withheld', () => {
    const report = createReport();
    report.canonicalRecommendations = [];
    report.canonicalActionPlan = [];
    report.policyBlockedRecommendations = [{
      id: 'blocked-category',
      findingId: 'finding-1',
      findingType: 'CATEGORY_CONCENTRATION',
      recommendationState: 'SEVERE_CONCENTRATION',
      actionPlanState: 'CATEGORY_CORRECTIVE_ACTION',
      status: 'NOT_AUTHORIZED',
      statusReason: 'POLICY_UNRESOLVED:BD-05',
      unresolvedPolicyIds: ['BD-05'],
      evidenceIds: ['evidence-1'],
      sourceInsightIds: [],
      sourceAlertIds: [],
      sourceId: 'report.recommendation.blocked-category',
    }];

    const { container } = renderPrintView(report);

    expect(container.textContent).toContain('Aucune étape de revue n’est disponible');
    expect(container.textContent).not.toContain('BD-05');
    expect(container.querySelector('#report-section-action-plan')?.textContent)
      .toContain('Aucune étape de revue');
  });

  it('prints observed satisfaction separately from current predictions and limits executive alerts to three', () => {
    const report = createReport();
    report.alerts = Array.from({ length: 4 }, (_, index) => ({
      id: `alert-${index + 1}`,
      title: `Alerte ${index + 1}`,
      severity: 'HIGH',
      category: 'SLA',
      message: `Message ${index + 1}`,
      reason: `Motif ${index + 1}`,
      evidence: '',
      metric: '',
      currentValue: null,
      threshold: null,
      source: '',
      dataNature: index === 0 ? 'OBSERVED' : 'PREDICTED',
      affectedPopulation: 1,
      recommendedAction: '',
    }));

    const { container } = renderPrintView(report);

    expect(container.textContent).toContain('OBSERVÉ · Notes enregistrées');
    expect(container.textContent).toContain('PRÉDICTION · Satisfaction actuelle');
    expect(container.textContent).toContain('Source : Ticket.Note (notes valides de 1 à 5).');
    expect(container.textContent).toContain('La provenance de ces valeurs comme avis clients authentiques n’est pas vérifiée');
    expect(container.textContent).toContain('Alerte 1');
    expect(container.textContent).toContain('Alerte 3');
    expect(container.textContent).not.toContain('Alerte 4');
    expect(container.textContent).toContain('OBSERVÉ');
    expect(container.textContent).toContain('PRÉDICTION');
  });

  it('labels alert actions as non-normative review and failure counts as non-unique', () => {
    const report = createReport();
    report.alerts = [{
      id: 'ALERT_PREDICTION_FAILURES',
      title: 'Couverture prédictive partielle',
      severity: 'WARNING',
      category: 'DATA_QUALITY',
      message: 'Des prédictions SLA et/ou de satisfaction ont échoué.',
      reason: 'Les échecs sont comptés séparément par domaine et ne sont pas dédupliqués en tickets uniques.',
      evidence: 'SlaFailures=2; SatisfactionFailures=3.',
      metric: 'PredictiveCoverage',
      currentValue: 5,
      threshold: null,
      source: 'PredictiveAggregation',
      dataNature: 'PREDICTED',
      affectedPopulation: 5,
      recommendedAction: 'Examiner les indicateurs avec la couverture affichée.',
    }];

    const { container } = renderPrintView(report);

    expect(container.textContent).toContain('Échecs de prédiction constatés : 5.');
    expect(container.textContent).toContain('À examiner :');
    expect(container.textContent).not.toContain('Action recommandée :');
    expect(container.textContent).not.toContain('5 ticket(s).');
  });

  it('states when real notes and predictive satisfaction are unavailable instead of presenting zero values', () => {
    const report = createReport();
    report.satisfaction.real = { population: 0, noteCount: 0, average: null, median: null, coverage: null, distribution: [] };
    report.predictiveSatisfaction.predictionsSucceeded = 0;
    report.predictiveSatisfaction.predictionsFailed = 2;
    report.predictiveSatisfaction.coverage = 0;
    report.predictiveSatisfaction.averagePredictedScore = null;
    report.narrativeContext.sections = [
      { sectionId: 'real-satisfaction-notes', sectionTitle: 'Notes', sectionPurpose: '', status: 'INSUFFICIENT_DATA', dataNature: 'OBSERVED' },
      { sectionId: 'predicted-satisfaction', sectionTitle: 'Prédictions', sectionPurpose: '', status: 'NOT_AVAILABLE', dataNature: 'PREDICTED' },
    ];
    report.narrativeContext.charts = [{
      chartId: 'satisfaction-current-distribution',
      title: 'Satisfaction prédite',
      purpose: 'Répartition des scores prédits.',
      metric: 'PredictedRating',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      status: 'INSUFFICIENT_DATA',
      dataPoints: [],
      keyFindings: [],
    }];

    const { container } = renderPrintView(report);

    expect(container.textContent).toContain('Données insuffisantes pour produire une analyse fiable');
    expect(container.textContent).toContain('0 prédictions réussies et 2 échecs sur 2 tickets éligibles');
    expect(container.textContent).toContain('0 notes valides sur 0 tickets clôturés éligibles');
    expect(container.textContent).not.toContain('moyenne prédite 0');
    expect(container.textContent).toContain('Aucune prédiction de satisfaction réussie n’est disponible pour cette population.');
    expect(container.querySelector('#report-section-predicted-satisfaction [data-report-metric="Taux"]')).toBeNull();
  });

  it('renders the same predicted satisfaction rate card in print and excludes model metadata', () => {
    const report = createReport();
    report.predictiveSatisfaction.averagePredictedScore = 4.02;
    report.predictiveSatisfaction.modelVersion = '2';

    const { container } = renderPrintView(report);
    expect(container.querySelector('#report-section-predicted-satisfaction [data-report-metric="Taux"]')).toBeNull();
    expect(container.querySelector('#report-section-predicted-satisfaction [data-report-metric="Modèle"]')).toBeNull();
  });

  it('prints empty predictive chart states with eligible, success, failure and as-of context', () => {
    const report = createReport();
    report.predictiveSla.populationEligible = 4;
    report.predictiveSla.predictionsSucceeded = 0;
    report.predictiveSla.predictionsFailed = 4;
    report.predictiveSla.coverage = 0;
    report.narrativeContext.charts = [{
      chartId: 'sla-risk-distribution',
      title: 'Distribution du risque SLA prédit',
      purpose: 'Distribution des prédictions réussies.',
      metric: 'RiskDistribution',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      population: 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS',
      status: 'INSUFFICIENT_DATA',
      dataPoints: [],
      keyFindings: [
        'Dénominateur : N=0 prédictions réussies.',
        'Entonnoir SLA : éligibles=4, succès=0, échecs=4, couverture=0 %.',
        'Prédiction en date de : 2026-02-01T00:00:00.000Z.',
      ],
    }];

    const { container } = renderPrintView(report);

    expect(container.textContent).toContain('Aucune valeur exploitable n’est disponible');
    expect(container.textContent).toContain('0 prédictions réussies et 4 échecs sur 4 tickets éligibles');
    expect(container.textContent).toContain('Référence prédictive : 01 février 2026 à 00:00');
    expect(container.textContent).not.toContain('dominant');
  });

  it('prints priority heatmap shares as percentages and leaves missing cells unavailable', () => {
    const report = createReport();
    report.predictiveSla.priorityHeatmap = [
      { riskLevel: 'Faible', priority: 'High', count: 70, percentage: 70, dataNature: 'PREDICTED', status: 'AVAILABLE' },
      { riskLevel: 'Critique', priority: 'High', count: 30, percentage: 30, dataNature: 'PREDICTED', status: 'AVAILABLE' },
      { riskLevel: 'Faible', priority: 'Low', count: 5, percentage: 25, dataNature: 'PREDICTED', status: 'AVAILABLE' },
      { riskLevel: 'Critique', priority: 'Low', count: 15, percentage: 75, dataNature: 'PREDICTED', status: 'AVAILABLE' },
    ];
    report.predictiveSla.populationEligible = 120;
    report.predictiveSla.predictionsSucceeded = 120;
    report.predictiveSla.predictionsFailed = 0;
    report.predictiveSla.coverage = 100;
    report.narrativeContext.charts = [{
      chartId: 'sla-risk-priority-heatmap',
      title: 'Risque SLA par priorité',
      purpose: 'Parts conditionnelles par priorité.',
      metric: 'WithinPriorityRiskRate',
      unit: '%',
      dataNature: 'PREDICTED',
      population: 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS',
      status: 'AVAILABLE',
      dataPoints: [
        { label: 'Faible:High', value: 70 },
        { label: 'Critique:High', value: 30 },
        { label: 'Critique:Low', value: 75 },
      ],
      keyFindings: ['High : N=100; Faible=70 (70 %), Critique=30 (30 %).', 'Low : N=20; Critique=15 (75 %).'],
    }];

    const { container } = renderPrintView(report);

    expect(container.textContent).toContain('70 %');
    expect(container.textContent).toContain('75 %');
    expect(container.textContent).toContain('100 prédictions réussies');
    expect(container.textContent).toContain('20 prédictions réussies');
    expect(container.textContent).toContain('—');
  });

  it('prints recorded-note denominator and coverage for no-note and partial-note populations', () => {
    const report = createReport();
    report.satisfaction.real = {
      population: 5,
      noteCount: 2,
      average: 3,
      median: 3,
      coverage: 40,
      distribution: [{ note: 2, count: 1, share: 50 }, { note: 4, count: 1, share: 50 }],
    };

    const { container } = renderPrintView(report);

    expect(container.textContent).toContain('2 notes valides sur 5 tickets clôturés éligibles');
    expect(container.textContent).toContain('3 sans note');
    expect(container.textContent).toContain('couverture 40 %');
    expect(container.textContent).toContain('Ticket.Note');

    report.satisfaction.real = { population: 5, noteCount: 0, average: null, median: null, coverage: 0, distribution: [] };
    const empty = renderPrintView(report);
    expect(empty.container.textContent).toContain('0 notes valides sur 5 tickets clôturés éligibles');
    expect(empty.container.textContent).toContain('5 sans note');
    expect(empty.container.textContent).toContain('couverture 0 %');

    report.satisfaction.real = {
      population: 5,
      noteCount: 5,
      average: 3,
      median: 3,
      coverage: 100,
      distribution: [{ note: 3, count: 5, share: 100 }],
    };
    const full = renderPrintView(report);
    expect(full.container.textContent).toContain('5 notes valides sur 5 tickets clôturés éligibles');
    expect(full.container.textContent).toContain('0 sans note');
    expect(full.container.textContent).toContain('couverture 100 %');
  });

  it('uses human-readable finding references and never exposes internal identifiers', () => {
    const report = createReport();
    report.findings[0].title = 'FINDING_INSIGHT_RESOLUTION';

    expect(getFindingReferenceLabel(report.findings[0])).toBe('Durées de résolution');
    expect(getFindingReferenceLabel(report.findings[0])).not.toContain('FINDING_INSIGHT');
  });

  it('shows historical and predictive Finding context without mixing periods', () => {
    const report = createReport();
    report.findings[0].historicalPeriodFrom = '2026-08-01T00:00:00Z';
    report.findings[0].historicalPeriodTo = '2026-11-01T00:00:00Z';
    report.findings[0].populationLabel = '2044 tickets clôturés avec une durée valide';

    const historicalContext = getFindingContext(report.findings[0], report);
    expect(historicalContext).toContain('Population analysée : 2044 tickets clôturés avec une durée valide');
    expect(historicalContext.join(' ')).toContain('Période analysée');

    report.findings[0].findingType = 'CURRENT_SLA_RISK';
    report.findings[0].historicalPeriodFrom = null;
    report.findings[0].historicalPeriodTo = null;
    report.findings[0].predictiveAsOf = '2026-11-25T20:40:34Z';
    report.findings[0].populationLabel = '102 tickets ouverts éligibles';
    const predictiveContext = getFindingContext(report.findings[0], report);
    expect(predictiveContext.join(' ')).toContain('Évaluation prédictive');
    expect(predictiveContext.join(' ')).not.toContain('Période analysée');
  });

  it('keeps business terminology free of internal architecture explanations', () => {
    const report = createReport();
    const { container } = render(<CanonicalItems report={report} kind="findings" />);
    expect(container.textContent).not.toContain('Les constats descriptifs restent séparés');
    expect(container.textContent).not.toContain('non normative');
    expect(container.textContent).not.toContain('politique métier');
  });

  it('filters stale forbidden alert text and uses tickets in PDF and Web report', () => {
    const report = createReport();
    report.alerts = [{
      id: 'ALERT_STALE',
      title: 'Risque SLA',
      severity: 'HIGH',
      category: 'SLA',
      message: '26 verdicts prédictifs.',
      reason: 'Revue humaine suggérée.',
      evidence: '',
      metric: '',
      currentValue: 26,
      threshold: null,
      thresholdType: '',
      source: '',
      sourceId: '',
      evidenceIds: [],
      dataNature: 'PREDICTED',
      affectedPopulation: 26,
      recommendedAction: 'Cela ne constitue pas une action métier approuvée.',
    } as unknown as ReportResponse['alerts'][number]];

    const screenView = render(<CanonicalItems report={report} kind="actions" />);
    expect(screenView.container.textContent).not.toContain('Revue humaine suggérée');
    expect(screenView.container.textContent).not.toContain('action métier approuvée');

    const printView = renderPrintView(report);
    expect(printView.container.textContent).not.toContain('Revue humaine suggérée');
    expect(printView.container.textContent).not.toContain('action métier approuvée');
    expect(printView.container.textContent).not.toContain('dossiers');
  });

  it('formats a valid P90 to median indicator and uses a consistent unavailable state', () => {
    const report = createReport();
    report.resolution.medianMinutes = 3412.5;
    report.resolution.p90Minutes = 5475.13;

    expect(getReviewIndicator(report.findings[0], report)).toEqual({
      label: 'Rapport 90e percentile / médiane',
      value: '1,60',
    });

    report.resolution.medianMinutes = 0;
    expect(getReviewIndicator(report.findings[0], report).value).toBe('Non disponible');
  });

  it('renders resolution evidence as readable French labels without raw metric keys', () => {
    const report = createReport();
    report.resolution.averageMinutes = 3276.96;
    report.resolution.medianMinutes = 3412.5;
    report.resolution.p90Minutes = 5475.13;
    report.resolution.validDurationCount = 2044;

    const evidence = getFindingEvidence(report.findings[0], report);
    expect(evidence).toContain('Durée moyenne');
    expect(evidence).toContain('Durée médiane');
    expect(evidence).toContain('90e percentile');
    expect(evidence).not.toContain('AverageMinutes');
    expect(evidence).not.toContain('MedianMinutes');
  });

  it('keeps predicted satisfaction scope independent from SLA eligibility in the print narrative', () => {
    const report = createReport();
    report.predictiveSla.populationEligible = 0;
    report.predictiveSatisfaction.populationEligible = 3;
    report.predictiveSatisfaction.predictionsSucceeded = 2;
    report.predictiveSatisfaction.predictionsFailed = 1;
    report.predictiveSatisfaction.coverage = 66.7;
    report.narrativeContext.charts = [{
      chartId: 'satisfaction-current-distribution',
      title: 'Distribution de satisfaction prédite',
      purpose: 'Scores prédits, non observations.',
      metric: 'PredictedRating',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      population: 'CURRENT_PREDICTED_SATISFACTION_POPULATION',
      status: 'AVAILABLE',
      dataPoints: [{ label: 'Satisfait', value: 2 }],
      keyFindings: [
        'Entonnoir Satisfaction : éligibles=3, succès=2, échecs=1, couverture=66,7 %.',
        'Ces valeurs sont des prédictions, jamais des notes ou retours clients enregistrés.',
      ],
    }];

    const { container } = renderPrintView(report);

    const narrative = container.querySelector('.print-chart[data-chart-id="satisfaction-current-distribution"] [data-chart-narrative]')?.textContent ?? '';
    expect(narrative).toContain('2 des 2 scores de satisfaction prédits');
    expect(narrative).toContain('2 prédictions réussies et 1 échec sur 3 tickets éligibles');
    expect(narrative).toContain('jamais des notes ou avis réellement enregistrés par les clients');
    expect(narrative).not.toContain('N=0 prédictions réussies');
  });

  it('uses the dark and light brand logos in the report without period or internship duration', () => {
    const { container } = renderPrintView(createReport());

    expect(container.querySelector('.report-cover-wordmark')?.getAttribute('src')).toBe('/smart-tickets-logo-fond-sombre.png');
    expect(container.querySelector('.report-cover-wordmark')?.getAttribute('alt')).toBe('SMART TICKETS');
    expect(container.querySelector('.report-toc-wordmark')?.getAttribute('src')).toBe('/smart-tickets-logo-fond-clair.png');
    expect(container.querySelector('.report-toc-wordmark')?.getAttribute('alt')).toBe('SMART TICKETS');
    expect(container.querySelector('.report-cover-meta')?.textContent).not.toContain('Période');
    expect(container.textContent).not.toContain('6 July');
    expect(container.textContent).not.toContain('31 August');
  });

  it('prints TOPSIS ranking rows without implementation details', () => {
    const report = createReport();
    report.topsis = {
      scope: 'CURRENT_OPEN_TICKETS',
      totalPopulation: 12,
      eligibleForRanking: 11,
      excludedCount: 1,
      appliedFilters: ['Priority'],
      ignoredFilters: ['From', 'To', 'Status'],
      exclusions: {
        slaUnavailable: 4,
        satisfactionUnavailable: 3,
        invalidSlaProbability: 2,
        invalidSatisfactionScore: 2,
        estimatedDurationUnavailable: 4,
      },
      predictiveAsOf: '2026-02-01T00:00:00Z',
      rankings: Array.from({ length: 11 }, (_, index) => ({
        ticketId: 42 + index,
        title: index === 0 ? 'Ticket test' : `Ticket test ${index + 1}`,
        client: 'Client test',
        category: 'Support',
        priority: 'High',
        rank: index + 1,
        proximityCoefficient: 0.75,
        slaRisk: 0.8,
        predictedSatisfaction: 2,
        estimatedDurationMinutes: 30,
        slaPredictionAvailable: true,
        satisfactionPredictionAvailable: true,
      })),
      unrankedTickets: [{
        ticketId: 99,
        title: 'Durée inconnue',
        client: 'Client test',
        priority: 'High',
        reason: 'Durée estimée indisponible',
      }],
    };

    const { container } = renderPrintView(report);
    const topsis = container.querySelector('#report-section-topsis');

    expect(container.textContent).not.toContain('RisqueSla=Cost');
    expect(container.textContent).not.toContain('Priorite=Benefit');
    expect(container.textContent).not.toContain('SLA indisponible');
    expect(container.textContent).not.toContain('satisfaction indisponible');
    expect(container.textContent).not.toContain('Filtres appliqués');
    expect(container.textContent).not.toContain('planifiés');
    expect(container.textContent).not.toContain('hors domaine');
    expect(container.textContent).not.toContain('4–70');
    expect(container.textContent).not.toContain('Les statistiques sont calculées');
    expect(container.textContent).toContain('Ticket test');
    expect(topsis?.querySelector('[data-report-metric="Population évaluée"] dd')).toHaveTextContent('12');
    expect(topsis?.querySelector('[data-report-metric="Éligibles TOPSIS"] dd')).toHaveTextContent('11');
    expect(topsis?.querySelector('[data-report-metric="Exclus"] dd')).toHaveTextContent('1');
    expect(topsis?.querySelector('[data-report-metric="Durée estimée indisponible"] dd')).toHaveTextContent('4');
    expect(topsis).toHaveTextContent('Durée estimée indisponible');
    expect(topsis).toHaveTextContent('La durée estimée étant indisponible, aucun rang ni score TOPSIS n’est attribué à ces tickets.');
    expect(topsis).toHaveTextContent('Tickets classés présentés : 11.');
    expect(topsis?.querySelector('table tbody')?.querySelectorAll('tr')).toHaveLength(11);
    expect(topsis?.querySelector('table')?.textContent).not.toContain('Durée inconnue');
    const unrankedTable = topsis?.querySelector('div.report-callout table');
    expect(unrankedTable?.textContent).toContain('Durée inconnue');
    expect(unrankedTable?.textContent).toContain('Durée estimée indisponible');
    expect(unrankedTable?.textContent).not.toContain('Rang');
    expect(unrankedTable?.textContent).not.toContain('Score');
  });
});
