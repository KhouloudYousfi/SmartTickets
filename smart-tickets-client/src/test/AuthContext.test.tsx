import { render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { authApi } from '../api/authApi';
import { clearAccessToken, refreshAccessToken } from '../api/axiosClient';
import { AuthProvider } from '../contexts/AuthContext';
import { ProtectedRoute } from '../components/common/ProtectedRoute';

vi.mock('../api/axiosClient', () => ({
  AUTH_SESSION_EXPIRED_EVENT: 'auth:session-expired',
  clearAccessToken: vi.fn(),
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
});
