import { PublicClientApplication } from '@azure/msal-browser';

const isMicrosoftLoginRequested =
  import.meta.env.VITE_AZURE_LOGIN_ENABLED?.trim().toLowerCase() === 'true';
const clientId = import.meta.env.VITE_AZURE_CLIENT_ID?.trim() ?? '';
const tenantId = import.meta.env.VITE_AZURE_TENANT_ID?.trim() ?? '';
const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const hasValidMicrosoftConfiguration =
  guidPattern.test(clientId) && guidPattern.test(tenantId);

if (isMicrosoftLoginRequested && !hasValidMicrosoftConfiguration) {
  console.warn('Microsoft SSO configuration is missing or invalid; Microsoft login is disabled.');
}

export const isMicrosoftLoginEnabled =
  isMicrosoftLoginRequested && hasValidMicrosoftConfiguration;
export const msalInstance = isMicrosoftLoginEnabled
  ? new PublicClientApplication({
      auth: {
        clientId,
        authority: `https://login.microsoftonline.com/${tenantId}`,
        redirectUri: window.location.origin,
        postLogoutRedirectUri: window.location.origin,
      },
      cache: {
        cacheLocation: 'sessionStorage',
      },
    })
  : null;
