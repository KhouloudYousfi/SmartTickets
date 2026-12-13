import { useState, useRef } from 'react';
import { useAuth } from '../../hooks/useAuth';
import { authApi } from '../../api/authApi';
import { MicrosoftLoginButton } from './MicrosoftLoginButton';
import { isMicrosoftLoginEnabled } from '../../config/msalConfig';

interface LoginFormProps {
  onToggleView?: () => void;
}

export function LoginForm({ onToggleView }: LoginFormProps) {
  const { login } = useAuth();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [isLoading, setIsLoading] = useState(false);
  const [isMicrosoftLoading, setIsMicrosoftLoading] = useState(false);
  const [apiError, setApiError] = useState<string | null>(null);
  const [touched, setTouched] = useState({ email: false, password: false });
  const flashRef = useRef<HTMLDivElement>(null);

  const validateEmail = (v: string) => /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(v);
  const emailError = touched.email && !validateEmail(email);
  const passwordError = touched.password && !password.trim();

  const triggerFlash = () => {
    if (!flashRef.current) return;
    flashRef.current.classList.remove('flash-animate');
    void flashRef.current.offsetWidth;
    flashRef.current.classList.add('flash-animate');
    setTimeout(() => flashRef.current?.classList.remove('flash-animate'), 300);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isLoading || isMicrosoftLoading) return;
    setTouched({ email: true, password: true });
    if (!validateEmail(email) || !password.trim()) return;

    setIsLoading(true);
    setApiError(null);
    try {
      const res = await authApi.login({ email, password });
      triggerFlash();
      login(res.data);
    } catch (err: unknown) {
      const e = err as { response?: { data?: { detail?: string; message?: string } } };
      setApiError(e?.response?.data?.detail || e?.response?.data?.message || 'Email ou mot de passe incorrect.');
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <form onSubmit={handleSubmit} noValidate style={{ width: '100%', display: 'flex', flexDirection: 'column', gap: '24px' }}>
      {/* Email */}
      <div>
        <label className="field-label" htmlFor="login-email">Adresse email</label>
        <div style={{ position: 'relative' }}>
          <span className="material-symbols-outlined" style={{ position: 'absolute', left: '16px', top: '50%', transform: 'translateY(-50%)', color: 'var(--theme-muted)', pointerEvents: 'none', fontSize: '20px' }}>mail</span>
          <input
            id="login-email"
            type="email"
            className={`input-field ${emailError ? 'input-has-error' : ''}`}
            placeholder="vous@exemple.com"
            value={email}
            onChange={e => { setEmail(e.target.value); if (touched.email && validateEmail(e.target.value)) setTouched(t => ({ ...t, email: false })); }}
            onBlur={() => setTouched(t => ({ ...t, email: true }))}
            autoComplete="email"
          />
        </div>
        <span className="field-error">{emailError ? 'Adresse email invalide.' : ''}</span>
      </div>

      {/* Password */}
      <div>
        <label className="field-label" htmlFor="login-password">Mot de passe</label>
        <div style={{ position: 'relative' }}>
          <span className="material-symbols-outlined" style={{ position: 'absolute', left: '16px', top: '50%', transform: 'translateY(-50%)', color: 'var(--theme-muted)', pointerEvents: 'none', fontSize: '20px' }}>lock</span>
          <input
            id="login-password"
            type={showPassword ? 'text' : 'password'}
            className={`input-field input-field-pr ${passwordError ? 'input-has-error' : ''}`}
            placeholder="••••••••"
            value={password}
            onChange={e => { setPassword(e.target.value); if (touched.password && e.target.value.trim()) setTouched(t => ({ ...t, password: false })); }}
            onBlur={() => setTouched(t => ({ ...t, password: true }))}
            autoComplete="current-password"
          />
          <button
            type="button"
            onClick={() => setShowPassword(!showPassword)}
            style={{ position: 'absolute', right: '16px', top: '50%', transform: 'translateY(-50%)', background: 'none', border: 'none', color: 'var(--theme-muted)', cursor: 'pointer', display: 'flex', alignItems: 'center', padding: 0 }}
            tabIndex={-1}
          >
            <span className="material-symbols-outlined" style={{ fontSize: '20px' }}>
              {showPassword ? 'visibility' : 'visibility_off'}
            </span>
          </button>
        </div>
        <span className="field-error">{passwordError ? 'Mot de passe requis.' : ''}</span>
      </div>

      {/* Se souvenir de moi */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <label style={{ display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer' }}>
          <input type="checkbox" className="custom-checkbox" />
          <span style={{ fontFamily: 'Roboto, sans-serif', fontSize: '12px', color: 'var(--theme-muted)' }}>Se souvenir de moi</span>
        </label>
      </div>

      {/* Erreur API */}
      {apiError && (
        <div style={{ padding: '10px 14px', borderRadius: '8px', background: 'rgba(239,68,68,0.08)', border: '1px solid rgba(239,68,68,0.2)' }}>
          <p style={{ color: '#f87171', fontSize: '13px', margin: 0, textAlign: 'center', fontFamily: 'Roboto, sans-serif' }}>{apiError}</p>
        </div>
      )}

      {/* Bouton Se connecter */}
      <button type="submit" disabled={isLoading || isMicrosoftLoading} className="btn-primary">
        <span>{isLoading ? 'Connexion...' : 'Se connecter'}</span>
        {!isLoading && <span className="material-symbols-outlined" style={{ fontSize: '20px' }}>login</span>}
        <div ref={flashRef} className="btn-flash" />
      </button>

      {isMicrosoftLoginEnabled && (
        <>
          <div className="divider-container"><span>OU</span></div>
          <MicrosoftLoginButton
            disabled={isLoading}
            onLoadingChange={setIsMicrosoftLoading}
          />
        </>
      )}

      {onToggleView && (
        <p style={{ textAlign: 'center', fontFamily: 'Roboto, sans-serif', fontSize: '12px', color: 'var(--theme-muted)', margin: 0 }}>
          Pas encore de compte ?{' '}
          <button type="button" onClick={onToggleView} style={{ background: 'none', border: 'none', color: '#F05A28', cursor: 'pointer', fontSize: '12px', fontFamily: 'Roboto, sans-serif', padding: 0, textDecoration: 'underline' }}>
            Créer un compte
          </button>
        </p>
      )}

    </form>
  );
}
