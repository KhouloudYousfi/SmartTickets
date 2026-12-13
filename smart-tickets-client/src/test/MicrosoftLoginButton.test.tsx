import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { authApi } from '../api/authApi';
import { MicrosoftLoginButton } from '../components/auth/MicrosoftLoginButton';

const { loginPopupMock, loginMock, useMsalMock, microsoftConfig } = vi.hoisted(() => ({
  loginPopupMock: vi.fn(),
  loginMock: vi.fn(),
  useMsalMock: vi.fn(),
  microsoftConfig: { enabled: true },
}));

vi.mock('@azure/msal-react', () => ({
  useMsal: useMsalMock,
}));

vi.mock('../hooks/useAuth', () => ({
  useAuth: () => ({ login: loginMock }),
}));

vi.mock('../config/msalConfig', () => ({
  get isMicrosoftLoginEnabled() {
    return microsoftConfig.enabled;
  },
}));

vi.mock('../api/authApi', () => ({
  authApi: { microsoftLogin: vi.fn() },
}));

describe('MicrosoftLoginButton', () => {
  const response = {
    data: {
      accessToken: 'microsoft-access-token',
      expiresAt: '2026-12-12T12:00:00Z',
      user: {
        id: 1,
        email: 'user@example.test',
        nom: 'Test',
        prenom: 'User',
        authProvider: 'Microsoft',
        isEmailVerified: true,
      },
    },
  } as Awaited<ReturnType<typeof authApi.microsoftLogin>>;

  beforeEach(() => {
    vi.clearAllMocks();
    microsoftConfig.enabled = true;
    useMsalMock.mockReturnValue({ instance: { loginPopup: loginPopupMock } });
    loginPopupMock.mockResolvedValue({ idToken: 'microsoft-id-token' });
    vi.mocked(authApi.microsoftLogin).mockResolvedValue(response);
  });

  it('shows a disabled button and does not use MSAL when configuration is absent', () => {
    microsoftConfig.enabled = false;
    render(<MicrosoftLoginButton />);

    const button = screen.getByRole('button', { name: 'Continuer avec Microsoft' });
    expect(button).toBeDisabled();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();

    fireEvent.click(button);

    expect(useMsalMock).not.toHaveBeenCalled();
    expect(loginPopupMock).not.toHaveBeenCalled();
    expect(authApi.microsoftLogin).not.toHaveBeenCalled();
  });

  it('uses the existing MSAL and Microsoft login API flow', async () => {
    render(<MicrosoftLoginButton />);
    fireEvent.click(screen.getByRole('button', { name: 'Continuer avec Microsoft' }));

    await waitFor(() => {
      expect(loginPopupMock).toHaveBeenCalledWith({
        scopes: ['openid', 'profile', 'email'],
        prompt: 'select_account',
      });
      expect(authApi.microsoftLogin).toHaveBeenCalledWith({ idToken: 'microsoft-id-token' });
      expect(loginMock).toHaveBeenCalledWith(response.data);
    });
  });

  it('explains that an unlinked identity needs a local account and Microsoft linking', async () => {
    vi.mocked(authApi.microsoftLogin).mockRejectedValue({
      response: {
        status: 401,
        data: { detail: 'Email ou mot de passe incorrect.' },
      },
    });
    render(<MicrosoftLoginButton />);

    fireEvent.click(screen.getByRole('button', { name: 'Continuer avec Microsoft' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /créez d'abord un compte local, puis liez Microsoft depuis votre compte/i,
    );
    expect(loginMock).not.toHaveBeenCalled();
  });

  it('shows MSAL errors and restores the button after failure', async () => {
    loginPopupMock.mockRejectedValue(new Error('Popup bloquée'));
    render(<MicrosoftLoginButton />);

    const button = screen.getByRole('button', { name: 'Continuer avec Microsoft' });
    fireEvent.click(button);

    expect(await screen.findByRole('alert')).toHaveTextContent('Popup bloquée');
    await waitFor(() => expect(button).toBeEnabled());
    expect(authApi.microsoftLogin).not.toHaveBeenCalled();
  });

  it('shows loading and prevents duplicate Microsoft attempts', async () => {
    let resolvePopup: ((result: { idToken: string }) => void) | undefined;
    loginPopupMock.mockImplementation(() => new Promise((resolve) => {
      resolvePopup = resolve;
    }));
    render(<MicrosoftLoginButton />);

    const button = screen.getByRole('button', { name: 'Continuer avec Microsoft' });
    fireEvent.click(button);
    fireEvent.click(button);

    expect(button).toBeDisabled();
    expect(screen.getByRole('button', { name: /connexion microsoft/i })).toHaveAttribute('aria-busy', 'true');
    expect(loginPopupMock).toHaveBeenCalledTimes(1);

    resolvePopup?.({ idToken: 'microsoft-id-token' });

    await waitFor(() => {
      expect(authApi.microsoftLogin).toHaveBeenCalledTimes(1);
      expect(button).toBeEnabled();
    });
  });
});
