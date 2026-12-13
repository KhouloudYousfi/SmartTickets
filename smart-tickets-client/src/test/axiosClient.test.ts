import {
  AxiosError,
  AxiosHeaders,
  InternalAxiosRequestConfig,
} from 'axios';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  AUTH_SESSION_EXPIRED_EVENT,
  axiosClient,
  clearAccessToken,
  getAccessToken,
  setAccessToken,
} from '../api/axiosClient';

function makeAccessToken(expiresInSeconds: number): string {
  const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + expiresInSeconds }));
  return `e30.${payload}.signature`;
}

function response(
  config: InternalAxiosRequestConfig,
  data: unknown,
  status = 200,
) {
  return {
    data,
    status,
    statusText: status === 200 ? 'OK' : 'Unauthorized',
    headers: new AxiosHeaders(),
    config,
  };
}

function unauthorized(config: InternalAxiosRequestConfig) {
  return httpFailure(config, 401);
}

function httpFailure(config: InternalAxiosRequestConfig, status: number) {
  const errorResponse = response(config, { detail: 'Request failed' }, status);
  return Promise.reject(
    new AxiosError('Request failed', 'ERR_BAD_REQUEST', config, undefined, errorResponse),
  );
}

describe('axiosClient session refresh', () => {
  let originalAdapter: typeof axiosClient.defaults.adapter;
  let refreshRequests: number;
  let protectedRequests: number;
  let loginRequests: number;
  let freshAccessToken: string;

  beforeEach(() => {
    originalAdapter = axiosClient.defaults.adapter;
    refreshRequests = 0;
    protectedRequests = 0;
    loginRequests = 0;
    freshAccessToken = makeAccessToken(900);
    clearAccessToken();
    localStorage.clear();
    axiosClient.defaults.adapter = async (config) => {
      if (config.url === '/auth/refresh') {
        refreshRequests += 1;
        return response(config, { accessToken: freshAccessToken, user: { id: 1 } });
      }
      if (config.url === '/auth/login') {
        loginRequests += 1;
        return response(config, { accessToken: 'login-token', user: { id: 1 } });
      }

      protectedRequests += 1;
      if (config.headers.get('Authorization') !== `Bearer ${freshAccessToken}`) {
        return unauthorized(config);
      }
      return response(config, { ok: true });
    };
  });

  afterEach(() => {
    axiosClient.defaults.adapter = originalAdapter;
    clearAccessToken();
    localStorage.clear();
  });

  it('allows login without starting a refresh', async () => {
    setAccessToken('previous-access-token');
    const result = await axiosClient.post('/auth/login', { email: 'person@example.test' });

    expect(result.data.accessToken).toBe('login-token');
    expect(loginRequests).toBe(1);
    expect(refreshRequests).toBe(0);
  });

  it('refreshes an expiring access token before sending the protected request', async () => {
    setAccessToken(makeAccessToken(-30));

    const result = await axiosClient.get('/tickets');

    expect(result.data).toEqual({ ok: true });
    expect(refreshRequests).toBe(1);
    expect(protectedRequests).toBe(1);
    expect(getAccessToken()).toBe(freshAccessToken);
    expect(localStorage.getItem('accessToken')).toBeNull();
  });

  it('removes the default authorization header when clearing the session', () => {
    axiosClient.defaults.headers.common.Authorization = 'Bearer previous-access-token';
    setAccessToken('access-token');

    expect(axiosClient.defaults.headers.common.Authorization).toBeUndefined();

    clearAccessToken();

    expect(getAccessToken()).toBeNull();
    expect(axiosClient.defaults.headers.common.Authorization).toBeUndefined();
  });

  it('does not send an access token with authentication endpoints', async () => {
    let refreshAuthorization: unknown;
    axiosClient.defaults.adapter = async (config) => {
      refreshAuthorization = config.headers.get('Authorization');
      return response(config, { accessToken: freshAccessToken });
    };
    setAccessToken('previous-access-token');

    await axiosClient.post('/auth/refresh');

    expect(refreshAuthorization).toBeUndefined();
    expect(axiosClient.defaults.headers.common.Authorization).toBeUndefined();
  });

  it('does not restore a session from a refresh that completes after logout', async () => {
    let finishRefresh: (() => void) | undefined;
    const refreshFinished = new Promise<void>((resolve) => {
      finishRefresh = resolve;
    });
    axiosClient.defaults.adapter = async (config) => {
      if (config.url === '/auth/refresh') {
        refreshRequests += 1;
        await refreshFinished;
        return response(config, { accessToken: freshAccessToken });
      }

      protectedRequests += 1;
      return response(config, { ok: true });
    };
    setAccessToken(makeAccessToken(-30));

    const request = axiosClient.get('/tickets');
    await vi.waitFor(() => expect(refreshRequests).toBe(1));
    clearAccessToken();
    finishRefresh?.();

    await expect(request).rejects.toThrow('Authentication session changed during token refresh.');
    expect(getAccessToken()).toBeNull();
    expect(axiosClient.defaults.headers.common.Authorization).toBeUndefined();
    expect(protectedRequests).toBe(0);
  });

  it('shares one refresh across simultaneous 401 responses', async () => {
    setAccessToken(makeAccessToken(120));

    const responses = await Promise.all([
      axiosClient.get('/tickets/1'),
      axiosClient.get('/tickets/2'),
    ]);

    expect(responses).toHaveLength(2);
    expect(refreshRequests).toBe(1);
    expect(protectedRequests).toBe(4);
  });

  it('clears the session and emits the expiration event when refresh is rejected', async () => {
    setAccessToken(makeAccessToken(-30));
    axiosClient.defaults.adapter = async (config) => {
      if (config.url === '/auth/refresh') {
        refreshRequests += 1;
        return unauthorized(config);
      }
      protectedRequests += 1;
      return unauthorized(config);
    };
    const expired = vi.fn();
    window.addEventListener(AUTH_SESSION_EXPIRED_EVENT, expired);

    await expect(axiosClient.get('/tickets')).rejects.toBeDefined();

    expect(refreshRequests).toBe(1);
    expect(getAccessToken()).toBeNull();
    expect(expired).toHaveBeenCalledTimes(1);
    window.removeEventListener(AUTH_SESSION_EXPIRED_EVENT, expired);
  });

  it('keeps the session and reports a refresh server error instead of treating it as logout', async () => {
    const token = makeAccessToken(-30);
    setAccessToken(token);
    axiosClient.defaults.adapter = async (config) => {
      refreshRequests += 1;
      return httpFailure(config, 503);
    };
    const expired = vi.fn();
    window.addEventListener(AUTH_SESSION_EXPIRED_EVENT, expired);

    await expect(axiosClient.get('/tickets')).rejects.toMatchObject({
      response: { status: 503 },
    });

    expect(getAccessToken()).toBe(token);
    expect(expired).not.toHaveBeenCalled();
    window.removeEventListener(AUTH_SESSION_EXPIRED_EVENT, expired);
  });
});
