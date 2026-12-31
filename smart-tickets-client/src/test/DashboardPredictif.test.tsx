import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import DashboardPredictif from '../pages/predictif/DashboardPredictif';
import { predictionsApi } from '../api/predictionsApi';
import type { DashboardPredictifDTO } from '../types/predictions';

vi.mock('../api/predictionsApi', () => ({
  predictionsApi: {
    getDashboard: vi.fn(),
    trainAll: vi.fn(),
    trainSpecific: vi.fn(),
  },
}));

const dashboard: DashboardPredictifDTO = {
  population: {
    totalOpenTickets: 10,
    fullyAnalyzedTickets: 8,
    slaPredictionsSucceeded: 9,
    slaPredictionsFailed: 1,
    slaPredictionsOutOfDomain: 0,
    satisfactionPredictionsSucceeded: 8,
    satisfactionPredictionsFailed: 2,
    incompletePredictionTickets: 2,
    slaCoverage: 90,
    satisfactionCoverage: 80,
    combinedCoverage: 80,
  },
  kpis: {
    ticketsAnalyzed: 8,
    highOrCriticalSlaRisk: 3,
    criticalSlaRisk: 1,
    alreadyOverdueSlaTickets: 0,
    averagePredictedSatisfaction: 2.8,
    predictedUnfavorableSatisfaction: 4,
    combinedPredictionCoverage: 80,
  },
  slaDistribution: [
    { label: 'Faible', count: 6, percentage: 66.7 },
    { label: 'Modéré', count: 1, percentage: 11.1 },
    { label: 'Élevé', count: 1, percentage: 11.1 },
    { label: 'Critique', count: 1, percentage: 11.1 },
  ],
  satisfactionDistribution: [
    { label: 'Très satisfait', count: 0, percentage: 0 },
    { label: 'Satisfait', count: 0, percentage: 0 },
    { label: 'Neutre', count: 8, percentage: 100 },
    { label: 'Insatisfait', count: 0, percentage: 0 },
    { label: 'Très insatisfait', count: 0, percentage: 0 },
  ],
  agentRiskAggregations: [{ agentName: 'Agent A', analyzedCount: 8, riskCount: 3, alreadyOverdueCount: 0, riskRate: 37.5, slaExposureRate: 37.5, criticalCount: 1, isSmallSample: true }],
  agentSatisfactionAggregations: [{ agentName: 'Agent A', analyzedCount: 8, unfavorableCount: 4, unfavorableRate: 50, averagePredictedSatisfaction: 2.8, isSmallSample: true }],
  categoryRiskAggregations: [],
  urgencyBuckets: [],
  categorySatisfactionAggregations: [],
  doubleRiskAggregations: [],
  riskCombinations: [{ label: 'SLA élevé + satisfaction faible', count: 2, percentage: 25 }],
  scatter: { totalAvailable: 2, returnedCount: 1, points: [{ ticketId: 1, clientName: 'Client', agentName: 'Agent A', slaRiskScore: 0.9, slaRiskLevel: 3, predictedSatisfaction: 2, predictedSatisfactionLevel: 0, isDoubleRisk: true }] },
  topSlaTickets: [{ ticketId: 1, titreTicket: 'SLA urgent', nomClient: 'Client', categorie: 'Réseau', risqueSla: 0.9, niveauRisque: 3, slaAlreadyOverdue: false, slaBreachObserved: null, rank: 1 }],
  topSatisfactionTickets: [{ ticketId: 2, titreTicket: 'Client insatisfait', nomClient: 'Client B', categorie: 'Logiciel', satisfactionPredite: 1.8, niveauSatisfaction: 0, rank: 1 }],
  topPrioritaires: [{
    ticketId: 3,
    titreTicket: 'Top priorité',
    statut: 'Ouvert',
    priorite: 'High',
    nomClient: 'Client C',
    dureeEstimeeMinutes: 90,
    risqueSla: 0.8,
    satisfaction: 2.5,
    slaPredictionAvailable: true,
    satisfactionPredictionAvailable: true,
    slaAlreadyOverdue: false,
    categorie: 'Support',
    secteur: 'IT',
    closenessCoefficient: 0.87,
    rank: 1,
    timestamp: '2026-09-08T23:00:00Z',
  }],
  topPrioritairesNonClasses: [],
  modelMetrics: { slaModelLoaded: true, satisfactionModelLoaded: true, lastTrainingDate: null, totalPredictions: 18, models: {} },
  generatedAt: '2026-09-08T23:00:00Z',
  ticketsOuverts: 10,
  ticketsRisqueSlaEleve: 3,
  satisfactionMoyennePredite: 2.8,
  ticketsAnalysesPourSla: 9,
  couvertureSla: 0.9,
  echantillonSlaTronque: true,
};

function renderDashboard() {
  return render(<DashboardPredictif />);
}

describe('DashboardPredictif', () => {
  beforeEach(() => vi.clearAllMocks());

  it('shows TOPSIS tickets with unavailable duration separately from ranked tickets', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      topPrioritairesNonClasses: [{
        ticketId: 99,
        reference: 'ST-99',
        titreTicket: 'Durée inconnue',
        nomClient: 'Client',
        priorite: 'High',
        reason: 'Durée estimée indisponible',
      }],
    });

    renderDashboard();

    const section = (await screen.findByRole('heading', { name: 'Tickets non classés — durée estimée indisponible' })).closest('section');
    expect(section).not.toBeNull();
    const table = within(section as HTMLElement).getByRole('table');
    expect(within(table).getByText('Durée estimée indisponible')).toBeInTheDocument();
    expect(within(table).queryByText('Rang')).not.toBeInTheDocument();
    expect(within(table).queryByText('Score TOPSIS')).not.toBeInTheDocument();
  });

  it('shows all selected top-N agent labels in fixed-size predictive charts', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      agentRiskAggregations: Array.from({ length: 7 }, (_, index) => ({
        agentName: `Agent ${index + 1}`,
        analyzedCount: 10,
        riskCount: 7 - index,
        alreadyOverdueCount: 0,
        riskRate: (7 - index) * 10,
        slaExposureRate: (7 - index) * 10,
        criticalCount: 0,
        isSmallSample: false,
      })),
      agentSatisfactionAggregations: Array.from({ length: 7 }, (_, index) => ({
        agentName: `Agent ${index + 1}`,
        analyzedCount: 10,
        unfavorableCount: index + 1,
        unfavorableRate: (index + 1) * 10,
        averagePredictedSatisfaction: 4 - index * 0.2,
        isSmallSample: false,
      })),
    });
    renderDashboard();

    await screen.findByRole('heading', { name: "Taux d'insatisfaction prédit par agent" });
    fireEvent.change(screen.getByLabelText('Top N satisfaction prédite par agent'), { target: { value: '7' } });

    expect(screen.getByTestId('predictive-agent-satisfaction-chart')).toHaveAttribute(
      'data-labels',
      'Agent 7|Agent 6|Agent 5|Agent 4|Agent 3|Agent 2|Agent 1',
    );
    expect(screen.getByTestId('predictive-agent-satisfaction-chart').closest('.glass-panel')?.querySelector('.dashboard-chart-plot'))
      .toBeInTheDocument();
  });

  it('affiche les KPI du nouveau contrat et les données partielles', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue(dashboard);
    renderDashboard();

    expect(await screen.findByText('Tickets ouverts évalués')).toBeInTheDocument();
    expect(screen.getAllByText('Signal SLA par agent (%)')).toHaveLength(1);
    expect(screen.getAllByText("Taux d'insatisfaction prédit par agent")).toHaveLength(1);
    const analysisGroup = document.getElementById('predictive-analysis');
    expect(analysisGroup).toBeInTheDocument();
    for (const chartId of [
      'predictive-sla-distribution',
      'predictive-satisfaction-distribution',
      'predictive-sla-agent',
      'predictive-satisfaction-agent',
      'predictive-sla-category',
      'predictive-satisfaction-category',
      'predictive-satisfaction-sla',
      'predictive-risk-combinations',
    ]) {
      expect(analysisGroup?.contains(document.getElementById(chartId))).toBe(true);
    }
    for (const chartId of ['predictive-sla-distribution', 'predictive-sla-agent', 'predictive-sla-category']) {
      expect(document.getElementById('predictive-sla-group')?.contains(document.getElementById(chartId))).toBe(true);
    }
    for (const chartId of ['predictive-satisfaction-distribution', 'predictive-satisfaction-agent', 'predictive-satisfaction-category']) {
      expect(document.getElementById('predictive-satisfaction-group')?.contains(document.getElementById(chartId))).toBe(true);
    }
    const slaDistribution = document.getElementById('predictive-sla-distribution');
    const slaAgent = document.getElementById('predictive-sla-agent');
    const slaCategory = document.getElementById('predictive-sla-category');
    expect(slaDistribution?.parentElement?.parentElement).toHaveClass('grid-cols-1', 'xl:grid-cols-2');
    expect(slaCategory?.parentElement?.parentElement).toBe(slaDistribution?.parentElement?.parentElement);
    expect(slaAgent?.parentElement?.parentElement).toHaveClass('xl:col-span-2');
    expect(slaDistribution!.compareDocumentPosition(slaCategory!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(slaCategory!.compareDocumentPosition(slaAgent!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const satisfactionDistribution = document.getElementById('predictive-satisfaction-distribution');
    const satisfactionCategory = document.getElementById('predictive-satisfaction-category');
    const satisfactionAgent = document.getElementById('predictive-satisfaction-agent');
    expect(satisfactionDistribution?.parentElement?.parentElement).toHaveClass('grid-cols-1', 'xl:grid-cols-2');
    expect(satisfactionCategory?.parentElement?.parentElement).toBe(satisfactionDistribution?.parentElement?.parentElement);
    expect(satisfactionAgent?.parentElement?.parentElement).toHaveClass('xl:col-span-2');
    expect(satisfactionCategory!.compareDocumentPosition(satisfactionAgent!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const sectionTitle = screen.getByRole('heading', { name: 'Risque SLA futur' });
    expect(sectionTitle).toHaveClass('text-xs', 'font-semibold', 'uppercase', 'tracking-[.25em]', 'text-primary');
    expect(sectionTitle.textContent).toBe('Risque SLA futur');
    expect(sectionTitle.querySelector('svg')).toBeNull();
    expect(sectionTitle.previousElementSibling).toBeNull();
    expect(document.getElementById('predictive-cross-risk-group')?.contains(document.getElementById('predictive-satisfaction-sla'))).toBe(true);
    expect(document.getElementById('predictive-cross-risk-group')?.contains(document.getElementById('predictive-risk-combinations'))).toBe(true);
    const predictiveAnchors = ['predictive-kpis', 'predictive-analysis', 'predictive-tickets']
      .map((id) => document.getElementById(id));
    for (let index = 1; index < predictiveAnchors.length; index += 1) {
      expect(predictiveAnchors[index - 1]!.compareDocumentPosition(predictiveAnchors[index]!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    }
    expect(document.getElementById('predictive-models')).toBeNull();
    expect(screen.queryByText('Fiabilité des modèles')).not.toBeInTheDocument();
    for (const title of ['Signal SLA par agent (%)', "Taux d'insatisfaction prédit par agent"]) {
      const heading = screen.getByRole('heading', { name: title });
      expect(heading.closest('.glass-panel')?.querySelector('.dashboard-chart-plot')).toBeInTheDocument();
    }
    expect(screen.queryByText('Échantillon faible')).not.toBeInTheDocument();
    expect(screen.getByText('Risque critique')).toBeInTheDocument();
    expect(screen.getByText('Satisfaction moyenne prédite')).toBeInTheDocument();
    expect(screen.getByText('Insatisfaction prédite')).toBeInTheDocument();
    expect(screen.queryByText('Couverture des prédictions')).not.toBeInTheDocument();
    for (const label of ['Tickets ouverts évalués', 'Risque élevé/critique', 'Risque critique', 'Échéances SLA dépassées', 'Satisfaction moyenne prédite', 'Insatisfaction prédite']) {
      expect(screen.getByText(label).parentElement).toHaveClass('h-full', 'min-h-[112px]', 'sm:min-h-[130px]');
      expect(screen.getByText(label).parentElement).toHaveClass('p-3', 'sm:p-5');
      expect(screen.getByText(label).parentElement?.parentElement).toHaveClass('h-full');
    }
    expect(screen.getByText('Risque élevé/critique')).toBeInTheDocument();
    expect(screen.getByTestId('predictive-population-contract')).toHaveAttribute(
      'data-satisfaction-chart-colors',
      '#f05a28,#f05a28,#bd3e15,#9a3412,#7c2d12',
    );
    expect(screen.getByText('Dataset tronqué : 1 / 2 points affichés.')).toBeInTheDocument();
    expect(screen.getByText('Top 10 SLA — risques futurs et échéances dépassées')).toBeInTheDocument();
    expect(screen.getByText('Top 10 — scores prédits de satisfaction les plus faibles')).toBeInTheDocument();
    expect(screen.getByText('Top 10 Priorisation TOPSIS')).toBeInTheDocument();
    expect(screen.getByText('Top priorité')).toBeInTheDocument();
    expect(screen.getByText('Haute')).toBeInTheDocument();
    expect(screen.getByText('87.0%')).toBeInTheDocument();
    for (const question of [
      'Quel niveau de risque SLA est le plus fréquent ?',
      'Quel niveau est le plus souvent prédit ?',
      'Part du groupe avec un risque futur élevé/critique ou une échéance dépassée; une échéance passée ne confirme pas un retard réel.',
      'Part des prédictions de score inférieur à 2,5 parmi les tickets évalués par agent.',
      'Part du groupe avec un risque futur élevé/critique ou une échéance dépassée; une échéance passée ne confirme pas un retard réel.',
      'Moyenne des scores ML prédits, non des notes enregistrées.',
      'Le score ML de satisfaction et le risque SLA sont deux dimensions affichées séparément; ce graphique ne représente pas des notes réelles.',
      'Comptages combinant le risque SLA et les scores de satisfaction prédits, sans notes réelles.',
    ]) {
      expect(screen.getAllByText(question).length).toBeGreaterThan(0);
    }
    expect(screen.getByText('Combinaisons de risques')).toBeInTheDocument();
    expect(screen.getByText('33,3% des 9 prédictions futures réussies')).toBeInTheDocument();
    expect(screen.queryByText('Fiabilité des modèles')).not.toBeInTheDocument();
    expect(document.getElementById('predictive-models')).toBeNull();
    expect(predictionsApi.trainAll).not.toHaveBeenCalled();
    expect(predictionsApi.trainSpecific).not.toHaveBeenCalled();
    expect(predictionsApi.getDashboard).toHaveBeenCalledTimes(1);
  });

  it('ouvre le reçu du ticket depuis les lignes SLA, satisfaction et TOPSIS', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue(dashboard);
    renderDashboard();

    const slaTicketButton = await screen.findByRole('button', { name: 'Ouvrir les détails du ticket : SLA urgent' });
    const slaTicketRow = slaTicketButton.closest('tr');
    if (!slaTicketRow) throw new Error('SLA ticket row is missing from the dashboard table.');
    expect(slaTicketRow).toHaveTextContent('Critical');
    fireEvent.click(slaTicketRow.children[2]!);
    const slaDialog = screen.getByRole('dialog', { name: 'Détails du ticket à risque SLA' });
    expect(slaDialog).toHaveTextContent('Réseau');
    expect(slaDialog.querySelector('.priority-stamp')).toHaveTextContent('RISQUE · Critical');
    expect(slaDialog.querySelector('.priority-stamp')).toHaveStyle({ color: '#7c2d12' });

    fireEvent.click(screen.getByRole('button', { name: 'Fermer les détails' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Détails du ticket à risque SLA' })).not.toBeInTheDocument());
    fireEvent.click(screen.getByRole('button', { name: 'Ouvrir les détails du ticket : Client insatisfait' }));
    expect(screen.getByRole('dialog', { name: "Détails du ticket à risque d'insatisfaction" })).toHaveTextContent('1.8 / 5');

    fireEvent.click(screen.getByRole('button', { name: 'Fermer les détails' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: "Détails du ticket à risque d'insatisfaction" })).not.toBeInTheDocument());
    fireEvent.click(screen.getByRole('button', { name: 'Ouvrir les détails du ticket : Top priorité' }));
    expect(screen.getByRole('dialog', { name: 'Détails du ticket priorisé' })).toHaveTextContent('87.0%');
  });

  it.each([
    [0, 'Low', '#f05a28'],
    [1, 'Medium', '#d9481b'],
    [2, 'High', '#9a3412'],
    [3, 'Critical', '#7c2d12'],
  ] as const)('maps SLA risk enum %i to the %s label and color', async (level, label, color) => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      topSlaTickets: [{ ...dashboard.topSlaTickets[0]!, niveauRisque: level }],
    });
    renderDashboard();

    const button = await screen.findByRole('button', { name: 'Ouvrir les détails du ticket : SLA urgent' });
    expect(button.closest('tr')).toHaveTextContent(label);
    fireEvent.click(button);
    const badge = screen.getByRole('dialog', { name: 'Détails du ticket à risque SLA' }).querySelector('.priority-stamp');
    expect(badge).toHaveTextContent(`RISQUE · ${label}`);
    expect(badge).toHaveStyle({ color });
  });

  it('affiche le libellé du niveau plutôt que sa valeur enum numérique', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      topSatisfactionTickets: [{
        ...dashboard.topSatisfactionTickets[0]!,
        satisfactionPredite: 2.9,
        niveauSatisfaction: 1,
      }],
    });
    renderDashboard();

    const ticketScore = await screen.findByText('2.9/5');
    expect(ticketScore.closest('tr')?.lastElementChild).toHaveTextContent('Insatisfait');
  });

  it('affiche les KPI du contrat sans convertir une échéance passée en risque futur', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      population: {
        ...dashboard.population,
        totalOpenTickets: 250,
        slaPredictionsSucceeded: 52,
        slaPredictionsFailed: 0,
        slaCoverage: 20.8,
        satisfactionPredictionsSucceeded: 200,
        satisfactionPredictionsFailed: 50,
        satisfactionCoverage: 80,
      },
      satisfactionDistribution: [
        { label: 'Très satisfait', count: 0, percentage: 0 },
        { label: 'Satisfait', count: 0, percentage: 0 },
        { label: 'Neutre', count: 200, percentage: 100 },
        { label: 'Insatisfait', count: 0, percentage: 0 },
        { label: 'Très insatisfait', count: 0, percentage: 0 },
      ],
      kpis: {
        ...dashboard.kpis,
        ticketsAnalyzed: 250,
        highOrCriticalSlaRisk: 12,
        criticalSlaRisk: 1,
        alreadyOverdueSlaTickets: 198,
        averagePredictedSatisfaction: 4.04982,
        predictedUnfavorableSatisfaction: 1,
      },
      topSlaTickets: [
        {
          ticketId: 10,
          titreTicket: 'Already overdue ticket',
          nomClient: 'Client A',
          categorie: 'Support',
          risqueSla: null,
          niveauRisque: 3,
          slaAlreadyOverdue: true,
          slaBreachObserved: null,
          rank: 1,
        },
        {
          ticketId: 11,
          titreTicket: 'Future breach risk',
          nomClient: 'Client B',
          categorie: 'Support',
          risqueSla: 0.92,
          niveauRisque: 3,
          slaAlreadyOverdue: false,
          slaBreachObserved: null,
          rank: 2,
        },
      ],
    });
    renderDashboard();

    for (const [label, expected] of [
      ['Tickets ouverts évalués', '250'],
      ['Risque élevé/critique', '12'],
      ['Risque critique', '1'],
      ['Échéances SLA dépassées', '198'],
      ['Satisfaction moyenne prédite', '4.0/5'],
      ['Insatisfaction prédite', '1'],
    ]) {
      expect(await screen.findByText(label).then((element) => element.parentElement)).toHaveTextContent(expected);
    }
    expect(screen.getByText('Risque élevé/critique').parentElement).toHaveTextContent('23,1% des 52 prédictions futures réussies');
    expect(screen.getByText('Échéances SLA dépassées').parentElement).toHaveTextContent('198');
    expect(screen.getByText('Already overdue ticket').closest('tr')).toHaveTextContent('Non applicable');
    expect(screen.getByText('Échéance dépassée')).toBeInTheDocument();
    expect(screen.queryByText(/ont déjà dépassé leur échéance SLA/)).not.toBeInTheDocument();
    expect(screen.getByText('Future breach risk').closest('tr')).toHaveTextContent('92.0%');
  });

  it('expose distinct dashboard populations and builds the SLA chart from 35 supported predictions', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      population: {
        ...dashboard.population,
        totalOpenTickets: 430,
        slaPredictionsSucceeded: 35,
        slaPredictionsFailed: 0,
        slaPredictionsOutOfDomain: 180,
        satisfactionPredictionsSucceeded: 430,
        satisfactionPredictionsFailed: 0,
        slaCoverage: 8.14,
        satisfactionCoverage: 100,
        combinedCoverage: 58.14,
      },
      kpis: {
        ...dashboard.kpis,
        ticketsAnalyzed: 430,
        alreadyOverdueSlaTickets: 215,
        combinedPredictionCoverage: 58.14,
      },
      slaDistribution: [
        { label: 'Faible', count: 5, percentage: 5 / 35 * 100 },
        { label: 'Modéré', count: 10, percentage: 10 / 35 * 100 },
        { label: 'Élevé', count: 12, percentage: 12 / 35 * 100 },
        { label: 'Critique', count: 8, percentage: 8 / 35 * 100 },
      ],
      satisfactionDistribution: [
        { label: 'Très satisfait', count: 0, percentage: 0 },
        { label: 'Satisfait', count: 329, percentage: 329 / 430 * 100 },
        { label: 'Neutre', count: 100, percentage: 100 / 430 * 100 },
        { label: 'Insatisfait', count: 1, percentage: 1 / 430 * 100 },
        { label: 'Très insatisfait', count: 0, percentage: 0 },
      ],
    });
    renderDashboard();

    const contract = await screen.findByTestId('predictive-population-contract');
    expect(contract).toHaveAttribute('data-open', '430');
    expect(contract).toHaveAttribute('data-sla-predictions', '35');
    expect(contract).toHaveAttribute('data-overdue', '215');
    expect(contract).toHaveAttribute('data-sla-out-of-domain', '180');
    expect(contract).toHaveAttribute('data-satisfaction-predictions', '430');
    expect(contract).toHaveAttribute('data-combined-coverage', '58.14');
    expect(contract).toHaveAttribute('data-sla-chart-total', '35');
    expect(contract).toHaveAttribute('data-sla-chart-label-count', '4');
    expect(contract).toHaveAttribute('data-sla-chart-value-count', '4');
    expect(contract).toHaveAttribute('data-sla-chart-values', '5,10,12,8');
    expect(contract).toHaveAttribute('data-satisfaction-chart-total', '430');
    expect(contract).toHaveAttribute('data-satisfaction-chart-label-count', '5');
    expect(contract).toHaveAttribute('data-satisfaction-chart-value-count', '5');
    expect(contract).toHaveAttribute('data-satisfaction-chart-values', '0,329,100,1,0');
    const slaChart = await screen.findByTestId('dashboard-sla-chart-data');
    const satisfactionChart = await screen.findByTestId('dashboard-satisfaction-chart-data');
    expect(slaChart).toHaveAttribute('data-source-count', '35');
    expect(slaChart).toHaveAttribute('data-total', '35');
    expect(slaChart).toHaveAttribute('data-label-count', '4');
    expect(slaChart).toHaveAttribute('data-value-count', '4');
    expect((slaChart.getAttribute('data-values') ?? '').split(',').reduce((total, value) => total + Number(value), 0)).toBe(35);
    expect(satisfactionChart).toHaveAttribute('data-source-count', '430');
    expect(satisfactionChart).toHaveAttribute('data-total', '430');
    expect(satisfactionChart).toHaveAttribute('data-label-count', '5');
    expect(satisfactionChart).toHaveAttribute('data-value-count', '5');
    expect((satisfactionChart.getAttribute('data-values') ?? '').split(',').reduce((total, value) => total + Number(value), 0)).toBe(430);
    expect(contract).toBeEmptyDOMElement();
    expect(await screen.findByRole('status')).toHaveTextContent('Hors domaine du modèle.');
    expect(screen.getByRole('status')).toHaveTextContent('aucune probabilité SLA ni aucun classement TOPSIS combiné');
  });

  it('gère une réponse vide sans recalculer ni planter', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      population: {
        ...dashboard.population,
        totalOpenTickets: 0,
        fullyAnalyzedTickets: 0,
        slaPredictionsSucceeded: 0,
        slaPredictionsFailed: 0,
        slaPredictionsOutOfDomain: 0,
        satisfactionPredictionsSucceeded: 0,
        satisfactionPredictionsFailed: 0,
        incompletePredictionTickets: 0,
        slaCoverage: 0,
        satisfactionCoverage: 0,
        combinedCoverage: 0,
      },
      kpis: { ...dashboard.kpis, averagePredictedSatisfaction: null },
      slaDistribution: [],
      satisfactionDistribution: [],
      agentRiskAggregations: [],
      agentSatisfactionAggregations: [],
      riskCombinations: [],
      scatter: { totalAvailable: 0, returnedCount: 0, points: [] },
      topSlaTickets: [],
      topSatisfactionTickets: [],
      topPrioritaires: [],
      topPrioritairesNonClasses: [],
    });

    renderDashboard();

    expect(await screen.findByText('Top 10 SLA — risques futurs et échéances dépassées')).toBeInTheDocument();
    expect(screen.getAllByText('Données insuffisantes').length).toBeGreaterThan(0);
    expect(screen.getByText('N/A')).toBeInTheDocument();
    expect(screen.getByText('Top 10 Priorisation TOPSIS')).toBeInTheDocument();
    expect(screen.getByText('Aucun ticket éligible au classement TOPSIS.')).toBeInTheDocument();
  });

  it('ignores model status details without triggering training', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue({
      ...dashboard,
      modelMetrics: {
        ...dashboard.modelMetrics,
        models: {
          SlaRisk: {
            isLoaded: false,
            qualityStatus: 'unknown',
            isStale: false,
            promotionDecision: 'unknown',
            groundTruthStatus: 'not_available',
          },
        },
      },
    });

    renderDashboard();

    expect(await screen.findByText('Tickets ouverts évalués')).toBeInTheDocument();
    expect(screen.queryByText('Modèle non chargé · Qualité non renseignée')).not.toBeInTheDocument();
    expect(screen.queryByText('Version à jour')).not.toBeInTheDocument();
    expect(predictionsApi.trainAll).not.toHaveBeenCalled();
    expect(predictionsApi.trainSpecific).not.toHaveBeenCalled();
  });

  it('omits redundant quick links while retaining the TOPSIS table', async () => {
    vi.mocked(predictionsApi.getDashboard).mockResolvedValue(dashboard);
    renderDashboard();

    expect(await screen.findByText('Tickets ouverts évalués')).toBeInTheDocument();
    expect(screen.queryByRole('navigation', { name: 'Accès rapide aux fonctionnalités' })).not.toBeInTheDocument();
    expect(screen.queryByText('Risques futurs et retards constatés')).not.toBeInTheDocument();
    expect(screen.queryByText('Prédictions et indicateurs disponibles')).not.toBeInTheDocument();
    expect(screen.queryByText('Classement déterministe des tickets')).not.toBeInTheDocument();
    expect(screen.queryByText('Analyse décisionnelle et export PDF')).not.toBeInTheDocument();
    expect(screen.queryByText('Aperçu des tickets prioritaires')).not.toBeInTheDocument();
    expect(screen.queryByText('Classement TOPSIS déterministe calculé par l’API.')).not.toBeInTheDocument();
    expect(screen.queryByText('Voir le classement')).not.toBeInTheDocument();
    expect(screen.getByText('Top priorité')).toBeInTheDocument();
    expect(screen.getByText('Top 10 Priorisation TOPSIS')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /entraîner|réentraîner/i })).not.toBeInTheDocument();
  });

});
