import { useRef, useState, type ChangeEvent, type FormEvent } from 'react';
import { apiErrorMessage } from '../../api/apiErrorMessage';
import { authApi } from '../../api/authApi';
import { useAuth } from '../../hooks/useAuth';
import { MicrosoftLoginButton } from './MicrosoftLoginButton';

interface RegisterFormProps {
  onToggleView: () => void;
}

interface RegistrationFields {
  nom: string;
  prenom: string;
  email: string;
  password: string;
  confirm: string;
}

type RegistrationField = keyof RegistrationFields;
type TouchedField = RegistrationField | 'terms';

export function RegisterForm({ onToggleView }: RegisterFormProps) {
  const { login } = useAuth();
  const [form, setForm] = useState<RegistrationFields>({
    nom: '',
    prenom: '',
    email: '',
    password: '',
    confirm: '',
  });
  const [showPassword, setShowPassword] = useState(false);
  const [termsAccepted, setTermsAccepted] = useState(false);
  const [isLoading, setIsLoading] = useState(false);
  const [isMicrosoftLoading, setIsMicrosoftLoading] = useState(false);
  const [apiError, setApiError] = useState<string | null>(null);
  const [touched, setTouched] = useState<Partial<Record<TouchedField, boolean>>>({});
  const flashRef = useRef<HTMLDivElement>(null);

  const errors = {
    nom: !form.nom.trim(),
    prenom: !form.prenom.trim(),
    email: !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(form.email),
    password: form.password.length < 8 || new TextEncoder().encode(form.password).length > 72,
    confirm: form.confirm !== form.password,
    terms: !termsAccepted,
  };

  const showError = (field: TouchedField) => touched[field] && errors[field];

  const inputProps = (
    field: RegistrationField,
    type: string,
    placeholder: string,
    autoComplete: string,
  ) => ({
    id: `reg-${field}`,
    type,
    value: form[field],
    placeholder,
    maxLength: field === 'password' || field === 'confirm' ? 100 : 200,
    className: `input-field ${field === 'password' || field === 'confirm' ? 'input-field-pr' : ''} ${showError(field) ? 'input-has-error' : ''}`,
    autoComplete,
    onChange: (event: ChangeEvent<HTMLInputElement>) => {
      setForm(current => ({ ...current, [field]: event.target.value }));
    },
    onBlur: () => setTouched(current => ({ ...current, [field]: true })),
  });

  const triggerFlash = () => {
    if (!flashRef.current) return;
    flashRef.current.classList.remove('flash-animate');
    void flashRef.current.offsetWidth;
    flashRef.current.classList.add('flash-animate');
    setTimeout(() => flashRef.current?.classList.remove('flash-animate'), 300);
  };

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (isLoading || isMicrosoftLoading) return;

    setTouched({
      nom: true,
      prenom: true,
      email: true,
      password: true,
      confirm: true,
      terms: true,
    });

    if (Object.values(errors).some(Boolean)) return;

    setIsLoading(true);
    setApiError(null);
    try {
      const response = await authApi.register({
        email: form.email.trim(),
        password: form.password,
        nom: form.nom.trim(),
        prenom: form.prenom.trim(),
        termsAccepted,
      });
      triggerFlash();
      login(response.data);
    } catch (error: unknown) {
      setApiError(apiErrorMessage(
        error,
        "Service d'inscription introuvable. Redémarrez l'API SmartTickets puis réessayez.",
      ));
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <form onSubmit={handleSubmit} noValidate style={{ width: '100%', display: 'flex', flexDirection: 'column', gap: '16px' }}>
      <div style={{ display: 'flex', gap: '16px', flexWrap: 'wrap' }}>
        <div style={{ flex: '1 1 120px', minWidth: '120px' }}>
          <label className="field-label" htmlFor="reg-nom">Nom</label>
          <div style={{ position: 'relative' }}>
            <span className="material-symbols-outlined" style={{ position: 'absolute', left: '16px', top: '50%', transform: 'translateY(-50%)', color: 'var(--theme-muted)', fontSize: '20px', pointerEvents: 'none' }}>person</span>
            <input {...inputProps('nom', 'text', 'Nom', 'family-name')} />
          </div>
          <span className="field-error">{showError('nom') ? 'Requis.' : ''}</span>
        </div>
        <div style={{ flex: '1 1 120px', minWidth: '120px' }}>
          <label className="field-label" htmlFor="reg-prenom">Prénom</label>
          <div style={{ position: 'relative' }}>
            <span className="material-symbols-outlined" style={{ position: 'absolute', left: '16px', top: '50%', transform: 'translateY(-50%)', color: 'var(--theme-muted)', fontSize: '20px', pointerEvents: 'none' }}>person_outline</span>
            <input {...inputProps('prenom', 'text', 'Prénom', 'given-name')} />
          </div>
          <span className="field-error">{showError('prenom') ? 'Requis.' : ''}</span>
        </div>
      </div>

      <div>
        <label className="field-label" htmlFor="reg-email">Adresse email</label>
        <div style={{ position: 'relative' }}>
          <span className="material-symbols-outlined" style={{ position: 'absolute', left: '16px', top: '50%', transform: 'translateY(-50%)', color: 'var(--theme-muted)', fontSize: '20px', pointerEvents: 'none' }}>mail</span>
          <input {...inputProps('email', 'email', 'vous@exemple.com', 'email')} />
        </div>
        <span className="field-error">{showError('email') ? 'Adresse e-mail invalide.' : ''}</span>
      </div>

      <div>
        <label className="field-label" htmlFor="reg-password">Mot de passe</label>
        <div style={{ position: 'relative' }}>
          <span className="material-symbols-outlined" style={{ position: 'absolute', left: '16px', top: '50%', transform: 'translateY(-50%)', color: 'var(--theme-muted)', fontSize: '20px', pointerEvents: 'none' }}>lock</span>
          <input {...inputProps('password', showPassword ? 'text' : 'password', 'Min. 8 caractères', 'new-password')} />
          <button
            type="button"
            aria-label={showPassword ? 'Masquer le mot de passe' : 'Afficher le mot de passe'}
            onClick={() => setShowPassword(current => !current)}
            style={{ position: 'absolute', right: '16px', top: '50%', transform: 'translateY(-50%)', background: 'none', border: 'none', color: 'var(--theme-muted)', cursor: 'pointer', display: 'flex', padding: 0 }}
          >
            <span className="material-symbols-outlined" style={{ fontSize: '20px' }}>{showPassword ? 'visibility' : 'visibility_off'}</span>
          </button>
        </div>
        <span className="field-error">{showError('password') ? 'Minimum 8 caractères, 72 octets maximum.' : ''}</span>
      </div>

      <div>
        <label className="field-label" htmlFor="reg-confirm">Confirmer le mot de passe</label>
        <div style={{ position: 'relative' }}>
          <span className="material-symbols-outlined" style={{ position: 'absolute', left: '16px', top: '50%', transform: 'translateY(-50%)', color: 'var(--theme-muted)', fontSize: '20px', pointerEvents: 'none' }}>lock_clock</span>
          <input {...inputProps('confirm', 'password', 'Confirmer le mot de passe', 'new-password')} />
        </div>
        <span className="field-error">{showError('confirm') ? 'Les mots de passe ne correspondent pas.' : ''}</span>
      </div>

      <div>
        <label style={{ display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer' }}>
          <input
            type="checkbox"
            className="custom-checkbox"
            id="reg-terms"
            checked={termsAccepted}
            onChange={event => {
              setTermsAccepted(event.target.checked);
              setTouched(current => ({ ...current, terms: true }));
            }}
          />
          <span style={{ fontFamily: 'Roboto, sans-serif', fontSize: '12px', color: 'var(--theme-muted)' }}>
            J'accepte les{' '}
            <a href="#" style={{ color: '#F05A28', textDecoration: 'underline' }} onClick={event => event.preventDefault()}>
              conditions d'utilisation
            </a>
          </span>
        </label>
        <span className="field-error">{showError('terms') ? 'Vous devez accepter les conditions.' : ''}</span>
      </div>

      {apiError && (
        <div role="alert" style={{ padding: '10px 14px', borderRadius: '8px', background: 'rgba(239,68,68,0.08)', border: '1px solid rgba(239,68,68,0.35)' }}>
          <p style={{ color: 'var(--theme-text)', fontSize: '13px', margin: 0, textAlign: 'center', fontFamily: 'Roboto, sans-serif' }}>{apiError}</p>
        </div>
      )}

      <button type="submit" disabled={isLoading || isMicrosoftLoading} className="btn-primary">
        <span>{isLoading ? 'Création...' : 'Créer mon compte'}</span>
        {!isLoading && <span className="material-symbols-outlined" style={{ fontSize: '20px' }}>person_add</span>}
        <div ref={flashRef} className="btn-flash" />
      </button>

      <div className="divider-container"><span>OU</span></div>
      <MicrosoftLoginButton
        disabled={isLoading}
        onLoadingChange={setIsMicrosoftLoading}
      />

      <p style={{ textAlign: 'center', fontFamily: 'Roboto, sans-serif', fontSize: '12px', color: 'var(--theme-muted)', margin: 0 }}>
        Déjà un compte ?{' '}
        <button type="button" onClick={onToggleView} style={{ background: 'none', border: 'none', color: '#F05A28', cursor: 'pointer', fontSize: '12px', fontFamily: 'Roboto, sans-serif', padding: 0, textDecoration: 'underline' }}>
          Se connecter
        </button>
      </p>
    </form>
  );
}
