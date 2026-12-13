import { describe, expect, it } from 'vitest';
import { buildMethodologyContent, buildPredictedSatisfactionMetricItems, buildReportChartNarratives, chartNarrative, composeNarrativeParagraphs, formatClosureRateSummary, formatPredictedSatisfactionRate, formatReportPeriod, humanizeChartLabel, humanizeHeatmapLabel, matchFindingNarrativeBlock } from '../pages/analytics/narrativePresentation';
import { ReportFinding, ReportNarrativeBlock, ReportNarrativeChart, ReportResponse } from '../types/report';

const finding = {
  id: 'finding.resolution',
  sourceFactId: 'fact.resolution',
  statement: 'statement',
  status: 'AVAILABLE',
  dataNature: 'DERIVED',
  evidenceIds: ['evidence.resolution'],
  title: 'Resolution',
  semanticCategory: 'MATERIAL_ANALYTICAL_FINDING',
  findingType: 'RESOLUTION_TAIL',
  populationCount: 100,
  numerator: 100,
  rate: 1.5,
  comparison: '',
  interpretation: '',
  limitation: '',
  metricToMonitor: '',
} as ReportFinding;

const findingBlock = (id: string, sourceFactIds: string[], evidenceReferences: string[]) => ({
  blockId: id,
  sectionId: 'findings-recommendations',
  role: 'Finding',
  semanticState: 'MATERIAL_TAIL',
  templateFamily: 'Finding',
  templateId: 'FINDING_DETAIL',
  variables: {},
  evidenceReferences,
  sourceFactIds,
  dataNature: 'DERIVED',
  claimType: 'DerivedClaim',
  status: 'AVAILABLE',
  priority: 'MEDIUM',
  order: 1,
  renderedText: id,
} as ReportNarrativeBlock);

describe('report narrative presentation', () => {
  const chartFixture = (
    chartId: string,
    dataPoints: ReportNarrativeChart['dataPoints'],
    keyFindings: string[] = [],
    status: string = 'AVAILABLE',
  ) => ({
    chartId,
    title: chartId,
    purpose: 'Définition générique à ne pas afficher.',
    metric: chartId,
    unit: 'tickets',
    dataNature: chartId.startsWith('sla-') || chartId === 'satisfaction-current-distribution' ? 'PREDICTED' : 'OBSERVED',
    status,
    dataPoints,
    keyFindings,
  } as ReportNarrativeChart);

  it('reports fallback, unique match, and ambiguity without selecting arbitrarily', () => {
    expect(matchFindingNarrativeBlock([], finding).status).toBe('FALLBACK');
    expect(matchFindingNarrativeBlock([findingBlock('unique', ['fact.resolution'], [])], finding)).toMatchObject({
      status: 'MATCHED',
      block: { blockId: 'unique' },
    });
    expect(matchFindingNarrativeBlock([
      findingBlock('first', [], ['evidence.resolution']),
      findingBlock('second', [], ['evidence.resolution']),
    ], finding)).toEqual({ status: 'AMBIGUOUS', block: null });
  });

  it('keeps validated blocks as separate ordered paragraphs', () => {
    const blocks = [
      { order: 2, renderedText: 'Deuxième.' },
      { order: 1, renderedText: 'Premier.' },
    ] as ReportNarrativeBlock[];

    expect(composeNarrativeParagraphs(blocks)).toEqual(['Premier.', 'Deuxième.']);
  });

  it('exposes a complete chart reading contract', () => {
    const chart = {
      chartId: 'activity-trends',
      purpose: 'Comparer les volumes par période.',
      metric: 'tickets',
      unit: 'tickets',
      dataNature: 'OBSERVED',
      keyFindings: ['Le volume augmente.'],
    } as ReportNarrativeChart;

    expect(chartNarrative(chart)).toMatchObject({
      definition: 'Comparer les volumes par période.',
      unit: 'tickets',
      nature: 'observée',
      observation: 'Le volume augmente.',
    });
  });

  it('does not infer a temporal trend for a distribution', () => {
    const chart = {
      chartId: 'sla-risk-distribution',
      title: 'Répartition du risque SLA',
      purpose: 'Distribuer les niveaux de risque.',
      metric: 'RiskDistribution',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      status: 'AVAILABLE',
      dataPoints: [{ label: 'Critical', value: 123 }, { label: 'High', value: 4 }],
      keyFindings: [],
    } as ReportNarrativeChart;

    expect(chartNarrative(chart).observation).toContain('niveau Critique est dominant');
    expect(chartNarrative(chart).observation).not.toContain('Count=');
    expect(chartNarrative(chart).observation).not.toMatch(/progression|recul/i);
  });

  it('reads a heatmap as a dominant cell instead of first and last points', () => {
    const chart = {
      chartId: 'sla-risk-priority-heatmap',
      title: 'Matrice risque priorité',
      purpose: 'Croiser le risque et la priorité.',
      metric: 'Count',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      status: 'AVAILABLE',
      dataPoints: [{ label: 'Critical:High', value: 123 }, { label: 'High:Medium', value: 4 }],
      keyFindings: [],
    } as ReportNarrativeChart;

    expect(chartNarrative(chart).observation).toContain('cellule dominante associe le niveau de risque Critique à la priorité Élevée');
    expect(chartNarrative(chart).observation).not.toMatch(/progression|recul/i);
  });

  it('humanizes technical chart labels and heatmap pairs', () => {
    expect(humanizeChartLabel('TresInsatisfait')).toBe('Très insatisfait');
    expect(humanizeHeatmapLabel('Low:Medium')).toBe('le niveau de risque Faible à la priorité Modérée');
    expect(humanizeHeatmapLabel('Faible:Medium')).not.toContain(':');
  });

  it('provides French methodology content with consequences', () => {
    const report = {
      metadata: {
        from: '2026-01-01T00:00:00Z',
        to: '2026-02-01T00:00:00Z',
        referenceTime: '2026-01-31T23:59:00Z',
        timeZone: 'UTC',
      },
      scopes: {
        analyticsScope: 'FILTERED_CREATION_POPULATION',
        predictiveScope: 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS',
        satisfactionPredictiveScope: 'CURRENT_PREDICTED_SATISFACTION_POPULATION',
        predictiveAsOf: '2026-02-01T04:30:00Z',
      },
      satisfaction: {
        real: {
          population: 2500,
          noteCount: 2044,
        },
      },
    } as never;
    const content = buildMethodologyContent(report);
    expect(content.scope).toContain('Période de création historique : 01 janvier 2026 au 31 janvier 2026.');
    expect(content.scope).toContain('01 janvier 2026 au 31 janvier 2026');
    expect(content.scope).toContain('tableaux mensuels de durée de résolution et de SLA');
    expect(content.scope).toContain('chaque taux SLA utilise son dénominateur admissible');
    expect(content.scope).toContain('les tickets ouverts admissibles à la prédiction de satisfaction');
    expect(content.scope).toContain('31 janvier 2026 à 23:59 (fuseau UTC)');
    expect(content.scope).toContain('calculées au 01 février 2026 à 04:30');
    expect(content.scope).not.toContain('18.Œ');
    expect(content.nature).toContain('créations');
    expect(content.nature).toContain('notes');
    expect(content.nature).toContain('authenticité comme avis client n’est pas vérifiée');
    expect(content.nature).toContain('SLA historiques');
    expect(content.nature).not.toContain('OBSERVED');
    expect(content.nature).not.toContain('DERIVED');
    expect(content.nature).not.toContain('PREDICTED');
    expect(content.mechanisms).toContain('TOPSIS');
    expect(content.mechanisms).toContain('tickets à examiner');
    expect(content.mechanisms).not.toContain('dossiers');
    expect(content.limitations).toHaveLength(7);
    const limitationsText = content.limitations.join(' ').replace(/\s+/g, ' ');
    expect(limitationsText).toContain('ne permettent pas d’établir une tendance historique');
    expect(limitationsText).toContain(
      'La population éligible au relevé de satisfaction comprend 2 500 tickets clôturés : 2 044 ont une note valide de 1 à 5 et 456 n’en ont pas.',
    );
    expect(limitationsText).toContain('période la plus récente peut être incomplète');
    expect(limitationsText).toContain('pas leur calibration ni leur exactitude');
  });

  it('formats the exclusive report end as the last included day and exposes the closure cohort denominator', () => {
    expect(formatReportPeriod('2026-01-01T00:00:00Z', '2026-02-01T00:00:00Z', 'UTC'))
      .toBe('01 janvier 2026 au 31 janvier 2026');
    expect(formatClosureRateSummary({
      kpis: {
        items: [{ key: 'ClosureRate', value: 95, numerator: 19, populationCount: 20 }],
      },
    } as never)).toBe('19 / 20 (95 %)');
  });

  it('labels open report periods without inventing a date boundary', () => {
    expect(formatReportPeriod('2026-01-15T00:00:00Z', null, 'UTC'))
      .toBe('À partir du 15 janvier 2026, sans borne supérieure');
    expect(formatReportPeriod(null, '2026-02-01T00:00:00Z', 'UTC'))
      .toBe('Jusqu’au 31 janvier 2026');
    expect(formatReportPeriod(null, null, 'UTC'))
      .toBe('Tout l’historique disponible');
  });

  it('uses the open period label directly in methodology without adding a false lower bound', () => {
    const report = {
      metadata: {
        from: null,
        to: '2026-02-01T00:00:00Z',
        referenceTime: '2026-02-02T00:00:00Z',
        timeZone: 'UTC',
      },
      scopes: {
        analyticsScope: 'FILTERED_CREATION_POPULATION',
        predictiveScope: 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS',
        satisfactionPredictiveScope: 'CURRENT_PREDICTED_SATISFACTION_POPULATION',
        predictiveAsOf: null,
      },
      satisfaction: { real: { population: 0, noteCount: 0 } },
    } as never;

    const scope = buildMethodologyContent(report).scope;
    expect(scope).toContain('Période de création historique : Jusqu’au 31 janvier 2026.');
    expect(scope).not.toContain('s’étend du Jusqu’au');
  });

  it('converts the predicted satisfaction score to a percentage and omits the model card', () => {
    const satisfaction: ReportResponse['predictiveSatisfaction'] = {
      populationTotal: 102,
      populationEligible: 102,
      predictionsSucceeded: 102,
      predictionsFailed: 0,
      coverage: 100,
      averagePredictedScore: 4.02,
      distribution: {},
      unfavorableCount: 0,
      unfavorableRate: 0,
      predictiveAsOf: null,
      modelVersion: '2',
    };

    expect(formatPredictedSatisfactionRate(4.02)).toBe('80.4 %');
    expect(formatPredictedSatisfactionRate(null)).toBe('—');
    expect(formatPredictedSatisfactionRate(5.01)).toBe('—');
    expect(buildPredictedSatisfactionMetricItems(satisfaction).some(([label]) => label === 'Taux')).toBe(false);
    expect(buildPredictedSatisfactionMetricItems(satisfaction)).not.toContainEqual(['Modèle', '2']);
    expect(buildPredictedSatisfactionMetricItems(satisfaction)).not.toContainEqual(['Échecs', '0']);
  });

  it('uses semantic populations and neutral rate wording for agent charts', () => {
    const chart = {
      chartId: 'sla-risk-by-agent',
      title: 'Risque SLA par agent',
      purpose: 'Comparer les tickets à risque par agent.',
      metric: 'RiskCount',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      status: 'AVAILABLE',
      population: 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS',
      dataPoints: [{ label: 'Manel Dahmani', value: 363 }],
      keyFindings: [],
    } as ReportNarrativeChart;

    expect(chartNarrative(chart).population).toContain('éligibles au signal SLA courant');
    expect(chartNarrative(chart).observation).toContain('taux sont descriptifs');
    expect(chartNarrative(chart).observation).not.toContain('plus grand volume');
    expect(chartNarrative(chart).observation).toContain('ne mesurent ni la performance individuelle');
    expect(chartNarrative(chart).observation).not.toContain('catégorie');
  });

  it('does not describe an incomplete current activity period as a complete trend', () => {
    const chart = {
      chartId: 'activity-trends',
      title: 'Activité mensuelle',
      purpose: 'Comparer les créations et clôtures.',
      metric: 'TicketCount',
      unit: 'tickets',
      dataNature: 'OBSERVED',
      status: 'AVAILABLE',
      dataPoints: [{ label: '2026-08:created', value: 10 }, { label: '2026-09:created', value: 2 }],
      keyFindings: ['Le dernier point correspond à une période courante partiellement observée et ne doit pas être comparé directement aux mois complets précédents.'],
    } as ReportNarrativeChart;

    expect(chartNarrative(chart).observation).toContain('période courante partiellement observée');
    expect(chartNarrative(chart).observation).not.toContain('recul entre le premier et le dernier point');
  });

  it('keeps denominator evidence visible alongside partial-period caveats', () => {
    const partialPeriod = 'Le dernier point correspond à une période courante partiellement observée et ne doit pas être comparé directement aux mois complets précédents.';
    const chart = {
      chartId: 'resolution-trends',
      title: 'Tendance de résolution observée',
      purpose: 'Comparer les durées moyennes et médianes valides par mois de clôture.',
      metric: 'ResolutionMinutes',
      unit: 'minutes',
      dataNature: 'DERIVED',
      status: 'AVAILABLE',
      dataPoints: [{ label: '2026-08:average', value: 100 }, { label: '2026-09:average', value: 120 }],
      keyFindings: [
        partialPeriod,
        'Pour 2026-09, les durées reposent sur 8 tickets clôturés avec une durée positive valide.',
      ],
    } as ReportNarrativeChart;

    const observation = chartNarrative(chart).observation;
    expect(chartNarrative(chart).nature).toBe('dérivée');
    expect(observation).toContain('8 tickets clôturés');
    expect(observation).toContain('période courante partiellement observée');
    expect(observation.split('période courante partiellement observée').length - 1).toBe(1);
    expect(observation).not.toContain('recul entre le premier et le dernier point');
  });

  it('keeps event series independent and chronological when their points are reordered', () => {
    const chart = {
      chartId: 'activity-trends',
      title: 'Créations et clôtures',
      purpose: 'Comparer les flux indépendants.',
      metric: 'TicketCount',
      unit: 'tickets',
      dataNature: 'OBSERVED',
      status: 'AVAILABLE',
      dataPoints: [
        { label: '2026-02:closed', value: 12 },
        { label: '2026-01:created', value: 10 },
        { label: '2026-02:created', value: 20 },
        { label: '2026-01:closed', value: 8 },
      ],
      keyFindings: [],
    } as ReportNarrativeChart;

    const observation = chartNarrative(chart).observation;
    expect(observation).toContain('Créés de 10 à 20 tickets');
    expect(observation).toContain('Clôturés de 8 à 12 tickets');
    expect(observation).toContain('ne mesure ni un stock ni une croissance de backlog');
    expect(observation).not.toContain('10 à 12');
    expect(chartNarrative({ ...chart, dataPoints: [...chart.dataPoints].reverse() }).observation).toBe(observation);
  });

  it('compares monthly average and median as separate chronological series', () => {
    const chart = {
      chartId: 'resolution-trends',
      title: 'Résolution',
      purpose: 'Durées mensuelles.',
      metric: 'ResolutionMinutes',
      unit: 'minutes',
      dataNature: 'DERIVED',
      status: 'AVAILABLE',
      dataPoints: [
        { label: '2026-02:median', value: 120 },
        { label: '2026-01:average', value: 100 },
        { label: '2026-02:average', value: 200 },
        { label: '2026-01:median', value: 150 },
      ],
      keyFindings: ['P90 global : 240 minutes sur 8 durées valides.'],
    } as ReportNarrativeChart;

    const observation = chartNarrative(chart).observation;
    expect(observation).toContain('Moyenne de 100 à 200 minutes');
    expect(observation).toContain('Médiane de 150 à 120 minutes');
    expect(observation).toContain('P90 global');
    expect(observation).not.toContain('100 à 120');
    expect(chartNarrative({ ...chart, dataPoints: [...chart.dataPoints].reverse() }).observation).toBe(observation);
  });

  it('keeps historical SLA rate changes descriptive when monthly populations vary', () => {
    const chart = {
      chartId: 'historical-sla-trends',
      title: 'Conformité historique',
      purpose: 'Taux mensuels sur cohortes variables.',
      metric: 'ComplianceRate',
      unit: '%',
      dataNature: 'DERIVED',
      status: 'AVAILABLE',
      dataPoints: [{ label: '2026-02', value: 50 }, { label: '2026-01', value: 90 }],
      keyFindings: ['2026-01 : N éligible=10, conformes=9, dépassements=1.'],
    } as ReportNarrativeChart;

    const observation = chartNarrative(chart).observation;
    expect(observation).toContain('ne démontrent pas à eux seuls une amélioration opérationnelle');
    expect(observation).toContain('N éligible=10');
    expect(observation).not.toContain('progression');
    expect(observation).not.toContain('recul entre');
  });

  it('does not interpret category risk rates or agent rates as raw-count rankings', () => {
    const category = {
      chartId: 'sla-risk-by-category',
      title: 'Risque par catégorie',
      purpose: 'Taux conditionnels.',
      metric: 'RiskRate',
      unit: '%',
      dataNature: 'PREDICTED',
      status: 'AVAILABLE',
      dataPoints: [{ label: 'Volume élevé', value: 20 }, { label: 'Taux élevé', value: 50 }],
      keyFindings: ['Volume élevé : 20/100 prédictions (20 %).', 'Taux élevé : 5/10 prédictions (50 %).'],
    } as ReportNarrativeChart;
    const agent = {
      ...category,
      chartId: 'sla-risk-by-agent',
      title: 'Risque par agent',
      keyFindings: ['Agent A : 20/100 prédictions (20 %).', 'Agent B : 3/4 prédictions (75 %); N faible.'],
    } as ReportNarrativeChart;

    expect(chartNarrative(category).observation).toContain('taux comparent les prédictions réussies');
    expect(chartNarrative(category).observation).not.toContain('plus grand volume');
    expect(chartNarrative(agent).observation).toContain('ne mesurent ni la performance individuelle');
    expect(chartNarrative(agent).observation).not.toContain('plus grand volume');
    expect(chartNarrative(agent).observation).toContain('N faible');
  });

  it('retains the empty-state prediction funnel without treating zero as a distribution', () => {
    const chart = {
      chartId: 'sla-risk-distribution',
      title: 'Risque SLA prédit',
      purpose: 'Distribution de prédictions réussies.',
      metric: 'RiskDistribution',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      status: 'INSUFFICIENT_DATA',
      dataPoints: [],
      keyFindings: [
        'Dénominateur : N=0 prédictions réussies.',
        'Entonnoir SLA : éligibles=0, succès=0, échecs=0, couverture=indisponible.',
        'Exclusions SLA : population totale=8, tickets éligibles=0, exclus avant prédiction=8.',
        'Exclusions SLA : motifs retenus par la classification du service (distincts des échecs de prédiction) : seuil SLA absent=4, seuil SLA nul=2, seuil SLA négatif=2.',
        'Prédiction en date de : 2026-02-01T00:00:00.000Z.',
      ],
    } as ReportNarrativeChart;

    expect(chartNarrative(chart).observation).toContain('éligibles=0, succès=0, échecs=0, couverture=indisponible');
    expect(chartNarrative(chart).observation).toContain('population totale=8, tickets éligibles=0, exclus avant prédiction=8');
    expect(chartNarrative(chart).observation).toContain('seuil SLA absent=4, seuil SLA nul=2, seuil SLA négatif=2');
    expect(chartNarrative(chart).nature).toBe('prédite');
    expect(chartNarrative(chart).observation).not.toContain('échecs=8');
    expect(chartNarrative(chart).observation).not.toContain('dominant');
  });

  it('describes probability buckets without claiming calibration or predictive accuracy', () => {
    const chart = {
      chartId: 'sla-risk-probability-buckets',
      title: 'Buckets de probabilité SLA',
      purpose: 'Distribution descriptive des scores de probabilité SLA prédits.',
      metric: 'ProbabilityBucket',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      population: 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS',
      period: '2026-02-01T00:00:00.000Z',
      status: 'AVAILABLE',
      dataPoints: [{ label: '10-20%', value: 3 }],
      keyFindings: [
        'Dénominateur : N=3 prédictions réussies.',
        'Couverture=60 % (3 succès sur 5 éligibles).',
        'Prédiction en date de : 2026-02-01T00:00:00.000Z.',
        'Aucun résultat observé apparié ne permet une affirmation de calibration ou d’exactitude.',
      ],
    } as ReportNarrativeChart;

    const narrative = chartNarrative(chart);
    expect(narrative.definition).toContain('Distribution descriptive');
    expect(narrative.observation).toContain('N=3 prédictions réussies');
    expect(narrative.observation).toContain('Couverture=60 %');
    expect(narrative.observation).toContain('Aucun résultat observé apparié');
    expect(narrative.observation).not.toContain('calibré');
    expect(narrative.observation).not.toContain('accuracy');
    expect(narrative.limitation).toContain('signal prédictif courant');
  });

  it('states that workload activity and cohort closures are separate series', () => {
    const chart = {
      chartId: 'workload-by-agent',
      title: 'Tickets actifs et clôturés par agent',
      purpose: 'Séries séparées.',
      metric: 'ActiveAndClosedTickets',
      unit: 'tickets',
      dataNature: 'OBSERVED',
      status: 'AVAILABLE',
      dataPoints: [
        { label: 'Unassigned:active', value: 3 },
        { label: 'Unassigned:closed-cohort', value: 8 },
      ],
      keyFindings: ['Actifs=3; clôturés dans la cohorte=8; aucun total combiné.'],
    } as ReportNarrativeChart;

    const observation = chartNarrative(chart).observation;
    expect(observation).toContain('tickets actifs et de tickets clôturés sont séparées');
    expect(observation).toContain('aucun total combiné');
    expect(observation).not.toContain('plus grand volume');
  });

  it('adds a proportionate SLA review without treating predicted risk as a confirmed breach', () => {
    const chart = {
      chartId: 'sla-risk-distribution',
      title: 'Risque SLA prédit',
      purpose: 'Distribution des prédictions réussies.',
      metric: 'RiskDistribution',
      unit: 'tickets',
      dataNature: 'PREDICTED',
      status: 'AVAILABLE',
      dataPoints: [
        { label: 'High', value: 12 },
        { label: 'Critical', value: 8 },
        { label: 'Low', value: 80 },
      ],
      keyFindings: ['Entonnoir SLA : éligibles=100, succès=100, échecs=0, couverture=100 %.'],
    } as ReportNarrativeChart;

    const narrative = chartNarrative(chart);
    expect(narrative.insight).toContain('20 prédictions');
    expect(narrative.vigilance).toContain('dépassement SLA confirmé');
    expect(narrative.action).toContain('Examiner les tickets');
  });

  it('adds recorded-satisfaction population, missing notes and low-sample limits', () => {
    const chart = {
      chartId: 'satisfaction-real-distribution',
      title: 'Notes historiques enregistrées',
      purpose: 'Notes enregistrées uniquement.',
      metric: 'RecordedHistoricalRating',
      unit: 'tickets',
      dataNature: 'OBSERVED',
      status: 'AVAILABLE',
      dataPoints: [
        { label: '1', value: 5 },
        { label: '2', value: 5 },
        { label: '4', value: 20 },
      ],
      keyFindings: [
        'Notes enregistrées valides dans Ticket.Note : N=30; tickets clôturés éligibles dans le périmètre analytique : N=100; sans note=70; couverture=30 %.',
      ],
    } as ReportNarrativeChart;

    const narrative = chartNarrative(chart);
    expect(narrative.insight).toContain('30 notes enregistrées');
    expect(narrative.insight).toContain('100 tickets');
    expect(narrative.vigilance).toContain('défavorables');
    expect(narrative.action).toContain('confirmer les enregistrements');
    expect(narrative.limitation).toContain('leur représentativité n’est pas établie');
  });

  it('builds a result-led integrated narrative for all twelve report charts', () => {
    const charts = [
      chartFixture('activity-trends', [
        { label: '2026-01:created', value: 10 },
        { label: '2026-01:closed', value: 8 },
        { label: '2026-02:created', value: 12 },
        { label: '2026-02:closed', value: 9 },
      ]),
      chartFixture('category-distribution', [
        { label: 'Support', value: 6 },
        { label: 'Access', value: 4 },
      ]),
      chartFixture('resolution-trends', [
        { label: '2026-01:average', value: 120 },
        { label: '2026-01:median', value: 80 },
      ], [
        'Pour 2026-01, les séries moyenne et médiane reposent sur 10 tickets clôturés avec une durée positive valide.',
        'P90 global de la population de résolution de la période : 180,0 minutes sur 10 durées valides.',
      ]),
      chartFixture('historical-sla-trends', [
        { label: '2026-01', value: 80 },
        { label: '2026-02', value: 60 },
      ], [
        'Pour 2026-01, N éligible=10, conformes=8, dépassements=2; conformité=80 %.',
        'Pour 2026-02, N éligible=5, conformes=3, dépassements=2; conformité=60 %.',
      ]),
      chartFixture('sla-risk-distribution', [
        { label: 'Low', value: 8 },
        { label: 'High', value: 2 },
      ], [
        'Entonnoir SLA : éligibles=12, succès=10, échecs=2, couverture=83,3 %.',
        'Exclusions SLA : population totale=14, tickets éligibles=12, exclus avant prédiction=2.',
        'Exclusions SLA : motifs retenus par la classification du service (distincts des échecs de prédiction) : seuil SLA absent=2.',
      ]),
      chartFixture('sla-risk-probability-buckets', [
        { label: '0-10%', value: 7 },
        { label: '10-20%', value: 3 },
      ], ['Entonnoir SLA : éligibles=12, succès=10, échecs=2, couverture=83,3 %.']),
      chartFixture('sla-risk-priority-heatmap', [
        { label: 'High:Urgent', value: 50 },
        { label: 'Low:Urgent', value: 50 },
      ], ['Priorité Urgent : N=10 prédictions réussies; comptes/taux par niveau de risque : High=5 (50 %), Low=5 (50 %).']),
      chartFixture('satisfaction-real-distribution', [
        { label: '4', value: 6 },
        { label: '5', value: 4 },
      ], ['Notes enregistrées valides dans Ticket.Note : N=10; tickets clôturés éligibles dans le périmètre analytique : N=12; sans note=2; couverture=83,3 %.']),
      chartFixture('satisfaction-current-distribution', [
        { label: 'Neutre', value: 6 },
        { label: 'Satisfait', value: 4 },
      ], ['Entonnoir Satisfaction : éligibles=12, succès=10, échecs=2, couverture=83,3 %.']),
      chartFixture('sla-risk-by-category', [
        { label: 'Support', value: 50 },
      ], ['Catégorie Support : 5/10 prédictions réussies (50 %); SLA éligibles=12, succès=10, échecs=2, couverture=83,3 %. N faible (<30); interprétation descriptive uniquement.']),
      chartFixture('sla-risk-by-agent', [
        { label: 'Agent A', value: 50 },
      ], ['Agent Agent A : 5/10 prédictions réussies (50 %); SLA éligibles=12, succès=10, échecs=2, couverture=83,3 %. N faible (<30); interprétation descriptive uniquement.']),
      chartFixture('workload-by-agent', [
        { label: 'Agent A:active', value: 3 },
        { label: 'Agent A:closed-cohort', value: 8 },
      ]),
    ];
    const report = {
      metadata: {
        from: '2026-01-01',
        to: '2026-02-01',
        referenceTime: '2026-02-01',
        timeZone: 'UTC',
      },
      scopes: { predictiveAsOf: '2026-02-01T00:00:00Z' },
      performance: { resolutionTrends: [] },
      sla: { historicalTrends: [] },
      satisfaction: {
        real: {
          population: 12,
          noteCount: 10,
          coverage: 83.3,
          distribution: [{ note: 4, count: 6, share: 60 }, { note: 5, count: 4, share: 40 }],
        },
      },
      predictiveSla: {
        populationEligible: 12,
        predictionsSucceeded: 10,
        predictionsFailed: 2,
        coverage: 83.3,
        priorityHeatmap: [],
        byAgent: [],
        byCategory: [],
      },
      predictiveSatisfaction: {
        populationEligible: 12,
        predictionsSucceeded: 10,
        predictionsFailed: 2,
        coverage: 83.3,
        predictiveAsOf: null,
      },
      workload: { agents: [] },
      narrativeContext: { charts },
    } as unknown as ReportResponse;
    const paragraphs = charts.map((chart) => chartNarrative(chart, report).paragraph);
    const narratives = buildReportChartNarratives(report);

    expect(paragraphs).toHaveLength(12);
    expect(paragraphs.every((paragraph) => paragraph.trim().length > 0)).toBe(true);
    expect([...narratives.keys()]).toEqual(charts.map((chart) => chart.chartId));
    expect([...narratives.values()]).toEqual(paragraphs);
    expect(narratives.get('sla-risk-distribution')).toContain('population totale=14');
    expect(narratives.get('sla-risk-distribution')).toContain('seuil SLA absent=2');
    expect(narratives.get('satisfaction-real-distribution')).toContain(
      'leur authenticité comme avis client n’est pas vérifiée',
    );
    expect(narratives.get('sla-risk-probability-buckets')).not.toContain('Exclusions SLA');
    expect(() => buildReportChartNarratives({
      ...report,
      narrativeContext: { ...report.narrativeContext, charts: [charts[0], charts[0]] },
    })).toThrow('plusieurs graphiques avec l’identifiant');
    expect(paragraphs.join(' ')).not.toMatch(/Définition générique|Lecture \/ insight|Action recommandée|Point de vigilance|Limite\s*:/);
  });

  it('keeps event series distinct, reports the monthly difference, and does not infer backlog', () => {
    const narrative = chartNarrative(chartFixture('activity-trends', [
      { label: '2026-01:created', value: 10 },
      { label: '2026-01:closed', value: 8 },
      { label: '2026-02:created', value: 12 },
      { label: '2026-02:closed', value: 9 },
    ])).paragraph;

    expect(narrative).toContain('Les créations progressent');
    expect(narrative).toContain('les clôtures progressent');
    expect(narrative).toContain('diffèrent');
    expect(narrative).toContain('ne mesure ni un stock ni une croissance de backlog');
    expect(narrative).not.toMatch(/stock augmente|backlog augmente|arrière-plan.*croît/i);
  });

  it('compares category concentration without asserting cause and distinguishes resolution measures', () => {
    const category = chartNarrative(chartFixture('category-distribution', [
      { label: 'Support', value: 6 },
      { label: 'Access', value: 4 },
    ])).paragraph;
    const resolution = chartNarrative(chartFixture('resolution-trends', [
      { label: '2026-01:average', value: 120 },
      { label: '2026-01:median', value: 80 },
    ], [
      'Pour 2026-01, les séries moyenne et médiane reposent sur 10 tickets clôturés avec une durée positive valide.',
      'P90 global de la population de résolution de la période : 180,0 minutes sur 10 durées valides.',
    ])).paragraph;

    expect(category).toContain('Support regroupe 6 tickets');
    expect(category).toContain('Access');
    expect(category).toContain('n’établit ni cause');
    expect(category).toContain('ne justifie pas une action corrective');
    expect(resolution).toContain('moyenne est supérieure à la médiane');
    expect(resolution).toContain('Moyennes mensuelles : 120 minutes en 2026-01');
    expect(resolution).toContain('médianes mensuelles : 80 minutes en 2026-01');
    expect(resolution).toContain('N=10');
    expect(resolution).not.toContain('P90 global');
    expect(resolution).not.toMatch(/agent.*responsable|a causé/i);
  });

  it('explains conflicting complete-period resolution indicators without choosing one as the trend', () => {
    const narrative = chartNarrative(chartFixture('resolution-trends', [
      { label: '2026-01:average', value: 120 },
      { label: '2026-01:median', value: 70 },
      { label: '2026-02:average', value: 100 },
      { label: '2026-02:median', value: 80 },
    ], [
      'Pour 2026-01, les séries moyenne et médiane reposent sur 10 tickets clôturés avec une durée positive valide.',
      'Pour 2026-02, les séries moyenne et médiane reposent sur 8 tickets clôturés avec une durée positive valide.',
    ])).paragraph;

    expect(narrative).toContain('évoluent en sens opposés');
    expect(narrative).toContain('la moyenne diminue');
    expect(narrative).toContain('la médiane augmente');
    expect(narrative).toContain('aucune tendance univoque');
    expect(narrative).toContain('N=10');
    expect(narrative).toContain('N=8');
  });

  it('uses eligible monthly SLA denominators and excludes a partial period from trend comparison', () => {
    const narrative = chartNarrative(chartFixture('historical-sla-trends', [
      { label: '2026-01', value: 80 },
      { label: '2026-02', value: 60 },
      { label: '2026-03', value: 20 },
    ], [
      'Pour 2026-01, N éligible=10, conformes=8, dépassements=2; conformité=80 %.',
      'Pour 2026-02, N éligible=5, conformes=3, dépassements=2; conformité=60 %.',
      'Pour 2026-03, N éligible=4, conformes=1, dépassements=3; conformité=20 %.',
      'Le dernier point correspond à une période courante partiellement observée et ne doit pas être comparé directement aux mois complets précédents.',
    ])).paragraph;

    expect(narrative).toContain('2026-01 (80 %)');
    expect(narrative).toContain('2026-02');
    expect(narrative).toContain('60 %');
    expect(narrative).toContain('5 éligibles');
    expect(narrative).toContain('5 éligibles');
    expect(narrative).not.toContain('2026-03 (20 %)');
    expect(narrative).toContain('ne suffit pas à démontrer une amélioration');
  });

  it('calls out a conflicting SLA rate and raw breach-count movement with changing denominators', () => {
    const narrative = chartNarrative(chartFixture('historical-sla-trends', [
      { label: '2026-01', value: 70 },
      { label: '2026-02', value: 80 },
    ], [
      'Pour 2026-01, N éligible=10, conformes=7, dépassements=3; conformité=70 %.',
      'Pour 2026-02, N éligible=20, conformes=16, dépassements=4; conformité=80 %.',
    ])).paragraph;

    expect(narrative).toContain('le taux observé augmente');
    expect(narrative).toContain('Les indicateurs divergent');
    expect(narrative).toContain('3 à 4');
    expect(narrative).toContain('10 à 20');
    expect(narrative).toContain('le compte brut dépend du volume');
    expect(narrative).toContain('ne suffit pas à démontrer une amélioration');
  });

  it('infers partial months from the report snapshot when chart findings omit them', () => {
    const snapshot = {
      metadata: {
        from: '2025-12-31T23:00:00Z',
        to: '2026-03-31T23:00:00Z',
        referenceTime: '2026-03-15T11:00:00Z',
        timeZone: 'Africa/Tunis',
      },
      performance: {
        periods: [],
        resolutionTrends: [
          { period: '2026-01', ticketCount: 10, averageResolutionMinutes: 100, medianResolutionMinutes: 80, dataNature: 'DERIVED', status: 'AVAILABLE' },
          { period: '2026-02', ticketCount: 10, averageResolutionMinutes: 200, medianResolutionMinutes: 150, dataNature: 'DERIVED', status: 'AVAILABLE' },
          { period: '2026-03', ticketCount: 4, averageResolutionMinutes: 300, medianResolutionMinutes: 250, dataNature: 'DERIVED', status: 'AVAILABLE' },
        ],
      },
      sla: {
        historicalTrends: [
          { period: '2026-01', eligibleCount: 10, compliantCount: 9, breachedCount: 1, complianceRate: 90 },
          { period: '2026-02', eligibleCount: 10, compliantCount: 7, breachedCount: 3, complianceRate: 70 },
          { period: '2026-03', eligibleCount: 4, compliantCount: 1, breachedCount: 3, complianceRate: 25 },
        ],
      },
    } as never;
    const narrative = chartNarrative(chartFixture('historical-sla-trends', [
      { label: '2026-01', value: 90 },
      { label: '2026-02', value: 70 },
      { label: '2026-03', value: 25 },
    ]), snapshot).paragraph;

    expect(narrative).toContain('2026-01 (90 %)');
    expect(narrative).toContain('2026-02 (70 %)');
    expect(narrative).not.toContain('2026-03 (25 %)');
    expect(narrative).toContain('2026-03 est partiellement observée');

    const resolution = chartNarrative(chartFixture('resolution-trends', [
      { label: '2026-01:average', value: 100 },
      { label: '2026-01:median', value: 80 },
      { label: '2026-02:average', value: 200 },
      { label: '2026-02:median', value: 150 },
      { label: '2026-03:average', value: 300 },
      { label: '2026-03:median', value: 250 },
    ]), snapshot).paragraph;

    expect(resolution).toContain('Sur le dernier mois complet comparable (2026-02)');
    expect(resolution).toContain('2026-02 : N=10');
    expect(resolution).not.toContain('2026-03 : N=4');
    expect(resolution).not.toContain('300 minutes en 2026-03');
  });

  it('separates predicted risk from historical breaches and does not invent an issue when risk is absent', () => {
    const atRisk = chartNarrative(chartFixture('sla-risk-distribution', [
      { label: 'Low', value: 80 },
      { label: 'High', value: 15 },
      { label: 'Critical', value: 5 },
    ], ['Entonnoir SLA : éligibles=100, succès=100, échecs=0, couverture=100 %.'])).paragraph;
    const noRisk = chartNarrative(chartFixture('sla-risk-distribution', [
      { label: 'Low', value: 10 },
    ], ['Entonnoir SLA : éligibles=10, succès=10, échecs=0, couverture=100 %.'])).paragraph;

    expect(atRisk).toContain('80 prédictions réussies sur 100');
    expect(atRisk).toContain('pas une escalade automatique');
    expect(atRisk).toContain('ni la conclusion d’un dépassement historique');
    expect(noRisk).toContain('Aucun niveau Élevé ou Critique');
    expect(noRisk).not.toMatch(/vérification proportionnée|examiner les tickets/i);
  });

  it('limits probability buckets to descriptive score concentration, not calibration or outcomes', () => {
    const narrative = chartNarrative(chartFixture('sla-risk-probability-buckets', [
      { label: '0-10%', value: 7 },
      { label: '10-20%', value: 3 },
    ], [
      'Entonnoir SLA : éligibles=12, succès=10, échecs=2, couverture=83,3 %.',
      'Aucun résultat observé apparié ne permet une affirmation de calibration ou d’exactitude.',
    ])).paragraph;

    expect(narrative).toContain('7 des 10 scores réussis');
    expect(narrative).toContain('83,3 %');
    expect(narrative).toContain('ne démontre ni calibration, ni exactitude, ni fréquence réelle de dépassement SLA');
  });

  it('uses satisfaction coverage over eligible closed tickets and keeps predictions distinct from feedback', () => {
    const recorded = chartNarrative(chartFixture('satisfaction-real-distribution', [
      { label: '4', value: 6 },
      { label: '5', value: 4 },
    ], ['Notes enregistrées valides dans Ticket.Note : N=10; tickets clôturés éligibles dans le périmètre analytique : N=12; sans note=2; couverture=83,3 %.'])).paragraph;
    const predicted = chartNarrative(chartFixture('satisfaction-current-distribution', [
      { label: 'Neutre', value: 6 },
      { label: 'Satisfait', value: 4 },
    ], ['Entonnoir Satisfaction : éligibles=12, succès=10, échecs=2, couverture=83,3 %.'])).paragraph;

    expect(recorded).toContain('12 tickets clôturés éligibles');
    expect(recorded).toContain('10 ont une note et 2 n’en ont pas');
    expect(recorded).toContain('couverture 83,3 %');
    expect(recorded).toContain('leur authenticité comme avis client n’est pas vérifiée');
    expect(recorded).not.toContain('satisfaction de tous les tickets');
    expect(predicted).toContain('scores de satisfaction prédits');
    expect(predicted).toContain('jamais des notes ou avis réellement enregistrés');
    expect(predicted).toContain('2 échecs');
  });

  it('rejects inconsistent recorded-satisfaction counts and coverage instead of overstating the distribution', () => {
    const chart = chartFixture('satisfaction-real-distribution', [
      { label: '2', value: 1 },
      { label: '4', value: 1 },
    ]);
    const snapshot = {
      satisfaction: {
        real: {
          population: 5,
          noteCount: 2,
          coverage: 40,
          distribution: [{ note: 2, count: 1 }, { note: 4, count: 1 }],
        },
      },
    };
    const consistent = chartNarrative(chart, snapshot as never).paragraph;
    const inconsistent = chartNarrative(chart, {
      ...snapshot,
      satisfaction: {
        real: {
          population: 5,
          noteCount: 2,
          coverage: 90,
          distribution: [{ note: 2, count: 1 }, { note: 4, count: 1 }],
        },
      },
    } as never).paragraph;

    expect(consistent).toContain('2 ont une note et 3 n’en ont pas');
    expect(consistent).toContain('couverture 40 %');
    expect(inconsistent).toContain('ne se réconcilient pas');
    expect(inconsistent).not.toContain('est la plus fréquente');
  });

  it('rejects prediction funnels whose eligible, success, failure and coverage values do not reconcile', () => {
    const chart = chartFixture('sla-risk-distribution', [
      { label: 'Low', value: 3 },
    ]);
    const narrative = chartNarrative(chart, {
      predictiveSla: {
        populationEligible: 4,
        predictionsSucceeded: 3,
        predictionsFailed: 2,
        coverage: 75,
      },
    } as never).paragraph;

    expect(narrative).toContain('ne se réconcilient pas');
    expect(narrative).toContain('3 prédictions réussies et 2 échecs sur 4 tickets éligibles');
    expect(narrative).not.toContain('niveau de risque le plus fréquent');
  });

  it('handles zero denominators without manufacturing rates or individual performance claims', () => {
    const realSatisfaction = chartNarrative(chartFixture('satisfaction-real-distribution', [], [
      'Notes enregistrées valides dans Ticket.Note : N=0; tickets clôturés éligibles dans le périmètre analytique : N=0; sans note=0; couverture=indisponible.',
    ], 'INSUFFICIENT_DATA')).paragraph;
    const priority = chartNarrative(chartFixture('sla-risk-priority-heatmap', [], [
      'Aucune prédiction SLA réussie n’est disponible pour construire cette matrice.',
    ], 'INSUFFICIENT_DATA')).paragraph;
    const byAgent = chartNarrative(chartFixture('sla-risk-by-agent', [], [
      'Agent Non attribué : taux indisponible (N réussi=0; risques=0); SLA éligibles=4, succès=0, échecs=4, couverture=0 %.',
    ], 'INSUFFICIENT_DATA')).paragraph;

    expect(realSatisfaction).toContain('0 éligible');
    expect(realSatisfaction).toContain('couverture indisponible');
    expect(priority).toContain('Aucun dénominateur positif');
    expect(byAgent).toContain('le dénominateur nul n’est pas assimilé à un taux de risque nul');
    expect(byAgent).not.toMatch(/performance individuelle|responsabilité.*agent/i);
  });

  it('keeps agent risk and workload descriptions neutral and separated', () => {
    const agent = chartNarrative(chartFixture('sla-risk-by-agent', [
      { label: 'Agent A', value: 50 },
    ], ['Agent Agent A : 5/10 prédictions réussies (50 %); SLA éligibles=12, succès=10, échecs=2, couverture=83,3 %. N faible (<30); interprétation descriptive uniquement.'])).paragraph;
    const workload = chartNarrative(chartFixture('workload-by-agent', [
      { label: 'Agent A:active', value: 3 },
      { label: 'Agent A:closed-cohort', value: 8 },
    ])).paragraph;

    expect(agent).toContain('5 tickets à risque sur 10 prédictions réussies');
    expect(agent).toContain('faible effectif');
    expect(agent).toContain('ne permet pas de déduire la performance, la responsabilité');
    expect(workload).toContain('périmètre courant à la date de référence');
    expect(workload).toContain('cohorte créée pendant la période historique');
    expect(workload).toContain('ne s’ajoutent pas aux actifs');
    expect(workload).not.toMatch(/productivité.*déduite|capacité.*déduite/i);
  });

  it('uses the established small-sample rule when risk-group findings are absent', () => {
    const snapshot = {
      metadata: {
        from: '2026-01-01T00:00:00Z',
        to: '2026-02-01T00:00:00Z',
        referenceTime: '2026-02-01T00:00:00Z',
        timeZone: 'UTC',
      },
      predictiveSla: {
        populationEligible: 4,
        predictionsSucceeded: 2,
        predictionsFailed: 2,
        coverage: 50,
        byCategory: [{
          categoryId: 1, categoryLabel: 'Support', agentId: null, agentLabel: '',
          populationCount: 4, predictedCount: 2, low: 0, moderate: 0, high: 1, critical: 0,
          riskCount: 1, riskRate: 50, averageProbability: null, dataNature: 'PREDICTED', status: 'AVAILABLE',
        }],
        byAgent: [{
          categoryId: null, categoryLabel: null, agentId: 1, agentLabel: 'Agent A',
          populationCount: 4, predictedCount: 2, low: 0, moderate: 0, high: 1, critical: 0,
          riskCount: 1, riskRate: 50, averageProbability: null, dataNature: 'PREDICTED', status: 'AVAILABLE',
        }],
      },
    } as never;
    const category = chartNarrative(chartFixture('sla-risk-by-category', [
      { label: 'Support', value: 50 },
    ]), snapshot).paragraph;
    const agent = chartNarrative(chartFixture('sla-risk-by-agent', [
      { label: 'Agent A', value: 50 },
    ]), snapshot).paragraph;

    expect(category).toContain('1 ticket à risque sur 2 prédictions réussies');
    expect(category).toContain('faible effectif');
    expect(agent).toContain('1 ticket à risque sur 2 prédictions réussies');
    expect(agent).toContain('faible effectif');
    expect(agent).toContain('ne permet pas de déduire la performance');
  });

  it('uses denominators and coverage from the same authoritative report snapshot when findings are absent', () => {
    const snapshot = {
      metadata: {
        from: '2026-01-01T00:00:00Z',
        to: '2026-02-01T00:00:00Z',
        referenceTime: '2026-02-01T00:00:00Z',
        timeZone: 'UTC',
      },
      performance: {
        periods: [],
        resolutionTrends: [{
          period: '2026-01',
          ticketCount: 7,
          averageResolutionMinutes: 120,
          medianResolutionMinutes: 80,
          dataNature: 'DERIVED',
          status: 'AVAILABLE',
        }],
      },
      resolution: { validDurationCount: 7, p90Minutes: 180 },
      sla: {
        historicalTrends: [{
          period: '2026-01',
          eligibleCount: 10,
          compliantCount: 8,
          breachedCount: 2,
          complianceRate: 80,
        }],
      },
      satisfaction: {
        real: { population: 12, noteCount: 10, average: 4, median: 4, coverage: 83.3, distribution: [{ note: 4, count: 10, share: 100 }] },
        predicted: { population: 0, predictedCount: 0, notPredictedCount: 0, average: null, coverage: null },
      },
      predictiveSla: {
        populationEligible: 12,
        predictionsSucceeded: 10,
        predictionsFailed: 2,
        coverage: 83.3,
        priorityHeatmap: [
          { riskLevel: 'High', priority: 'Urgent', count: 5, percentage: 50, dataNature: 'PREDICTED', status: 'AVAILABLE' },
          { riskLevel: 'Low', priority: 'Urgent', count: 5, percentage: 50, dataNature: 'PREDICTED', status: 'AVAILABLE' },
        ],
        byCategory: [{
          categoryId: 1, categoryLabel: 'Support', agentId: null, agentLabel: '',
          populationCount: 12, predictedCount: 10, low: 0, moderate: 0, high: 5, critical: 0,
          riskCount: 5, riskRate: 50, averageProbability: null, dataNature: 'PREDICTED', status: 'AVAILABLE',
        }],
        byAgent: [{
          categoryId: null, categoryLabel: null, agentId: 1, agentLabel: 'Agent A',
          populationCount: 12, predictedCount: 10, low: 0, moderate: 0, high: 5, critical: 0,
          riskCount: 5, riskRate: 50, averageProbability: null, dataNature: 'PREDICTED', status: 'AVAILABLE',
        }],
      },
      predictiveSatisfaction: {
        populationTotal: 6, populationEligible: 6, predictionsSucceeded: 4, predictionsFailed: 2,
        coverage: 66.7, averagePredictedScore: 3, distribution: {}, unfavorableCount: 0,
        unfavorableRate: null, predictiveAsOf: null,
      },
      workload: {
        agents: [{ agentId: 1, label: 'Agent A', activeTickets: 3, closedTickets: 8, loadShare: null }],
      },
    } as unknown as ReportResponse;

    expect(chartNarrative(chartFixture('resolution-trends', [
      { label: '2026-01:average', value: 120 },
      { label: '2026-01:median', value: 80 },
    ]), snapshot).paragraph).toContain('N=7');
    expect(chartNarrative(chartFixture('historical-sla-trends', [
      { label: '2026-01', value: 80 },
    ]), snapshot).paragraph).toContain('10 éligibles');
    expect(chartNarrative(chartFixture('sla-risk-distribution', [
      { label: 'Low', value: 8 },
      { label: 'High', value: 2 },
    ]), snapshot).paragraph).toContain('83,3 %');
    expect(chartNarrative(chartFixture('sla-risk-priority-heatmap', [
      { label: 'High:Urgent', value: 50 },
      { label: 'Low:Urgent', value: 50 },
    ]), snapshot).paragraph).toContain('5 sur 10 prédictions réussies');
    expect(chartNarrative(chartFixture('sla-risk-priority-heatmap', [
      { label: 'High:Urgent', value: 50 },
      { label: 'Low:Urgent', value: 50 },
    ]), snapshot).paragraph).toContain('effectif prédictif faible');
    expect(chartNarrative(chartFixture('satisfaction-real-distribution', [
      { label: '4', value: 10 },
    ]), snapshot).paragraph).toContain('12 tickets clôturés éligibles');
    expect(chartNarrative(chartFixture('satisfaction-current-distribution', [
      { label: 'Neutre', value: 4 },
    ]), snapshot).paragraph).toContain('2 échecs');
    expect(chartNarrative(chartFixture('sla-risk-by-category', [
      { label: 'Support', value: 50 },
    ]), snapshot).paragraph).toContain('sur 10 prédictions réussies');
    expect(chartNarrative(chartFixture('sla-risk-by-agent', [
      { label: 'Agent A', value: 50 },
    ]), snapshot).paragraph).toContain('l’agent Agent A');
    expect(chartNarrative(chartFixture('workload-by-agent', []), snapshot).paragraph)
      .toContain('Ces deux populations restent distinctes');
  });
});
