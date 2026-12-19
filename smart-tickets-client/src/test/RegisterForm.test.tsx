import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { authApi } from '../api/authApi';
import { RegisterForm } from '../components/auth/RegisterForm';

const { loginMock, microsoftConfig } = vi.hoisted(() => ({
  loginMock: vi.fn(),
  microsoftConfig: { enabled: false },
}));

vi.mock('../hooks/useAuth', () => ({
  useAuth: () => ({ login: loginMock }),
}));

vi.mock('../api/authApi', () => ({
  authApi: { register: vi.fn() },
}));

vi.mock('../components/auth/MicrosoftLoginButton', () => ({
  MicrosoftLoginButton: ({
    disabled,
    onLoadingChange,
  }: {
    disabled?: boolean;
    onLoadingChange?: (isLoading: boolean) => void;
  }) => (
    <>
      <button
        type="button"
        disabled={disabled || !microsoftConfig.enabled}
        onClick={() => onLoadingChange?.(true)}
      >
        Continuer avec Microsoft
      </button>
    </>
  ),
}));

describe('RegisterForm', () => {
  const toggleMock = vi.fn();

  beforeEach(() => {
    vi.clearAllMocks();
    microsoftConfig.enabled = false;
    vi.mocked(authApi.register).mockResolvedValue({
      data: {
        accessToken: 'access-token',
        expiresAt: '2026-11-29T12:00:00Z',
        user: {
          id: 1,
          email: 'user@gmail.com',
          nom: 'Test',
          prenom: 'User',
          authProvider: 'Local',
          isEmailVerified: false,
        },
      },
    } as Awaited<ReturnType<typeof authApi.register>>);
  });

  it('affiche les champs originaux et l’option secondaire Microsoft', () => {
    render(<RegisterForm onToggleView={toggleMock} />);

    expect(screen.getByLabelText(/^nom$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/^prénom$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/adresse email/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/^mot de passe$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/confirmer le mot de passe/i)).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: /conditions d'utilisation/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /continuer avec microsoft/i })).toBeDisabled();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(screen.getByText('OU')).toBeInTheDocument();
  });

  it('affiche les conditions sans lien et le texte ne déclenche pas de navigation', () => {
    render(<RegisterForm onToggleView={toggleMock} />);
    const termsText = screen.getByText("J'accepte les conditions d'utilisation");
    const currentUrl = window.location.href;

    expect(screen.queryByRole('link', { name: /conditions d'utilisation/i })).not.toBeInTheDocument();
    fireEvent.click(termsText);
    expect(window.location.href).toBe(currentUrl);
  });

  it('bloque l’inscription locale pendant le parcours Microsoft', () => {
    microsoftConfig.enabled = true;
    render(<RegisterForm onToggleView={toggleMock} />);

    fireEvent.click(screen.getByRole('button', { name: /continuer avec microsoft/i }));

    expect(screen.getByRole('button', { name: /créer mon compte/i })).toBeDisabled();
    expect(authApi.register).not.toHaveBeenCalled();
  });

  it('signale un mot de passe trop court, une confirmation différente et les conditions non acceptées', async () => {
    render(<RegisterForm onToggleView={toggleMock} />);

    fireEvent.change(screen.getByLabelText(/^mot de passe$/i), { target: { value: 'short' } });
    fireEvent.change(screen.getByLabelText(/confirmer le mot de passe/i), { target: { value: 'different' } });
    fireEvent.click(screen.getByRole('button', { name: /créer mon compte/i }));

    expect(await screen.findByText(/minimum 8 caractères/i)).toBeInTheDocument();
    expect(screen.getByText(/ne correspondent pas/i)).toBeInTheDocument();
    expect(screen.getByText(/adresse e-mail invalide/i)).toBeInTheDocument();
    expect(screen.getByText(/vous devez accepter les conditions/i)).toBeInTheDocument();
    expect(authApi.register).not.toHaveBeenCalled();
  });

  it('crée un compte avec une adresse externe et ouvre la session', async () => {
    render(<RegisterForm onToggleView={toggleMock} />);

    fireEvent.change(screen.getByLabelText(/^nom$/i), { target: { value: ' Test ' } });
    fireEvent.change(screen.getByLabelText(/^prénom$/i), { target: { value: ' User ' } });
    fireEvent.change(screen.getByLabelText(/adresse email/i), { target: { value: 'user@gmail.com' } });
    fireEvent.change(screen.getByLabelText(/^mot de passe$/i), { target: { value: 'Password123!' } });
    fireEvent.change(screen.getByLabelText(/confirmer le mot de passe/i), { target: { value: 'Password123!' } });
    fireEvent.click(screen.getByRole('checkbox', { name: /conditions d'utilisation/i }));
    fireEvent.click(screen.getByRole('button', { name: /créer mon compte/i }));

    await waitFor(() => {
      expect(authApi.register).toHaveBeenCalledWith({
        email: 'user@gmail.com',
        password: 'Password123!',
        nom: 'Test',
        prenom: 'User',
        termsAccepted: true,
      });
    });
    expect(loginMock).toHaveBeenCalledWith(expect.objectContaining({ accessToken: 'access-token' }));
  });

  it('affiche le message de doublon renvoyé par le serveur', async () => {
    vi.mocked(authApi.register).mockRejectedValue({
      response: { status: 409, data: { detail: 'Un compte existe déjà avec cette adresse e-mail.' } },
    });
    render(<RegisterForm onToggleView={toggleMock} />);

    fireEvent.change(screen.getByLabelText(/^nom$/i), { target: { value: 'Test' } });
    fireEvent.change(screen.getByLabelText(/^prénom$/i), { target: { value: 'User' } });
    fireEvent.change(screen.getByLabelText(/adresse email/i), { target: { value: 'user@gmail.com' } });
    fireEvent.change(screen.getByLabelText(/^mot de passe$/i), { target: { value: 'Password123!' } });
    fireEvent.change(screen.getByLabelText(/confirmer le mot de passe/i), { target: { value: 'Password123!' } });
    fireEvent.click(screen.getByRole('checkbox', { name: /conditions d'utilisation/i }));
    fireEvent.click(screen.getByRole('button', { name: /créer mon compte/i }));

    expect(await screen.findByRole('alert')).toHaveTextContent(/compte existe déjà/i);
    expect(loginMock).not.toHaveBeenCalled();
  });

  it('explique quand le serveur ne connaît pas encore la route d’inscription', async () => {
    vi.mocked(authApi.register).mockRejectedValue({
      response: { status: 404, data: {} },
    });
    render(<RegisterForm onToggleView={toggleMock} />);

    fireEvent.change(screen.getByLabelText(/^nom$/i), { target: { value: 'Test' } });
    fireEvent.change(screen.getByLabelText(/^prénom$/i), { target: { value: 'User' } });
    fireEvent.change(screen.getByLabelText(/adresse email/i), { target: { value: 'user@gmail.com' } });
    fireEvent.change(screen.getByLabelText(/^mot de passe$/i), { target: { value: 'Password123!' } });
    fireEvent.change(screen.getByLabelText(/confirmer le mot de passe/i), { target: { value: 'Password123!' } });
    fireEvent.click(screen.getByRole('checkbox', { name: /conditions d'utilisation/i }));
    fireEvent.click(screen.getByRole('button', { name: /créer mon compte/i }));

    expect(await screen.findByRole('alert')).toHaveTextContent(/redémarrez l'API SmartTickets/i);
    expect(loginMock).not.toHaveBeenCalled();
  });
});
