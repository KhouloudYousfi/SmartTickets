import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import TicketDetailsOverlay from '../components/tickets/TicketDetailsOverlay';

function OverlayHarness() {
  const [isOpen, setIsOpen] = useState(false);
  const [hasTrigger, setHasTrigger] = useState(true);

  return (
    <>
      {hasTrigger && (
        <button type="button" onClick={() => setIsOpen(true)}>
          Open ticket details
        </button>
      )}
      <button type="button" onClick={() => setHasTrigger(false)}>
        Remove opener
      </button>
      <button type="button">Outside action</button>
      {isOpen && (
        <TicketDetailsOverlay
          ariaLabel="Ticket details"
          kicker="Ticket"
          title="Ticket details title"
          subtitle="Ticket details subtitle"
          onDismiss={() => setIsOpen(false)}
        >
          <button type="button">First detail action</button>
          <button type="button" disabled>Disabled detail action</button>
          <button type="button" hidden>Hidden detail action</button>
          <button type="button" tabIndex={-1}>Programmatic detail action</button>
        </TicketDetailsOverlay>
      )}
    </>
  );
}

describe('TicketDetailsOverlay focus management', () => {
  it('moves focus into the dialog and confines Tab and Shift+Tab to usable controls', async () => {
    const user = userEvent.setup();
    render(<OverlayHarness />);

    await user.click(screen.getByRole('button', { name: 'Open ticket details' }));

    const dialog = screen.getByRole('dialog', { name: 'Ticket details' });
    const title = screen.getByRole('heading', { name: 'Ticket details title' });
    const closeButton = within(dialog).getByRole('button', { name: 'Fermer les détails' });
    const firstDetailAction = within(dialog).getByRole('button', { name: 'First detail action' });
    const disabledAction = within(dialog).getByRole('button', { name: 'Disabled detail action' });
    const hiddenAction = dialog.querySelector<HTMLButtonElement>('button[hidden]');
    const programmaticAction = within(dialog).getByRole('button', { name: 'Programmatic detail action' });

    expect(title).toHaveFocus();

    await user.tab();
    expect(closeButton).toHaveFocus();
    await user.tab({ shift: true });
    expect(firstDetailAction).toHaveFocus();
    await user.tab();
    expect(closeButton).toHaveFocus();

    screen.getByRole('button', { name: 'Outside action' }).focus();
    await user.tab();
    expect(closeButton).toHaveFocus();
    await user.tab({ shift: true });
    expect(firstDetailAction).toHaveFocus();
    expect(disabledAction).not.toHaveFocus();
    expect(hiddenAction).not.toBe(document.activeElement);
    expect(programmaticAction).not.toHaveFocus();
  });

  it('restores focus to the opener after closing and supports repeated Escape closes', async () => {
    const user = userEvent.setup();
    render(<OverlayHarness />);

    const trigger = screen.getByRole('button', { name: 'Open ticket details' });
    for (let cycle = 0; cycle < 2; cycle++) {
      await user.click(trigger);
      expect(screen.getByRole('heading', { name: 'Ticket details title' })).toHaveFocus();
      await user.keyboard('{Escape}');
      await waitFor(() => {
        expect(screen.queryByRole('dialog', { name: 'Ticket details' })).not.toBeInTheDocument();
      });
      expect(trigger).toHaveFocus();
    }
  });

  it('only closes the topmost dialog when Escape is pressed', async () => {
    const user = userEvent.setup();
    const lowerDismiss = vi.fn();

    function NestedOverlayHarness() {
      const [upperOpen, setUpperOpen] = useState(true);

      return (
        <>
          <TicketDetailsOverlay
            ariaLabel="Lower dialog"
            kicker="Ticket"
            title="Lower dialog title"
            subtitle="Lower dialog subtitle"
            onDismiss={lowerDismiss}
          >
            <button type="button">Lower action</button>
          </TicketDetailsOverlay>
          {upperOpen && (
            <TicketDetailsOverlay
              ariaLabel="Upper dialog"
              kicker="Ticket"
              title="Upper dialog title"
              subtitle="Upper dialog subtitle"
              onDismiss={() => setUpperOpen(false)}
            >
              <button type="button">Upper action</button>
            </TicketDetailsOverlay>
          )}
        </>
      );
    }

    render(<NestedOverlayHarness />);

    await user.keyboard('{Escape}');
    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Upper dialog' })).not.toBeInTheDocument();
    });

    expect(screen.getByRole('dialog', { name: 'Lower dialog' })).toBeInTheDocument();
    expect(lowerDismiss).not.toHaveBeenCalled();
  });

  it('does not attempt to restore focus when the opener was removed', async () => {
    const user = userEvent.setup();
    render(<OverlayHarness />);

    const trigger = screen.getByRole('button', { name: 'Open ticket details' });
    await user.click(trigger);
    const focusSpy = vi.spyOn(trigger, 'focus');

    fireEvent.click(screen.getByRole('button', { name: 'Remove opener' }));
    expect(trigger).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Fermer les détails' }));
    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Ticket details' })).not.toBeInTheDocument();
    });
    expect(focusSpy).not.toHaveBeenCalled();
  });
});
