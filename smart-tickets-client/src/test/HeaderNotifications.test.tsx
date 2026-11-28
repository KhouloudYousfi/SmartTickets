import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import HeaderNotifications from '../components/layout/HeaderNotifications';
import { predictionsApi } from '../api/predictionsApi';
import type { CriticalPriorityNotificationsResponse } from '../types/slaPrediction';

vi.mock('../api/predictionsApi', () => ({
  predictionsApi: {
    getCriticalPriorityNotifications: vi.fn(),
  },
}));

const response: CriticalPriorityNotificationsResponse = {
  weekStartUtc: '2026-11-16T00:00:00Z',
  tickets: [{
    ticketId: 21,
    reference: 'ST-21',
    ticketTitle: 'Incident prioritaire',
    createdAt: '2026-11-18T08:30:00Z',
    client: 'Client A',
    category: 'Infrastructure',
    priority: 'Critical',
    agent: 'Amina Ben Ali',
    status: 'Ouvert',
  }],
};

describe('HeaderNotifications', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(predictionsApi.getCriticalPriorityNotifications).mockResolvedValue(response);
  });
  afterEach(() => vi.useRealTimers());

  it('loads the alert count on mount and refreshes it while the menu stays closed', async () => {
    vi.useFakeTimers();
    const updatedResponse: CriticalPriorityNotificationsResponse = {
      ...response,
      tickets: [
        ...response.tickets,
        { ...response.tickets[0]!, ticketId: 22, reference: 'ST-22', ticketTitle: 'Nouvelle alerte' },
      ],
    };
    vi.mocked(predictionsApi.getCriticalPriorityNotifications)
      .mockResolvedValueOnce(response)
      .mockResolvedValueOnce(updatedResponse);
    render(<HeaderNotifications onSelectTicket={vi.fn()} />);

    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByTestId('critical-alert-count')).toHaveTextContent('1');

    await act(async () => {
      await vi.advanceTimersByTimeAsync(15_000);
    });

    expect(screen.getByTestId('critical-alert-count')).toHaveTextContent('2');
    expect(predictionsApi.getCriticalPriorityNotifications).toHaveBeenCalledTimes(2);
  });

  it('shows critical-priority tickets and opens the selected ticket details', async () => {
    const user = userEvent.setup();
    const onSelectTicket = vi.fn();
    render(<HeaderNotifications onSelectTicket={onSelectTicket} />);

    await user.click(screen.getByRole('button', { name: 'Alertes critiques' }));

    expect(await screen.findByRole('heading', { name: 'Priorité métier critique' })).toBeInTheDocument();
    expect(screen.getByText('Tickets Critiques créés cette semaine')).toBeInTheDocument();
    await waitFor(() => {
      expect(predictionsApi.getCriticalPriorityNotifications).toHaveBeenCalledWith(
        expect.any(String),
        expect.any(AbortSignal),
      );
    });

    await user.click(screen.getByRole('button', { name: 'Ouvrir les détails du ticket ST-21' }));

    expect(onSelectTicket).toHaveBeenCalledWith(response.tickets[0]);
    expect(screen.queryByRole('dialog', { name: 'Alertes critiques de la semaine' })).not.toBeInTheDocument();
  });

  it('surfaces API errors instead of showing an empty-alert state', async () => {
    vi.mocked(predictionsApi.getCriticalPriorityNotifications).mockRejectedValue(new Error('API unavailable'));
    render(<HeaderNotifications onSelectTicket={vi.fn()} />);

    fireEvent.click(screen.getByRole('button', { name: 'Alertes critiques' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Impossible de joindre le service. API unavailable');
    expect(screen.queryByText('Aucun ticket dans cette catégorie.')).not.toBeInTheDocument();
  });

  it('closes the notification list when clicking outside', async () => {
    const user = userEvent.setup();
    render(<HeaderNotifications onSelectTicket={vi.fn()} />);

    await user.click(screen.getByRole('button', { name: 'Alertes critiques' }));
    expect(await screen.findByRole('dialog', { name: 'Alertes critiques de la semaine' })).toBeInTheDocument();

    fireEvent.pointerDown(document.body);

    expect(screen.queryByRole('dialog', { name: 'Alertes critiques de la semaine' })).not.toBeInTheDocument();
  });
});
