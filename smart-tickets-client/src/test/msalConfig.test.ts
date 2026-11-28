import { afterEach, describe, expect, it, vi } from 'vitest';

describe('Microsoft Login configuration', () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.resetModules();
  });

  it('defaults to disabled without requiring Entra settings', async () => {
    vi.stubEnv('VITE_AZURE_LOGIN_ENABLED', 'false');
    vi.stubEnv('VITE_AZURE_CLIENT_ID', '');
    vi.stubEnv('VITE_AZURE_TENANT_ID', '');

    const config = await import('../config/msalConfig');

    expect(config.isMicrosoftLoginEnabled).toBe(false);
    expect(config.msalInstance).toBeNull();
  });

  it('fails safely when enabled with incomplete Entra settings', async () => {
    vi.stubEnv('VITE_AZURE_LOGIN_ENABLED', 'true');
    vi.stubEnv('VITE_AZURE_CLIENT_ID', '');
    vi.stubEnv('VITE_AZURE_TENANT_ID', '');

    await expect(import('../config/msalConfig')).rejects.toThrow(
      /VITE_AZURE_CLIENT_ID or VITE_AZURE_TENANT_ID is missing or invalid/,
    );
  });
});
