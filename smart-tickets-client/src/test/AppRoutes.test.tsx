import { render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Outlet } from 'react-router-dom';
import type { ReactNode } from 'react';
import App from '../App';

vi.mock('@azure/msal-react', () => ({
  MsalProvider: ({ children }: { children: ReactNode }) => children,
}));

vi.mock('../config/msalConfig', () => ({
  msalInstance: null,
}));

vi.mock('../contexts/AuthContext', () => ({
  AuthProvider: ({ children }: { children: ReactNode }) => children,
}));

vi.mock('../components/common/ProtectedRoute', () => ({
  ProtectedRoute: ({ children }: { children: ReactNode }) => children,
}));

vi.mock('../components/layout/MainLayout', () => ({
  MainLayout: () => <Outlet />,
}));

vi.mock('../pages/LoginPage', () => ({
  default: () => <div>login page</div>,
}));

vi.mock('../pages/predictif/DashboardPredictif', () => ({
  default: () => <div>dashboard page</div>,
}));

describe('App routes', () => {
  beforeEach(() => {
    window.history.replaceState({}, '', '/register');
  });

  it('does not expose a public registration route', async () => {
    render(<App />);

    expect(await screen.findByText('dashboard page')).toBeDefined();
    expect(screen.queryByText(/créer un compte/i)).toBeNull();
  });
});
