import { fireEvent, render, screen, waitFor, act, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import PredictionSLA from '../pages/predictif/PredictionSLA';
import { predictionsApi } from '../api/predictionsApi';
import type { SlaPredictionDashboardResponse } from '../types/slaPrediction';
import {
  buildSlaDashboardDataContract,
  buildSlaDistributionData,
  buildSlaProbabilityData,
} from '../pages/predictif/slaDashboardContract';

vi.mock('../api/predictionsApi', () => ({
  predictionsApi: {
    getSlaDashboard: vi.fn(),
  },
}));

vi.mock('react-chartjs-2', () => ({
  Bar: ({ data, options, updateMode }: { updateMode?: string; options?: { indexAxis?: string }; data?: { labels?: string[]; datasets?: { data?: number[] }[] } }) => (
    <div
      data-testid="chart"
      data-update-mode={updateMode}
      data-index-axis={options?.indexAxis}
      data-labels={data?.labels?.join('|')}
      data-values={data?.datasets?.[0]?.data?.join(',')}
    />
  ),
  Doughnut: ({ updateMode }: { updateMode?: string }) => <div data-testid="chart" data-update-mode={updateMode} />,
  Line: ({ data, updateMode }: { updateMode?: string; data: { labels: string[]; datasets?: { label?: string; data?: unknown[]; showLine?: boolean; borderColor?: string; pointBackgroundColor?: string; borderDash?: number[] }[] } }) => (
    <div
      data-testid="chart"
      data-update-mode={updateMode}
      data-labels={data.labels.join('|')}
      data-series={JSON.stringify(data.datasets?.map((dataset) => ({
        label: dataset.label,
        data: dataset.data,
        borderColor: dataset.borderColor,
        pointBackgroundColor: dataset.pointBackgroundColor,
        borderDash: dataset.borderDash,
      })))}
    >
      {data.datasets?.map((dataset) => `${dataset.label}:${dataset.showLine ?? true}`).join('|')}
    </div>
  ),
}));

const dashboard: SlaPredictionDashboardResponse = {
  totalEligible: 4,
  successfulPredictions: 4,
  failedPredictions: 0,
  openPopulationCount: 4,
  futureSupportedPredictionCount: 4,
  predictionFailureCount: 0,
  isPopulationConsistent: true,
  alreadyOverdueTickets: 0,
  outOfDomainTickets: 0,
  overdueTickets: { items: [], totalCount: 0, page: 1, pageSize: 20, totalPages: 0 },
  kpis: {
    ticketsAnalyzed: 4,
    highOrCriticalRiskTickets: 2,
    highOrCriticalRiskPercentage: 50,
    criticalRiskTickets: 1,
    averageRiskProbability: 0.475,
    historicalSlaCompliancePercentage: 80,
    trend: 'Up',
  },
  riskDistribution: [
    { riskLevel: 'Low', count: 1, percentage: 25 },
    { riskLevel: 'Moderate', count: 1, percentage: 25 },
    { riskLevel: 'High', count: 1, percentage: 25 },
    { riskLevel: 'Critical', count: 1, percentage: 25 },
  ],
  riskByCategory: [{ name: 'Infrastructure', analyzedTickets: 2, highOrCriticalTickets: 2, riskRate: 100, isSmallSample: false }],
  riskByAgent: [
    { name: 'Zoe Zed', analyzedTickets: 1, highOrCriticalTickets: 1, riskRate: 100, isSmallSample: true },
    { name: 'Non assigné', analyzedTickets: 1, highOrCriticalTickets: 0, riskRate: 0, isSmallSample: true },
    { name: 'Ada Lovelace', analyzedTickets: 2, highOrCriticalTickets: 1, riskRate: 50, isSmallSample: true },
  ],
  riskTrend: { currentMonth: '2026-09', points: [
    { month: '2026-08', dataType: 'HistoricalActual', riskPercentage: 20, validTickets: 10, breachedTickets: 2, compliantTickets: 8, eligibleTickets: 10, analyzedTickets: null, predictedRiskTickets: null, predictionFailures: null },
    { month: '2026-09', dataType: 'CurrentPredicted', riskPercentage: 50, validTickets: null, breachedTickets: null, compliantTickets: null, eligibleTickets: null, analyzedTickets: 4, predictedRiskTickets: 2, predictionFailures: null },
  ], currentRisk: 50, recentHistoricalAverage: 20, deltaPoints: 30, trend: 'Up' },
  monthlyForecast: {
    isAvailable: true,
    unavailableReason: null,
    lastObservedMonth: '2026-08',
    points: [
      { month: '2026-09', value: 20, horizon: 1, method: 'Naive' },
      { month: '2026-10', value: 18, horizon: 2, method: 'RecencyWeightedMovingAverage3' },
    ],
  },
  probabilityDistribution: [
    { lowerBoundPercentage: 0, upperBoundPercentage: 10, count: 3, percentage: 75 },
    { lowerBoundPercentage: 10, upperBoundPercentage: 20, count: 1, percentage: 25 },
  ],
  riskByPriority: [],
  riskTickets: { items: [{ ticketId: 1, ticketTitle: 'Network outage', createdAt: '2026-09-12T10:00:00Z', client: 'Client', category: 'Infrastructure', priority: 'Critical', agent: 'Non assigné', operationalStatus: 'FUTURE_BREACH_RISK', actualDurationMinutes: null, slaBreachObserved: null, slaDurationMinutes: 120, slaDeadline: '2026-09-12T12:00:00Z', overdueMinutes: null, riskLevel: 'Critical', riskProbability: 0.9, slaBreachPredicted: true }], totalCount: 1, page: 1, pageSize: 20, totalPages: 1 },
  modelPerformance: { f1Score: 0.81, precision: 0.77, recall: 0.74, rocAuc: 0.93, decisionThreshold: null, trueNegative: null, falsePositive: null, falseNegative: null, truePositive: null },
};

function mockAnimationFrames() {
  const callbacks = new Map<number, FrameRequestCallback>();
  let nextId = 0;
  let now = 0;
  vi.spyOn(performance, 'now').mockImplementation(() => now);
  const requestFrame = vi.spyOn(window, 'requestAnimationFrame').mockImplementation((callback) => {
    const id = ++nextId;
    callbacks.set(id, callback);
    return id;
  });
  vi.spyOn(window, 'cancelAnimationFrame').mockImplementation((id) => {
    callbacks.delete(id);
  });

  return {
    requestFrame,
    advance(milliseconds: number) {
      act(() => {
        for (let elapsed = 16; elapsed < milliseconds; elapsed += 16) {
          now += 16;
          const currentCallbacks = [...callbacks.values()];
          callbacks.clear();
          currentCallbacks.forEach((callback) => callback(now));
        }
        const remaining = milliseconds - ((Math.floor((milliseconds - 1) / 16)) * 16);
        now += remaining > 0 ? remaining : 0;
        const currentCallbacks = [...callbacks.values()];
        callbacks.clear();
        currentCallbacks.forEach((callback) => callback(now));
      });
    },
  };
}

function averageRiskProbabilityText() {
  const label = screen.getByText('Probabilité moyenne');
  return label.parentElement?.parentElement?.querySelector('p')?.textContent;
}

describe('PredictionSLA', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(predictionsApi.getSlaDashboard).mockReset();
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('keeps pagination on its run without showing a manual refresh button', async () => {
    const firstRunPageOne: SlaPredictionDashboardResponse = {
      ...dashboard,
      dashboardRunId: 'run-1',
      riskTickets: { ...dashboard.riskTickets, pageSize: 1, totalCount: 2, totalPages: 2 },
    };
    const firstRunPageTwo: SlaPredictionDashboardResponse = {
      ...firstRunPageOne,
      riskTickets: {
        ...firstRunPageOne.riskTickets,
        items: [{ ...firstRunPageOne.riskTickets.items[0]!, ticketId: 2, ticketTitle: 'Second ticket' }],
        page: 2,
      },
    };
    const secondRunPageTwo = { ...firstRunPageTwo, dashboardRunId: 'run-2' };
    vi.mocked(predictionsApi.getSlaDashboard).mockImplementation(async (query) => {
      if (query?.dashboardRunId === 'run-1' && query?.page === 2) return firstRunPageTwo;
      if (query?.dashboardRunId === undefined && query?.page === 2) return secondRunPageTwo;
      return firstRunPageOne;
    });

    render(<PredictionSLA />);
    await screen.findByText('Probabilité moyenne');
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenCalledTimes(1));
    expect(predictionsApi.getSlaDashboard).toHaveBeenLastCalledWith(
      expect.objectContaining({ dashboardRunId: undefined, page: 1 }),
      expect.any(AbortSignal),
    );
    expect(screen.queryByRole('button', { name: 'Actualiser le dashboard SLA' })).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenLastCalledWith(
      expect.objectContaining({ dashboardRunId: 'run-1', page: 2 }),
      expect.any(AbortSignal),
    ));
    expect(await screen.findByText('Second ticket')).toBeInTheDocument();

    expect(screen.getAllByText('Page 2 / 2').length).toBeGreaterThan(0);
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenCalledTimes(2));
  }, 15_000);

  it('preserves the current page during polling and avoids a duplicate reload', async () => {
    vi.useFakeTimers();
    const firstRunPageOne: SlaPredictionDashboardResponse = {
      ...dashboard,
      dashboardRunId: 'run-1',
      riskTickets: { ...dashboard.riskTickets, pageSize: 1, totalCount: 2, totalPages: 2 },
    };
    const firstRunPageTwo: SlaPredictionDashboardResponse = {
      ...firstRunPageOne,
      riskTickets: {
        ...firstRunPageOne.riskTickets,
        items: [{ ...firstRunPageOne.riskTickets.items[0]!, ticketId: 2, ticketTitle: 'Second ticket' }],
        page: 2,
      },
    };
    const secondRunPageTwo = {
      ...firstRunPageTwo,
      dashboardRunId: 'run-2',
      riskTickets: {
        ...firstRunPageTwo.riskTickets,
        items: [{ ...firstRunPageTwo.riskTickets.items[0]!, ticketId: 3, ticketTitle: 'Fresh ticket' }],
      },
    };
    vi.mocked(predictionsApi.getSlaDashboard).mockImplementation(async (query) => {
      if (query?.dashboardRunId === 'run-1' && query?.page === 2) return firstRunPageTwo;
      if (query?.dashboardRunId === undefined && query?.page === 2) return secondRunPageTwo;
      return firstRunPageOne;
    });

    render(<PredictionSLA />);
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByText('Probabilité moyenne')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByText('Second ticket')).toBeInTheDocument();

    await act(async () => {
      vi.advanceTimersByTime(15_000);
      await Promise.resolve();
      await Promise.resolve();
    });

    const calls = vi.mocked(predictionsApi.getSlaDashboard).mock.calls;
    expect(calls).toHaveLength(3);
    expect(calls[calls.length - 1]?.[0]).toEqual(expect.objectContaining({
      dashboardRunId: undefined,
      page: 2,
    }));
    expect(screen.getByText('Fresh ticket')).toBeInTheDocument();
    expect(screen.getAllByText('Page 2 / 2').length).toBeGreaterThan(0);
    expect(screen.getByText('Probabilité moyenne')).toBeInTheDocument();
  }, 15_000);

  it('moves an out-of-range SLA page to the last available page after refresh', async () => {
    vi.useFakeTimers();
    const runOnePageOne: SlaPredictionDashboardResponse = {
      ...dashboard,
      dashboardRunId: 'run-1',
      riskTickets: { ...dashboard.riskTickets, pageSize: 1, totalCount: 2, totalPages: 2 },
    };
    const runOnePageTwo: SlaPredictionDashboardResponse = {
      ...runOnePageOne,
      riskTickets: {
        ...runOnePageOne.riskTickets,
        items: [{ ...runOnePageOne.riskTickets.items[0]!, ticketId: 2, ticketTitle: 'Second ticket' }],
        page: 2,
      },
    };
    const runTwoOutOfRange: SlaPredictionDashboardResponse = {
      ...runOnePageTwo,
      dashboardRunId: 'run-2',
      riskTickets: {
        ...runOnePageTwo.riskTickets,
        items: [],
        totalCount: 1,
        totalPages: 1,
      },
    };
    const runTwoPageOne: SlaPredictionDashboardResponse = {
      ...runOnePageOne,
      dashboardRunId: 'run-2',
      riskTickets: {
        ...runOnePageOne.riskTickets,
        totalCount: 1,
        totalPages: 1,
      },
    };
    vi.mocked(predictionsApi.getSlaDashboard).mockImplementation(async (query) => {
      if (query?.dashboardRunId === 'run-1' && query?.page === 2) return runOnePageTwo;
      if (query?.dashboardRunId === undefined && query?.page === 2) return runTwoOutOfRange;
      if (query?.dashboardRunId === 'run-2' && query?.page === 1) return runTwoPageOne;
      return runOnePageOne;
    });

    render(<PredictionSLA />);
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByText('Second ticket')).toBeInTheDocument();

    await act(async () => {
      vi.advanceTimersByTime(15_000);
      await Promise.resolve();
      await Promise.resolve();
      await Promise.resolve();
    });

    expect(vi.mocked(predictionsApi.getSlaDashboard).mock.calls).toHaveLength(4);
    const calls = vi.mocked(predictionsApi.getSlaDashboard).mock.calls;
    expect(calls[calls.length - 1]?.[0]).toEqual(expect.objectContaining({
      dashboardRunId: 'run-2',
      page: 1,
    }));
    expect(screen.getByText('Page 1 / 1')).toBeInTheDocument();
  }, 15_000);

  it('anime la probabilité moyenne initiale jusqu’au pourcentage affiché', async () => {
    const animation = mockAnimationFrames();
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({
      ...dashboard,
      kpis: { ...dashboard.kpis, averageRiskProbability: 0.21308834788699946 },
    });
    render(<PredictionSLA />);

    await screen.findByText('Probabilité moyenne');
    await waitFor(() => expect(animation.requestFrame).toHaveBeenCalled());
    expect(averageRiskProbabilityText()).toBe('0%');
    animation.advance(425);
    expect(averageRiskProbabilityText()).not.toBe('0%');
    expect(averageRiskProbabilityText()).not.toBe('21%');

    animation.advance(1_000);
    expect(averageRiskProbabilityText()).toBe('21%');
  });

  it('ouvre le reçu du ticket depuis sa ligne dans le tableau de risque SLA', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue(dashboard);
    render(<PredictionSLA />);

    const ticketButton = await screen.findByRole('button', { name: 'Ouvrir les détails du ticket #1: Network outage' });
    const ticketRow = ticketButton.closest('tr');
    if (!ticketRow) throw new Error('SLA ticket row is missing from the risk table.');
    fireEvent.click(ticketRow.children[1]!);
    const dialog = screen.getByRole('dialog', { name: 'Détails du ticket à risque SLA' });
    expect(dialog).toHaveTextContent('Client');
    expect(dialog).toHaveTextContent('Infrastructure');
    expect(dialog).toHaveTextContent('90%');
    expect(within(dialog).getByRole('progressbar', { name: 'Probabilité de dépassement futur' })).toHaveAttribute('aria-valuenow', '90');
  });

  it('ne redémarre pas l’animation quand seule la précision brute change', async () => {
    const animation = mockAnimationFrames();
    let resolveRefresh!: (response: SlaPredictionDashboardResponse) => void;
    vi.mocked(predictionsApi.getSlaDashboard)
      .mockResolvedValueOnce({
        ...dashboard,
        kpis: { ...dashboard.kpis, averageRiskProbability: 0.21308834788699946 },
      })
      .mockImplementationOnce(() => new Promise((resolve) => { resolveRefresh = resolve; }));
    render(<PredictionSLA />);

    await screen.findByText('Probabilité moyenne');
    await waitFor(() => expect(animation.requestFrame).toHaveBeenCalled());
    animation.advance(1_000);
    expect(averageRiskProbabilityText()).toBe('21%');
    const animationRequestCount = animation.requestFrame.mock.calls.length;

    fireEvent.change(screen.getByLabelText('Priorité'), { target: { value: 'Critical' } });
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenCalledTimes(2));
    await act(async () => {
      resolveRefresh({
        ...dashboard,
        kpis: { ...dashboard.kpis, averageRiskProbability: 0.21313617904396617 },
      });
      await Promise.resolve();
      await Promise.resolve();
    });

    expect(averageRiskProbabilityText()).toBe('21%');
    expect(averageRiskProbabilityText()).not.toBe('0%');
    expect(animation.requestFrame).toHaveBeenCalledTimes(animationRequestCount);
  });

  it('anime un nouveau pourcentage lorsque la probabilité affichée change', async () => {
    const animation = mockAnimationFrames();
    let resolveRefresh!: (response: SlaPredictionDashboardResponse) => void;
    vi.mocked(predictionsApi.getSlaDashboard)
      .mockResolvedValueOnce({
        ...dashboard,
        kpis: { ...dashboard.kpis, averageRiskProbability: 0.21308834788699946 },
      })
      .mockImplementationOnce(() => new Promise((resolve) => { resolveRefresh = resolve; }));
    render(<PredictionSLA />);

    await screen.findByText('Probabilité moyenne');
    await waitFor(() => expect(animation.requestFrame).toHaveBeenCalled());
    animation.advance(1_000);
    expect(averageRiskProbabilityText()).toBe('21%');
    const animationRequestCount = animation.requestFrame.mock.calls.length;

    fireEvent.change(screen.getByLabelText('Priorité'), { target: { value: 'Critical' } });
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenCalledTimes(2));
    await act(async () => {
      resolveRefresh({
        ...dashboard,
        kpis: { ...dashboard.kpis, averageRiskProbability: 0.22 },
      });
      await Promise.resolve();
      await Promise.resolve();
    });

    expect(averageRiskProbabilityText()).toBe('21%');
    expect(animation.requestFrame).toHaveBeenCalledTimes(animationRequestCount + 1);
    animation.advance(1_000);
    expect(averageRiskProbabilityText()).toBe('22%');
  });

  it('appelle le dashboard SLA et affiche les six KPI, six charts et le tableau', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue(dashboard);
    render(<PredictionSLA />);

    expect(await screen.findByText('Prédictions futures')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Risque SLA' })).toBeInTheDocument();
    const riskAnalysisGroup = document.getElementById('sla-risk-analysis');
    const trendAnalysisGroup = document.getElementById('sla-trend-analysis');
    expect(riskAnalysisGroup?.contains(document.getElementById('sla-risk-distribution'))).toBe(true);
    expect(riskAnalysisGroup?.contains(document.getElementById('sla-risk-priority'))).toBe(true);
    expect(trendAnalysisGroup?.contains(document.getElementById('sla-breach-trend'))).toBe(true);
    expect(trendAnalysisGroup?.contains(document.getElementById('sla-probability-distribution'))).toBe(true);
    expect(predictionsApi.getSlaDashboard).toHaveBeenCalledWith(expect.objectContaining({ page: 1, pageSize: 20 }), expect.any(AbortSignal));
    await waitFor(() => {
      for (const title of ['Prédictions futures', 'Échéances SLA dépassées', 'Risque élevé / critique', 'Risque critique', 'Probabilité moyenne', 'SLA compliance historique', 'Tendance du risque', 'Distribution du risque SLA', 'Risque SLA par catégorie', 'Répartition des risques SLA par agent', 'Risque SLA selon la priorité du ticket', 'Historique et prévision statistique du taux de dépassement SLA', 'Probabilité de dépassement SLA par plage', 'Tickets à risque SLA']) {
        expect(screen.getByText(title)).toBeInTheDocument();
      }
      expect(screen.queryByText('Fiabilité du modèle SLA')).not.toBeInTheDocument();
    });
    const probabilityChart = await screen.findByTestId('sla-probability-chart-data');
    expect(probabilityChart).toHaveAttribute('data-labels', '0-10%|10-20%');
    expect(probabilityChart).toHaveAttribute('data-values', '3,1');
    expect(probabilityChart.querySelector('[data-testid="chart"]')).toHaveAttribute('data-index-axis', 'y');
    expect(document.getElementById('sla-breach-trend')?.parentElement).toHaveClass('lg:col-span-2');
    expect(document.getElementById('sla-probability-distribution')?.parentElement).toHaveClass('lg:col-span-2');
    expect(screen.getByText(/Risque SLA : estimation future du modèle\. Priorité : criticité métier du ticket\. Les échéances déjà dépassées sont suivies séparément\./)).toBeInTheDocument();
    expect(screen.getByText('90%')).toBeInTheDocument();
    expect(screen.getByText(/des 4 prédictions futures réussies/)).toBeInTheDocument();
    for (const question of [
      'Quel niveau de risque SLA est le plus fréquent ?',
      'Quelles catégories sont les plus exposées au risque SLA ?',
      'Statistiques descriptives des prédictions réussies; elles ne constituent pas une évaluation individuelle.',
      'Ligne pleine : taux réel des mois complets. Ligne pointillée : prévision statistique du mois courant et du suivant.',
      'Combien de tickets sont estimés dans chaque plage de probabilité de dépassement SLA ?',
      'Le risque est une estimation du modèle; la priorité indique la criticité métier.',
    ]) {
      expect(screen.getByText(question)).toBeInTheDocument();
    }
    await screen.findByTestId('sla-agent-risk-chart');
    const agentRiskHeading = screen.getByRole('heading', { name: 'Répartition des risques SLA par agent' });
    const agentRiskCard = agentRiskHeading.closest('section');
    expect(agentRiskCard?.textContent).toContain('Statistiques descriptives des prédictions réussies');
    expect(agentRiskCard?.textContent).toContain('4 prédictions réussies · 0 échecs · couverture 100.0%');
    expect(agentRiskCard?.textContent).not.toMatch(/prédictions réussies analysées|couverture :|gèrent le plus|capacité|responsabilité|performance|productivité|charge de travail/i);
    const agentRiskChart = screen.getByTestId('sla-agent-risk-chart');
    expect(agentRiskChart).toHaveAttribute('data-labels', 'Ada Lovelace|Zoe Zed|Non assigné');
    expect(agentRiskChart).toHaveAttribute('data-values', '1,1,0');
    expect(agentRiskCard?.querySelector('table')).toBeNull();
    expect(screen.getAllByText('Critique').length).toBeGreaterThan(0);
    for (const label of ['F1-Score gauge', 'Precision gauge', 'Recall gauge', 'ROC-AUC gauge']) {
      expect(screen.queryByLabelText(label)).not.toBeInTheDocument();
    }
    expect(screen.getByTestId('sla-population-contract')).toBeEmptyDOMElement();
    await waitFor(() => expect(screen.getAllByTestId('chart').length).toBeGreaterThan(0));
    expect(screen.getAllByTestId('chart').every((chart) => chart.getAttribute('data-update-mode') === 'none')).toBe(true);
    expect(screen.queryByText(/Les graphiques probabilistes portent uniquement/)).not.toBeInTheDocument();
    expect(screen.queryByText('Métriques issues uniquement du metadata/report runtime du modèle champion.')).not.toBeInTheDocument();
    await waitFor(() => {
      const trendChart = screen.queryAllByTestId('chart').find((chart) =>
        chart.textContent?.includes('Historique observé — mois complets'),
      );
      expect(trendChart).toBeDefined();
      expect(trendChart).toHaveTextContent('Historique observé — mois complets:true');
      expect(trendChart).toHaveTextContent('Prévision statistique mensuelle:true');
      expect(trendChart).not.toHaveTextContent('Risque ML agrégé des tickets ouverts (%)');
      const monthLabels = trendChart?.getAttribute('data-labels') ?? '';
      expect(monthLabels).toContain('août 2026');
      expect(monthLabels).toContain('sept. 2026');
      expect(monthLabels).toContain('oct. 2026');
      expect(monthLabels).not.toMatch(/Invalid Date|h[12]|Naive|MovingAverage3|RecencyWeightedMovingAverage3/i);
      const series = JSON.parse(trendChart?.getAttribute('data-series') ?? '[]') as { label: string; data: (number | null)[]; borderColor: string; pointBackgroundColor: string; borderDash?: number[] }[];
      expect(series[0].data).toEqual([20, null, null]);
      expect(series[1].data).toEqual([null, 20, 18]);
      expect(series[0].borderColor).toBe('#f05a28');
      expect(series[0].pointBackgroundColor).toBe('#f05a28');
      expect(series[1].borderColor).toBe('#e87925');
      expect(series[1].pointBackgroundColor).toBe('#e87925');
      expect(series[1].borderDash).toEqual([6, 5]);
    });
  });

  it('identifie les tickets hors domaine sans les présenter comme des prédictions ou des échecs', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({
      ...dashboard,
      totalEligible: 430,
      successfulPredictions: 35,
      alreadyOverdueTickets: 215,
      outOfDomainTickets: 180,
      openPopulationCount: 430,
      futureSupportedPredictionCount: 35,
      predictionFailureCount: 0,
      isPopulationConsistent: true,
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 35 },
      riskDistribution: [
        { riskLevel: 'Low', count: 5, percentage: 5 / 35 * 100 },
        { riskLevel: 'Moderate', count: 10, percentage: 10 / 35 * 100 },
        { riskLevel: 'High', count: 12, percentage: 12 / 35 * 100 },
        { riskLevel: 'Critical', count: 8, percentage: 8 / 35 * 100 },
      ],
      probabilityDistribution: [{ lowerBoundPercentage: 0, upperBoundPercentage: 25, count: 35, percentage: 100 }],
    });
    render(<PredictionSLA />);

    const populationSummary = await screen.findByTestId('sla-population-contract');
    expect(populationSummary).toBeEmptyDOMElement();
    expect(await screen.findByText('Hors domaine du modèle.')).toBeInTheDocument();
    expect(await screen.findByText(/180 ticket\(s\) ouvert\(s\) futur\(s\) ont un SLA hors du domaine SlaRisk validé/)).toBeInTheDocument();
    expect(screen.queryByText(/180 prédiction\(s\) n’ont pas abouti/)).not.toBeInTheDocument();
    const contractElement = screen.getByTestId('sla-population-contract');
    expect(contractElement).toHaveAttribute('data-open', '430');
    expect(contractElement).toHaveAttribute('data-future-predictions', '35');
    expect(contractElement).toHaveAttribute('data-overdue', '215');
    expect(contractElement).toHaveAttribute('data-out-of-domain', '180');
    expect(contractElement).toHaveAttribute('data-failed', '0');
    expect(contractElement).toHaveAttribute('data-risk-distribution', '35');
    expect(contractElement).toHaveAttribute('data-probability-bins', '35');
    expect(contractElement).toHaveAttribute('data-risk-label-count', '4');
    expect(contractElement).toHaveAttribute('data-risk-value-count', '4');
    expect(contractElement).toHaveAttribute('data-risk-values', '5,10,12,8');
    expect(contractElement).toHaveAttribute('data-probability-label-count', '1');
    expect(contractElement).toHaveAttribute('data-probability-value-count', '1');
    expect(contractElement).toHaveAttribute('data-probability-values', '35');
    const riskChart = await screen.findByTestId('sla-risk-chart-data');
    const probabilityChart = await screen.findByTestId('sla-probability-chart-data');
    expect(riskChart).toHaveAttribute('data-source-population', '35');
    expect(riskChart).toHaveAttribute('data-total', '35');
    expect(riskChart).toHaveAttribute('data-label-count', '4');
    expect(riskChart).toHaveAttribute('data-value-count', '4');
    expect((riskChart.getAttribute('data-values') ?? '').split(',').reduce((total, value) => total + Number(value), 0)).toBe(35);
    expect(probabilityChart).toHaveAttribute('data-source-population', '35');
    expect(probabilityChart).toHaveAttribute('data-total', '35');
    expect(probabilityChart).toHaveAttribute('data-label-count', '1');
    expect(probabilityChart).toHaveAttribute('data-value-count', '1');
    expect((probabilityChart.getAttribute('data-values') ?? '').split(',').reduce((total, value) => total + Number(value), 0)).toBe(35);
    expect(probabilityChart).toHaveAttribute('data-chart-type', 'horizontal-bars');
    expect(buildSlaDashboardDataContract({
      ...dashboard,
      totalEligible: 430,
      successfulPredictions: 35,
      alreadyOverdueTickets: 215,
      outOfDomainTickets: 180,
      openPopulationCount: 430,
      futureSupportedPredictionCount: 35,
      predictionFailureCount: 0,
      isPopulationConsistent: true,
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 35 },
      riskDistribution: [
        { riskLevel: 'Low', count: 5, percentage: 5 / 35 * 100 },
        { riskLevel: 'Moderate', count: 10, percentage: 10 / 35 * 100 },
        { riskLevel: 'High', count: 12, percentage: 12 / 35 * 100 },
        { riskLevel: 'Critical', count: 8, percentage: 8 / 35 * 100 },
      ],
      probabilityDistribution: [{ lowerBoundPercentage: 0, upperBoundPercentage: 25, count: 35, percentage: 100 }],
    }).isConsistent).toBe(true);
    expect(buildSlaDistributionData([
      { riskLevel: 'Low', count: 5, percentage: null },
      { riskLevel: 'Moderate', count: 10, percentage: null },
      { riskLevel: 'High', count: 12, percentage: null },
      { riskLevel: 'Critical', count: 8, percentage: null },
    ])).toMatchObject({
      labels: ['Low', 'Moderate', 'High', 'Critical'],
      values: [5, 10, 12, 8],
      total: 35,
    });
    expect(buildSlaProbabilityData([
      { lowerBoundPercentage: 0, upperBoundPercentage: 25, count: 35, percentage: 100 },
    ])).toMatchObject({
      labels: ['0-25%'],
      values: [35],
      total: 35,
    });
  });

  it('debounce la recherche avant de transmettre le terme au backend', async () => {
    vi.useFakeTimers();
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue(dashboard);
    render(<PredictionSLA />);
    await act(async () => {
      await Promise.resolve();
    });
    const search = screen.getByRole('textbox');

    fireEvent.change(search, { target: { value: '1234' } });
    expect(predictionsApi.getSlaDashboard).toHaveBeenCalledTimes(1);

    await act(async () => {
      vi.advanceTimersByTime(300);
    });

    expect(predictionsApi.getSlaDashboard).toHaveBeenLastCalledWith(
      expect.objectContaining({ search: '1234', page: 1 }),
      expect.any(AbortSignal),
    );
    vi.useRealTimers();
  });

  it('réinitialise les deux paginations lorsque la recherche SLA change', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({
      ...dashboard,
      openPopulationCount: 49,
      alreadyOverdueTickets: 45,
      overdueTickets: { ...dashboard.overdueTickets, totalCount: 45, totalPages: 3 },
    });
    render(<PredictionSLA />);
    await screen.findByText('Prédictions futures');

    fireEvent.click(screen.getByRole('button', { name: 'Page suivante des tickets hors SLA' }));
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenLastCalledWith(
      expect.objectContaining({ overduePage: 2 }),
      expect.any(AbortSignal),
    ));

    fireEvent.change(screen.getByLabelText('Recherche des tickets SLA'), { target: { value: '  Client  ' } });
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenLastCalledWith(
      expect.objectContaining({ search: 'Client', page: 1, overduePage: 1 }),
      expect.any(AbortSignal),
    ));
  });

  it('transmet la priorité, le tri, la direction et la taille de page', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({
      ...dashboard,
      dashboardRunId: 'sla-run',
    });
    render(<PredictionSLA />);
    await screen.findByText('Prédictions futures');
    const priority = screen.getByLabelText('Priorité');
    expect(priority).toHaveClass('h-9', 'bg-[#101010]', 'focus:border-orange-500', 'focus:ring-2');
    fireEvent.change(priority, { target: { value: 'Critical' } });
    fireEvent.change(screen.getByLabelText('Trier par'), { target: { value: 'createdAt' } });
    fireEvent.change(screen.getByLabelText('Ordre'), { target: { value: 'asc' } });
    fireEvent.change(screen.getByLabelText('Taille de page'), { target: { value: '50' } });
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenLastCalledWith(
      expect.objectContaining({ priority: 'Critical', sortBy: 'createdAt', sortDirection: 'asc', pageSize: 50, page: 1, dashboardRunId: 'sla-run' }),
      expect.any(AbortSignal),
    ));

    fireEvent.click(screen.getByRole('button', { name: 'Réinitialiser les filtres SLA' }));
    await waitFor(() => expect(predictionsApi.getSlaDashboard).toHaveBeenLastCalledWith(
      expect.objectContaining({
        page: 1,
        overduePage: 1,
        pageSize: 20,
        sortBy: 'probability',
        sortDirection: 'desc',
      }),
      expect.any(AbortSignal),
    ));
    const resetCalls = vi.mocked(predictionsApi.getSlaDashboard).mock.calls;
    const resetQuery = resetCalls[resetCalls.length - 1]?.[0];
    expect(resetQuery).not.toHaveProperty('priority');
    expect(resetQuery).not.toHaveProperty('category');
    expect(resetQuery).not.toHaveProperty('agent');
    expect(resetQuery).not.toHaveProperty('riskLevel');
    expect(resetQuery).not.toHaveProperty('search');
    expect(screen.getByLabelText('Priorité')).toHaveValue('');
    expect(screen.getByLabelText('Taille de page')).toHaveValue('20');
  });

  it('affiche le texte de sélection de la heatmap SLA', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({
      ...dashboard,
      riskByPriority: [{ riskLevel: 'Critical', priority: 'Critical', count: 4 }],
    });
    render(<PredictionSLA />);

    await screen.findByRole('heading', { name: 'Risque SLA selon la priorité du ticket' });
    fireEvent.click(screen.getByRole('button', { name: 'Critique, Critique: 4' }));
    expect(screen.getByText('Sélection : Critique · Critique — 4 ticket(s).')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Relief' })).not.toBeInTheDocument();
  });

  it('navigates the monthly SLA trend with compact range presets', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue(dashboard);
    vi.stubGlobal('IntersectionObserver', undefined);
    render(<PredictionSLA />);

    const range = await screen.findByTestId('timeline-range-chart');
    expect(within(range).getByRole('button', { name: '3 mois' })).toBeInTheDocument();
    fireEvent.click(within(range).getByRole('button', { name: '1 mois' }));
    expect(range).toHaveAttribute('data-start-index', '2');
    expect(range).toHaveAttribute('data-end-index', '2');
  });

  it('n’affiche pas les métriques du modèle SLA', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({ ...dashboard, modelPerformance: null, kpis: { ...dashboard.kpis, averageRiskProbability: null, historicalSlaCompliancePercentage: null } });
    render(<PredictionSLA />);

    await screen.findByText('Tickets à risque SLA');
    expect(screen.queryByText('Fiabilité du modèle SLA')).not.toBeInTheDocument();
    expect(screen.queryByText('Decision Threshold')).not.toBeInTheDocument();
    expect(screen.queryByText('TP')).not.toBeInTheDocument();
    expect(screen.queryByText('TN')).not.toBeInTheDocument();
    expect(screen.queryByText('FP')).not.toBeInTheDocument();
    expect(screen.queryByText('FN')).not.toBeInTheDocument();
  });

  it('affiche un état explicite pour une indisponibilité HTTP 503', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockRejectedValue({ response: { status: 503 } });
    render(<PredictionSLA />);

    expect(await screen.findByRole('alert')).toHaveTextContent('prédiction');
    expect(screen.queryByText('Tickets analysés')).not.toBeInTheDocument();
  });

  it('affiche une seule erreur de rafraîchissement et conserve les données précédentes', async () => {
    vi.mocked(predictionsApi.getSlaDashboard)
      .mockResolvedValueOnce(dashboard)
      .mockRejectedValueOnce(new Error('API indisponible'));
    render(<PredictionSLA />);

    expect(await screen.findByText('Prédictions futures')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Actualiser' })).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Priorité'), { target: { value: 'Critical' } });

    await waitFor(() => {
      const refreshErrors = screen.getAllByRole('alert')
        .filter((alert) => alert.textContent?.includes('API indisponible'));
      expect(refreshErrors).toHaveLength(1);
      expect(refreshErrors[0]).toHaveTextContent('les données précédentes sont conservées');
    });
    expect(screen.getByText('Prédictions futures')).toBeInTheDocument();
  });

  it('conserve les données sans afficher de message de chargement', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue(dashboard);
    render(<PredictionSLA />);

    expect(await screen.findByText('Prédictions futures')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Actualiser' })).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Priorité'), { target: { value: 'Critical' } });

    expect(screen.queryByText('Actualisation en cours…')).not.toBeInTheDocument();
    expect(screen.getByText('Prédictions futures')).toBeInTheDocument();
    expect(screen.queryByText('Chargement du dashboard SLA…')).not.toBeInTheDocument();
  });

  it('affiche un dataset vide sans inventer de métriques', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({
      ...dashboard,
      successfulPredictions: 0,
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 0, highOrCriticalRiskTickets: 0, criticalRiskTickets: 0, averageRiskProbability: null, historicalSlaCompliancePercentage: null },
      riskDistribution: [],
      riskByCategory: [],
      riskByAgent: [],
      probabilityDistribution: [],
      riskTickets: { ...dashboard.riskTickets, items: [], totalCount: 0, totalPages: 0 },
      modelPerformance: null,
    });
    render(<PredictionSLA />);

    await waitFor(() => expect(screen.getByText('Aucun ticket à risque.')).toBeInTheDocument());
    expect(screen.getAllByText('N/A').length).toBeGreaterThanOrEqual(2);
  });

  it('shows overdue ticket details without the overdue warning banner or invented probabilities', async () => {
    vi.mocked(predictionsApi.getSlaDashboard).mockResolvedValue({
      ...dashboard,
      successfulPredictions: 0,
      alreadyOverdueTickets: 3,
      overdueTickets: {
        items: [{
          ticketId: 42,
          ticketTitle: 'Ticket déjà en retard',
          createdAt: '2026-09-12T10:00:00Z',
          client: 'Client',
          category: 'Infrastructure',
          priority: 'Critical',
          agent: 'Non assigné',
          operationalStatus: 'ALREADY_OVERDUE',
          actualDurationMinutes: null,
          slaBreachObserved: null,
          slaDurationMinutes: 120,
          slaDeadline: '2026-09-12T12:00:00Z',
          overdueMinutes: 300,
          riskLevel: '',
          riskProbability: null,
          slaBreachPredicted: null,
        }],
        totalCount: 3,
        page: 1,
        pageSize: 20,
        totalPages: 1,
      },
      kpis: { ...dashboard.kpis, ticketsAnalyzed: 0, averageRiskProbability: null },
    });
    render(<PredictionSLA />);

    expect(await screen.findByRole('heading', { name: 'Échéances SLA dépassées' })).toBeInTheDocument();
    expect(screen.queryByText(/ticket\(s\) ouvert\(s\) ont déjà dépassé leur échéance/)).not.toBeInTheDocument();
    expect(screen.getByText('#42')).toBeInTheDocument();
    expect(screen.getByText('300 min')).toBeInTheDocument();
    expect(screen.getByText(/ne confirme pas un retard réellement constaté/)).toBeInTheDocument();
    expect(screen.getByText(/résultat réel n’est pas établi/)).toBeInTheDocument();
  });
});
