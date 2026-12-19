import { Navigate, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { AuthBackground } from '../components/auth/AuthBackground';
import { LoginForm } from '../components/auth/LoginForm';
import { RegisterForm } from '../components/auth/RegisterForm';
import { SmartTicketsWordmark } from '../components/brand/SmartTicketsWordmark';
import { ThemeToggleButton } from '../components/common/ThemeToggleButton';

/**
 * LoginPage — Page d'authentification ITANIS
 */
export default function LoginPage() {
  const { isAuthenticated } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const isRegistering = location.pathname === '/register';

  if (isAuthenticated) {
    return <Navigate to="/predictif/dashboard" replace />;
  }

  const toggleView = (view: 'login' | 'register') => {
    navigate(view === 'register' ? '/register' : '/login');
    window.scrollTo({ top: 0, behavior: 'smooth' });
  };

  return (
    <div className="login-page" style={{ minHeight: '100vh', display: 'flex', flexDirection: 'column', color: 'var(--theme-text)', overflowY: 'auto', fontFamily: 'Roboto, sans-serif', position: 'relative' }}>
      {/* Background ITANIS animé */}
      <AuthBackground />
      <ThemeToggleButton className="login-theme-toggle" />

      {/* Zone de contenu — centrage vertical + horizontal */}
      <div style={{
        flexGrow: 1,
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        width: '100%',
        padding: 'clamp(16px, 5vw, 80px) 16px',
        position: 'relative',
        zIndex: 10,
      }}>
        {/* Glass Card — max-width 480px comme code.html */}
        <main className="glass-card" style={{ padding: 'clamp(24px, 5vw, 40px)' }}>
          {/* Logo Area */}
          <div style={{ marginBottom: '24px', display: 'flex', flexDirection: 'column', alignItems: 'center', width: '100%' }}>
            <img
              src="/logo_smart_tickets.png"
              alt="SMART TICKETS Logo"
              style={{ height: '60px', width: 'auto', objectFit: 'contain', marginBottom: '16px', filter: 'drop-shadow(0 0 15px rgba(240,90,40,0.3))' }}
              onError={e => { (e.target as HTMLImageElement).style.display = 'none'; }}
            />
            <h1 style={{
              fontFamily: 'Poppins, sans-serif',
              fontSize: 'clamp(24px, 5vw, 32px)',
              fontWeight: 700,
              letterSpacing: '-0.04em',
              textTransform: 'uppercase',
              display: 'flex',
              justifyContent: 'center',
              textAlign: 'center',
              margin: 0,
              lineHeight: 1.2,
            }}>
              <SmartTicketsWordmark />
            </h1>
            <p style={{
              fontFamily: 'Roboto, sans-serif',
              fontSize: '12px',
              color: 'var(--theme-muted)',
              marginTop: '8px',
              letterSpacing: '0.2em',
              textTransform: 'uppercase',
              textAlign: 'center',
            }}>
              {isRegistering ? 'Créer un compte' : 'Portail de Connexion'}
            </p>
          </div>

          {isRegistering ? (
            <div style={{ animation: 'fadeIn 400ms cubic-bezier(0.16, 1, 0.3, 1) forwards' }}>
              <RegisterForm onToggleView={() => toggleView('login')} />
            </div>
          ) : (
            <div style={{ animation: 'fadeIn 400ms cubic-bezier(0.16, 1, 0.3, 1) forwards' }}>
              <LoginForm onToggleView={() => toggleView('register')} />
            </div>
          )}
        </main>
      </div>

      {/* Footer */}
      <footer style={{ width: '100%', padding: '32px 16px', textAlign: 'center', opacity: 0.7, position: 'relative', zIndex: 10 }}>
        <p style={{ fontFamily: 'Roboto Mono, monospace', fontSize: '13px', color: 'var(--theme-muted)', margin: 0 }}>
          © 2026 ITANIS — <SmartTicketsWordmark />
        </p>
      </footer>
    </div>
  );
}
