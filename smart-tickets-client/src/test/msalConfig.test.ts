import { afterEach, describe, expect, it, vi } from 'vitest';

describe('Microsoft Login configuration', () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.resetModules();
    vi.restoreAllMocks();
  });

  it('keeps Microsoft login disabled when Entra settings are absent', async () => {
    vi.stubEnv('VITE_AZURE_LOGIN_ENABLED', 'false');
    vi.stubEnv('VITE_AZURE_CLIENT_ID', '');
    vi.stubEnv('VITE_AZURE_TENANT_ID', '');

    const config = await import('../config/msalConfig');

    expect(config.isMicrosoftLoginEnabled).toBe(false);
    expect(config.msalInstance).toBeNull();
  });

  it('keeps Microsoft login disabled without throwing when enabled with incomplete Entra settings', async () => {
    vi.stubEnv('VITE_AZURE_LOGIN_ENABLED', 'true');
    vi.stubEnv('VITE_AZURE_CLIENT_ID', 'do-not-log-this');
    vi.stubEnv('VITE_AZURE_TENANT_ID', '');
    const warning = vi.spyOn(console, 'warn').mockImplementation(() => {});

    const config = await import('../config/msalConfig');

    expect(config.isMicrosoftLoginEnabled).toBe(false);
    expect(config.msalInstance).toBeNull();
    expect(warning).toHaveBeenCalledWith(
      'Microsoft SSO configuration is missing or invalid; Microsoft login is disabled.',
    );
    expect(warning.mock.calls.flat().join(' ')).not.toContain('do-not-log-this');
  });

  it('keeps Microsoft login enabled with valid Entra settings', async () => {
    vi.stubEnv('VITE_AZURE_LOGIN_ENABLED', 'true');
    vi.stubEnv('VITE_AZURE_CLIENT_ID', '11111111-1111-4111-8111-111111111111');
    vi.stubEnv('VITE_AZURE_TENANT_ID', '22222222-2222-4222-8222-222222222222');

    const config = await import('../config/msalConfig');

    expect(config.isMicrosoftLoginEnabled).toBe(true);
    expect(config.msalInstance).not.toBeNull();
  });
});
