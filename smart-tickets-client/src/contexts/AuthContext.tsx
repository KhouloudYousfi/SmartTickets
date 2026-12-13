import React, { useState, useEffect, useCallback } from 'react';
import { authApi } from '../api/authApi';
import {
  AUTH_SESSION_EXPIRED_EVENT,
  clearAccessToken,
  isAuthSessionChangedError,
  refreshAccessToken,
  setAccessToken,
} from '../api/axiosClient';
import { apiErrorMessage } from '../api/apiErrorMessage';
import { AuthResponse, User } from '../types/auth';
import { AuthContext } from './AuthContextDefinition';

function getHttpStatus(error: unknown): number | undefined {
  if (typeof error !== 'object' || error === null || !('response' in error)) return undefined;
  const response = error.response;
  if (typeof response !== 'object' || response === null || !('status' in response)) return undefined;
  return typeof response.status === 'number' ? response.status : undefined;
}

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [user, setUser] = useState<User | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [authError, setAuthError] = useState<string | null>(null);

  const login = useCallback((response: AuthResponse) => {
    setAccessToken(response.accessToken);
    setAuthError(null);
    setUser(response.user);
  }, []);

  const logout = useCallback(async () => {
    clearAccessToken();
    setAuthError(null);
    setUser(null);

    try {
      await authApi.logout();
      window.location.href = '/login';
    } catch (error: unknown) {
      setAuthError(apiErrorMessage(error, 'Impossible de fermer la session auprès de l’API.'));
    }
  }, []);

  const refreshUser = useCallback(async () => {
    try {
      const response = await authApi.me();
      setAuthError(null);
      setUser(response.data);
    } catch (error: unknown) {
      if (getHttpStatus(error) === 401) {
        setUser(null);
        setAuthError(null);
        return;
      }

      setAuthError(apiErrorMessage(error, 'Impossible de vérifier la session auprès de l’API.'));
    }
  }, []);

  useEffect(() => {
    const expireSession = () => {
      setAuthError(null);
      setUser(null);
    };
    window.addEventListener(AUTH_SESSION_EXPIRED_EVENT, expireSession);
    return () => window.removeEventListener(AUTH_SESSION_EXPIRED_EVENT, expireSession);
  }, []);

  useEffect(() => {
    const initAuth = async () => {
      try {
        await refreshAccessToken();
        await refreshUser();
      } catch (error: unknown) {
        if (isAuthSessionChangedError(error)) return;
        setUser(null);
        setAuthError(getHttpStatus(error) === 401
          ? null
          : apiErrorMessage(error, 'Impossible de restaurer la session auprès de l’API.'));
      } finally {
        setIsLoading(false);
      }
    };
    localStorage.removeItem('accessToken');
    void initAuth();
  }, [refreshUser]);

  return (
    <AuthContext.Provider value={{ user, isAuthenticated: !!user, isLoading, authError, login, logout, refreshUser }}>
      {children}
    </AuthContext.Provider>
  );
}
