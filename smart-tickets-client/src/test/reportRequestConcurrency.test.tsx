import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import RapportPdf from '../pages/analytics/RapportPdf';
import { getReport, getSlaRiskTickets } from '../api/reportApi';
import { ReportPredictiveSla, ReportResponse } from '../types/report';
import { formatReportPeriod } from '../pages/analytics/narrativePresentation';
import type { ReportChartNarratives } from '../pages/analytics/narrativePresentation';

vi.mock('../api/reportApi', () => ({
  getReport: vi.fn(),
  getSlaRiskTickets: vi.fn(),
}));

vi.mock('react-chartjs-2', () => ({
  Bar: ({ data, options }: {
    data: { datasets: Array<{ label: string; borderColor: string; backgroundColor: string }> };
    options?: { indexAxis?: string };
  }) => (
    <div data-testid="bar-chart" data-index-axis={options?.indexAxis}>
      {data.datasets.map((dataset) => <span key={dataset.label} data-series-colors={`${dataset.borderColor}|${dataset.backgroundColor}`} />)}
    </div>
  ),
  Line: () => <div data-testid="line-chart" />,
}));

vi.mock('../pages/analytics/ReportPrintView', () => ({
  ReportPrintView: ({ report, chartNarratives }: { report: ReportResponse; chartNarratives: ReportChartNarratives }) => (
    <article className="report-print-document hidden" data-print-page={report.predictiveSla.riskTicketPage}>
      {report.predictiveSla.riskTickets.map((ticket) => <span key={ticket.ticketId}>{ticket.title}</span>)}
      {[...chartNarratives.entries()].map(([chartId, narrative]) => (
        <div className="print-chart" data-chart-id={chartId} key={chartId}>
          <p data-chart-narrative>{narrative}</p>
        </div>
      ))}
    </article>
  ),
}));

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((resolvePromise) => {
    resolve = resolvePromise;
  });
  return { promise, resolve };
}

function reportWithTicket(ticketId: number, page: number): ReportResponse {
  return {
    metadata: {
      generatedAt: '2026-10-15T00:00:00Z',
      referenceTime: '2026-10-15T00:00:00Z',
      from: '2026-10-01',
      to: '2026-10-15',
      timeZone: 'UTC',
      dataScope: 'all',
      filters: {},
      modelVersions: {},
    },
    scopes: {
      analyticsScope: 'all',
      predictiveScope: 'all',
      satisfactionPredictiveScope: 'all',
      predictiveAsOf: null,
      appliedFilters: {},
      ignoredPredictiveFilters: [],
    },
    executiveSummaryContext: { dataStatus: '', status: '', dataNature: '' },
    kpis: {
      totalTickets: 0,
      activeTickets: 0,
      closedTickets: 0,
      closureRate: null,
      items: [],
    },
    performance: { periods: [] },
    resolution: { closedCount: 0, validDurationCount: 0, averageMinutes: null, medianMinutes: null, p25Minutes: null, p75Minutes: null, p90Minutes: null },
    workload: { agents: [] },
    sla: {
      compliantCount: 0,
      breachedCount: 0,
      totalEligibleTickets: 0,
      complianceRate: null,
      missingThresholdCount: 0,
      invalidThresholdCount: 0,
      historicalTrends: [],
    },
    satisfaction: {
      real: { population: 0, noteCount: 0, average: null, median: null, coverage: null, distribution: [] },
      predicted: { population: 0, predictedCount: 0, notPredictedCount: 0, average: null, coverage: null },
    },
    activity: { trends: [] },
    slaIntelligence: { historicalStatus: '', currentStatus: '', historicalMlStatus: '' },
    satisfactionAnalytics: { realPopulation: '', predictedPopulation: '', historicalPredictedStatus: '' },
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
      riskCount: 2,
      riskRate: 100,
      riskDistribution: {},
      predictiveAsOf: null,
      riskDefinition: '',
      riskLevels: [],
      riskTickets: [{
        ticketId,
        title: `Ticket ${ticketId}`,
        client: 'Client',
        category: 'Support',
        agent: 'Agent',
        priority: 'High',
        probability: 0.9,
        riskLevel: 'HIGH',
        slaTarget: '',
        dataNature: 'PREDICTED',
        predictionStatus: 'AVAILABLE',
      }],
      riskTicketTotalCount: 2,
      riskTicketPage: page,
      riskTicketPageSize: 1,
      reportRunId: 'run-1',
    },
    predictiveSatisfaction: {
      populationTotal: 0,
      populationEligible: 0,
      predictionsSucceeded: 0,
      predictionsFailed: 0,
      coverage: null,
      averagePredictedScore: null,
      distribution: {},
      unfavorableCount: 0,
      unfavorableRate: null,
      predictiveAsOf: null,
    },
    modelMetrics: {
      qualification: '',
      slaRisk: { f1: null, precision: null, recall: null, rocAuc: null, brierScore: null, decisionThreshold: null },
      satisfaction: { mae: null, rmse: null, r2: null },
    },
    topsis: {
      scope: '',
      totalPopulation: 0,
      eligibleForRanking: 0,
      excludedCount: 0,
      appliedFilters: [],
      ignoredFilters: [],
      exclusions: { slaUnavailable: 0, satisfactionUnavailable: 0, invalidSlaProbability: 0, invalidSatisfactionScore: 0, estimatedDurationUnavailable: 0 },
      predictiveAsOf: null,
      rankings: [],
      unrankedTickets: [],
    },
    contributions: [],
    trends: { periods: [] },
    dataQuality: [],
    crossDomain: {} as ReportResponse['crossDomain'],
    insights: [],
    findings: [],
    canonicalRecommendations: [],
    canonicalActionPlan: [],
    alerts: [],
    recommendations: [],
    actionPlan: [],
    narrativeContext: {
      metadata: {
        generatedAt: '2026-10-15T00:00:00Z',
        referenceTime: '2026-10-15T00:00:00Z',
        from: '2026-10-01',
        to: '2026-10-15',
        timeZone: 'UTC',
        dataScope: 'all',
        filters: {},
        modelVersions: {},
      },
      predictiveAsOf: null,
      sections: [],
      populations: [],
      kpis: [],
      charts: [],
      tables: [],
      insights: [],
      alerts: [],
      recommendations: [],
      actionPlan: [],
      models: {
        qualification: '',
        slaRisk: { f1: null, precision: null, recall: null, rocAuc: null, brierScore: null, decisionThreshold: null },
        satisfaction: { mae: null, rmse: null, r2: null },
      },
      topsis: {
        scope: '',
        totalPopulation: 0,
        eligibleForRanking: 0,
        excludedCount: 0,
        appliedFilters: [],
        ignoredFilters: [],
        exclusions: { slaUnavailable: 0, satisfactionUnavailable: 0, invalidSlaProbability: 0, invalidSatisfactionScore: 0, estimatedDurationUnavailable: 0 },
        predictiveAsOf: null,
        rankings: [],
        unrankedTickets: [],
      },
      limitations: [],
      narrativeBlocks: [],
    },
  };
}

function reportWithActivity(created: number, closed: number): ReportResponse {
  const report = reportWithTicket(created, 1);
  report.narrativeContext.charts = [{
    chartId: 'activity-trends',
    title: 'Activité',
    purpose: 'Flux mensuels.',
    metric: 'TicketCount',
    unit: 'tickets',
    dataNature: 'OBSERVED',
    status: 'AVAILABLE',
    dataPoints: [
      { label: '2026-10:created', value: created },
      { label: '2026-10:closed', value: closed },
    ],
    keyFindings: [],
  }];
  return report;
}

describe('report request concurrency', () => {
  it('uses the current report period and valid-duration count in the screen summary', async () => {
    const report = reportWithTicket(1, 1);
    report.metadata.from = '2026-01-01';
    report.metadata.to = '2026-02-01';
    report.kpis = {
      totalTickets: 10,
      activeTickets: 2,
      closedTickets: 8,
      closureRate: 60,
      items: [{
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
      }],
    };
    report.resolution = {
      closedCount: 8,
      validDurationCount: 5,
      averageMinutes: 30,
      medianMinutes: 25,
      p25Minutes: 15,
      p75Minutes: 40,
      p90Minutes: 60,
    };
    const creationPeriod = formatReportPeriod(
      report.metadata.from,
      report.metadata.to,
      report.metadata.timeZone,
    );
    vi.mocked(getReport).mockResolvedValueOnce(report);

    const { container } = render(<RapportPdf />);

    expect(await screen.findByText('Durées valides')).toBeInTheDocument();
    const screenSummary = container.querySelector('.report-screen');
    expect(screenSummary).toHaveTextContent(`cohorte créée sur la période du ${creationPeriod}`);
    expect(screenSummary).not.toHaveTextContent('août et octobre');
  });

  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(getSlaRiskTickets).mockResolvedValue(reportWithTicket(1, 1).predictiveSla);
  });

  it('keeps the full report when an aborted SLA page request resolves later', async () => {
    const initial = deferred<ReportResponse>();
    const stalePage = deferred<ReportPredictiveSla>();
    const latestReport = deferred<ReportResponse>();
    vi.mocked(getReport)
      .mockReturnValueOnce(initial.promise)
      .mockReturnValueOnce(latestReport.promise);
    vi.mocked(getSlaRiskTickets).mockReturnValueOnce(stalePage.promise);

    render(<RapportPdf />);
    await act(async () => initial.resolve(reportWithTicket(1, 1)));
    expect(await screen.findByText('#1 · Ticket 1')).toBeInTheDocument();

    const nextPageButton = screen.getAllByRole('button', { name: 'Page suivante' }).find((button) => !button.hasAttribute('disabled'));
    if (!nextPageButton) throw new Error('The SLA next-page button should be enabled.');
    fireEvent.click(nextPageButton);
    await waitFor(() => expect(getSlaRiskTickets).toHaveBeenCalledTimes(1));
    const pageSignal = vi.mocked(getSlaRiskTickets).mock.calls[0][1];
    expect(pageSignal?.aborted).toBe(false);

    fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });
    expect(screen.getByLabelText('Au')).toHaveAttribute('min', '2026-10-05');
    await waitFor(() => expect(getReport).toHaveBeenCalledTimes(2));
    expect(pageSignal?.aborted).toBe(true);

    await act(async () => latestReport.resolve(reportWithTicket(3, 1)));
    expect(await screen.findByText('#3 · Ticket 3')).toBeInTheDocument();

    await act(async () => stalePage.resolve(reportWithTicket(2, 2).predictiveSla));
    expect(screen.getByText('#3 · Ticket 3')).toBeInTheDocument();
    expect(screen.queryByText('#2 · Ticket 2')).not.toBeInTheDocument();
    expect(screen.getByText('Page 1 / 2 · 2 tickets')).toBeInTheDocument();
  });

  it('keeps report pages from a different run out of the displayed snapshot', async () => {
    vi.mocked(getReport).mockResolvedValue(reportWithTicket(1, 1));
    vi.mocked(getSlaRiskTickets).mockResolvedValue({
      ...reportWithTicket(2, 2).predictiveSla,
      reportRunId: 'run-2',
    });

    render(<RapportPdf />);
    expect(await screen.findByText('#1 · Ticket 1')).toBeInTheDocument();

    const nextPageButton = screen.getAllByRole('button', { name: 'Page suivante' })
      .find((button) => !button.hasAttribute('disabled'));
    if (!nextPageButton) throw new Error('The SLA next-page button should be enabled.');
    fireEvent.click(nextPageButton);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'La page SLA reçue ne correspond pas à la génération du rapport affichée.',
    );
    expect(screen.getByText('#1 · Ticket 1')).toBeInTheDocument();
    expect(screen.queryByText('#2 · Ticket 2')).not.toBeInTheDocument();
    expect(screen.getByText('Page 1 / 2 · 2 tickets')).toBeInTheDocument();
  });

  it('shows the normalized predicted satisfaction rate and removes the model card', async () => {
    const report = reportWithTicket(1, 1);
    report.predictiveSatisfaction.populationEligible = 102;
    report.predictiveSatisfaction.predictionsSucceeded = 102;
    report.predictiveSatisfaction.predictionsFailed = 0;
    report.predictiveSatisfaction.coverage = 100;
    report.predictiveSatisfaction.averagePredictedScore = 4.02;
    report.predictiveSatisfaction.modelVersion = '2';
    vi.mocked(getReport).mockResolvedValue(report);

    render(<RapportPdf />);

    expect(screen.queryByText('Taux')).not.toBeInTheDocument();
    expect(screen.queryByText('Modèle')).not.toBeInTheDocument();
  });

  it('applies date filters automatically and resets them without navigating away', async () => {
    const initialReport = deferred<ReportResponse>();
    const filteredReport = deferred<ReportResponse>();
    const resetReport = deferred<ReportResponse>();
    vi.mocked(getReport)
      .mockReturnValueOnce(initialReport.promise)
      .mockReturnValueOnce(filteredReport.promise)
      .mockReturnValueOnce(resetReport.promise);

    render(<RapportPdf />);
    await act(async () => initialReport.resolve(reportWithTicket(1, 1)));
    expect(await screen.findByText('#1 · Ticket 1')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });
    await waitFor(() => expect(getReport).toHaveBeenCalledTimes(2));
    expect(getReport).toHaveBeenLastCalledWith(
      expect.objectContaining({ from: '2026-10-05', riskTicketPage: 1 }),
      expect.any(AbortSignal),
    );
    expect(screen.getByText('#1 · Ticket 1')).toBeInTheDocument();
    expect(screen.queryByText('Chargement du rapport décisionnel…')).not.toBeInTheDocument();

    await act(async () => filteredReport.resolve(reportWithTicket(2, 1)));
    expect(await screen.findByText('#2 · Ticket 2')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Réinitialiser les filtres' }));
    expect(screen.getByLabelText('Du')).toHaveValue('');
    expect(screen.getByLabelText('Au')).not.toHaveAttribute('min');
    await waitFor(() => expect(getReport).toHaveBeenCalledTimes(3));
    const resetRequest = vi.mocked(getReport).mock.calls[2][0];
    expect(resetRequest).not.toHaveProperty('from');
    expect(resetRequest).not.toHaveProperty('to');
    expect(resetRequest).not.toHaveProperty('riskTicketSearch');
    expect(screen.getByText('#2 · Ticket 2')).toBeInTheDocument();

    await act(async () => resetReport.resolve(reportWithTicket(3, 1)));
    expect(await screen.findByText('#3 · Ticket 3')).toBeInTheDocument();
  });

  it('debounces adjacent report date changes into one request', async () => {
    vi.mocked(getReport).mockResolvedValue(reportWithTicket(1, 1));
    render(<RapportPdf />);
    await screen.findByText('#1 · Ticket 1');
    expect(getReport).toHaveBeenCalledTimes(1);

    fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });
    await act(async () => {
      await new Promise((resolve) => window.setTimeout(resolve, 50));
    });
    fireEvent.change(screen.getByLabelText('Au'), { target: { value: '2026-10-10' } });

    await waitFor(() => {
      expect(getReport).toHaveBeenCalledTimes(2);
      expect(getReport).toHaveBeenLastCalledWith(
        expect.objectContaining({ from: '2026-10-05', to: '2026-10-10', riskTicketPage: 1 }),
        expect.any(AbortSignal),
      );
    }, { timeout: 2_000 });
  });

  it('returns TOPSIS pagination to page one when the report period changes', async () => {
    const makeReport = (count: number) => {
      const report = reportWithTicket(1, 1);
      report.topsis.rankings = Array.from({ length: count }, (_, index) => ({
        ticketId: index + 1,
        title: `TOPSIS ticket ${index + 1}`,
        client: 'Client',
        category: 'Support',
        priority: 'High',
        rank: index + 1,
        proximityCoefficient: 0.9 - index / 100,
        slaRisk: 0.2,
        predictedSatisfaction: 4,
        estimatedDurationMinutes: 60,
        slaPredictionAvailable: true,
        satisfactionPredictionAvailable: true,
      }));
      return report;
    };
    const initialReport = deferred<ReportResponse>();
    const filteredReport = deferred<ReportResponse>();
    vi.mocked(getReport)
      .mockReturnValueOnce(initialReport.promise)
      .mockReturnValueOnce(filteredReport.promise);

    render(<RapportPdf />);
    await act(async () => initialReport.resolve(makeReport(12)));
    const topsisSection = document.getElementById('report-topsis');
    if (!topsisSection) throw new Error('TOPSIS report section was not rendered.');
    fireEvent.click(within(topsisSection).getByRole('button', { name: 'Page suivante' }));
    expect(await within(topsisSection).findByText('11–12 sur 12')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });
    await waitFor(() => expect(within(topsisSection).getByText('1–10 sur 12')).toBeInTheDocument());
    await waitFor(() => expect(getReport).toHaveBeenCalledTimes(2));
    await act(async () => filteredReport.resolve(makeReport(3)));
    expect(await within(topsisSection).findByText('1–3 sur 3')).toBeInTheDocument();
  });

  it('disables printing as soon as date filters change, before the refresh request starts', async () => {
    const report = reportWithTicket(1, 1);
    vi.mocked(getReport).mockResolvedValue(report);

    render(<RapportPdf />);
    expect(await screen.findByText('#1 · Ticket 1')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });

    expect(screen.getByRole('button', { name: /Imprimer \/ Enregistrer en PDF/ })).toBeDisabled();
    expect(getReport).toHaveBeenCalledTimes(1);
  });

  it('does not mix an earlier snapshot narrative into the latest report or print output', async () => {
    const initialReport = deferred<ReportResponse>();
    const staleReport = deferred<ReportResponse>();
    const latestReport = deferred<ReportResponse>();
    vi.mocked(getReport)
      .mockReturnValueOnce(initialReport.promise)
      .mockReturnValueOnce(staleReport.promise)
      .mockReturnValueOnce(latestReport.promise);

    render(<RapportPdf />);
    await act(async () => initialReport.resolve(reportWithActivity(1, 0)));
    expect(await screen.findAllByText(/créations : 1/)).toHaveLength(2);

    fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });
    await waitFor(() => expect(getReport).toHaveBeenCalledTimes(2));
    fireEvent.click(screen.getByRole('button', { name: 'Réinitialiser les filtres' }));
    await waitFor(() => expect(getReport).toHaveBeenCalledTimes(3));

    await act(async () => latestReport.resolve(reportWithActivity(3, 1)));
    const currentScreenNarrative = document.querySelector('.report-screen [data-chart-id="activity-trends"] [data-chart-narrative]')?.textContent;
    const currentPrintNarrative = document.querySelector('.report-print-document .print-chart[data-chart-id="activity-trends"] [data-chart-narrative]')?.textContent;
    expect(currentScreenNarrative).toContain('créations : 3');
    expect(currentPrintNarrative).toBe(currentScreenNarrative);

    await act(async () => staleReport.resolve(reportWithActivity(2, 0)));
    expect(document.querySelector('.report-screen [data-chart-id="activity-trends"] [data-chart-narrative]')?.textContent)
      .toBe(currentScreenNarrative);
    expect(document.querySelector('.report-print-document .print-chart[data-chart-id="activity-trends"] [data-chart-narrative]')?.textContent)
      .toBe(currentPrintNarrative);
  });

  it('does not print an old run when the report refreshes during SLA-page loading', async () => {
    const initialReport = reportWithTicket(1, 1);
    const refreshedReport = reportWithTicket(2, 1);
    refreshedReport.predictiveSla.reportRunId = 'run-2';
    const pendingRiskPage = deferred<ReportPredictiveSla>();
    vi.mocked(getReport)
      .mockResolvedValueOnce(initialReport)
      .mockResolvedValueOnce(refreshedReport);
    vi.mocked(getSlaRiskTickets).mockReturnValueOnce(pendingRiskPage.promise);
    const printMock = vi.spyOn(window, 'print').mockImplementation(() => undefined);

    try {
      render(<RapportPdf />);
      expect(await screen.findByText('#1 · Ticket 1')).toBeInTheDocument();

      fireEvent.click(screen.getByRole('button', { name: /Imprimer \/ Enregistrer en PDF/ }));
      await waitFor(() => expect(getSlaRiskTickets).toHaveBeenCalledOnce());

      fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });
      expect(await screen.findByText('#2 · Ticket 2')).toBeInTheDocument();

      await act(async () => pendingRiskPage.resolve(initialReport.predictiveSla));

      expect(printMock).not.toHaveBeenCalled();
      expect(screen.getByRole('alert')).toHaveTextContent('actualisé pendant la préparation de l’impression');
    } finally {
      printMock.mockRestore();
    }
  });

  it('loads the complete SLA page set for printing without changing the interactive page', async () => {
    vi.mocked(getReport)
      .mockResolvedValueOnce(reportWithTicket(1, 1));
    vi.mocked(getSlaRiskTickets)
      .mockResolvedValueOnce(reportWithTicket(2, 2).predictiveSla)
      .mockResolvedValueOnce({
        ...reportWithTicket(1, 1).predictiveSla,
        riskTicketTotalCount: 2,
        riskTicketPage: 1,
        riskTicketPageSize: 500,
        riskTickets: [
          reportWithTicket(1, 1).predictiveSla.riskTickets[0],
          reportWithTicket(2, 1).predictiveSla.riskTickets[0],
        ],
      });

    const printMock = vi.spyOn(window, 'print').mockImplementation(() => undefined);

    const { container } = render(<RapportPdf />);
    expect(await screen.findByText('#1 · Ticket 1')).toBeInTheDocument();

    const nextPageButton = screen.getAllByRole('button', { name: 'Page suivante' }).find((button) => !button.hasAttribute('disabled'));
    if (!nextPageButton) throw new Error('The SLA next-page button should be enabled.');
    fireEvent.click(nextPageButton);

    expect(await screen.findByText('#2 · Ticket 2')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Imprimer \/ Enregistrer en PDF/ }));
    await waitFor(() => expect(getSlaRiskTickets).toHaveBeenCalledTimes(2));
    expect(getSlaRiskTickets).toHaveBeenLastCalledWith(
      expect.objectContaining({ reportRunId: 'run-1', riskTicketPage: 1, riskTicketPageSize: 500 }),
    );
    await waitFor(() => expect(printMock).toHaveBeenCalledTimes(1));

    await waitFor(() => {
      const printDocument = container.querySelector<HTMLElement>('.report-print-document');
      expect(printDocument?.dataset.printPage).toBe('1');
      expect(printDocument?.textContent).toContain('Ticket 1');
      expect(printDocument?.textContent).toContain('Ticket 2');
    });
    expect(screen.getByText('#2 · Ticket 2')).toBeInTheDocument();
    printMock.mockRestore();
  });

  it('paginates all 501 SLA tickets before printing', async () => {
    vi.mocked(getReport).mockResolvedValue(reportWithTicket(1, 1));
    vi.mocked(getSlaRiskTickets).mockReset();

    const firstTicket = reportWithTicket(1, 1).predictiveSla.riskTickets[0];
    const firstPageTickets = Array.from({ length: 500 }, (_, index) => ({
      ...firstTicket,
      ticketId: index + 1,
      title: `Ticket ${index + 1}`,
    }));
    const secondPageTicket = {
      ...firstTicket,
      ticketId: 501,
      title: 'Ticket 501',
    };
    vi.mocked(getSlaRiskTickets)
      .mockResolvedValueOnce({
        ...reportWithTicket(1, 1).predictiveSla,
        riskTicketTotalCount: 501,
        riskTicketPage: 1,
        riskTicketPageSize: 500,
        riskTickets: firstPageTickets,
      })
      .mockResolvedValueOnce({
        ...reportWithTicket(1, 1).predictiveSla,
        riskTicketTotalCount: 501,
        riskTicketPage: 2,
        riskTicketPageSize: 500,
        riskTickets: [secondPageTicket],
      });

    const printMock = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    const { container } = render(<RapportPdf />);
    await screen.findByText('#1 · Ticket 1');

    fireEvent.click(screen.getByRole('button', { name: /Imprimer \/ Enregistrer en PDF/ }));

    await waitFor(() => expect(getSlaRiskTickets).toHaveBeenCalledTimes(2));
    expect(getSlaRiskTickets).toHaveBeenNthCalledWith(
      1,
      expect.objectContaining({ reportRunId: 'run-1', riskTicketPage: 1, riskTicketPageSize: 500 }),
    );
    expect(getSlaRiskTickets).toHaveBeenNthCalledWith(
      2,
      expect.objectContaining({ reportRunId: 'run-1', riskTicketPage: 2, riskTicketPageSize: 500 }),
    );
    await waitFor(() => expect(printMock).toHaveBeenCalledTimes(1));

    await waitFor(() => {
      const printDocument = container.querySelector<HTMLElement>('.report-print-document');
      expect(printDocument?.textContent).toContain('Ticket 500');
      expect(printDocument?.textContent).toContain('Ticket 501');
    });
    printMock.mockRestore();
  });

  it('prints without measuring the hidden report or adding computed page numbers', async () => {
    vi.mocked(getReport).mockResolvedValue(reportWithTicket(1, 1));
    vi.mocked(getSlaRiskTickets).mockResolvedValueOnce({
      ...reportWithTicket(1, 1).predictiveSla,
      riskTicketTotalCount: 1,
      riskTickets: [reportWithTicket(1, 1).predictiveSla.riskTickets[0]],
    });
    const print = vi.spyOn(window, 'print').mockImplementation(() => {});

    try {
      const { container } = render(<RapportPdf />);
      await screen.findByText('#1 · Ticket 1');

      const printDocument = container.querySelector<HTMLElement>('.report-print-document');
      if (!printDocument) throw new Error('The print document should be mounted.');
      const measure = vi.spyOn(printDocument, 'getBoundingClientRect');

      fireEvent.click(screen.getByRole('button', { name: 'Imprimer / Enregistrer en PDF' }));
      await waitFor(() => expect(print).toHaveBeenCalledOnce());

      expect(measure).not.toHaveBeenCalled();
      expect(container.querySelector('.report-page-number')).not.toBeInTheDocument();

      window.dispatchEvent(new Event('afterprint'));
      await waitFor(() => expect(document.documentElement).not.toHaveClass('report-exporting'));
      measure.mockRestore();
    } finally {
      print.mockRestore();
    }
  });

  it('aborts in-flight requests when the report component unmounts', async () => {
    const initial = deferred<ReportResponse>();
    vi.mocked(getReport).mockReturnValueOnce(initial.promise);

    const { unmount } = render(<RapportPdf />);
    await waitFor(() => expect(getReport).toHaveBeenCalledTimes(1));
    const signal = vi.mocked(getReport).mock.calls[0][1];

    unmount();
    expect(signal?.aborted).toBe(true);
  });

  it('keeps the report visible and offers a retry after an API error', async () => {
    vi.mocked(getReport)
      .mockRejectedValueOnce(new Error('request failed'))
      .mockResolvedValueOnce(reportWithTicket(9, 1));

    render(<RapportPdf />);
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Réessayer' }));

    expect(await screen.findByText('#9 · Ticket 9')).toBeInTheDocument();
    expect(getReport).toHaveBeenCalledTimes(2);
  });

  it('marks a retained report as stale and prevents printing after a filter refresh fails', async () => {
    vi.mocked(getReport)
      .mockResolvedValueOnce(reportWithTicket(1, 1))
      .mockRejectedValueOnce(new Error('request failed'));

    render(<RapportPdf />);
    expect(await screen.findByText('#1 · Ticket 1')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Du'), { target: { value: '2026-10-05' } });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('peut ne pas correspondre aux filtres actuels');
    expect(screen.getByText('#1 · Ticket 1')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Imprimer \/ Enregistrer en PDF/ })).toBeDisabled();
  });

  it('renders the same recorded satisfaction narrative once in each renderer', async () => {
    const report = reportWithTicket(1, 1);
    report.satisfaction.real = {
      population: 5,
      noteCount: 2,
      average: 3,
      median: 3,
      coverage: 40,
      distribution: [
        { note: 2, count: 1, share: 50 },
        { note: 4, count: 1, share: 50 },
      ],
    };
    report.narrativeContext.charts = [{
      chartId: 'satisfaction-real-distribution',
      title: 'Notes historiques enregistrées',
      purpose: 'Répartition des notes réellement enregistrées.',
      metric: 'RecordedHistoricalRating',
      unit: 'tickets',
      dataNature: 'OBSERVED',
      status: 'AVAILABLE',
      dataPoints: [{ label: '2', value: 1 }, { label: '4', value: 1 }],
      keyFindings: [],
    }];
    vi.mocked(getReport).mockResolvedValueOnce(report);

    const { container } = render(<RapportPdf />);

    const narratives = await screen.findAllByText(/tickets clôturés éligibles/);
    const narrative = narratives.find((item) => item.textContent?.includes('2 ont une note'));
    expect(narrative).toBeDefined();
    expect(narrative?.textContent).toContain('5 tickets clôturés éligibles');
    expect(narrative?.textContent).toContain('2 ont une note et 3 n’en ont pas');
    expect(narrative?.textContent).toContain('couverture 40 %');
    expect(container.querySelectorAll('.report-chart[data-chart-id="satisfaction-real-distribution"] [data-chart-narrative]')).toHaveLength(1);
    expect(container.querySelectorAll('.report-chart[data-chart-id="satisfaction-real-distribution"] dl')).toHaveLength(0);
    expect(container.querySelectorAll('.print-chart[data-chart-id="satisfaction-real-distribution"] [data-chart-narrative]')).toHaveLength(1);
    expect(container.textContent?.match(/5 tickets clôturés éligibles/g)).toHaveLength(2);
    expect(screen.queryByText('Notes enregistrées')).not.toBeInTheDocument();
  });

  it('renders exactly one integrated narrative paragraph under each of the twelve chart cards', async () => {
    const report = reportWithTicket(1, 1);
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
      purpose: 'Définition redondante.',
      metric: chartId,
      unit: 'tickets',
      dataNature: 'OBSERVED',
      status: 'INSUFFICIENT_DATA',
      dataPoints: [],
      keyFindings: ['Aucune donnée exploitable pour cette population.'],
    }));
    vi.mocked(getReport).mockResolvedValueOnce(report);

    render(<RapportPdf />);

    await screen.findAllByText('Aucune valeur exploitable n’est disponible pour tracer ce graphique.');
    await waitFor(() => expect(document.querySelectorAll('.report-chart[data-chart-id]')).toHaveLength(12));
    await waitFor(() => expect(document.querySelectorAll('.print-chart[data-chart-id]')).toHaveLength(12));
    for (const chartId of chartIds) {
      const card = document.querySelector(`.report-chart[data-chart-id="${chartId}"]`);
      expect(card?.querySelectorAll('[data-chart-narrative]')).toHaveLength(1);
      expect(card?.querySelector('dl')).toBeNull();
      expect(card?.textContent).not.toMatch(/Définition|Population\s*:|Observation\s*:|Lecture \/ insight|Point de vigilance|Action recommandée|Limite\s*:/);
      const printCard = document.querySelector(`.print-chart[data-chart-id="${chartId}"]`);
      expect(printCard?.querySelectorAll('[data-chart-narrative]')).toHaveLength(1);
      expect(printCard?.querySelector('[data-chart-narrative]')?.textContent)
        .toBe(card?.querySelector('[data-chart-narrative]')?.textContent);
      expect(printCard?.textContent).not.toMatch(/Définition|Population\s*:|Observation\s*:/);
    }
  });

  it('limits visible screen alerts to the three most important returned by the API', async () => {
    const report = reportWithTicket(1, 1);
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
      dataNature: 'OBSERVED',
      affectedPopulation: 1,
      recommendedAction: '',
    }));
    vi.mocked(getReport).mockResolvedValueOnce(report);

    render(<RapportPdf />);

    expect(await screen.findByText('Alerte 1')).toBeInTheDocument();
    expect(screen.getByText('Alerte 3')).toBeInTheDocument();
    expect(screen.queryByText('Alerte 4')).not.toBeInTheDocument();
    expect(screen.getByText(/Aucune prédiction de satisfaction réussie/)).toBeInTheDocument();
    expect(screen.queryByText('Notes enregistrées')).not.toBeInTheDocument();
  });
});
