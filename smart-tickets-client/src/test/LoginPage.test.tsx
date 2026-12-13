import { fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import LoginPage from '../pages/LoginPage';

vi.mock('../hooks/useAuth', () => ({
  useAuth: () => ({ isAuthenticated: false, login: vi.fn() }),
}));

vi.mock('../components/auth/AuthBackground', () => ({
  AuthBackground: () => null,
}));

vi.mock('../components/common/ThemeToggleButton', () => ({
  ThemeToggleButton: () => null,
}));

describe('LoginPage shared authentication view', () => {
  beforeEach(() => {
    vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined);
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('switches between login and registration using the same page', () => {
    render(
      <MemoryRouter initialEntries={['/login']}>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/register" element={<LoginPage />} />
        </Routes>
      </MemoryRouter>,
    );

    expect(screen.getByText('Portail de Connexion')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /créer un compte/i }));

    expect(screen.getByText('Créer un compte', { selector: 'p' })).toBeInTheDocument();
    expect(screen.getByLabelText(/^nom$/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /^se connecter$/i }));

    expect(screen.getByText('Portail de Connexion')).toBeInTheDocument();
    expect(screen.getByLabelText(/adresse email/i)).toBeInTheDocument();
  });
});
