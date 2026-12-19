import { Navigate } from 'react-router-dom';
import { useAuth } from '../../hooks/useAuth';

interface ProtectedRouteProps {
  children: React.ReactNode;
}

export function ProtectedRoute({ children }: ProtectedRouteProps) {
  const { isAuthenticated, isLoading, authError, refreshUser } = useAuth();

  if (isLoading) {
    return (
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: '100vh', background: 'var(--theme-background)' }}>
        <div style={{
          width: '48px', height: '48px', border: '3px solid transparent',
          borderTopColor: '#F05A28', borderRadius: '50%',
          animation: 'spin 0.8s linear infinite'
        }} />
        <style>{`@keyframes spin { to { transform: rotate(360deg); } }`}</style>
      </div>
    );
  }

  if (authError) {
    return (
      <main className="flex min-h-screen flex-col items-center justify-center gap-4 bg-[#0A0A0A] p-6 text-center text-text-primary">
        <div role="alert" className="max-w-xl rounded-xl border border-red-500/30 bg-red-500/10 p-5 text-red-200">
          {authError}
        </div>
        <button
          type="button"
          onClick={() => void refreshUser()}
          className="rounded-xl border border-white/10 bg-white/5 px-4 py-2 text-sm hover:bg-white/10"
        >
          Réessayer la vérification de session
        </button>
      </main>
    );
  }

  if (!isAuthenticated) {
    return <Navigate to="/login" replace />;
  }

  return <>{children}</>;
}
