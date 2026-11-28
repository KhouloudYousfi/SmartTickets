/**
 * Tests unitaires — LoginForm
 * Vérifie la validation email, password, et l'état du formulaire
 */
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { LoginForm } from '../components/auth/LoginForm';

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
  MicrosoftLoginButton: () => <button>Microsoft</button>,
}));

vi.mock('../config/msalConfig', () => ({
  isMicrosoftLoginEnabled: false,
  msalInstance: null,
}));

describe('LoginForm', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('Affiche le formulaire avec tous les champs', () => {
    render(<LoginForm />);
    expect(screen.getByLabelText(/adresse email/i)).toBeDefined();
    expect(screen.getByLabelText(/mot de passe/i)).toBeDefined();
    expect(screen.getByRole('button', { name: /se connecter/i })).toBeDefined();
    expect(screen.queryByRole('button', { name: /créer un compte/i })).toBeNull();
  });

  it('Masque Microsoft Login lorsque la fonctionnalité est désactivée', () => {
    render(<LoginForm />);
    expect(screen.queryByRole('button', { name: /microsoft/i })).toBeNull();
  });

  it('Montre une erreur si email invalide', async () => {
    render(<LoginForm />);
    const emailInput = screen.getByLabelText(/adresse email/i);

    fireEvent.change(emailInput, { target: { value: 'invalid-email' } });
    fireEvent.blur(emailInput);

    await waitFor(() => {
      expect(screen.getByText(/adresse email invalide/i)).toBeDefined();
    });
  });

  it('Pas d\'erreur avec un email valide', async () => {
    render(<LoginForm />);
    const emailInput = screen.getByLabelText(/adresse email/i);

    fireEvent.change(emailInput, { target: { value: 'john.doe@example.test' } });
    fireEvent.blur(emailInput);

    await waitFor(() => {
      expect(screen.queryByText(/adresse email invalide/i)).toBeNull();
    });
  });

  it('Montre une erreur si mot de passe vide à la soumission', async () => {
    render(<LoginForm />);
    const submitBtn = screen.getByRole('button', { name: /se connecter/i });
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(screen.getByText(/mot de passe requis/i)).toBeDefined();
    });
  });

  it('Toggle de la visibilité du mot de passe', () => {
    render(<LoginForm />);
    const passwordInput = screen.getByLabelText(/mot de passe/i) as HTMLInputElement;
    expect(passwordInput.type).toBe('password');

    const toggleBtn = document.querySelector('button[tabindex="-1"]') as HTMLButtonElement;
    if (toggleBtn) {
      fireEvent.click(toggleBtn);
      expect(passwordInput.type).toBe('text');
    }
  });

});
