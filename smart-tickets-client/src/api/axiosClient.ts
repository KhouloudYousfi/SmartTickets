import axios, { AxiosError, InternalAxiosRequestConfig } from 'axios';

const API_BASE_URL = import.meta.env.VITE_API_URL || 'http://localhost:5177/api';

export const axiosClient = axios.create({
  baseURL: API_BASE_URL,
  headers: { 'Content-Type': 'application/json' },
  withCredentials: true,
});

export const AUTH_SESSION_EXPIRED_EVENT = 'auth:session-expired';

let accessToken: string | null = null;

export function getAccessToken(): string | null {
  return accessToken;
}

export function setAccessToken(token: string): void {
  sessionGeneration += 1;
  refreshPromise = null;
  accessToken = token;
  delete axiosClient.defaults.headers.common.Authorization;
  sessionExpirationHandled = false;
}

export function clearAccessToken(): void {
  sessionGeneration += 1;
  refreshPromise = null;
  accessToken = null;
  delete axiosClient.defaults.headers.common.Authorization;
}

interface RetriableRequestConfig extends InternalAxiosRequestConfig {
  _retry?: boolean;
}

interface PendingRefresh {
  sessionGeneration: number;
  promise: Promise<string>;
}

class AuthSessionChangedError extends Error {
  constructor() {
    super('Authentication session changed during token refresh.');
    this.name = 'AuthSessionChangedError';
  }
}

export function isAuthSessionChangedError(error: unknown): boolean {
  return error instanceof AuthSessionChangedError;
}

let refreshPromise: PendingRefresh | null = null;
let sessionExpirationHandled = false;
let sessionGeneration = 0;

function isUnauthorizedError(error: unknown): boolean {
  return axios.isAxiosError(error) && error.response?.status === 401;
}

function tokenExpiresWithin(token: string, seconds: number): boolean {
  const parts = token.split('.');
  if (parts.length !== 3) return true;

  try {
    const base64Payload = parts[1].replace(/-/g, '+').replace(/_/g, '/');
    const payload = JSON.parse(atob(base64Payload.padEnd(Math.ceil(base64Payload.length / 4) * 4, '='))) as { exp?: unknown };
    return typeof payload.exp !== 'number' || payload.exp * 1000 <= Date.now() + seconds * 1000;
  } catch {
    return true;
  }
}

axiosClient.interceptors.request.use(
  async (config: InternalAxiosRequestConfig) => {
    if (!isRefreshableRequest(config.url)) return config;

    const token = accessToken;
    if (token) {
      sessionExpirationHandled = false;
      if (tokenExpiresWithin(token, 30)) {
        try {
          const freshToken = await refreshAccessToken();
          config.headers.set('Authorization', `Bearer ${freshToken}`);
        } catch (error) {
          if (isUnauthorizedError(error)) expireSession();
          throw error;
        }
      } else {
        config.headers.set('Authorization', `Bearer ${token}`);
      }
    }
    return config;
  },
  (error) => Promise.reject(error)
);

function isRefreshableRequest(url: string | undefined): boolean {
  if (!url) return true;
  return !/\/auth\/(login|microsoft\/login|refresh|logout)(?:[/?]|$)/i.test(url);
}

function expireSession(expectedGeneration = sessionGeneration): void {
  if (expectedGeneration !== sessionGeneration) return;
  if (sessionExpirationHandled) return;
  sessionExpirationHandled = true;
  clearAccessToken();
  delete axiosClient.defaults.headers.common.Authorization;
  window.dispatchEvent(new Event(AUTH_SESSION_EXPIRED_EVENT));
}

export function refreshAccessToken(): Promise<string> {
  const requestGeneration = sessionGeneration;
  if (refreshPromise?.sessionGeneration === requestGeneration) {
    return refreshPromise.promise;
  }

  let promise: Promise<string>;
  promise = axiosClient
    .post<{ accessToken?: string }>('/auth/refresh', {}, { withCredentials: true, timeout: 10000 })
    .then(({ data }) => {
      if (!data.accessToken) {
        throw new Error('Refresh endpoint returned no access token.');
      }
      if (requestGeneration !== sessionGeneration) {
        throw new AuthSessionChangedError();
      }

      accessToken = data.accessToken;
      sessionExpirationHandled = false;
      return data.accessToken;
    })
    .catch((error: unknown) => {
      if (isUnauthorizedError(error)) expireSession(requestGeneration);
      throw error;
    })
    .finally(() => {
      if (refreshPromise?.promise === promise) refreshPromise = null;
    });

  refreshPromise = { sessionGeneration: requestGeneration, promise };
  return promise;
}

axiosClient.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const originalRequest = error.config as RetriableRequestConfig | undefined;
    if (
      error.response?.status === 401 &&
      originalRequest &&
      !originalRequest._retry &&
      isRefreshableRequest(originalRequest.url)
    ) {
      originalRequest._retry = true;
      try {
        await refreshAccessToken();
        originalRequest.headers.set('Authorization', `Bearer ${accessToken}`);
        return axiosClient(originalRequest);
      } catch (refreshError) {
        if (isUnauthorizedError(refreshError)) expireSession();
        return Promise.reject(refreshError);
      }
    }

    return Promise.reject(error);
  }
);
