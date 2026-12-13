import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import { lazy, Suspense } from 'react';
import { MsalProvider } from '@azure/msal-react';
import { msalInstance } from './config/msalConfig';
import { AuthProvider } from './contexts/AuthContext';
import { ProtectedRoute } from './components/common/ProtectedRoute';
import { MainLayout } from './components/layout/MainLayout';
import { SmartTicketsWordmark } from './components/brand/SmartTicketsWordmark';
import { ThemeProvider } from './contexts/ThemeProvider';

const LoginPage = lazy(() => import('./pages/LoginPage'));

// Prédictif
const DashboardPredictif = lazy(() => import('./pages/predictif/DashboardPredictif'));

const PredictionSLA = lazy(() => import('./pages/predictif/PredictionSLA'));
const Priorisation = lazy(() => import('./pages/predictif/Priorisation'));

// Analytics
const DashboardAnalytics = lazy(() => import('./pages/analytics/DashboardAnalytics'));
const Satisfaction = lazy(() => import('./pages/analytics/Satisfaction'));
const RapportPdf = lazy(() => import('./pages/analytics/RapportPdf'));

function AppLoading() {
  return (
    <div role="status" aria-live="polite" className="flex min-h-screen items-center justify-center gap-3 text-sm" style={{ backgroundColor: 'var(--theme-background)', color: 'var(--theme-muted)' }}>
      <span aria-hidden="true" className="h-5 w-5 animate-spin rounded-full border-2 border-white/20 border-t-primary motion-reduce:animate-none" />
      <span>Préparation de <SmartTicketsWordmark />…</span>
    </div>
  );
}

export default function App() {
  const application = (
    <AuthProvider>
      <BrowserRouter>
        <Suspense fallback={<AppLoading />}>
          <Routes>
            {/* Public */}
            <Route path="/login"    element={<LoginPage />} />
            <Route path="/register" element={<LoginPage />} />

            {/* Protected — MainLayout contient Header + Sidebar + WebGL */}
            <Route element={<ProtectedRoute><MainLayout /></ProtectedRoute>}>
              <Route path="/predictif/dashboard"    element={<DashboardPredictif />} />

              <Route path="/predictif/sla"          element={<PredictionSLA />} />
              <Route path="/predictif/priorisation" element={<Priorisation />} />

              <Route path="/analytics/dashboard"   element={<DashboardAnalytics />} />
              <Route path="/analytics/satisfaction" element={<Satisfaction />} />
              <Route path="/analytics/report" element={<RapportPdf />} />
            </Route>

            {/* Redirections */}
            <Route path="/"  element={<Navigate to="/predictif/dashboard" replace />} />
            <Route path="*"  element={<Navigate to="/predictif/dashboard" replace />} />
          </Routes>
        </Suspense>
      </BrowserRouter>
    </AuthProvider>
  );

  const themedApplication = <ThemeProvider>{application}</ThemeProvider>;

  return msalInstance
    ? <MsalProvider instance={msalInstance}>{themedApplication}</MsalProvider>
    : themedApplication;
}
