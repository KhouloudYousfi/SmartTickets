import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import DashboardAnalytics, { AnimatedNumber } from '../pages/analytics/DashboardAnalytics';
import { getAnalyticsDashboard } from '../api/analyticsApi';
import { useDashboardRefresh } from '../hooks/useDashboardRefresh';
import type { AnalyticsDashboardResponse } from '../types/analytics';

vi.mock('../api/analyticsApi', () => ({
  getAnalyticsDashboard: vi.fn(),
}));

vi.mock('react-chartjs-2', () => ({
  Bar: () => <div data-testid="bar-chart" />,
  Chart: () => <div data-testid="chart" />,
  Doughnut: ({ updateMode, options }: { updateMode?: string; options?: { plugins?: { legend?: { position?: string } } } }) => (
    <div data-testid="doughnut-chart" data-update-mode={updateMode} data-legend-position={options?.plugins?.legend?.position} />
  ),
  Line: () => <div data-testid="line-chart" />,
}));

vi.mock('../components/analytics/useViewportVisible', () => ({
  useViewportVisible: () => ({ ref: { current: null }, visible: true }),
}));

const analyticsDashboard: AnalyticsDashboardResponse = {
  metadata: {
    lastUpdated: '2026-11-21T12:00:00Z',
    referenceTime: '2026-11-21T12:00:00Z',
    from: null,
    to: null,
    timezone: 'Africa/Tunis',
    dataScope: 'CURRENT_OPERATIONAL_DATA',
    filters: {},
  },
  kpis: {
    total: 1,
    active: 1,
    futureScheduled: 0,
    closed: 0,
    closureRate: null,
    unassignedActive: 1,
    criticalActive: 0,
    assignedActive: 0,
    resolutionMedianMinutes: null,
    agingMedianDays: null,
  },
  flow: [],
  workload: { agents: [], unassignedCount: 1, topNShare: 0 },
  distribution: { dimension: 'status', items: [] },
  distributions: { status: { dimension: 'status', items: [] } },
  aging: { count: 0, minDays: null, medianDays: null, p75Days: null, p95Days: null, maxDays: null },
  clients: { items: [], othersCount: 0, totalEligible: 0, topN: 5 },
  resolution: [],
  categoryPriority: { categories: [], priorities: [], cells: [] },
  insights: [],
  recommendations: [],
  dataQualityWarnings: [],
  report: {
    workload: { agents: [{ agentId: null, label: 'Non assigné', activeTickets: 1, closedTickets: 0 }] },
    contributions: [],
    sla: {
      compliantCount: 0,
      breachedCount: 0,
      totalEligibleTickets: 0,
      complianceRate: null,
      missingThresholdCount: 0,
      invalidThresholdCount: 0,
    },
    satisfaction: {
      real: { noteCount: 0, population: 0, coverage: null, average: null, median: null, distribution: [] },
    },
  },
};

function RefreshingKpi({ load }: { load: (signal: AbortSignal) => Promise<number> }) {
  const refresh = useDashboardRefresh(load, {
    refreshIntervalMs: 60_000,
    getErrorMessage: () => 'Réseau indisponible',
  });
  return (
    <div>
      <AnimatedNumber value={refresh.data} />
      {refresh.error && <span>{refresh.error}</span>}
      <button onClick={refresh.refresh}>Actualiser</button>
    </div>
  );
}

describe('AnimatedNumber', () => {
  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  describe('DashboardAnalytics', () => {
    it('describes closure figures as observed counts rather than individual capacity', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue(analyticsDashboard);
      render(<DashboardAnalytics />);

      expect(screen.queryByRole('button', { name: /Actualiser/i })).not.toBeInTheDocument();
      const heading = await screen.findByRole('heading', { name: 'Charge des tickets par agent' });
      const copy = heading.parentElement;
      expect(copy).toHaveTextContent('Actifs : instantané à la référence.');
      expect(copy).toHaveTextContent('Clôturés : tickets créés pendant la période et fermés avant la référence.');
      expect(copy).not.toHaveTextContent(/quelle capacité de clôture|productivité|charge de travail/i);
      expect(screen.getByTestId('workload-agent-chart')).toHaveClass('dashboard-chart-plot');
      const pilotageAnchors = [
        'analytics-period',
        'analytics-kpis',
        'analytics-activity',
        'analytics-portfolio-profile',
        'analytics-active-portfolio',
      ].map((id) => document.getElementById(id));
      expect(pilotageAnchors.every(Boolean)).toBe(true);
      for (let index = 1; index < pilotageAnchors.length; index += 1) {
        expect(pilotageAnchors[index - 1]!.compareDocumentPosition(pilotageAnchors[index]!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      }
      expect(document.getElementById('analytics-activity')?.contains(document.getElementById('analytics-trends'))).toBe(true);
      expect(document.getElementById('analytics-activity')?.contains(document.getElementById('analytics-workload'))).toBe(true);
      expect(document.getElementById('analytics-portfolio-profile')?.contains(document.getElementById('analytics-resolution-time'))).toBe(true);
      expect(document.getElementById('analytics-portfolio-profile')?.contains(document.getElementById('analytics-real-sla'))).toBe(true);
      const chartGrid = screen.getByTestId('dashboard-analytics-chart-grid');
      expect(chartGrid).toHaveClass('grid-cols-1');
      const workloadRow = heading.closest('section');
      const heatmapRow = screen.getByRole('heading', { name: 'Concentration des tickets par catégorie et priorité' }).closest('section');
      const categoryGroup = document.getElementById('analytics-category-priority');
      expect(workloadRow?.parentElement).toBe(document.getElementById('analytics-activity'));
      expect(heatmapRow?.parentElement).toBe(categoryGroup);
      expect(screen.getByRole('heading', { name: 'Contribution des catégories' }).closest('section')?.parentElement)
        .toBe(categoryGroup);
      for (const title of [
        'Flux des tickets : créations et clôtures',
        'Évolution du temps nécessaire pour résoudre les tickets',
      ]) {
        expect(screen.getByRole('heading', { name: title }).closest('section')).toHaveClass('xl:col-span-2');
      }
      const slaCard = screen.getByRole('heading', { name: 'SLA réel' }).closest('.dashboard-chart-card');
      const historicalSatisfactionCard = screen.getByRole('heading', { name: 'Satisfaction historique enregistrée' }).closest('.dashboard-chart-card');
      expect(slaCard?.parentElement).toHaveClass('grid-cols-1', 'xl:grid-cols-2');
      expect(historicalSatisfactionCard?.parentElement).toBe(slaCard?.parentElement);
      expect(slaCard?.parentElement?.parentElement).toHaveClass('h-full');
      expect(categoryGroup).toHaveClass('grid-cols-1', 'xl:grid-cols-2');
      const distributionCard = screen.getByRole('heading', { name: 'Répartition des tickets' }).closest('section');
      expect(distributionCard?.parentElement).toBe(categoryGroup);
      expect(distributionCard).not.toHaveClass('xl:col-span-2');
      const contributionHeading = screen.getByRole('heading', { name: 'Contribution des catégories' });
      const distributionHeading = screen.getByRole('heading', { name: 'Répartition des tickets' });
      const priorityHeading = screen.getByRole('heading', { name: 'Concentration des tickets par catégorie et priorité' });
      const resolutionHeading = screen.getByRole('heading', { name: 'Évolution du temps nécessaire pour résoudre les tickets' });
      expect(priorityHeading.compareDocumentPosition(contributionHeading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      expect(contributionHeading.compareDocumentPosition(resolutionHeading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      expect(contributionHeading.compareDocumentPosition(distributionHeading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      expect(document.getElementById('analytics-portfolio-sla-satisfaction')).toBeInTheDocument();
      const agingRow = screen.getByRole('heading', { name: 'Ancienneté des tickets actifs' }).closest('section');
      const clientsRow = screen.getByRole('heading', { name: 'Principaux clients par nombre de tickets actifs' }).closest('section');
      expect(document.getElementById('analytics-active-portfolio')).toHaveClass('grid-cols-1', 'xl:grid-cols-2');
      expect(agingRow?.parentElement).toBe(document.getElementById('analytics-active-portfolio'));
      expect(clientsRow?.parentElement).toBe(document.getElementById('analytics-active-portfolio'));
      expect(screen.getByText('Solde net = tickets créés − tickets clôturés sur la période. Il indique la variation du stock, pas le nombre total de tickets actifs.')).toBeInTheDocument();
      expect(screen.getByText(/Données à la référence du/)).toBeInTheDocument();
      expect(screen.queryByText(/UTC|Africa\/Tunis|heure de Tunis/)).not.toBeInTheDocument();
      const satisfaction = screen.getByRole('heading', { name: 'Satisfaction historique enregistrée' }).parentElement;
      expect(satisfaction).toHaveTextContent('Comment les notes historiques enregistrées se répartissent-elles entre les niveaux 1 à 5 ?');
      expect(satisfaction).toHaveTextContent('Aucune note réelle valide (1–5) n’est disponible');
    });

    it('surfaces data quality warnings returned by the API', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];
        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue({
        ...analyticsDashboard,
        dataQualityWarnings: [{
          code: 'INVALID_RESOLUTION_ROW',
          metric: 'CH-06',
          count: 2,
          scope: 'current request',
        }],
      });
      render(<DashboardAnalytics />);

      const warning = await screen.findByText('Avertissements sur la qualité des données');
      expect(warning.parentElement).toHaveAttribute('role', 'status');
      expect(warning.parentElement).toHaveTextContent('INVALID_RESOLUTION_ROW (CH-06) : 2 · current request');
    });

    it('explains that the last successful response remains visible after a refresh failure', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];
        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockClear();
      vi.mocked(getAnalyticsDashboard)
        .mockResolvedValueOnce(analyticsDashboard)
        .mockRejectedValueOnce(new Error('Network unavailable'));
      render(<DashboardAnalytics />);

      await screen.findByRole('heading', { name: 'Charge des tickets par agent' });
      fireEvent.change(screen.getByLabelText('Date de début'), { target: { value: '2020-01-01' } });

      expect(await screen.findByText(
        /Les dernières données valides restent affichées et peuvent ne pas correspondre aux filtres actuellement sélectionnés\./,
      )).toBeInTheDocument();
      expect(getAnalyticsDashboard).toHaveBeenLastCalledWith(
        expect.objectContaining({ from: '2020-01-01' }),
        expect.anything(),
      );
    });

    it('places related report donuts on one row with visible legends and filter fields', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];
        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue({
        ...analyticsDashboard,
        report: {
          ...analyticsDashboard.report!,
          satisfaction: {
            real: {
              ...analyticsDashboard.report!.satisfaction.real,
              noteCount: 2,
              population: 4,
              coverage: 0.5,
              average: 4.5,
              median: 4.5,
              distribution: [{ note: 4, count: 1 }, { note: 5, count: 1 }],
            },
          },
        },
      });
      render(<DashboardAnalytics />);

      const slaCard = (await screen.findByRole('heading', { name: 'SLA réel' })).closest('.dashboard-chart-card');
      const satisfactionCard = screen.getByRole('heading', { name: 'Satisfaction historique enregistrée' }).closest('.dashboard-chart-card');
      expect(slaCard?.parentElement).toHaveClass('grid-cols-1', 'xl:grid-cols-2');
      expect(satisfactionCard?.parentElement).toBe(slaCard?.parentElement);
      expect(slaCard!.compareDocumentPosition(satisfactionCard!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      for (const card of [slaCard, satisfactionCard]) {
        expect(card?.querySelector('[class*="h-[220px]"]')).toBeInTheDocument();
        expect(card?.querySelector('[data-testid="doughnut-chart"]')).toHaveAttribute('data-legend-position', 'right');
      }
      expect(screen.getByLabelText('Date de début')).toBeVisible();
      expect(screen.getByLabelText('Date de fin')).toBeVisible();
    });

    it('filters temporal charts with range sliders and period presets', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue({
        ...analyticsDashboard,
        flow: ['2026-01', '2026-02', '2026-03', '2026-04', '2026-05'].map((period) => ({
          period,
          createdCount: 2,
          closedCount: 1,
          netFlow: 1,
          closureRate: 50,
        })),
      });
      render(<DashboardAnalytics />);

      const [flowRange] = await screen.findAllByTestId('timeline-range-chart');
      expect(flowRange).toHaveAttribute('data-start-index', '0');
      expect(flowRange).toHaveAttribute('data-end-index', '4');
      fireEvent.click(within(flowRange).getByRole('button', { name: '3 mois' }));
      expect(flowRange).toHaveAttribute('data-start-index', '2');
      fireEvent.change(within(flowRange).getByRole('slider', { name: 'Début de période Flux des tickets' }), { target: { value: '3' } });
      expect(flowRange).toHaveAttribute('data-start-index', '3');
      fireEvent.click(within(flowRange).getByRole('button', { name: '1 an' }));
      expect(flowRange).toHaveAttribute('data-start-index', '0');
      expect(within(flowRange).queryByRole('button', { name: 'Tout' })).not.toBeInTheDocument();
      fireEvent.change(screen.getByLabelText('Date de début'), { target: { value: '2026-01-01' } });
      await waitFor(() => expect(getAnalyticsDashboard).toHaveBeenLastCalledWith(
        expect.objectContaining({ from: '2026-01-01', granularity: 'month' }),
        expect.anything(),
      ));
      expect(within(flowRange).getByRole('button', { name: '1 an' })).toBeInTheDocument();
    });

    it('requests a rolling twelve-month period ending in the current Tunisian month', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];
        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue(analyticsDashboard);
      render(<DashboardAnalytics />);

      await waitFor(() => expect(getAnalyticsDashboard).toHaveBeenCalled());
      const request = vi.mocked(getAnalyticsDashboard).mock.calls[0]?.[0];
      if (!request) throw new Error('The rolling analytics request was not created.');
      expect(request.granularity).toBe('month');
      expect(request.from).toMatch(/^\d{4}-\d{2}-01$/);
      expect(request.to).toMatch(/^\d{4}-\d{2}-\d{2}$/);
      expect(new Date(`${request.from}T00:00:00Z`).getUTCMonth())
        .toBe((new Date(`${request.to}T00:00:00Z`).getUTCMonth() + 1) % 12);
      expect(new Date(`${request.from}T00:00:00Z`).getUTCFullYear())
        .toBe(new Date(`${request.to}T00:00:00Z`).getUTCFullYear() - (new Date(`${request.to}T00:00:00Z`).getUTCMonth() === 11 ? 0 : 1));
    });

    it('combines snapshot active tickets with period closures by agent identity', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue({
        ...analyticsDashboard,
        workload: {
          agents: [
            { agentId: 1, label: 'Agent actif uniquement', count: 2, share: 66.7 },
            { agentId: 3, label: 'Agent mixte', count: 1, share: 33.3 },
          ],
          unassignedCount: 0,
          topNShare: 100,
        },
        report: {
          ...analyticsDashboard.report!,
          workload: {
            agents: [
              { agentId: 2, label: 'Agent clôturé uniquement', activeTickets: 0, closedTickets: 3 },
              { agentId: 3, label: 'Agent mixte', activeTickets: 99, closedTickets: 2 },
            ],
          },
        },
      });
      render(<DashboardAnalytics />);

      const chart = await screen.findByTestId('workload-agent-chart');
      expect(chart).toHaveAttribute(
        'data-labels',
        'Agent mixte|Agent clôturé uniquement|Agent actif uniquement',
      );
      expect(chart).toHaveAttribute('data-active-values', '1,0,2');
      expect(chart).toHaveAttribute('data-closed-values', '2,3,0');
      expect(screen.getByRole('option', { name: 'Agent clôturé uniquement' })).toBeInTheDocument();
    });

    it('keeps the full agent choices available after applying an agent filter', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      const allAgents = [
        { agentId: 1, label: 'Agent A', count: 2, share: 50 },
        { agentId: 2, label: 'Agent B', count: 2, share: 50 },
      ];
      const responseForAgent = (agentId?: number): AnalyticsDashboardResponse => {
        const agents = agentId === undefined
          ? allAgents
          : allAgents.filter((agent) => agent.agentId === agentId);
        const agentLabels = agents.map((agent) => ({
          agentId: agent.agentId,
          label: agent.label,
          activeTickets: agent.count,
          closedTickets: 0,
        }));
        return {
          ...analyticsDashboard,
          metadata: {
            ...analyticsDashboard.metadata,
            filters: { ...analyticsDashboard.metadata.filters, agentId: agentId?.toString() ?? null },
          },
          workload: { agents, unassignedCount: 0, topNShare: 100 },
          report: {
            ...analyticsDashboard.report!,
            workload: { agents: agentLabels },
          },
        };
      };
      vi.mocked(getAnalyticsDashboard).mockImplementation(async (request) =>
        responseForAgent(request?.agentId));
      render(<DashboardAnalytics />);

      const agentSelect = await screen.findByLabelText('Agent');
      expect(within(agentSelect).getByRole('option', { name: 'Agent A' })).toBeInTheDocument();
      expect(within(agentSelect).getByRole('option', { name: 'Agent B' })).toBeInTheDocument();

      fireEvent.change(agentSelect, { target: { value: '1' } });
      await waitFor(() => expect(getAnalyticsDashboard).toHaveBeenLastCalledWith(
        expect.objectContaining({ agentId: 1 }),
        expect.any(AbortSignal),
      ));
      expect(within(agentSelect).getByRole('option', { name: 'Agent B' })).toBeInTheDocument();

      fireEvent.change(agentSelect, { target: { value: '2' } });
      await waitFor(() => expect(getAnalyticsDashboard).toHaveBeenLastCalledWith(
        expect.objectContaining({ agentId: 2 }),
        expect.any(AbortSignal),
      ));
    });

    it('reports an incompatible workload response instead of merging missing IDs as unassigned', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue({
        ...analyticsDashboard,
        report: {
          ...analyticsDashboard.report!,
          workload: {
            agents: [
              { label: 'Agent legacy A', activeTickets: 0, closedTickets: 4 },
              { label: 'Agent legacy B', activeTickets: 0, closedTickets: 6 },
            ],
          },
        },
      });
      render(<DashboardAnalytics />);

      expect(await screen.findByRole('alert')).toHaveTextContent(
        'Certains agents ne peuvent pas être identifiés pour répartir les clôtures.',
      );
      const chart = await screen.findByTestId('workload-agent-chart');
      expect(chart).toHaveAttribute('data-closed-values', '');
      expect(screen.getByRole('heading', { name: 'Charge des tickets par agent' })).toBeInTheDocument();
    });

    it('keeps snapshot analytics visible when the selected creation cohort is empty', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue({
        ...analyticsDashboard,
        kpis: { ...analyticsDashboard.kpis, total: 0 },
      });
      render(<DashboardAnalytics />);

      expect(await screen.findByText('Tickets actifs')).toBeInTheDocument();
      expect(screen.queryByRole('heading', {
        name: 'Aucune donnée disponible pour les critères sélectionnés.',
      })).not.toBeInTheDocument();
    });

    it('updates the distribution total with the selected dimension and keeps other clients grouped', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue({
        ...analyticsDashboard,
        distribution: { dimension: 'status', items: [{ label: 'Ouvert', count: 4, percentage: 100 }] },
        distributions: {
          status: { dimension: 'status', items: [{ label: 'Ouvert', count: 4, percentage: 100 }] },
          priority: { dimension: 'priority', items: [
            { label: 'Haute', count: 4, percentage: 66.7 },
            { label: 'Basse', count: 2, percentage: 33.3 },
          ] },
        },
        clients: {
          items: [{ clientId: 1, label: 'Client principal', count: 3, share: 75 }, { clientId: 0, label: 'Autres', count: 1, share: 25 }],
          othersCount: 1,
          totalEligible: 4,
          topN: 1,
        },
      });
      render(<DashboardAnalytics />);

      expect(await screen.findByTestId('distribution-chart-data')).toHaveAttribute('data-total', '4');
      expect(screen.queryByRole('checkbox', { name: 'Autres' })).not.toBeInTheDocument();
      expect(screen.queryByText(/Tickets hors Top N regroupés dans « Autres »/)).not.toBeInTheDocument();

      fireEvent.change(screen.getByLabelText('Dimension'), { target: { value: 'priority' } });

      expect(await screen.findByRole('heading', { name: 'Répartition des tickets' })).toBeInTheDocument();
      expect(screen.getByLabelText('Dimension')).toHaveValue('priority');
      await waitFor(() => expect(screen.getByTestId('distribution-chart-data')).toHaveAttribute('data-total', '6'));
      expect(screen.getByTestId('distribution-chart-data').querySelector('[data-testid="doughnut-chart"]'))
        .toHaveAttribute('data-update-mode', 'none');
      await waitFor(() => expect(getAnalyticsDashboard).toHaveBeenLastCalledWith(
        expect.objectContaining({ distributionDimension: 'priority', includeOthers: true }),
        expect.anything(),
      ));

      fireEvent.change(screen.getByLabelText('Top N clients'), { target: { value: '150' } });
      await waitFor(() => expect(getAnalyticsDashboard).toHaveBeenLastCalledWith(
        expect.objectContaining({ topN: 100 }),
        expect.anything(),
      ));
      expect(screen.getByLabelText('Top N clients')).toHaveValue(100);
      fireEvent.click(screen.getByRole('button', { name: 'Réinitialiser les filtres du dashboard' }));
      await waitFor(() => expect(getAnalyticsDashboard).toHaveBeenLastCalledWith(
        expect.objectContaining({ distributionDimension: 'status', topN: 5, includeOthers: true }),
        expect.anything(),
      ));
      expect(screen.getByLabelText('Dimension')).toHaveValue('status');
      expect(screen.getByLabelText('Top N clients')).toHaveValue(5);
    });

    it('removes the in-card filter groups while keeping the distribution dimension selector', async () => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }));
      vi.stubGlobal('IntersectionObserver', class {
        readonly root = null;
        readonly rootMargin = '0px';
        readonly thresholds = [0];

        constructor(_callback: IntersectionObserverCallback) {}
        observe(_target: Element) {}
        unobserve(_target: Element) {}
        disconnect() {}
        takeRecords(): IntersectionObserverEntry[] { return []; }
      });
      vi.mocked(getAnalyticsDashboard).mockResolvedValue(analyticsDashboard);
      render(<DashboardAnalytics />);

      await screen.findByRole('heading', { name: 'Répartition des tickets' });
      expect(screen.queryByRole('group', { name: 'Filtres Statut' })).not.toBeInTheDocument();
      expect(screen.queryByRole('group', { name: 'Filtres Priorité' })).not.toBeInTheDocument();
      expect(screen.queryByRole('group', { name: 'Filtres Catégorie' })).not.toBeInTheDocument();
      expect(screen.getByLabelText('Dimension')).toHaveValue('status');
    });
  });

  it('does not restart unchanged values and animates changed values from the current display', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('matchMedia', () => ({ matches: false }));
    const requestFrame = vi.spyOn(window, 'requestAnimationFrame');
    const { rerender } = render(<AnimatedNumber value={10} suffix=" tickets" />);

    await act(async () => { vi.advanceTimersByTime(1_000); });
    expect(screen.getByText('10 tickets')).toBeInTheDocument();
    const completedAnimationFrames = requestFrame.mock.calls.length;

    rerender(<AnimatedNumber value={10} suffix=" tickets" />);
    expect(requestFrame).toHaveBeenCalledTimes(completedAnimationFrames);
    rerender(<AnimatedNumber value={10.01} suffix=" tickets" />);
    expect(requestFrame).toHaveBeenCalledTimes(completedAnimationFrames);

    rerender(<AnimatedNumber value={20} suffix=" tickets" />);
    await act(async () => { vi.advanceTimersByTime(350); });
    const intermediateValue = Number.parseFloat(
      screen.getByText(/tickets/).textContent?.match(/[\d,.]+/)?.[0]?.replace(',', '.') ?? '',
    );
    expect(intermediateValue).toBeGreaterThan(10);
    expect(intermediateValue).toBeLessThan(20);

    rerender(<AnimatedNumber value={20.01} suffix=" tickets" />);
    await act(async () => { vi.advanceTimersByTime(500); });
    expect(screen.getByText('20 tickets')).toBeInTheDocument();
  });

  it('keeps the last animated KPI value after a failed background refresh', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('matchMedia', () => ({ matches: false }));
    const load = vi.fn()
      .mockResolvedValueOnce(12)
      .mockRejectedValueOnce(new Error('offline'));
    render(<RefreshingKpi load={load} />);

    await act(async () => { await Promise.resolve(); });
    await act(async () => { vi.advanceTimersByTime(1_000); });
    expect(screen.getByText('12')).toBeInTheDocument();

    screen.getByRole('button', { name: 'Actualiser' }).click();
    await act(async () => { await Promise.resolve(); });

    expect(screen.getByText('12')).toBeInTheDocument();
    expect(screen.getByText('Réseau indisponible')).toBeInTheDocument();
  });
});
