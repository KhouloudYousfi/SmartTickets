import { useState, type FormEvent } from 'react';
import { useMsal } from '@azure/msal-react';
import { authApi } from '../../api/authApi';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import { useAuth } from '../../hooks/useAuth';

function getHttpStatus(error: unknown): number | undefined {
  if (typeof error !== 'object' || error === null || !('response' in error)) return undefined;
  const response = error.response;
  if (typeof response !== 'object' || response === null || !('status' in response)) return undefined;
  return typeof response.status === 'number' ? response.status : undefined;
}

function isUserCancellation(error: unknown): boolean {
  return typeof error === 'object'
    && error !== null
    && 'errorCode' in error
    && error.errorCode === 'user_cancelled';
}

export function LinkMicrosoftAccountButton() {
  const { instance } = useMsal();
  const { login } = useAuth();
  const [idToken, setIdToken] = useState<string | null>(null);
  const [currentPassword, setCurrentPassword] = useState('');
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const startMicrosoftAuthentication = async () => {
    setIsLoading(true);
    setError(null);
    try {
      const result = await instance.loginPopup({
        scopes: ['openid', 'profile', 'email'],
        prompt: 'select_account',
      });
      if (!result.idToken) {
        setError("Microsoft n'a pas fourni d'ID token valide.");
        return;
      }

      setIdToken(result.idToken);
    } catch (authError: unknown) {
      if (!isUserCancellation(authError)) {
        setError(apiErrorMessage(authError, 'Impossible de démarrer la connexion Microsoft.'));
      }
    } finally {
      setIsLoading(false);
    }
  };

  const submitLink = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!idToken) return;

    setIsLoading(true);
    setError(null);
    try {
      const response = await authApi.linkMicrosoft(idToken, currentPassword);
      login(response.data);
      setIdToken(null);
      setCurrentPassword('');
    } catch (linkError: unknown) {
      const status = getHttpStatus(linkError);
      setError(status === 409
        ? apiErrorMessage(linkError, 'Cette identité Microsoft est déjà liée à un compte.')
        : status === 401
          ? 'Le mot de passe actuel ou le token Microsoft est invalide.'
          : apiErrorMessage(linkError, 'Impossible de lier le compte Microsoft.'));
    } finally {
      setIsLoading(false);
    }
  };

  const cancelLink = () => {
    setIdToken(null);
    setCurrentPassword('');
    setError(null);
  };

  return (
    <>
      <button
        type="button"
        onClick={() => void startMicrosoftAuthentication()}
        disabled={isLoading}
        aria-label="Lier un compte Microsoft"
        className="header-tool-button rounded-full border border-white/10 bg-white/[0.03] px-3 py-2 text-xs text-text-secondary transition-colors hover:border-primary/40 hover:text-primary disabled:opacity-60"
      >
        {isLoading && !idToken ? 'Connexion Microsoft…' : 'Lier Microsoft'}
      </button>

      {idToken && (
        <div
          role="dialog"
          aria-modal="true"
          aria-labelledby="link-microsoft-title"
          className="fixed inset-0 z-[100] flex items-center justify-center bg-black/70 p-4"
        >
          <form
            onSubmit={(event) => void submitLink(event)}
            className="w-full max-w-sm rounded-2xl border border-white/10 bg-[#141414] p-6 shadow-2xl"
          >
            <h2 id="link-microsoft-title" className="mb-4 text-lg font-semibold text-text-primary">
              Confirmer la liaison
            </h2>
            <label htmlFor="link-microsoft-password" className="mb-2 block text-sm text-text-secondary">
              Mot de passe local actuel
            </label>
            <input
              id="link-microsoft-password"
              type="password"
              autoComplete="current-password"
              required
              value={currentPassword}
              onChange={(event) => setCurrentPassword(event.target.value)}
              className="w-full rounded-lg border border-white/15 bg-black/30 px-3 py-2 text-text-primary focus:border-primary focus:outline-none"
            />
            {error && <p role="alert" className="mt-3 text-sm text-red-400">{error}</p>}
            <div className="mt-5 flex justify-end gap-2">
              <button
                type="button"
                onClick={cancelLink}
                disabled={isLoading}
                className="rounded-lg px-3 py-2 text-sm text-text-secondary hover:text-text-primary"
              >
                Annuler
              </button>
              <button
                type="submit"
                disabled={isLoading || currentPassword.length === 0}
                className="rounded-lg bg-primary px-3 py-2 text-sm font-medium text-white disabled:opacity-60"
              >
                {isLoading ? 'Liaison…' : 'Confirmer'}
              </button>
            </div>
          </form>
        </div>
      )}

      {!idToken && error && <p role="alert" className="mt-2 text-xs text-red-400">{error}</p>}
    </>
  );
}
