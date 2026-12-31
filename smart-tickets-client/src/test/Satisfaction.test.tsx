import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import Satisfaction from '../pages/analytics/Satisfaction';
import { predictionsApi } from '../api/predictionsApi';
import type { SatisfactionDashboardResponse } from '../types/predictions';
import {
  buildSatisfactionDashboardDataContract,
  buildSatisfactionDistributionData,
  buildPredictedRatingData,
  buildSatisfactionScoreData,
} from '../pages/analytics/satisfactionDashboardContract';

vi.mock('../api/predictionsApi', () => ({
  predictionsApi: { getSatisfactionDashboard: vi.fn() },
}));

vi.mock('../components/analytics/useViewportVisible', () => ({
  useViewportVisible: () => ({ ref: () => undefined, visible: true }),
}));

vi.mock('react-chartjs-2', () => ({
  Bar: ({ data }: { data: { labels: string[]; datasets?: { data?: (number | null)[]; backgroundColor?: string | string[] }[] } }) => (
    <div
      data-testid="bar-chart"
      data-labels={data.labels.join('|')}
      data-values={data.datasets?.[0]?.data?.join(',')}
      data-colors={Array.isArray(data.datasets?.[0]?.backgroundColor) ? data.datasets?.[0]?.backgroundColor.join(',') : data.datasets?.[0]?.backgroundColor}
    >
      {data.labels.join('|')}
    </div>
  ),
  Doughnut: ({ data }: { data: { labels: string[]; datasets?: { data?: number[] }[] } }) => (
    <div data-testid="doughnut-chart" data-labels={data.labels.join('|')} data-values={data.datasets?.[0]?.data?.join(',')} />
  ),
  Line: ({ data }: { data: { labels: string[]; datasets?: { label?: string; data?: unknown[]; borderColor?: string; pointBackgroundColor?: string; borderDash?: number[] }[] } }) => (
    <div
      data-testid="line-chart"
      data-labels={data.labels.join('|')}
      data-series={JSON.stringify(data.datasets?.map((dataset) => ({
        label: dataset.label,
        data: dataset.data,
        borderColor: dataset.borderColor,
        pointBackgroundColor: dataset.pointBackgroundColor,
        borderDash: dataset.borderDash,
      })))}
    >
      {data.labels.join('|')} {data.datasets?.map((dataset) => dataset.label).join('|')}
    </div>
  ),
}));

const dashboard: SatisfactionDashboardResponse = {
  totalEligible: 2,
  successfulPredictions: 2,
  failedPredictions: 0,
  predictionPopulationCount: 2,
  predictionDistribution: [
    { level: 'Très satisfait', count: 0, percentage: 0 },
    { level: 'Satisfait', count: 0, percentage: 0 },
    { level: 'Neutre', count: 1, percentage: 50 },
    { level: 'Insatisfait', count: 1, percentage: 50 },
    { level: 'Très insatisfait', count: 0, percentage: 0 },
  ],
  riskTicketCount: 1,
  isPartialResult: false,
  kpis: {
    ticketsAnalyzed: 2,
    averagePredictedSatisfaction: 3.2,
    lowSatisfactionTickets: 1,
    lowSatisfactionRate: 0.5,
    atRiskTickets: 1,
    meanSatisfactionGap: null,
    trend: 'InsufficientData',
  },
  distribution: [
    { level: 'Très satisfait', count: 0, percentage: 0 },
    { level: 'Satisfait', count: 0, percentage: 0 },
    { level: 'Neutre', count: 1, percentage: 50 },
    { level: 'Insatisfait', count: 1, percentage: 50 },
    { level: 'Très insatisfait', count: 0, percentage: 0 },
  ],
  byCategory: [{ name: 'Infrastructure', analyzedTickets: 2, averagePredictedSatisfaction: 3.2, lowSatisfactionTickets: 1, lowSatisfactionRate: 0.5 }],
  byAgent: [{ name: 'Non assigné', analyzedTickets: 2, averagePredictedSatisfaction: 3.2, lowSatisfactionTickets: 1, lowSatisfactionRate: 0.5 }],
  trendPoints: [],
  scoreDistribution: [
    { label: '[1.0,1.5)', count: 0, percentage: 0 },
    { label: '[1.5,2.0)', count: 0, percentage: 0 },
    { label: '[2.0,2.5)', count: 0, percentage: 0 },
    { label: '[2.5,3.0)', count: 1, percentage: 50 },
    { label: '[3.0,3.5)', count: 0, percentage: 0 },
    { label: '[3.5,4.0)', count: 1, percentage: 50 },
    { label: '[4.0,4.5)', count: 0, percentage: 0 },
    { label: '[4.5,5.0)', count: 0, percentage: 0 },
    { label: '[5.0,5.0]', count: 0, percentage: 0 },
  ],
  scoreDiagnostics: {
    predictionCount: 2,
    rawScoreCount: 2,
    minimumRawScore: 2.9,
    maximumRawScore: 3.5,
    meanRawScore: 3.2,
    minimumDisplayedScore: 2.9,
    maximumDisplayedScore: 3.5,
    meanDisplayedScore: 3.2,
    countBelow2: 0,
    count2ToLessThan3: 1,
    count3ToLessThan4: 1,
    count4ToLessThan5: 0,
    countAt5: 0,
  },
  clientTrends: {
    previousPeriodStart: '2026-05',
    recentPeriodStart: '2026-08',
    periodMonths: 3,
    minimumNotesPerPeriod: 5,
    clients: [
      { clientId: 1, clientName: 'Client Alpha', previousAverage: 4.2, previousNoteCount: 8, recentAverage: 3.8, recentNoteCount: 16, changeInAverage: -0.4 },
      { clientId: 2, clientName: 'Client Beta', previousAverage: 3.5, previousNoteCount: 10, recentAverage: 4.2, recentNoteCount: 9, changeInAverage: 0.7 },
    ],
  },
  satisfactionByPriority: (['Très insatisfait', 'Insatisfait', 'Neutre', 'Satisfait', 'Très satisfait'] as const).flatMap((satisfactionLevel) =>
    ['Low', 'Medium', 'High', 'Critical'].map((priority) => ({
      satisfactionLevel,
      priority,
      count: satisfactionLevel === 'Insatisfait' && priority === 'High'
        ? 1
        : satisfactionLevel === 'Neutre' && priority === 'Medium' ? 1 : 0,
    })),
  ),
  riskTickets: {
    items: [{ ticketId: 1, ticketReference: 'Network outage', date: null, client: 'Client', category: 'Infrastructure', agent: 'Non assigné', priority: 'High', predictedSatisfaction: 2.9, satisfactionLevel: 'Insatisfait', threshold: 3, distanceToThreshold: -0.1, actualSatisfaction: null }],
    totalCount: 1,
    page: 1,
    pageSize: 20,
    totalPages: 1,
  },
  modelPerformance: null,
  actualVsPredicted: [{ period: '2026-01', actual: 3.5, predicted: null, actualCount: 2, predictedCount: 0 }],
  monthlyForecast: { isAvailable: false, unavailableReason: 'Historique insuffisant.', lastObservedMonth: null, points: [] },
  currentMonthRecordedObservation: null,
  recordedNoteCount: 2,
  averageRecordedSatisfaction: 3.5,
  medianRecordedSatisfaction: 3.5,
  recordedScoreDistribution: [{ note: 3, count: 1, percentage: 0.5 }, { note: 4, count: 1, percentage: 0.5 }],
};

describe('Satisfaction', () => {
  beforeEach(() => vi.clearAllMocks());
  afterEach(() => vi.useRealTimers());

  it('regroupe les histogrammes existants en cinq notes, y compris les catégories nulles', () => {
    const data = buildPredictedRatingData([
      { label: '[1.0,1.5)', count: 1, percentage: 10 },
      { label: '[1.5,2.0)', count: 2, percentage: 10 },
      { label: '[2.0,2.5)', count: 3, percentage: 10 },
      { label: '[2.5,3.0)', count: 4, percentage: 10 },
      { label: '[3.0,3.5)', count: 5, percentage: 10 },
      { label: '[3.5,4.0)', count: 6, percentage: 10 },
      { label: '[4.0,4.5)', count: 7, percentage: 10 },
      { label: '[4.5,5.0)', count: 8, percentage: 10 },
      { label: '[5.0,5.0]', count: 9, percentage: 10 },
    ]);

    expect(data.labels).toEqual([
      'Note 5 : Très satisfait',
      'Note 4 : Satisfait',
      'Note 3 : Neutre',
      'Note 2 : Insatisfait',
      'Note 1 : Très insatisfait',
    ]);
    expect(data.values).toEqual([9, 15, 11, 7, 3]);
    expect(data.total).toBe(45);
    expect(buildPredictedRatingData([]).values).toEqual([0, 0, 0, 0, 0]);
  });

  it('renders the historical comparison, prediction charts and risk table without the removed historical summary blocks', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue(dashboard);
    render(<Satisfaction />);

    expect(screen.getByText('Chargement du dashboard de satisfaction…')).toBeInTheDocument();
    expect(await screen.findByText('Prédictions de satisfaction')).toBeInTheDocument();
    const predictionsGroup = document.getElementById('satisfaction-predictions');
    const predictionAnalysisGroup = document.getElementById('satisfaction-prediction-analysis');
    const historyGroup = document.getElementById('satisfaction-history');
    expect(predictionsGroup).toBeInTheDocument();
    expect(predictionAnalysisGroup).toBeInTheDocument();
    expect(historyGroup).toBeInTheDocument();
    for (const chartId of ['satisfaction-level-distribution', 'satisfaction-score-distribution', 'satisfaction-category', 'satisfaction-agent']) {
      expect(predictionsGroup?.contains(document.getElementById(chartId))).toBe(true);
    }
    expect(predictionAnalysisGroup?.contains(document.getElementById('satisfaction-priority'))).toBe(true);
    expect(predictionAnalysisGroup?.contains(document.getElementById('satisfaction-client-trends'))).toBe(true);
    expect(document.getElementById('satisfaction-prediction-coverage')).toBeNull();
    expect(historyGroup?.contains(document.getElementById('satisfaction-monthly-history'))).toBe(true);
    expect(historyGroup?.contains(document.getElementById('satisfaction-client-trends'))).toBe(false);
    expect(predictionsGroup?.contains(document.getElementById('satisfaction-monthly-history'))).toBe(false);
    expect(document.getElementById('satisfaction-risk-tickets')).toHaveTextContent("Tickets prédits à risque d'insatisfaction");
    expect(document.getElementById('satisfaction-model')).toBeNull();
    expect(screen.queryByText('Performance du modèle')).not.toBeInTheDocument();
    const ticketReviewGroup = document.getElementById('satisfaction-ticket-review');
    expect(ticketReviewGroup?.contains(document.getElementById('satisfaction-filters'))).toBe(true);
    expect(ticketReviewGroup?.contains(document.getElementById('satisfaction-risk-tickets'))).toBe(true);
    const satisfactionAnchors = [
      'satisfaction-kpis',
      'satisfaction-predictions',
      'satisfaction-prediction-analysis',
      'satisfaction-history',
      'satisfaction-ticket-review',
    ].map((id) => document.getElementById(id));
    expect(satisfactionAnchors.every(Boolean)).toBe(true);
    for (let index = 1; index < satisfactionAnchors.length; index += 1) {
      expect(satisfactionAnchors[index - 1]!.compareDocumentPosition(satisfactionAnchors[index]!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    }
    expect(screen.queryByText(/Dates affichées selon l’heure de Tunis/)).not.toBeInTheDocument();
    expect(screen.queryByRole('note')).not.toBeInTheDocument();
    for (const title of [
      'Distribution des niveaux de satisfaction prédits',
      'Distribution des scores prédits',
      'Satisfaction prédite par catégorie',
      'Satisfaction prédite par agent',
      'Historique complet et prévision statistique mensuelle',
      'Satisfaction prédite × priorité',
      'Évolution des notes par client',
      "Tickets prédits à risque d'insatisfaction",
    ]) {
      expect(screen.getAllByText(title).length).toBeGreaterThan(0);
    }
    const scoreChartData = await screen.findByTestId('satisfaction-score-chart-data');
    expect(scoreChartData).toHaveAttribute('data-labels', '[1.0,1.5)|[1.5,2.0)|[2.0,2.5)|[2.5,3.0)|[3.0,3.5)|[3.5,4.0)|[4.0,4.5)|[4.5,5.0)|[5.0,5.0]');
    expect(scoreChartData).toHaveAttribute('data-values', '0,0,0,1,0,1,0,0,0');
    expect(scoreChartData).toHaveAttribute('data-total', '2');
    const scoreChart = scoreChartData.querySelector('[data-testid="doughnut-chart"]');
    expect(scoreChart).toHaveAttribute('data-labels', '[1.0,1.5)|[1.5,2.0)|[2.0,2.5)|[2.5,3.0)|[3.0,3.5)|[3.5,4.0)|[4.0,4.5)|[4.5,5.0)|[5.0,5.0]');
    expect(scoreChart).toHaveAttribute('data-values', '0,0,0,1,0,1,0,0,0');
    const ratingChart = await screen.findByTestId('satisfaction-distribution-data');
    expect(ratingChart).toHaveAttribute('data-labels', 'Note 5 : Très satisfait|Note 4 : Satisfait|Note 3 : Neutre|Note 2 : Insatisfait|Note 1 : Très insatisfait');
    expect(ratingChart).toHaveAttribute('data-values', '0,0,1,1,0');
    const agentCard = screen.getByRole('heading', { name: 'Satisfaction prédite par agent' }).closest('section');
    expect(agentCard?.querySelector('.dashboard-chart-plot')).toBeInTheDocument();
    for (const label of [
      'Écart prédiction - historique réel',
      'Tendance prédite vs historique réel',
    ]) {
      expect(screen.getByText(label)).toBeInTheDocument();
    }
    for (const question of [
      'Quel niveau est le plus souvent prédit ?',
      'Quelles catégories ont la meilleure satisfaction ?',
      'Quels agents ont les meilleurs ou les plus faibles scores ?',
      'Quelles moyennes ont le plus évolué ? Une valeur négative indique une baisse, une positive une hausse.',
      'Quelles priorités concentrent les tickets avec les scores prédits les plus faibles ?',
    ]) {
      expect(screen.getByText(question)).toBeInTheDocument();
    }
    expect(screen.getAllByText('N/A').length).toBeGreaterThan(0);
    expect(screen.queryByText('Note réelle (si disponible)')).not.toBeInTheDocument();
    expect(screen.queryByText(/La prédiction est distincte de la note réelle/)).not.toBeInTheDocument();
    expect(screen.queryByText('Notes historiques enregistrées')).not.toBeInTheDocument();
    expect(screen.queryByText('Moyenne historique enregistrée')).not.toBeInTheDocument();
    expect(screen.queryByText('Médiane historique enregistrée')).not.toBeInTheDocument();
    expect(screen.queryByText('Distribution des notes historiques enregistrées')).not.toBeInTheDocument();
    const charts = await screen.findAllByTestId('line-chart');
    expect(charts[0]).toHaveTextContent('janv. 2026');
    expect(charts).toHaveLength(1);
    expect(charts[0]).toHaveAttribute('data-labels', 'janv. 2026');
    expect(charts[0]).not.toHaveTextContent(/Invalid Date|h[12]|MovingAverage3|RecencyWeightedMovingAverage3/);
    const series = JSON.parse(charts[0].getAttribute('data-series') ?? '[]') as { label: string; data: (number | null)[]; borderColor: string; pointBackgroundColor: string; borderDash?: number[] }[];
    expect(series[0].label).toBe('Historique observé — mois complets');
    expect(series[0].data).toEqual([3.5]);
    expect(series[0].borderColor).toBe('#f05a28');
    expect(series[0].pointBackgroundColor).toBe('#f05a28');
    expect(series[1]).toBeUndefined();
    expect(screen.getByText(/Historique complet et prévision statistique mensuelle/)).toBeInTheDocument();
    const clientTrendData = await screen.findByTestId('satisfaction-client-trends-data');
    expect(clientTrendData).toHaveAttribute('data-previous-period', 'mai 2026 – juil. 2026');
    expect(clientTrendData).toHaveAttribute('data-recent-period', 'août 2026 – oct. 2026');
    expect(clientTrendData).toHaveAttribute('data-minimum-notes', '5');
    const clientTrendChart = clientTrendData.querySelector('[data-testid="bar-chart"]');
    expect(clientTrendChart).toHaveAttribute('data-labels', 'Client Beta|Client Alpha');
    expect(clientTrendChart).toHaveAttribute('data-values', '0.7,-0.4');
    expect(clientTrendChart).toHaveAttribute('data-colors', '#f05a28,#7c2d12');
    expect(screen.getAllByText('Satisfait').length).toBeGreaterThan(0);
  });

  it('explains when no client has enough recorded notes for the comparison', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      clientTrends: { ...dashboard.clientTrends, clients: [] },
    });
    render(<Satisfaction />);

    expect(await screen.findByText(
      'Aucun client ne dispose d’au moins 5 notes valides dans chacune des deux périodes de trois mois.',
    )).toHaveAttribute('role', 'status');
    expect(screen.queryByTestId('satisfaction-client-trends-data')).not.toBeInTheDocument();
  });

  it('ouvre le reçu de satisfaction en sélectionnant le ticket du tableau', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue(dashboard);
    render(<Satisfaction />);

    const row = (await screen.findByRole('button', { name: 'Ouvrir les détails du ticket Network outage' })).closest('tr');
    if (!row) throw new Error('Ticket row is missing from the satisfaction table.');
    expect(row).toHaveTextContent('2.9 / 5');
    expect(row).toHaveTextContent('Insatisfait');
    fireEvent.click(row.children[2]!);
    const dialog = screen.getByRole('dialog', { name: "Détails du ticket à risque d'insatisfaction" });
    expect(dialog).toHaveTextContent('Client');
    expect(dialog).toHaveTextContent('Infrastructure');
    expect(dialog).toHaveTextContent('Insatisfait');
    expect(dialog).not.toHaveTextContent('Note réellement enregistrée');
    expect(dialog).toHaveTextContent('Seuil de satisfaction');
    expect(screen.getByRole('progressbar', { name: 'Satisfaction prédite' })).toHaveAttribute('aria-valuenow', '58');
  });

  it('limits the agent satisfaction chart to the selected top N while keeping its card height fixed', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      byAgent: [
        { name: 'Agent A', analyzedTickets: 1, averagePredictedSatisfaction: 4.8, lowSatisfactionTickets: 0, lowSatisfactionRate: 0 },
        { name: 'Agent B', analyzedTickets: 1, averagePredictedSatisfaction: 4.2, lowSatisfactionTickets: 0, lowSatisfactionRate: 0 },
        { name: 'Agent C', analyzedTickets: 1, averagePredictedSatisfaction: 3.9, lowSatisfactionTickets: 1, lowSatisfactionRate: 1 },
        { name: 'Agent D', analyzedTickets: 1, averagePredictedSatisfaction: 3.2, lowSatisfactionTickets: 1, lowSatisfactionRate: 1 },
        { name: 'Agent E', analyzedTickets: 1, averagePredictedSatisfaction: 2.8, lowSatisfactionTickets: 1, lowSatisfactionRate: 1 },
        { name: 'Agent F', analyzedTickets: 1, averagePredictedSatisfaction: 2.1, lowSatisfactionTickets: 1, lowSatisfactionRate: 1 },
      ],
    });
    render(<Satisfaction />);

    const heading = await screen.findByRole('heading', { name: 'Satisfaction prédite par agent' });
    const card = heading.closest('.glass-panel');
    await waitFor(() => expect(card?.querySelector('[data-testid="bar-chart"]')).not.toBeNull());
    const chart = card?.querySelector('[data-testid="bar-chart"]');
    expect(chart).toHaveTextContent('Agent A|Agent B|Agent C|Agent D|Agent E');
    expect(card?.querySelector('.dashboard-chart-plot')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Top N satisfaction par agent'), { target: { value: '6' } });

    expect(chart).toHaveTextContent('Agent A|Agent B|Agent C|Agent D|Agent E|Agent F');
  });

  it('keeps all 430 Satisfaction predictions separate from one risk-table row', async () => {
    const allPredictions: SatisfactionDashboardResponse = {
      ...dashboard,
      totalEligible: 430,
      successfulPredictions: 430,
      predictionPopulationCount: 430,
      riskTicketCount: 1,
      kpis: {
        ...dashboard.kpis,
        ticketsAnalyzed: 430,
        atRiskTickets: 1,
      },
      distribution: [
        { level: 'Très satisfait', count: 0, percentage: 0 },
        { level: 'Satisfait', count: 329, percentage: 329 * 100 / 430 },
        { level: 'Neutre', count: 100, percentage: 100 * 100 / 430 },
        { level: 'Insatisfait', count: 1, percentage: 100 / 430 },
        { level: 'Très insatisfait', count: 0, percentage: 0 },
      ],
      predictionDistribution: [
        { level: 'Très satisfait', count: 0, percentage: 0 },
        { level: 'Satisfait', count: 329, percentage: 329 * 100 / 430 },
        { level: 'Neutre', count: 100, percentage: 100 * 100 / 430 },
        { level: 'Insatisfait', count: 1, percentage: 100 / 430 },
        { level: 'Très insatisfait', count: 0, percentage: 0 },
      ],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        predictionCount: 430,
        rawScoreCount: 430,
        countBelow2: 0,
        count2ToLessThan3: 1,
        count3ToLessThan4: 100,
        count4ToLessThan5: 329,
        countAt5: 0,
      },
      scoreDistribution: [
        { label: '[1.0,1.5)', count: 0, percentage: 0 },
        { label: '[1.5,2.0)', count: 0, percentage: 0 },
        { label: '[2.0,2.5)', count: 1, percentage: 100 / 430 },
        { label: '[2.5,3.0)', count: 0, percentage: 0 },
        { label: '[3.0,3.5)', count: 0, percentage: 0 },
        { label: '[3.5,4.0)', count: 100, percentage: 100 * 100 / 430 },
        { label: '[4.0,4.5)', count: 200, percentage: 200 * 100 / 430 },
        { label: '[4.5,5.0)', count: 129, percentage: 129 * 100 / 430 },
        { label: '[5.0,5.0]', count: 0, percentage: 0 },
      ],
      riskTickets: {
        ...dashboard.riskTickets,
        totalCount: 1,
        items: [dashboard.riskTickets.items[0]],
      },
    };
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue(allPredictions);

    render(<Satisfaction />);

    const population = await screen.findByTestId('satisfaction-population-contract');
    expect(screen.queryByText(/Le tableau ci-dessous ne contient que le sous-ensemble à risque/)).not.toBeInTheDocument();
    expect(population).toHaveAttribute('data-predictions', '430');
    expect(population).toHaveAttribute('data-risk-tickets', '1');
    expect(population).toHaveAttribute('data-distribution-total', '430');
    expect(population).toHaveAttribute('data-distribution-label-count', '5');
    expect(population).toHaveAttribute('data-distribution-values', '0,329,100,1,0');
    const distributionChart = await screen.findByTestId('satisfaction-distribution-data');
    expect(distributionChart).toHaveAttribute('data-source-population', '430');
    expect(distributionChart).toHaveAttribute('data-total', '430');
    expect(distributionChart).toHaveAttribute('data-label-count', '5');
    expect(distributionChart).toHaveAttribute('data-value-count', '5');
    expect((distributionChart.getAttribute('data-values') ?? '').split(',').reduce((total, value) => total + Number(value), 0)).toBe(430);
    const levelBars = distributionChart.querySelectorAll('.mt-1.h-3 > div');
    expect(levelBars[0]).toHaveStyle({ backgroundColor: 'rgb(207, 116, 64)' });
    expect(levelBars[1]).toHaveStyle({ backgroundColor: 'rgb(207, 116, 64)' });
    expect(levelBars[2]).toHaveStyle({ backgroundColor: 'rgb(169, 154, 136)' });
    expect(levelBars[3]).toHaveStyle({ backgroundColor: 'rgb(201, 130, 88)' });
    expect(levelBars[4]).toHaveStyle({ backgroundColor: 'rgb(201, 130, 88)' });
    expect(population).toHaveAttribute('data-score-bin-total', '430');
    expect(population).toHaveAttribute('data-score-label-count', '9');
    expect(population).toHaveAttribute('data-score-bin-values', '0,0,1,0,0,100,200,129,0');
    expect(population).toHaveAttribute('data-prediction-rows', '430');
    expect(population).toHaveAttribute('data-risk-table-rows', '1');
    expect(population).toBeEmptyDOMElement();
    expect(await screen.findByTestId('satisfaction-risk-table')).toHaveAttribute('data-row-count', '1');
    expect(await screen.findByTestId('satisfaction-score-chart-data')).toHaveAttribute('data-total', '430');

    const contract = buildSatisfactionDashboardDataContract(allPredictions);
    expect(contract.isConsistent).toBe(true);
    expect(buildSatisfactionDistributionData(allPredictions.distribution)).toMatchObject({
      labels: ['Très satisfait', 'Satisfait', 'Neutre', 'Insatisfait', 'Très insatisfait'],
      total: 430,
    });
    expect(buildPredictedRatingData(allPredictions.scoreDistribution).values).toEqual([0, 329, 100, 1, 0]);
    expect(buildSatisfactionScoreData(allPredictions.scoreDistribution).total).toBe(430);
  });

  it('keeps the genuine risk tickets visible when optional raw prediction diagnostics are absent', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        rawScoreCount: 0,
        minimumRawScore: null,
        maximumRawScore: null,
        meanRawScore: null,
      },
    });

    render(<Satisfaction />);

    expect(await screen.findByTestId('satisfaction-population-contract')).toBeEmptyDOMElement();
    expect(await screen.findByTestId('satisfaction-distribution-data')).toHaveAttribute('data-label-count', '5');
    expect(await screen.findByTestId('satisfaction-risk-table')).toHaveAttribute('data-row-count', '1');
    expect(screen.getByText('Network outage')).toBeInTheDocument();
    expect(screen.getByText('2.9 / 5')).toBeInTheDocument();
  });

  it('keeps the prediction population and charts when there are no risk tickets', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      riskTicketCount: 0,
      kpis: { ...dashboard.kpis, lowSatisfactionTickets: 0, lowSatisfactionRate: 0, atRiskTickets: 0 },
      predictionDistribution: [
        { level: 'Très satisfait', count: 0, percentage: 0 },
        { level: 'Satisfait', count: 0, percentage: 0 },
        { level: 'Neutre', count: 2, percentage: 100 },
        { level: 'Insatisfait', count: 0, percentage: 0 },
        { level: 'Très insatisfait', count: 0, percentage: 0 },
      ],
      distribution: [
        { level: 'Très satisfait', count: 0, percentage: 0 },
        { level: 'Satisfait', count: 0, percentage: 0 },
        { level: 'Neutre', count: 2, percentage: 100 },
        { level: 'Insatisfait', count: 0, percentage: 0 },
        { level: 'Très insatisfait', count: 0, percentage: 0 },
      ],
      scoreDistribution: [{ label: '[3.0,3.5)', count: 2, percentage: 100 }],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        countBelow2: 0,
        count2ToLessThan3: 0,
        count3ToLessThan4: 2,
        count4ToLessThan5: 0,
        countAt5: 0,
      },
      riskTickets: { ...dashboard.riskTickets, items: [], totalCount: 0, totalPages: 0 },
    });
    render(<Satisfaction />);

    const population = await screen.findByTestId('satisfaction-population-contract');
    expect(population).toBeEmptyDOMElement();
    expect(population).toHaveAttribute('data-predictions', '2');
    expect(population).toHaveAttribute('data-risk-tickets', '0');
    expect(population).toHaveAttribute('data-distribution-total', '2');
    expect(population).toHaveAttribute('data-score-bin-total', '2');
    expect(population).toHaveAttribute('data-risk-table-rows', '0');
    const ratingChart = await screen.findByTestId('satisfaction-distribution-data');
    expect(ratingChart).toHaveAttribute('data-label-count', '5');
    expect(ratingChart).toHaveAttribute('data-values', '0,0,2,0,0');
    expect(buildSatisfactionDashboardDataContract({
      ...dashboard,
      riskTicketCount: 0,
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 2, lowSatisfactionTickets: 0, atRiskTickets: 0 },
      predictionDistribution: [
        { level: 'Très satisfait', count: 0, percentage: 0 },
        { level: 'Satisfait', count: 0, percentage: 0 },
        { level: 'Neutre', count: 2, percentage: 100 },
        { level: 'Insatisfait', count: 0, percentage: 0 },
        { level: 'Très insatisfait', count: 0, percentage: 0 },
      ],
      scoreDistribution: [{ label: '[3.0,3.5)', count: 2, percentage: 100 }],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        countBelow2: 0,
        count2ToLessThan3: 0,
        count3ToLessThan4: 2,
        count4ToLessThan5: 0,
        countAt5: 0,
      },
      riskTickets: { ...dashboard.riskTickets, items: [], totalCount: 0, totalPages: 0 },
    }).isConsistent).toBe(true);
  });

  it('shows the no-valid-predictions empty state for a consistent empty population', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      totalEligible: 2,
      successfulPredictions: 0,
      failedPredictions: 2,
      predictionPopulationCount: 0,
      riskTicketCount: 0,
      predictionDistribution: dashboard.predictionDistribution.map((item) => ({ ...item, count: 0, percentage: 0 })),
      distribution: dashboard.distribution.map((item) => ({ ...item, count: 0, percentage: 0 })),
      scoreDistribution: [],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        predictionCount: 0,
        rawScoreCount: 0,
        countBelow2: 0,
        count2ToLessThan3: 0,
        count3ToLessThan4: 0,
        count4ToLessThan5: 0,
        countAt5: 0,
      },
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 0, lowSatisfactionTickets: 0, atRiskTickets: 0 },
      riskTickets: { ...dashboard.riskTickets, items: [], totalCount: 0, totalPages: 0 },
    });

    render(<Satisfaction />);

    expect(await screen.findByText('Aucune prédiction valide disponible.')).toBeInTheDocument();
    const ratingChart = await screen.findByTestId('satisfaction-distribution-data');
    expect(ratingChart).toHaveAttribute('data-labels', 'Note 5 : Très satisfait|Note 4 : Satisfait|Note 3 : Neutre|Note 2 : Insatisfait|Note 1 : Très insatisfait');
    expect(ratingChart).toHaveAttribute('data-values', '0,0,0,0,0');
    expect(screen.queryByText('Aucun ticket à risque parmi les prédictions actuelles.')).not.toBeInTheDocument();
  });

  it('updates the explanatory text when a priority heatmap cell is selected', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      satisfactionByPriority: [{ satisfactionLevel: 'Satisfait', priority: 'Low', count: 3 }],
    });
    render(<Satisfaction />);
    await screen.findByText('Satisfaction prédite × priorité');
    fireEvent.click(screen.getByRole('button', { name: 'Satisfait, Faible: 3' }));
    expect(screen.getByText('Sélection : Satisfait · Faible — 3 ticket(s).')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Relief' })).not.toBeInTheDocument();
  });

  it('transmits search, filters, sorting and page size and resets to page one', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      dashboardRunId: 'satisfaction-run',
    });
    render(<Satisfaction />);
    await screen.findByText('Prédictions de satisfaction');
    const level = screen.getByLabelText('Niveau');
    const category = screen.getByLabelText('Catégorie');
    const agent = screen.getByLabelText('Agent');
    const priority = screen.getByLabelText('Priorité');
    expect(priority).toHaveClass('h-9', 'bg-[#101010]', 'focus:border-orange-500', 'focus:ring-2');
    expect(screen.getByRole('option', { name: 'Haute' })).toHaveValue('High');
    const sort = screen.getByLabelText('Trier par');
    const direction = screen.getByLabelText('Ordre');
    const pageSize = screen.getByLabelText('Taille de page');
    const search = screen.getByLabelText('Recherche des tickets de satisfaction');
    fireEvent.change(search, { target: { value: '  client  ' } });
    await waitFor(() => expect(search).toHaveValue('  client  '));
    fireEvent.change(level, { target: { value: 'Insatisfait' } });
    await waitFor(() => expect(level).toHaveValue('Insatisfait'));
    fireEvent.change(category, { target: { value: 'Infrastructure' } });
    await waitFor(() => expect(category).toHaveValue('Infrastructure'));
    fireEvent.change(agent, { target: { value: 'Non assigné' } });
    await waitFor(() => expect(agent).toHaveValue('Non assigné'));
    fireEvent.change(priority, { target: { value: 'High' } });
    await waitFor(() => expect(priority).toHaveValue('High'));
    fireEvent.change(sort, { target: { value: 'date' } });
    await waitFor(() => expect(sort).toHaveValue('date'));
    fireEvent.change(direction, { target: { value: 'desc' } });
    await waitFor(() => expect(direction).toHaveValue('desc'));
    fireEvent.change(pageSize, { target: { value: '10' } });
    await waitFor(() => expect(pageSize).toHaveValue('10'));

    await waitFor(() => {
      const calls = vi.mocked(predictionsApi.getSatisfactionDashboard).mock.calls;
      expect(calls.some(([query]) => query?.search === 'client' && query.page === 1)).toBe(true);
    });
    await waitFor(() => {
      expect(vi.mocked(predictionsApi.getSatisfactionDashboard)).toHaveBeenLastCalledWith(
        expect.objectContaining({ dashboardRunId: 'satisfaction-run' }),
        expect.any(AbortSignal),
      );
    });

    fireEvent.click(screen.getByRole('button', { name: 'Réinitialiser les filtres de satisfaction' }));
    await waitFor(() => {
      const calls = vi.mocked(predictionsApi.getSatisfactionDashboard).mock.calls;
      expect(calls[calls.length - 1]?.[0]).toEqual(expect.objectContaining({
        page: 1,
        pageSize: 20,
        search: undefined,
        satisfactionLevel: undefined,
        category: undefined,
        agent: undefined,
        priority: undefined,
        sort: 'predictedSatisfaction',
        sortDirection: 'asc',
      }));
    });
    expect(search).toHaveValue('');
    expect(category).toHaveValue('');
    expect(priority).toHaveValue('');
  });

  it('debounces search before resetting pagination to avoid a stale extra request', async () => {
    const predictionDistribution = dashboard.predictionDistribution.map((item) => ({
      ...item,
      count: item.level === 'Insatisfait' ? 21 : 0,
      percentage: item.level === 'Insatisfait' ? 100 : 0,
    }));
    const pageOne: SatisfactionDashboardResponse = {
      ...dashboard,
      totalEligible: 21,
      successfulPredictions: 21,
      predictionPopulationCount: 21,
      predictionDistribution,
      distribution: predictionDistribution,
      riskTicketCount: 21,
      kpis: {
        ...dashboard.kpis,
        ticketsAnalyzed: 21,
        lowSatisfactionTickets: 21,
        lowSatisfactionRate: 1,
        atRiskTickets: 21,
      },
      scoreDistribution: [{ label: '[2.5,3.0)', count: 21, percentage: 100 }],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        predictionCount: 21,
        rawScoreCount: 21,
        countBelow2: 0,
        count2ToLessThan3: 21,
        count3ToLessThan4: 0,
        count4ToLessThan5: 0,
        countAt5: 0,
      },
      riskTickets: { ...dashboard.riskTickets, totalCount: 21, pageSize: 20, totalPages: 2 },
    };
    const pageTwo: SatisfactionDashboardResponse = {
      ...pageOne,
      riskTickets: {
        ...pageOne.riskTickets,
        items: [{ ...pageOne.riskTickets.items[0]!, ticketId: 2, ticketReference: 'Ticket 2' }],
        page: 2,
      },
    };
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockImplementation(async (query) =>
      query?.page === 2 ? pageTwo : pageOne);
    render(<Satisfaction />);

    await screen.findByLabelText('Taille de page');
    await waitFor(() => expect(screen.getByRole('button', { name: 'Page suivante' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));
    await waitFor(() => expect(screen.getByText(/Page 2 \/ 2/)).toBeInTheDocument());
    const callsBeforeSearch = vi.mocked(predictionsApi.getSatisfactionDashboard).mock.calls.length;
    fireEvent.change(screen.getByLabelText('Recherche des tickets de satisfaction'), { target: { value: 'ticket' } });

    await act(async () => {
      await new Promise((resolve) => window.setTimeout(resolve, 100));
    });
    expect(predictionsApi.getSatisfactionDashboard).toHaveBeenCalledTimes(callsBeforeSearch);

    await waitFor(() => {
      const calls = vi.mocked(predictionsApi.getSatisfactionDashboard).mock.calls;
      expect(calls).toHaveLength(callsBeforeSearch + 1);
      expect(calls[calls.length - 1]?.[0]).toEqual(expect.objectContaining({ search: 'ticket', page: 1 }));
    }, { timeout: 2_000 });
  });

  it('renders explicit API errors and hides the manual refresh control', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockRejectedValue(new Error('API unavailable'));
    render(<Satisfaction />);
    expect(await screen.findByText(/Impossible de joindre le service.*API unavailable/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Actualiser/i })).not.toBeInTheDocument();
  });

  it('reuses the dashboard run when requesting another risk-ticket page', async () => {
    const riskItems = Array.from({ length: 11 }, (_, index) => ({
      ...dashboard.riskTickets.items[0],
      ticketId: index + 1,
      ticketReference: `Ticket ${index + 1}`,
    }));
    const predictionDistribution = dashboard.predictionDistribution.map((item) => ({
      ...item,
      count: item.level === 'Insatisfait' ? 11 : item.level === 'Neutre' ? 9 : 0,
      percentage: item.level === 'Insatisfait' ? 55 : item.level === 'Neutre' ? 45 : 0,
    }));
    const pageOne: SatisfactionDashboardResponse = {
      ...dashboard,
      dashboardRunId: 'snapshot-1',
      totalEligible: 20,
      successfulPredictions: 20,
      predictionPopulationCount: 20,
      predictionDistribution,
      riskTicketCount: 11,
      kpis: {
        ...dashboard.kpis,
        ticketsAnalyzed: 20,
        averagePredictedSatisfaction: 2.95,
        lowSatisfactionTickets: 11,
        lowSatisfactionRate: 0.55,
        atRiskTickets: 11,
      },
      distribution: predictionDistribution,
      scoreDistribution: [
        { label: '[2.5,3.0)', count: 11, percentage: 55 },
        { label: '[3.0,3.5)', count: 9, percentage: 45 },
      ],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        predictionCount: 20,
        rawScoreCount: 20,
        meanRawScore: 2.95,
        meanDisplayedScore: 2.95,
        countBelow2: 0,
        count2ToLessThan3: 11,
        count3ToLessThan4: 9,
        count4ToLessThan5: 0,
        countAt5: 0,
      },
      riskTickets: {
        items: riskItems.slice(0, 10),
        totalCount: 11,
        page: 1,
        pageSize: 10,
        totalPages: 2,
      },
    };
    const pageTwo: SatisfactionDashboardResponse = {
      ...pageOne,
      riskTickets: {
        ...pageOne.riskTickets,
        items: riskItems.slice(10),
        page: 2,
      },
    };
    const initialDashboard: SatisfactionDashboardResponse = {
      ...pageOne,
      dashboardRunId: 'initial-snapshot',
      riskTickets: {
        ...pageOne.riskTickets,
        items: riskItems,
        pageSize: 20,
        totalPages: 1,
      },
    };
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockImplementation(async (query) => {
      if (query?.page === 2) return pageTwo;
      return query?.pageSize === 10 ? pageOne : initialDashboard;
    });
    render(<Satisfaction />);

    const pageSize = await screen.findByLabelText('Taille de page');
    fireEvent.change(pageSize, { target: { value: '10' } });
    expect(await screen.findByText(/Page 1 \/ 2/)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Page suivante' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));

    await waitFor(() => {
      expect(vi.mocked(predictionsApi.getSatisfactionDashboard).mock.calls.map(([query]) => query))
        .toContainEqual(expect.objectContaining({ page: 2, dashboardRunId: 'snapshot-1' }));
    });
  });

  it('synchronizes page state when the API clamps the requested risk-ticket page', async () => {
    const atRiskTickets = Array.from({ length: 10 }, (_, index) => ({
      ...dashboard.riskTickets.items[0],
      ticketId: index + 1,
      ticketReference: `Ticket ${index + 1}`,
      predictedSatisfaction: 1.75,
      satisfactionLevel: 'Très insatisfait' as const,
    }));
    const pageOne: SatisfactionDashboardResponse = {
      ...dashboard,
      dashboardRunId: 'snapshot-1',
      totalEligible: 11,
      successfulPredictions: 11,
      predictionPopulationCount: 11,
      riskTicketCount: 11,
      predictionDistribution: [
        { level: 'Très satisfait', count: 0, percentage: 0 },
        { level: 'Satisfait', count: 0, percentage: 0 },
        { level: 'Neutre', count: 0, percentage: 0 },
        { level: 'Insatisfait', count: 0, percentage: 0 },
        { level: 'Très insatisfait', count: 11, percentage: 100 },
      ],
      distribution: [
        { level: 'Très satisfait', count: 0, percentage: 0 },
        { level: 'Satisfait', count: 0, percentage: 0 },
        { level: 'Neutre', count: 0, percentage: 0 },
        { level: 'Insatisfait', count: 0, percentage: 0 },
        { level: 'Très insatisfait', count: 11, percentage: 100 },
      ],
      scoreDistribution: [{ label: '[1.5,2.0)', count: 11, percentage: 100 }],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        predictionCount: 11,
        rawScoreCount: 11,
        countBelow2: 11,
        count2ToLessThan3: 0,
        count3ToLessThan4: 0,
        count4ToLessThan5: 0,
        countAt5: 0,
      },
      kpis: {
        ...dashboard.kpis,
        ticketsAnalyzed: 11,
        lowSatisfactionTickets: 11,
        atRiskTickets: 11,
      },
      riskTickets: {
        ...dashboard.riskTickets,
        items: atRiskTickets,
        totalCount: 11,
        page: 1,
        pageSize: 10,
        totalPages: 2,
      },
    };
    const clampedPage: SatisfactionDashboardResponse = {
      ...dashboard,
      dashboardRunId: 'snapshot-1',
      riskTickets: {
        ...dashboard.riskTickets,
        totalCount: 1,
        page: 1,
        pageSize: 10,
        totalPages: 1,
      },
    };
    const nowOutOfRange: SatisfactionDashboardResponse = {
      ...clampedPage,
      riskTickets: {
        ...clampedPage.riskTickets,
        items: [],
        page: 2,
      },
    };
    let clampRequested = false;
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockImplementation(async (query) => {
      if (query?.page === 2) {
        clampRequested = true;
        return nowOutOfRange;
      }
      if (clampRequested && query?.dashboardRunId === 'snapshot-1') return clampedPage;
      return pageOne;
    });
    render(<Satisfaction />);

    const pageSize = await screen.findByLabelText('Taille de page');
    fireEvent.change(pageSize, { target: { value: '10' } });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Page suivante' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));

    await waitFor(() => {
      const calls = vi.mocked(predictionsApi.getSatisfactionDashboard).mock.calls;
      expect(calls.some(([query]) => query?.page === 2)).toBe(true);
      expect(calls[calls.length - 1]?.[0]).toEqual(expect.objectContaining({
        page: 1,
        dashboardRunId: 'snapshot-1',
      }));
    });
  });

  it('does not reload the dashboard just to store its run id', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      dashboardRunId: 'snapshot-1',
    });
    render(<Satisfaction />);

    await screen.findByLabelText('Taille de page');
    await waitFor(() => expect(predictionsApi.getSatisfactionDashboard).toHaveBeenCalledTimes(1));
  });

  it('preserves the selected ticket page during periodic refresh without reloading it again', async () => {
    vi.useFakeTimers();
    const predictionDistribution = dashboard.predictionDistribution.map((item) => ({
      ...item,
      count: item.level === 'Insatisfait' ? 21 : 0,
      percentage: item.level === 'Insatisfait' ? 100 : 0,
    }));
    const firstRunPageOne: SatisfactionDashboardResponse = {
      ...dashboard,
      totalEligible: 21,
      successfulPredictions: 21,
      predictionPopulationCount: 21,
      predictionDistribution,
      distribution: predictionDistribution,
      riskTicketCount: 21,
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 21, lowSatisfactionTickets: 21, lowSatisfactionRate: 1, atRiskTickets: 21 },
      scoreDistribution: [{ label: '[2.5,3.0)', count: 21, percentage: 100 }],
      scoreDiagnostics: {
        ...dashboard.scoreDiagnostics,
        predictionCount: 21,
        rawScoreCount: 21,
        countBelow2: 0,
        count2ToLessThan3: 21,
        count3ToLessThan4: 0,
        count4ToLessThan5: 0,
        countAt5: 0,
      },
      dashboardRunId: 'satisfaction-run-1',
      riskTickets: { ...dashboard.riskTickets, totalCount: 21, totalPages: 2 },
    };
    const firstRunPageTwo: SatisfactionDashboardResponse = {
      ...firstRunPageOne,
      riskTickets: {
        ...firstRunPageOne.riskTickets,
        items: [{ ...dashboard.riskTickets.items[0]!, ticketId: 2, ticketReference: 'Page deux' }],
        page: 2,
      },
    };
    const refreshedPageTwo: SatisfactionDashboardResponse = {
      ...firstRunPageTwo,
      dashboardRunId: 'satisfaction-run-2',
      riskTickets: {
        ...firstRunPageTwo.riskTickets,
        items: [{ ...dashboard.riskTickets.items[0]!, ticketId: 3, ticketReference: 'Page deux actualisée' }],
      },
    };
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockImplementation(async (query) => {
      if (query?.dashboardRunId === 'satisfaction-run-1' && query?.page === 2) return firstRunPageTwo;
      if (query?.dashboardRunId === undefined && query?.page === 2) return refreshedPageTwo;
      return firstRunPageOne;
    });

    render(<Satisfaction />);
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByRole('button', { name: 'Page suivante' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByText(/Page 2 \/ 2/)).toBeInTheDocument();

    await act(async () => {
      vi.advanceTimersByTime(15_000);
      await Promise.resolve();
      await Promise.resolve();
    });

    const calls = vi.mocked(predictionsApi.getSatisfactionDashboard).mock.calls;
    expect(calls).toHaveLength(3);
    expect(calls[calls.length - 1]?.[0]).toEqual(expect.objectContaining({
      page: 2,
      dashboardRunId: undefined,
    }));
    expect(screen.getByText(/Page 2 \/ 2/)).toBeInTheDocument();
    expect(screen.getByText('Page deux actualisée')).toBeInTheDocument();
  });

  it('renders forecast values on their target months and removes the partial-month warning message', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      currentMonthRecordedObservation: {
        month: '2026-10',
        isAvailable: true,
        unavailableReason: null,
        average: 3.98,
        count: 2231,
        asOfUtc: '2026-10-23T19:14:23Z',
      },
      monthlyForecast: {
        isAvailable: true,
        unavailableReason: null,
        lastObservedMonth: '2026-01',
        points: [
          { month: '2026-02', value: 3.6, horizon: 1, method: 'MovingAverage3' },
          { month: '2026-03', value: 3.7, horizon: 2, method: 'RecencyWeightedMovingAverage3' },
        ],
      },
    });
    render(<Satisfaction />);

    const charts = await screen.findAllByTestId('line-chart');
    expect(charts).toHaveLength(1);
    expect(screen.getByText(/Historique complet et prévision statistique mensuelle/)).toBeInTheDocument();
    expect(screen.queryByText('Notes historiques enregistrées et moyenne ML des tickets ouverts')).not.toBeInTheDocument();
    expect(screen.queryByText('Moyenne prédite des tickets ouverts')).not.toBeInTheDocument();
    expect(screen.queryByText(/La date de fermeture ne prouve pas/)).not.toBeInTheDocument();
    expect(screen.queryByText(/2231/)).not.toBeInTheDocument();
    expect(charts[0]).toHaveAttribute('data-labels', 'janv. 2026|févr. 2026|mars 2026');
    expect(charts[0]).not.toHaveTextContent(/Invalid Date|h[12]|MovingAverage3|RecencyWeightedMovingAverage3/);
    const series = JSON.parse(charts[0].getAttribute('data-series') ?? '[]') as { label: string; data: (number | null)[]; borderColor: string; pointBackgroundColor: string; borderDash?: number[] }[];
    expect(series[0].data).toEqual([3.5, null, null]);
    expect(series[1].data).toEqual([null, 3.6, 3.7]);
    expect(series[0].borderColor).toBe('#f05a28');
    expect(series[1].borderColor).toBe('#e87925');
    expect(series[0].pointBackgroundColor).toBe('#f05a28');
    expect(series[1].pointBackgroundColor).toBe('#e87925');
    expect(series[1].borderDash).toEqual([6, 5]);
  });

  it('renders valid monthly history even when the unrelated ML population contract is inconsistent', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 3 },
    });
    render(<Satisfaction />);

    expect(await screen.findByRole('alert')).toHaveTextContent('Incohérence du contrat Satisfaction');
    expect(document.getElementById('satisfaction-predictions')).toBeInTheDocument();
    expect(document.getElementById('satisfaction-prediction-analysis')).toHaveTextContent('Cette section sera disponible lorsque les données de prédiction seront cohérentes.');
    expect(document.getElementById('satisfaction-history')).toBeInTheDocument();
    expect(document.getElementById('satisfaction-risk-tickets')).toHaveTextContent('Cette section sera disponible lorsque les données de prédiction seront cohérentes.');
    const chart = await screen.findByTestId('line-chart');
    const series = JSON.parse(chart.getAttribute('data-series') ?? '[]') as { label: string; data: (number | null)[] }[];
    expect(chart).toHaveAttribute('data-labels', 'janv. 2026');
    expect(series[0].data).toEqual([3.5]);
    expect(series[1]).toBeUndefined();
  });

  it('renders valid forecast target months when historical observations are absent', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      actualVsPredicted: [],
      monthlyForecast: {
        isAvailable: true,
        unavailableReason: null,
        lastObservedMonth: '2026-09',
        points: [
          { month: '2026-10', value: 4.1, horizon: 1, method: 'MovingAverage3' },
          { month: '2026-11', value: 4.2, horizon: 2, method: 'RecencyWeightedMovingAverage3' },
        ],
      },
    });
    render(<Satisfaction />);

    const chart = await screen.findByTestId('line-chart');
    expect(chart).toHaveAttribute('data-labels', 'oct. 2026|nov. 2026');
    const series = JSON.parse(chart.getAttribute('data-series') ?? '[]') as { label: string; data: (number | null)[] }[];
    expect(series[0].data).toEqual([null, null]);
    expect(series[1].data).toEqual([4.1, 4.2]);
  });

  it('preserves historical gaps and suppresses forecasts whose origin does not match the latest observed month', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      actualVsPredicted: [
        { period: '2026-01', actual: 3.5, predicted: null, actualCount: 2, predictedCount: 0 },
        { period: '2026-03', actual: 4, predicted: null, actualCount: 3, predictedCount: 0 },
      ],
      monthlyForecast: {
        isAvailable: true,
        unavailableReason: null,
        lastObservedMonth: '2026-02',
        points: [
          { month: '2026-03', value: 3.8, horizon: 1, method: 'MovingAverage3' },
          { month: '2026-04', value: 3.9, horizon: 2, method: 'RecencyWeightedMovingAverage3' },
        ],
      },
    });
    render(<Satisfaction />);

    const chart = (await screen.findAllByTestId('line-chart'))[0];
    expect(chart).toHaveAttribute('data-labels', 'janv. 2026|févr. 2026|mars 2026');
    const series = JSON.parse(chart.getAttribute('data-series') ?? '[]') as { label: string; data: (number | null)[] }[];
    expect(series).toHaveLength(1);
    expect(series[0].data).toEqual([3.5, null, 4]);
    expect(await screen.findByText('Prévision indisponible : mois cible ou métadonnées invalides.')).toBeInTheDocument();
  });

  it('rejects malformed historical rows without dropping valid observations', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      actualVsPredicted: [
        { period: '2026-01', actual: 3.5, predicted: null, actualCount: 2, predictedCount: 0 },
        { period: 'janv. 2026', actual: 4, predicted: null, actualCount: 2, predictedCount: 0 },
        { period: '2026-02', actual: 6, predicted: null, actualCount: 2, predictedCount: 0 },
        { period: '2026-03', actual: Number.NaN, predicted: null, actualCount: 2, predictedCount: 0 },
      ],
    });
    render(<Satisfaction />);

    const chart = await screen.findByTestId('line-chart');
    expect(chart).toHaveAttribute('data-labels', 'janv. 2026');
    const series = JSON.parse(chart.getAttribute('data-series') ?? '[]') as { label: string; data: (number | null)[] }[];
    expect(series[0].data).toEqual([3.5]);
    expect(chart).not.toHaveTextContent(/Invalid Date|NaN|janv\. 2026\|/);
  });

  it('shows API errors separately instead of presenting them as missing chart data', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockRejectedValue(new Error('API unavailable'));
    render(<Satisfaction />);

    expect(await screen.findByText(/Impossible de joindre le service.*API unavailable/)).toBeInTheDocument();
    expect(screen.queryByText(/Aucune observation historique valide à afficher/)).not.toBeInTheDocument();
    expect(screen.queryByTestId('line-chart')).not.toBeInTheDocument();
  });

  it('keeps an explicit empty state visible when there are no valid historical months or forecast points', async () => {
    vi.mocked(predictionsApi.getSatisfactionDashboard).mockResolvedValue({
      ...dashboard,
      actualVsPredicted: [],
      monthlyForecast: {
        isAvailable: false,
        unavailableReason: 'Historique insuffisant.',
        lastObservedMonth: null,
        points: [],
      },
    });
    render(<Satisfaction />);

    expect(await screen.findByText('Aucune observation historique valide à afficher. Historique insuffisant.')).toBeInTheDocument();
    expect(screen.queryByTestId('line-chart')).not.toBeInTheDocument();
  });
});
