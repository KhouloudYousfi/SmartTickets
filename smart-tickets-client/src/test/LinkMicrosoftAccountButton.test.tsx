import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { authApi } from '../api/authApi';
import { LinkMicrosoftAccountButton } from '../components/auth/LinkMicrosoftAccountButton';

const { loginPopupMock, loginMock } = vi.hoisted(() => ({
  loginPopupMock: vi.fn(),
  loginMock: vi.fn(),
}));

vi.mock('@azure/msal-react', () => ({
  useMsal: () => ({ instance: { loginPopup: loginPopupMock } }),
}));

vi.mock('../hooks/useAuth', () => ({
  useAuth: () => ({ login: loginMock }),
}));

vi.mock('../api/authApi', () => ({
  authApi: { linkMicrosoft: vi.fn() },
}));

describe('LinkMicrosoftAccountButton', () => {
  const response = {
    data: {
      accessToken: 'updated-access-token',
      expiresAt: '2026-12-01T12:00:00Z',
      user: {
        id: 1,
        email: 'local@example.test',
        nom: 'Local',
        prenom: 'User',
        authProvider: 'Local',
        isEmailVerified: true,
      },
    },
  } as Awaited<ReturnType<typeof authApi.linkMicrosoft>>;

  beforeEach(() => {
    vi.clearAllMocks();
    loginPopupMock.mockResolvedValue({ idToken: 'microsoft-id-token' });
    vi.mocked(authApi.linkMicrosoft).mockResolvedValue(response);
  });

  it('authenticates with Microsoft, asks for the local password, and updates auth only on success', async () => {
    const user = userEvent.setup();
    render(<LinkMicrosoftAccountButton />);

    await user.click(screen.getByRole('button', { name: 'Lier un compte Microsoft' }));
    expect(loginPopupMock).toHaveBeenCalledWith({
      scopes: ['openid', 'profile', 'email'],
      prompt: 'select_account',
    });

    const dialog = await screen.findByRole('dialog', { name: 'Confirmer la liaison' });
    await user.type(
      screen.getByLabelText('Mot de passe local actuel'),
      'Password123!',
    );
    expect(loginMock).not.toHaveBeenCalled();
    await user.click(within(dialog).getByRole('button', { name: 'Confirmer' }));

    await waitFor(() => {
      expect(authApi.linkMicrosoft).toHaveBeenCalledWith(
        'microsoft-id-token',
        'Password123!',
      );
    });
    expect(loginMock).toHaveBeenCalledWith(response.data);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('shows an identity conflict without clearing the current auth session', async () => {
    const user = userEvent.setup();
    vi.mocked(authApi.linkMicrosoft).mockRejectedValue({
      response: { status: 409, data: { detail: 'Cette identité est déjà liée.' } },
    });
    render(<LinkMicrosoftAccountButton />);

    await user.click(screen.getByRole('button', { name: 'Lier un compte Microsoft' }));
    await user.type(screen.getByLabelText('Mot de passe local actuel'), 'Password123!');
    fireEvent.click(screen.getByRole('button', { name: 'Confirmer' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Cette identité est déjà liée.');
    expect(loginMock).not.toHaveBeenCalled();
  });
});
