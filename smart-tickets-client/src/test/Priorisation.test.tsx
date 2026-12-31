import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter } from 'react-router-dom';
import Priorisation from '../pages/predictif/Priorisation';
import { predictionsApi } from '../api/predictionsApi';
import type { RankingResponse } from '../types/predictions';
import type { CriticalPriorityNotificationTicket } from '../types/slaPrediction';

vi.mock('../api/predictionsApi', () => ({
  predictionsApi: {
    getRanking: vi.fn(),
  },
}));

const rankings: RankingResponse[] = Array.from({ length: 120 }, (_, index) => ({
  ticketId: index + 1,
  reference: `ST-${index + 1}`,
  titreTicket: `Ticket ${index + 1}`,
  statut: 'Ouvert',
  priorite: index % 2 === 0 ? 'High' : 'Medium',
  nomClient: `Client ${index % 5}`,
  dureeEstimeeMinutes: 60 + index,
  tempsEcouleMinutes: 720,
  tempsAgentPrincipalMinutes: 34,
  slaHeuresRestantes: 6.5,
  agentPrincipal: 'Amina Ben Ali',
  risqueSla: index / 100,
  satisfaction: 3 + index / 100,
  slaPredictionAvailable: true,
  satisfactionPredictionAvailable: true,
  slaAlreadyOverdue: false,
  categorie: 'Support',
  secteur: 'IT',
  closenessCoefficient: (120 - index) / 120,
  rank: index + 1,
  timestamp: '2026-10-04T00:00:00Z',
}));

function renderPriorisation(notification?: CriticalPriorityNotificationTicket) {
  const initialEntry = notification
    ? { pathname: '/predictif/priorisation', state: { criticalNotification: notification } }
    : '/predictif/priorisation';
  return render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <Priorisation />
    </MemoryRouter>,
  );
}

describe('Priorisation', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  beforeEach(() => {
    vi.clearAllMocks();
    Object.defineProperty(window, 'matchMedia', {
      configurable: true,
      value: vi.fn(() => ({ matches: true })),
    });
    vi.mocked(predictionsApi.getRanking).mockResolvedValue({
      rankings,
      totalPopulation: rankings.length,
      eligibleForRanking: rankings.length,
      excludedCount: 0,
      exclusionReasons: {
        slaUnavailable: 0,
        satisfactionUnavailable: 0,
        invalidSlaProbability: 0,
        invalidSatisfactionScore: 0,
        estimatedDurationUnavailable: 0,
      },
      unrankedTickets: [],
    });
  });

  it('requests the complete ranking from the API', async () => {
    renderPriorisation();

    await screen.findByRole('table');

    expect(predictionsApi.getRanking).toHaveBeenCalledWith(0, expect.any(AbortSignal));
  });

  it('shows the four ranking KPIs with the complete decision-focused table', async () => {
    vi.mocked(predictionsApi.getRanking).mockResolvedValue({
      rankings: rankings.slice(0, 100),
      totalPopulation: 120,
      eligibleForRanking: 100,
      excludedCount: 20,
      exclusionReasons: {
        slaUnavailable: 20,
        satisfactionUnavailable: 0,
        invalidSlaProbability: 0,
        invalidSatisfactionScore: 0,
        estimatedDurationUnavailable: 0,
      },
      unrankedTickets: [],
    });

    renderPriorisation();
    const table = await screen.findByRole('table');

    for (const title of ['Synthèse de la priorisation', 'Ordre de traitement des tickets']) {
      const heading = screen.getByRole('heading', { name: title });
      expect(heading).toHaveClass('text-xs', 'font-semibold', 'uppercase', 'tracking-[.25em]', 'text-primary');
      expect(heading.textContent).toBe(title);
      expect(heading.querySelector('svg')).toBeNull();
    }
    expect(screen.queryByRole('columnheader', { name: 'Action' })).not.toBeInTheDocument();
    expect(await screen.findByText('Population')).toBeInTheDocument();
    expect(screen.getByText('Tickets critiques retournés')).toBeInTheDocument();
    expect(screen.getByText('Score TOPSIS moyen')).toBeInTheDocument();
    expect(screen.getByText('Score TOPSIS maximal')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByText('Population').closest('.glass-panel')).toHaveTextContent('120'));
    expect(screen.getByText('Tickets critiques retournés').closest('.glass-panel')).toHaveTextContent('0');
    expect(screen.getByText('Score TOPSIS moyen').closest('.glass-panel')).toHaveTextContent('58.7%');
    expect(screen.getByText('Score TOPSIS maximal').closest('.glass-panel')).toHaveTextContent('100.0%');
    for (const label of ['Population', 'Tickets critiques retournés', 'Score TOPSIS moyen', 'Score TOPSIS maximal']) {
      expect(screen.getByText(label).closest('.glass-panel')?.querySelector('svg')).toHaveClass('text-primary');
    }
    expect(screen.queryByText(/Classement limité par topN=50/)).not.toBeInTheDocument();

    const firstRow = within(table).getAllByRole('row')[1];
    expect(firstRow).toHaveTextContent('#1');
    expect(firstRow).toHaveTextContent('100.0%');
    expect(firstRow).toHaveTextContent('Haute');
    expect(screen.getByRole('option', { name: 'Haute' })).toHaveValue('High');
  });

  it('shows an empty eligible population without rendering zero as a ranking score', async () => {
    vi.mocked(predictionsApi.getRanking).mockResolvedValue({
      rankings: [],
      totalPopulation: 3,
      eligibleForRanking: 0,
      excludedCount: 3,
      exclusionReasons: {
        slaUnavailable: 3,
        satisfactionUnavailable: 0,
        invalidSlaProbability: 0,
        invalidSatisfactionScore: 0,
        estimatedDurationUnavailable: 0,
      },
      unrankedTickets: [],
    });

    renderPriorisation();

    expect(await screen.findByText('Aucun ticket éligible pour la priorisation.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByText('Population').closest('.glass-panel')).toHaveTextContent('3'));
    expect(screen.getByText('Score TOPSIS moyen').closest('.glass-panel')).toHaveTextContent('N/A');
    expect(screen.getByText('Score TOPSIS maximal').closest('.glass-panel')).toHaveTextContent('N/A');
  });

  it('paginates and searches across the complete ranking response', async () => {
    renderPriorisation();

    const table = await screen.findByRole('table');
    const visibleRows = () => within(table).getAllByRole('row').filter((row) => row.querySelector('td')).length;
    const pageSize = screen.getByRole('combobox', { name: 'Taille de page' });

    await waitFor(() => expect(visibleRows()).toBe(10));
    fireEvent.change(pageSize, { target: { value: '20' } });
    await waitFor(() => expect(visibleRows()).toBe(20));
    expect(screen.getByText('120 résultat(s) après filtre · sur 120 retourné(s) · page 1/6')).toBeInTheDocument();

    fireEvent.change(pageSize, { target: { value: '50' } });
    await waitFor(() => expect(visibleRows()).toBe(50));
    expect(screen.getByText('120 résultat(s) après filtre · sur 120 retourné(s) · page 1/3')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));
    fireEvent.click(screen.getByRole('button', { name: 'Page suivante' }));
    expect(within(table).getByText('Ticket 120')).toBeInTheDocument();

    const search = screen.getByPlaceholderText('Rechercher ticket, titre, client, priorité, statut, catégorie ou secteur...');
    fireEvent.change(search, { target: { value: 'Ticket 120' } });
    expect(await within(table).findByText('Ticket 120')).toBeInTheDocument();
    expect(screen.getByText('1 résultat(s) après filtre · sur 120 retourné(s) · page 1/1')).toBeInTheDocument();
  });

  it('sorts in both directions and resets the complete filter state', async () => {
    renderPriorisation();
    const table = await screen.findByRole('table');
    const firstRank = () => within(table).getAllByRole('row')[1]?.querySelector('td')?.textContent;

    fireEvent.change(screen.getByRole('combobox', { name: 'Trier par' }), { target: { value: 'rank' } });
    await waitFor(() => expect(firstRank()).toBe('#1'));
    fireEvent.change(screen.getByRole('combobox', { name: 'Ordre de tri' }), { target: { value: 'desc' } });
    await waitFor(() => expect(firstRank()).toBe('#120'));

    fireEvent.change(
      screen.getByPlaceholderText('Rechercher ticket, titre, client, priorité, statut, catégorie ou secteur...'),
      { target: { value: 'Ticket 120' } },
    );
    expect(await screen.findByText('1 résultat(s) après filtre · sur 120 retourné(s) · page 1/1')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Réinitialiser les filtres' }));

    await waitFor(() => expect(screen.getByText('120 résultat(s) après filtre · sur 120 retourné(s) · page 1/12')).toBeInTheDocument());
    expect(screen.getByRole('combobox', { name: 'Trier par' })).toHaveValue('score');
    expect(screen.getByRole('combobox', { name: 'Ordre de tri' })).toHaveValue('desc');
    expect(screen.getByRole('combobox', { name: 'Taille de page' })).toHaveValue('10');
  });

  it('searches with the displayed French priority label', async () => {
    renderPriorisation();
    await screen.findByRole('table');

    fireEvent.change(
      screen.getByPlaceholderText('Rechercher ticket, titre, client, priorité, statut, catégorie ou secteur...'),
      { target: { value: 'Haute' } },
    );

    expect(await screen.findByText('60 résultat(s) après filtre · sur 120 retourné(s) · page 1/6')).toBeInTheDocument();
  });

  it('uses urgency icons and opens the ticket details in a right-side panel', async () => {
    const user = userEvent.setup();
    renderPriorisation();

    const firstPriority = await screen.findByRole('button', { name: /1er prioritaire/ });
    expect(firstPriority).toHaveClass('priority-podium-card');
    expect(within(firstPriority).getByText('1er prioritaire')).toHaveClass('text-orange-300');
    const priorityIcon = firstPriority.querySelector('svg');
    expect(priorityIcon).toHaveAttribute('aria-hidden', 'true');
    expect(priorityIcon).toHaveClass('w-5', 'h-5');

    await user.click(firstPriority);

    const dialog = screen.getByRole('dialog', { name: 'Détails du ticket priorisé' });
    expect(dialog).toHaveClass('ticket-details-panel', 'max-w-xl', 'overflow-y-auto');
    expect(dialog.querySelector('.ticket-receipt')).not.toBeNull();
    expect(dialog.querySelector('.priority-stamp')).toHaveTextContent('Haute');
    expect(dialog.parentElement?.parentElement).toBe(document.body);
    expect(document.body.style.overflow).not.toBe('hidden');
  });

  it('shows ticket facts, SLA context, predictions, and the relative ranking score in the details panel', async () => {
    const unavailable: RankingResponse = {
      ...rankings[0],
      risqueSla: 0,
      satisfaction: 0,
      dureeEstimeeMinutes: 0,
      slaPredictionAvailable: false,
      satisfactionPredictionAvailable: false,
    };
    vi.mocked(predictionsApi.getRanking).mockResolvedValue({
      rankings: [unavailable],
      totalPopulation: 1,
      eligibleForRanking: 1,
      excludedCount: 0,
      exclusionReasons: {
        slaUnavailable: 0,
        satisfactionUnavailable: 0,
        invalidSlaProbability: 0,
        invalidSatisfactionScore: 0,
        estimatedDurationUnavailable: 0,
      },
      unrankedTickets: [],
    });

    renderPriorisation();
    const table = await screen.findByRole('table');
    const row = within(table).getByText('Ticket 1').closest('tr');
    if (!row) throw new Error('Ticket row is missing from the ranking table.');
    expect(within(row).getByText('0 min')).toBeInTheDocument();
    expect(within(row).getAllByText('N/A')).toHaveLength(2);

    fireEvent.click(row.children[2]!);
    const dialog = screen.getByRole('dialog', { name: 'Détails du ticket priorisé' });
    expect(dialog).toHaveTextContent('ST-1 · Rang TOPSIS #1');
    expect(dialog).toHaveTextContent('Ticket 1');
    expect(within(dialog).getByText('État').parentElement).toHaveTextContent('Ouvert');
    expect(within(dialog).getByText('Client').parentElement).toHaveTextContent('Client 0');
    expect(within(dialog).getByText('Agent responsable').parentElement).toHaveTextContent('Amina Ben Ali');
    expect(within(dialog).getByText('Temps écoulé depuis la création').parentElement).toHaveTextContent('12 h');
    expect(within(dialog).getByText('Catégorie').parentElement).toHaveTextContent('Support');
    expect(within(dialog).getByText('Secteur').parentElement).toHaveTextContent('IT');
    expect(within(dialog).getByText('Risque SLA estimé').parentElement).toHaveTextContent('N/A');
    expect(within(dialog).getByText('Temps SLA restant estimé').parentElement).toHaveTextContent('N/A');
    expect(within(dialog).getByText('Satisfaction prédite').parentElement).toHaveTextContent('N/A');
    expect(within(dialog).getByText('Score TOPSIS relatif').parentElement).toHaveTextContent('100.0%');
    expect(within(dialog).getByRole('progressbar', { name: 'Score TOPSIS relatif' })).toHaveAttribute('aria-valuenow', '100');
    expect(within(dialog).getByRole('progressbar', { name: 'Risque SLA estimé' })).not.toHaveAttribute('aria-valuenow');
    expect(within(dialog).getByRole('progressbar', { name: 'Satisfaction prédite' })).not.toHaveAttribute('aria-valuenow');
  });

  it('displays available SLA, satisfaction, and remaining-time predictions in the panel', async () => {
    const user = userEvent.setup();
    renderPriorisation();
    const table = await screen.findByRole('table');
    const row = within(table).getByText('Ticket 1').closest('tr');
    if (!row) throw new Error('Ticket row is missing from the ranking table.');

    await user.click(within(row).getByRole('button', { name: 'Ouvrir les détails du ticket ST-1' }));
    const dialog = screen.getByRole('dialog', { name: 'Détails du ticket priorisé' });
    expect(within(dialog).getByText('Risque SLA estimé').parentElement).toHaveTextContent('0.0%');
    expect(within(dialog).getByText('Temps SLA restant estimé').parentElement).toHaveTextContent('6 h 30 min');
    expect(within(dialog).getByText('Satisfaction prédite').parentElement).toHaveTextContent('3.0/5');
    expect(within(dialog).getByRole('progressbar', { name: 'Risque SLA estimé' })).toHaveAttribute('aria-valuenow', '0');
    expect(within(dialog).getByRole('progressbar', { name: 'Satisfaction prédite' })).toHaveAttribute('aria-valuenow', '60');
  });

  it('keeps details viewport-anchored when opened from a later ranking page', async () => {
    const user = userEvent.setup();
    renderPriorisation();
    const table = await screen.findByRole('table');

    await user.selectOptions(screen.getByRole('combobox', { name: 'Taille de page' }), '50');
    await user.click(screen.getByRole('button', { name: 'Page suivante' }));
    await user.click(screen.getByRole('button', { name: 'Page suivante' }));

    const lastRow = within(table).getByText('Ticket 120').closest('tr');
    if (!lastRow) throw new Error('Ticket 120 is missing from the last ranking page.');
    await user.click(within(lastRow).getByRole('button', { name: 'Ouvrir les détails du ticket ST-120' }));

    const dialog = screen.getByRole('dialog', { name: 'Détails du ticket priorisé' });
    expect(dialog.parentElement?.parentElement).toBe(document.body);
    expect(dialog.parentElement).toHaveClass('ticket-details-backdrop', 'fixed', 'inset-0');
    expect(dialog).toHaveTextContent('Ticket 120');
  });

  it('labels a passed SLA deadline without claiming an observed breach', async () => {
    const user = userEvent.setup();
    const overdue: RankingResponse = { ...rankings[0], slaAlreadyOverdue: true };
    vi.mocked(predictionsApi.getRanking).mockResolvedValue({
      rankings: [overdue],
      totalPopulation: 1,
      eligibleForRanking: 1,
      excludedCount: 0,
      exclusionReasons: {
        slaUnavailable: 0,
        satisfactionUnavailable: 0,
        invalidSlaProbability: 0,
        invalidSatisfactionScore: 0,
        estimatedDurationUnavailable: 0,
      },
      unrankedTickets: [],
    });

    renderPriorisation();
    const table = await screen.findByRole('table');
    const row = within(table).getByText('Ticket 1').closest('tr');
    if (!row) throw new Error('Ticket row is missing from the ranking table.');
    expect(row).toHaveTextContent('Échéance SLA dépassée');
    expect(row).not.toHaveTextContent('Retard constaté');

    await user.click(within(row).getByRole('button', { name: 'Ouvrir les détails du ticket ST-1' }));
    expect(screen.getByRole('dialog', { name: 'Détails du ticket priorisé' }))
      .toHaveTextContent('Échéance dépassée; retard réel non établi');
  });

  it('shows missing-duration tickets separately without a rank or TOPSIS score', async () => {
    vi.mocked(predictionsApi.getRanking).mockResolvedValue({
      rankings: [rankings[0]],
      totalPopulation: 2,
      eligibleForRanking: 1,
      excludedCount: 1,
      exclusionReasons: {
        slaUnavailable: 0,
        satisfactionUnavailable: 0,
        invalidSlaProbability: 0,
        invalidSatisfactionScore: 0,
        estimatedDurationUnavailable: 1,
      },
      unrankedTickets: [{
        ticketId: 900,
        reference: 'ST-900',
        titreTicket: 'Durée inconnue',
        nomClient: 'Client X',
        priorite: 'High',
        reason: 'Durée estimée indisponible',
      }],
    });

    renderPriorisation();

    const section = (await screen.findByRole('heading', { name: 'Tickets non classés' })).closest('section');
    expect(section).not.toBeNull();
    expect(section).toHaveTextContent('Durée estimée indisponible');
    expect(section).toHaveTextContent('Durée inconnue');
    const table = within(section as HTMLElement).getByRole('table');
    expect(within(table).getByRole('columnheader', { name: 'Motif' })).toBeInTheDocument();
    expect(within(table).queryByRole('columnheader', { name: 'Rang' })).not.toBeInTheDocument();
    expect(within(table).queryByRole('columnheader', { name: 'Score TOPSIS' })).not.toBeInTheDocument();

    fireEvent.change(
      screen.getByPlaceholderText('Rechercher ticket, titre, client, priorité, statut, catégorie ou secteur...'),
      { target: { value: 'aucun ticket classé correspondant' } },
    );
    expect(await screen.findByText('Aucun ticket correspondant aux filtres.')).toBeInTheDocument();
    expect(screen.getByText('Durée inconnue')).toBeInTheDocument();
  });

  it('keeps refreshed unavailable-duration tickets in the separate section', async () => {
    vi.useFakeTimers();
    const initialUnranked = {
      ticketId: 900,
      reference: 'ST-900',
      titreTicket: 'Durée inconnue initiale',
      nomClient: 'Client X',
      priorite: 'High',
      reason: 'Durée estimée indisponible',
    };
    const refreshedUnranked = {
      ...initialUnranked,
      ticketId: 901,
      reference: 'ST-901',
      titreTicket: 'Durée inconnue actualisée',
    };
    vi.mocked(predictionsApi.getRanking)
      .mockResolvedValueOnce({
        rankings: [rankings[0]],
        totalPopulation: 2,
        eligibleForRanking: 1,
        excludedCount: 1,
        exclusionReasons: {
          slaUnavailable: 0,
          satisfactionUnavailable: 0,
          invalidSlaProbability: 0,
          invalidSatisfactionScore: 0,
          estimatedDurationUnavailable: 1,
        },
        unrankedTickets: [initialUnranked],
      })
      .mockResolvedValueOnce({
        rankings: [rankings[0]],
        totalPopulation: 2,
        eligibleForRanking: 1,
        excludedCount: 1,
        exclusionReasons: {
          slaUnavailable: 0,
          satisfactionUnavailable: 0,
          invalidSlaProbability: 0,
          invalidSatisfactionScore: 0,
          estimatedDurationUnavailable: 1,
        },
        unrankedTickets: [refreshedUnranked],
      });

    renderPriorisation();
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByText('Durée inconnue initiale')).toBeInTheDocument();

    await act(async () => {
      await vi.advanceTimersByTimeAsync(30_000);
    });

    expect(screen.queryByText('Durée inconnue initiale')).not.toBeInTheDocument();
    expect(screen.getByText('Durée inconnue actualisée')).toBeInTheDocument();
  });

  it('opens the details overlay for an alert ticket that is not in the TOPSIS ranking', async () => {
    const alertTicket: CriticalPriorityNotificationTicket = {
      ticketId: 9001,
      reference: 'ST-9001',
      ticketTitle: 'Serveur de production indisponible',
      createdAt: '2026-11-18T08:30:00Z',
      client: 'Client urgent',
      category: 'Infrastructure',
      priority: 'Critical',
      agent: 'Amina Ben Ali',
      status: 'Ouvert',
    };

    renderPriorisation(alertTicket);

    const dialog = await screen.findByRole('dialog', { name: 'Détails du ticket priorisé' });
    expect(dialog).toHaveTextContent('ST-9001');
    expect(dialog).toHaveTextContent('Serveur de production indisponible');
    expect(dialog).toHaveTextContent('Créé le');
    expect(within(dialog).queryByText('Risque SLA estimé')).not.toBeInTheDocument();
    expect(within(dialog).queryByText(/Rang TOPSIS/)).not.toBeInTheDocument();
  });

  it('closes the right-side detail panel with its button, the backdrop, and Escape', async () => {
    const user = userEvent.setup();
    renderPriorisation();
    const firstPriority = await screen.findByRole('button', { name: /1er prioritaire/ });

    await user.click(firstPriority);
    await user.click(screen.getByRole('button', { name: 'Fermer les détails' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Détails du ticket priorisé' })).not.toBeInTheDocument());

    await user.click(firstPriority);
    const dialog = screen.getByRole('dialog', { name: 'Détails du ticket priorisé' });
    fireEvent.click(dialog.parentElement!);
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Détails du ticket priorisé' })).not.toBeInTheDocument());

    await user.click(firstPriority);
    fireEvent.keyDown(window, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Détails du ticket priorisé' })).not.toBeInTheDocument());
  });

  it('does not mislabel a failed ranking request as an empty ticket population', async () => {
    vi.mocked(predictionsApi.getRanking).mockRejectedValue(new Error('API unavailable'));

    renderPriorisation();

    expect(await screen.findByText('Classement indisponible ; consultez le message d’erreur ci-dessus.')).toBeInTheDocument();
    expect(screen.queryByText('Aucun ticket ouvert à prioriser.')).not.toBeInTheDocument();
  });
});
