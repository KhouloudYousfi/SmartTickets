import { useState } from 'react';
import { useMsal } from '@azure/msal-react';
import { useAuth } from '../../hooks/useAuth';
import { authApi } from '../../api/authApi';

/**
 * MicrosoftLoginButton — Bouton stylisé
 * Glassmorphism orange avec logo Microsoft couleurs officielles
 */
export function MicrosoftLoginButton() {
  const { instance } = useMsal();
  const { login } = useAuth();
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleLogin = async () => {
    setIsLoading(true);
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
      const e = err as { errorCode?: string; response?: { data?: { detail?: string } }; message?: string };
      if (e?.errorCode === 'user_cancelled') { setIsLoading(false); return; }
      setError(e?.response?.data?.detail || e?.message || 'Erreur Microsoft.');
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <div>
      <button
        type="button"
        onClick={handleLogin}
        disabled={isLoading}
        className="btn-microsoft"
      >
        {/* Logo Microsoft couleurs officielles */}
        <svg width="20" height="20" viewBox="0 0 21 21" aria-hidden="true">
          <rect x="1" y="1" width="9" height="9" fill="#F25022" />
          <rect x="11" y="1" width="9" height="9" fill="#7FBA00" />
          <rect x="1" y="11" width="9" height="9" fill="#00A4EF" />
          <rect x="11" y="11" width="9" height="9" fill="#FFB900" />
        </svg>
        <span style={{ fontWeight: 500 }}>
          {isLoading ? 'Connexion Microsoft...' : 'Se connecter avec Microsoft'}
        </span>
      </button>

      {error && (
        <p style={{ color: '#f87171', fontSize: '12px', textAlign: 'center', marginTop: '6px', fontFamily: 'Roboto, sans-serif' }}>
          {error}
        </p>
      )}
    </div>
  );
}
