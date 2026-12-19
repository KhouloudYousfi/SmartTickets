/**
 * Tests unitaires — LoginForm
 * Vérifie la validation email, password, et l'état du formulaire
 */
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { LoginForm } from '../components/auth/LoginForm';

const { microsoftConfig } = vi.hoisted(() => ({
  microsoftConfig: { enabled: false },
}));

// Mock des dépendances externes
vi.mock('../hooks/useAuth', () => ({
  useAuth: () => ({ login: vi.fn() }),
}));

vi.mock('../api/authApi', () => ({
  authApi: {
    login: vi.fn()
  }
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

describe('LoginForm', () => {
  const mockToggle = vi.fn();

  beforeEach(() => {
    vi.clearAllMocks();
    microsoftConfig.enabled = false;
  });

  it('Affiche le formulaire avec tous les champs', () => {
    render(<LoginForm onToggleView={mockToggle} />);
    expect(screen.getByLabelText(/adresse email/i)).toBeDefined();
    expect(screen.getByLabelText(/mot de passe/i)).toBeDefined();
    expect(screen.getByRole('button', { name: /se connecter/i })).toBeDefined();
    expect(screen.getByRole('button', { name: /créer un compte/i })).toBeDefined();
  });

  it('Affiche Microsoft désactivé sans configuration Entra', () => {
    render(<LoginForm onToggleView={mockToggle} />);

    const microsoftButton = screen.getByRole('button', { name: /continuer avec microsoft/i });
    expect(screen.getByText('OU')).toBeInTheDocument();
    expect(microsoftButton).toBeDisabled();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
  });

  it('Bloque le formulaire local pendant le parcours Microsoft configuré', () => {
    microsoftConfig.enabled = true;
    render(<LoginForm onToggleView={mockToggle} />);

    const microsoftButton = screen.getByRole('button', { name: /continuer avec microsoft/i });

    fireEvent.click(microsoftButton);

    expect(screen.getByRole('button', { name: /se connecter/i })).toBeDisabled();
  });

  it('Montre une erreur si le format de l’email est invalide', async () => {
    render(<LoginForm onToggleView={mockToggle} />);
    const emailInput = screen.getByLabelText(/adresse email/i);

    fireEvent.change(emailInput, { target: { value: 'invalid-email' } });
    fireEvent.blur(emailInput);

    await waitFor(() => {
      expect(screen.getByText(/adresse e-mail invalide/i)).toBeDefined();
    });
  });

  it('Accepte une adresse e-mail valide hors du domaine ITANIS', async () => {
    render(<LoginForm onToggleView={mockToggle} />);
    const emailInput = screen.getByLabelText(/adresse email/i);

    fireEvent.change(emailInput, { target: { value: 'john.doe@gmail.com' } });
    fireEvent.blur(emailInput);

    await waitFor(() => {
      expect(screen.queryByText(/adresse e-mail invalide/i)).toBeNull();
    });
  });

  it('Montre une erreur si mot de passe vide à la soumission', async () => {
    render(<LoginForm onToggleView={mockToggle} />);
    const submitBtn = screen.getByRole('button', { name: /se connecter/i });
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(screen.getByText(/mot de passe requis/i)).toBeDefined();
    });
  });

  it('Passe vers le formulaire de création de compte', () => {
    render(<LoginForm onToggleView={mockToggle} />);
    fireEvent.click(screen.getByRole('button', { name: /créer un compte/i }));

    expect(mockToggle).toHaveBeenCalledTimes(1);
  });

  it('Toggle de la visibilité du mot de passe', () => {
    render(<LoginForm onToggleView={mockToggle} />);
    const passwordInput = screen.getByLabelText(/mot de passe/i) as HTMLInputElement;
    expect(passwordInput.type).toBe('password');

    const toggleBtn = document.querySelector('button[tabindex="-1"]') as HTMLButtonElement;
    if (toggleBtn) {
      fireEvent.click(toggleBtn);
      expect(passwordInput.type).toBe('text');
    }
  });

});
