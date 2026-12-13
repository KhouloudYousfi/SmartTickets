import { useRef, useState } from 'react';
import { useMsal } from '@azure/msal-react';
import { useAuth } from '../../hooks/useAuth';
import { authApi } from '../../api/authApi';
import { isMicrosoftLoginEnabled } from '../../config/msalConfig';

interface MicrosoftLoginButtonProps {
  disabled?: boolean;
  onLoadingChange?: (isLoading: boolean) => void;
}

function getHttpStatus(error: unknown): number | undefined {
  if (typeof error !== 'object' || error === null || !('response' in error)) return undefined;
  const response = error.response;
  if (typeof response !== 'object' || response === null || !('status' in response)) return undefined;
  return typeof response.status === 'number' ? response.status : undefined;
}

export function MicrosoftLoginButton({
  disabled = false,
  onLoadingChange,
}: MicrosoftLoginButtonProps) {
  if (!isMicrosoftLoginEnabled) {
    return (
      <button type="button" disabled className="btn-microsoft">
        <MicrosoftLogo />
        <span style={{ fontWeight: 500 }}>Continuer avec Microsoft</span>
      </button>
    );
  }

  return (
    <ConfiguredMicrosoftLoginButton
      disabled={disabled}
      onLoadingChange={onLoadingChange}
    />
  );
}

function ConfiguredMicrosoftLoginButton({
  disabled,
  onLoadingChange,
}: MicrosoftLoginButtonProps) {
  const { instance } = useMsal();
  const { login } = useAuth();
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const requestInFlight = useRef(false);

  const handleLogin = async () => {
    if (disabled || requestInFlight.current) return;

    requestInFlight.current = true;
    setIsLoading(true);
    onLoadingChange?.(true);
    setError(null);
    try {
      const response = await instance.loginPopup({
        scopes: ['openid', 'profile', 'email'],
        prompt: 'select_account',
      });
      const idToken = response.idToken;
      if (!idToken) throw new Error('ID Token manquant');
      const apiResponse = await authApi.microsoftLogin({ idToken });
      login(apiResponse.data);
    } catch (err: unknown) {
      if (typeof err === 'object' && err !== null && 'errorCode' in err && err.errorCode === 'user_cancelled') {
        return;
      }

      if (getHttpStatus(err) === 401) {
        setError(
          "Connexion Microsoft refusée. Vérifiez que votre compte SmartTickets est actif. Si cette identité n'est pas encore associée, créez d'abord un compte local, puis liez Microsoft depuis votre compte.",
        );
        return;
      }

      const apiError = typeof err === 'object' && err !== null
        ? err as {
          response?: { data?: { detail?: string; message?: string } };
          message?: string;
        }
        : {};
      setError(
        apiError.response?.data?.detail
          || apiError.response?.data?.message
          || apiError.message
          || 'Erreur Microsoft.',
      );
    } finally {
      requestInFlight.current = false;
      setIsLoading(false);
      onLoadingChange?.(false);
    }
  };

  return (
    <div>
      <button
        type="button"
        onClick={() => void handleLogin()}
        disabled={disabled || isLoading}
        aria-busy={isLoading}
        className="btn-microsoft"
      >
        <MicrosoftLogo />
        <span style={{ fontWeight: 500 }}>
          {isLoading ? 'Connexion Microsoft…' : 'Continuer avec Microsoft'}
        </span>
      </button>

      {error && (
        <p role="alert" style={{ color: '#f87171', fontSize: '12px', textAlign: 'center', marginTop: '6px', fontFamily: 'Roboto, sans-serif' }}>
          {error}
        </p>
      )}
    </div>
  );
}

function MicrosoftLogo() {
  return (
    <svg width="20" height="20" viewBox="0 0 21 21" aria-hidden="true">
      <rect x="1" y="1" width="9" height="9" fill="#F25022" />
      <rect x="11" y="1" width="9" height="9" fill="#7FBA00" />
      <rect x="1" y="11" width="9" height="9" fill="#00A4EF" />
      <rect x="11" y="11" width="9" height="9" fill="#FFB900" />
    </svg>
  );
}
