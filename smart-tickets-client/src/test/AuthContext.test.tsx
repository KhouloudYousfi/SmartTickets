import { fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { authApi } from '../api/authApi';
import { clearAccessToken, refreshAccessToken } from '../api/axiosClient';
import { AuthProvider } from '../contexts/AuthContext';
import { AuthContext } from '../contexts/AuthContextDefinition';
import { ProtectedRoute } from '../components/common/ProtectedRoute';

vi.mock('../api/axiosClient', () => ({
  AUTH_SESSION_EXPIRED_EVENT: 'auth:session-expired',
  clearAccessToken: vi.fn(),
  isAuthSessionChangedError: vi.fn(() => false),
  refreshAccessToken: vi.fn(),
  setAccessToken: vi.fn(),
}));

vi.mock('../api/authApi', () => ({
  authApi: {
    me: vi.fn(),
    logout: vi.fn(),
  },
}));

function renderProtectedRoute() {
  return render(
    <AuthProvider>
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route path="/login" element={<p>Login page</p>} />
          <Route
            path="/dashboard"
            element={
              <ProtectedRoute>
                <p>Dashboard data</p>
              </ProtectedRoute>
            }
          />
        </Routes>
      </MemoryRouter>
    </AuthProvider>,
  );
}

function AuthStateControls() {
  return (
    <AuthContext.Consumer>
      {(auth) => (
        <>
          <span data-testid="current-user">{auth?.user?.email ?? 'signed-out'}</span>
          <span role="alert">{auth?.authError}</span>
          <button type="button" onClick={() => void auth?.refreshUser()}>Refresh profile</button>
          <button type="button" onClick={() => void auth?.logout()}>Logout</button>
        </>
      )}
    </AuthContext.Consumer>
  );
}

describe('authentication error state', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    vi.mocked(refreshAccessToken).mockResolvedValue('in-memory-access-token');
    vi.mocked(clearAccessToken).mockReset();
  });

  it('shows an API error instead of redirecting a server failure to login', async () => {
    vi.mocked(authApi.me).mockRejectedValue({ response: { status: 500 } });

    renderProtectedRoute();

    expect(await screen.findByRole('alert')).toHaveTextContent('serveur');
    expect(await screen.findByRole('main')).toHaveClass('text-text-primary');
    expect(screen.queryByText('Login page')).not.toBeInTheDocument();
    expect(screen.queryByText('Dashboard data')).not.toBeInTheDocument();
  });

  it('renders the dashboard only after the authenticated profile is loaded', async () => {
    vi.mocked(authApi.me).mockResolvedValue({
      data: { id: 1, email: 'user@example.test', nom: 'Test', prenom: 'User' },
    } as Awaited<ReturnType<typeof authApi.me>>);

    renderProtectedRoute();

    expect(await screen.findByText('Dashboard data')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(refreshAccessToken).toHaveBeenCalledTimes(1);
  });

  it('preserves the current user when a profile refresh returns a conflict', async () => {
    vi.mocked(authApi.me)
      .mockResolvedValueOnce({
        data: { id: 1, email: 'user@example.test', nom: 'Test', prenom: 'User' },
      } as Awaited<ReturnType<typeof authApi.me>>)
      .mockRejectedValueOnce({
        response: { status: 409, data: { detail: 'Identity already linked.' } },
      });

    render(
      <AuthProvider>
        <AuthStateControls />
      </AuthProvider>,
    );

    expect(await screen.findByTestId('current-user')).toHaveTextContent('user@example.test');
    fireEvent.click(screen.getByRole('button', { name: 'Refresh profile' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Identity already linked.');
    expect(screen.getByTestId('current-user')).toHaveTextContent('user@example.test');
  });

  it('clears the current user when a profile refresh returns unauthorized', async () => {
    vi.mocked(authApi.me)
      .mockResolvedValueOnce({
        data: { id: 1, email: 'user@example.test', nom: 'Test', prenom: 'User' },
      } as Awaited<ReturnType<typeof authApi.me>>)
      .mockRejectedValueOnce({ response: { status: 401 } });

    render(
      <AuthProvider>
        <AuthStateControls />
      </AuthProvider>,
    );

    expect(await screen.findByTestId('current-user')).toHaveTextContent('user@example.test');
    fireEvent.click(screen.getByRole('button', { name: 'Refresh profile' }));

    expect(await screen.findByTestId('current-user')).toHaveTextContent('signed-out');
    expect(screen.getByRole('alert')).toBeEmptyDOMElement();
  });

  it('clears the local session even when the logout request fails', async () => {
    vi.mocked(authApi.me).mockResolvedValue({
      data: { id: 1, email: 'user@example.test', nom: 'Test', prenom: 'User' },
    } as Awaited<ReturnType<typeof authApi.me>>);
    vi.mocked(authApi.logout).mockRejectedValue(new Error('Network unavailable'));

    render(
      <AuthProvider>
        <AuthStateControls />
      </AuthProvider>,
    );

    expect(await screen.findByTestId('current-user')).toHaveTextContent('user@example.test');
    fireEvent.click(screen.getByRole('button', { name: 'Logout' }));

    expect(await screen.findByTestId('current-user')).toHaveTextContent('signed-out');
    expect(clearAccessToken).toHaveBeenCalledTimes(1);
    expect(await screen.findByRole('alert')).toHaveTextContent('Network unavailable');
  });
});
