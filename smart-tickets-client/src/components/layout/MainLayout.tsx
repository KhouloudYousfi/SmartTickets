import { Suspense, useLayoutEffect, useRef, useState, useEffect } from 'react';
import { Outlet, NavLink, useLocation, useNavigate } from 'react-router-dom';
import { ChevronDown, ChevronLeft, ChevronRight, List, RotateCw } from 'lucide-react';
import { useAuth } from '../../hooks/useAuth';
import { isMicrosoftLoginEnabled } from '../../config/msalConfig';
import { LinkMicrosoftAccountButton } from '../auth/LinkMicrosoftAccountButton';
import { GridCanvas } from './GridCanvas';
import HeaderNotifications from './HeaderNotifications';
import type { CriticalPriorityNotificationTicket } from '../../types/slaPrediction';
import { SmartTicketsWordmark } from '../brand/SmartTicketsWordmark';
import { ThemeToggleButton } from '../common/ThemeToggleButton';
import { PointerHalo } from '../common/PointerHalo';

type Module = 'predictif' | 'analytics';
type PageSection = { id: string; label: string };

const NAV: Record<Module, { id: string; path: string; label: string; mobileLabel: string; icon: string; sections: PageSection[] }[]> = {
  predictif: [
    {
      id: 'dashboard-predictif',
      path: '/predictif/dashboard',
      label: "Vue d'Anticipation",
      mobileLabel: 'Anticiper',
      icon: 'dashboard',
      sections: [
        { id: 'predictive-kpis', label: 'Synthèse des indicateurs' },
        { id: 'predictive-analysis', label: 'Analyses prédictives' },
        { id: 'predictive-tickets', label: 'Tickets à examiner' },
      ],
    },
    {
      id: 'prediction-sla',
      path: '/predictif/sla',
      label: 'Prédiction SLA',
      mobileLabel: 'Risque SLA',
      icon: 'warning',
      sections: [
        { id: 'sla-kpis', label: 'Synthèse du risque SLA' },
        { id: 'sla-risk-analysis', label: 'Exposition et facteurs de risque' },
        { id: 'sla-trend-analysis', label: 'Évolution et projections' },
        { id: 'sla-tickets', label: 'Tickets à examiner' },
      ],
    },
    {
      id: 'priorisation',
      path: '/predictif/priorisation',
      label: 'Priorisation',
      mobileLabel: 'Prioriser',
      icon: 'sort',
      sections: [
        { id: 'priorisation-kpis', label: 'Synthèse de la priorisation' },
        { id: 'priorisation-ranking', label: 'Ordre de traitement des tickets' },
      ],
    },
  ],
  analytics: [
    {
      id: 'dashboard-analytics',
      path: '/analytics/dashboard',
      label: 'Vue de Pilotage',
      mobileLabel: 'Pilotage',
      icon: 'dashboard',
      sections: [
        { id: 'analytics-period', label: 'Périmètre temporel' },
        { id: 'analytics-kpis', label: 'Synthèse du portefeuille' },
        { id: 'analytics-activity', label: 'Activité et charge opérationnelle' },
        { id: 'analytics-portfolio-profile', label: 'Composition et performance du portefeuille' },
        { id: 'analytics-active-portfolio', label: 'Surveillance du portefeuille actif' },
      ],
    },
    {
      id: 'satisfaction',
      path: '/analytics/satisfaction',
      label: 'Satisfaction',
      mobileLabel: 'Satisfaction',
      icon: 'sentiment_satisfied',
      sections: [
        { id: 'satisfaction-kpis', label: 'Synthèse de satisfaction' },
        { id: 'satisfaction-predictions', label: 'Portrait de satisfaction prévisionnelle' },
        { id: 'satisfaction-prediction-analysis', label: 'Interactions et comparaison des résultats' },
        { id: 'satisfaction-history', label: 'Tendances historiques' },
        { id: 'satisfaction-ticket-review', label: 'Tickets à examiner' },
      ],
    },
    {
      id: 'report',
      path: '/analytics/report',
      label: 'Rapports',
      mobileLabel: 'Rapports',
      icon: 'summarize',
      sections: [
        { id: 'report-filters', label: 'Périmètre du rapport' },
        { id: 'report-executive-summary', label: 'Synthèse et priorités' },
        { id: 'report-activity', label: 'Activité du portefeuille' },
        { id: 'report-resolution-time', label: 'Efficacité de résolution' },
        { id: 'report-historical-sla', label: 'Conformité SLA observée' },
        { id: 'report-current-sla-intelligence', label: 'Risques SLA en cours' },
        { id: 'report-real-satisfaction-notes', label: 'Retour de satisfaction enregistré' },
        { id: 'report-predicted-satisfaction', label: 'Tendance de satisfaction estimée' },
        { id: 'report-workload', label: 'Répartition de la charge' },
        { id: 'report-topsis', label: 'Ordre relatif de traitement' },
        { id: 'report-findings-recommendations', label: 'Décisions et recommandations' },
        { id: 'report-action-plan', label: 'Actions à suivre' },
        { id: 'report-methodology-limitations', label: 'Méthode et limites d’interprétation' },
      ],
    },
  ],
};

function preloadRoute(path: string) {
  const routeImport = {
    '/predictif/dashboard': () => import('../../pages/predictif/DashboardPredictif'),
    '/predictif/sla': () => import('../../pages/predictif/PredictionSLA'),
    '/predictif/priorisation': () => import('../../pages/predictif/Priorisation'),
    '/analytics/dashboard': () => import('../../pages/analytics/DashboardAnalytics'),
    '/analytics/satisfaction': () => import('../../pages/analytics/Satisfaction'),
    '/analytics/report': () => import('../../pages/analytics/RapportPdf'),
  }[path];

  if (routeImport) {
    void routeImport().catch((error: unknown) => {
      console.error(`Impossible de précharger la route ${path}.`, error);
    });
  }
}

function preloadSiblingRoutes() {
  const routeImports = [
    () => import('../../pages/predictif/DashboardPredictif'),
    () => import('../../pages/predictif/PredictionSLA'),
    () => import('../../pages/predictif/Priorisation'),
    () => import('../../pages/analytics/DashboardAnalytics'),
    () => import('../../pages/analytics/Satisfaction'),
    () => import('../../pages/analytics/RapportPdf'),
  ];

  void Promise.all(routeImports.map((routeImport) => routeImport()))
    .catch((error: unknown) => {
      console.error('Impossible de précharger les routes secondaires.', error);
    });
}

function PageLoading() {
  return (
    <div role="status" aria-live="polite" className="flex min-h-[320px] items-center justify-center gap-3 text-sm text-gray-300">
      <span aria-hidden="true" className="h-5 w-5 animate-spin rounded-full border-2 border-white/20 border-t-primary motion-reduce:animate-none" />
      <span>Chargement de la page…</span>
    </div>
  );
}

function PageContentTransition() {
  const contentRef = useRef<HTMLDivElement>(null);

  useLayoutEffect(() => {
    const cards = contentRef.current?.querySelectorAll<HTMLElement>('.glass-panel, .dashboard-chart-card');
    cards?.forEach((card, index) => {
      card.style.setProperty('--page-stagger-delay', `${Math.min(index, 7) * 65}ms`);
    });

    return () => {
      cards?.forEach((card) => card.style.removeProperty('--page-stagger-delay'));
    };
  }, []);

  return (
    <div ref={contentRef} className="page-transition motion-safe:animate-page-enter motion-reduce:animate-none print:animate-none">
      <Outlet />
    </div>
  );
}

export function MainLayout() {
  const { logout, user }  = useAuth();
  const location    = useLocation();
  const navigate    = useNavigate();
  const mod: Module = location.pathname.startsWith('/analytics') ? 'analytics' : 'predictif';
  const activeNavIndex = Math.max(0, NAV[mod].findIndex((item) => item.path === location.pathname));
  const activePage = NAV[mod][activeNavIndex];
  const [isCollapsed, setIsCollapsed] = useState(false);
  const [isMobileViewport, setIsMobileViewport] = useState(() => window.innerWidth < 1024);
  const [expandedPagePath, setExpandedPagePath] = useState<string | null>(location.pathname);
  const [isMobileSectionsOpen, setIsMobileSectionsOpen] = useState(false);
  const [activeSectionId, setActiveSectionId] = useState<string | null>(activePage.sections[0]?.id ?? null);

  useLayoutEffect(() => {
    if (location.pathname === '/predictif/priorisation' || location.pathname === '/analytics/report') {
      window.scrollTo({ top: 0, left: 0, behavior: 'instant' });
    }
  }, [location.pathname]);

  useEffect(() => {
    const onResize = () => setIsMobileViewport(window.innerWidth < 1024);
    window.addEventListener('resize', onResize);
    return () => window.removeEventListener('resize', onResize);
  }, []);

  useEffect(() => {
    const preload = () => preloadSiblingRoutes();
    if (typeof window.requestIdleCallback === 'function') {
      const idleCallback = window.requestIdleCallback(preload, { timeout: 2_000 });
      return () => window.cancelIdleCallback(idleCallback);
    }

    const timer = window.setTimeout(preload, 1_000);
    return () => window.clearTimeout(timer);
  }, []);

  useEffect(() => {
    setExpandedPagePath(location.pathname);
    setIsMobileSectionsOpen(false);
    setActiveSectionId(activePage.sections[0]?.id ?? null);
  }, [activePage.sections, location.pathname]);

  useEffect(() => {
    if (!isMobileSectionsOpen) return undefined;
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setIsMobileSectionsOpen(false);
    };
    document.addEventListener('keydown', closeOnEscape);
    return () => document.removeEventListener('keydown', closeOnEscape);
  }, [isMobileSectionsOpen]);

  useEffect(() => {
    if (typeof IntersectionObserver === 'undefined') return undefined;

    const sectionElements = activePage.sections
      .map(({ id }) => document.getElementById(id))
      .filter((element): element is HTMLElement => element !== null);
    if (sectionElements.length === 0) return undefined;

    const observer = new IntersectionObserver((entries) => {
      const currentSection = entries
        .filter((entry) => entry.isIntersecting)
        .sort((first, second) => first.boundingClientRect.top - second.boundingClientRect.top)[0];
      if (currentSection) setActiveSectionId(currentSection.target.id);
    }, { rootMargin: '-16% 0px -70% 0px' });

    sectionElements.forEach((element) => observer.observe(element));
    return () => observer.disconnect();
  }, [activePage.sections]);

  const switchModule = (m: Module) => {
    const path = `/${m}/dashboard`;
    preloadRoute(path);
    navigate(path);
  };

  const inactiveColor = 'text-text-secondary';

  const isReportRoute = location.pathname === '/analytics/report';

  return (
    <div className={`app-shell text-text-primary font-body-md min-h-screen flex flex-col overflow-x-clip ${isReportRoute ? 'report-print-layout' : ''}`}>
      <GridCanvas />
      <PointerHalo />
      <div className="app-ambient-effects" aria-hidden="true">
        <div className="app-ambient-blob app-ambient-blob--left" />
        <div className="app-ambient-blob app-ambient-blob--right" />
      </div>

      {/* Wrapping layer for the whole UI to ensure it stays above the WebGL background */}
      <div className="relative z-10 flex flex-col flex-1">
        {/* HEADER */}
      <header className="theme-glass-chrome sticky left-0 right-0 top-0 z-50 flex h-[112px] w-full flex-wrap content-center items-center justify-between gap-x-2 gap-y-1 rounded-b-2xl border-x border-b border-white/10 bg-[#0A0A0A]/95 px-3 backdrop-blur-[20px] sm:h-16 sm:flex-nowrap sm:gap-2 sm:px-4 md:px-xl">

        {/* Left: Logo */}
        <div className="order-1 flex min-w-0 shrink-0 items-center gap-1 sm:gap-sm">
          <img src="/logo_smart_tickets.png"
               alt="Smart Tickets Logo"
               className="h-7 w-7 rounded-lg object-contain sm:h-9 sm:w-9" />
          <h1 className="whitespace-nowrap font-h1 text-[15px] font-bold uppercase leading-none tracking-tighter sm:text-[20px]">
            <SmartTicketsWordmark />
          </h1>
        </div>

        {/* Center: Module Switcher */}
        <div className="theme-glass-chrome order-3 relative isolate flex w-full min-w-0 items-center rounded-full border border-white/10 bg-[#0A0A0A]/90 p-1 shadow-inner backdrop-blur-md sm:order-2 sm:w-auto">
          <span aria-hidden="true" className={`module-switch-indicator absolute bottom-1 top-1 w-[calc(50%-4px)] rounded-full bg-primary shadow-[0_2px_8px_rgba(240,90,40,0.28)] transition-transform duration-700 ease-[cubic-bezier(0.22,1,0.36,1)] motion-reduce:transition-none ${mod === 'analytics' ? 'translate-x-full' : 'translate-x-0'}`} />
          <button id="module-predictif" onClick={() => switchModule('predictif')} aria-pressed={mod === 'predictif'}
            aria-label="Anticipation"
            className={`relative z-10 flex min-w-0 flex-1 items-center justify-center whitespace-nowrap rounded-full px-3 py-1.5 font-label-caps text-[10px] uppercase tracking-wide transition-[color,transform] duration-300 active:scale-[0.98] motion-reduce:transition-none sm:px-4 sm:text-[12px] md:px-6 ${mod === 'predictif' ? 'text-text-primary' : 'text-text-secondary hover:text-primary'}`}>
            <span className="sm:hidden">ANTICIPATION</span><span className="hidden sm:inline">ANTICIPATION</span>
          </button>
          <button id="module-analytics" onClick={() => switchModule('analytics')} aria-pressed={mod === 'analytics'}
            aria-label="Pilotage"
            className={`relative z-10 flex min-w-0 flex-1 items-center justify-center whitespace-nowrap rounded-full px-3 py-1.5 font-label-caps text-[10px] uppercase tracking-wide transition-[color,transform] duration-300 active:scale-[0.98] motion-reduce:transition-none sm:px-4 sm:text-[12px] md:px-6 ${mod === 'analytics' ? 'text-text-primary' : 'text-text-secondary hover:text-primary'}`}>
            PILOTAGE
          </button>
        </div>

        {/* Right: Global Actions */}
        <div className="order-2 flex shrink-0 items-center gap-1 sm:order-3 sm:gap-md">
          <button
            type="button"
            onClick={() => window.location.reload()}
            aria-label="Actualiser la page"
            title="Actualiser la page"
            className="header-tool-button group flex h-9 w-9 items-center justify-center rounded-full border border-white/10 bg-white/[0.03] text-gray-300 transition-colors hover:border-primary/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          >
            <RotateCw aria-hidden="true" className="h-4 w-4 transition-[transform,color] duration-500 group-hover:rotate-[360deg] group-hover:text-primary motion-reduce:transition-none" />
          </button>
          <ThemeToggleButton className="header-tool-button" />
          <HeaderNotifications
            onSelectTicket={(ticket: CriticalPriorityNotificationTicket) => navigate('/predictif/priorisation', {
              state: { criticalNotification: ticket },
            })}
          />
          <div className="flex items-center gap-sm">
            <div className="theme-icon-surface flex h-9 w-9 items-center justify-center rounded-full border border-primary/40">
              <span className="material-symbols-outlined text-[16px] text-primary">person</span>
            </div>
          </div>
          {isMicrosoftLoginEnabled
            && user?.authProvider === 'Local'
            && !user.isEmailVerified
            && <LinkMicrosoftAccountButton />}
          <button onClick={logout} aria-label="Déconnexion" className="text-text-secondary hover:text-primary flex items-center transition-colors" title="Déconnexion">
            <span className="material-symbols-outlined text-[20px]">logout</span>
          </button>
        </div>
      </header>

      {/* BODY */}
      <div className="flex flex-1 pt-2 sm:pt-6">

        {/* Sidebar */}
        <aside id="sidebar"
          className={`theme-glass-chrome sticky top-[88px] ml-3 hidden shrink-0 ${isCollapsed ? 'w-20' : 'w-[260px]'} h-[calc(100vh-100px)] rounded-2xl border border-white/10 bg-[#0A0A0A]/95 py-lg lg:flex flex-col z-40 overflow-visible transition-[width] duration-300`}>

          <div className={`mb-4 flex items-center ${isCollapsed ? 'justify-center px-2' : 'px-lg'}`}>
            <span id="sidebar-module-label" className={`font-label-caps text-[10px] uppercase tracking-[0.15em] text-primary/60 ${isCollapsed ? 'lg:sr-only' : ''}`}>
              {mod === 'predictif' ? 'ANTICIPATION' : 'PILOTAGE'}
            </span>
          </div>

          <nav id="sidebar-nav" aria-label="Navigation principale" className="relative flex min-h-0 flex-1 flex-col gap-1 overflow-y-auto px-3">
            <span
              aria-hidden="true"
              data-testid="sidebar-selection-indicator"
              className="sidebar-selection-indicator"
              style={{ transform: `translateY(${activeNavIndex * 52}px)` }}
            />
            {NAV[mod].map((item, index) => {
              const isActive = location.pathname === item.path;
              const sectionsExpanded = isActive && expandedPagePath === item.path;

              return (
                <div key={item.id} className="relative z-10">
                  <div className="relative">
                    <NavLink
                      to={item.path}
                      aria-label={item.label}
                      aria-expanded={item.sections.length > 0 ? sectionsExpanded : undefined}
                      aria-controls={isActive && item.sections.length > 0 ? `sections-${item.id}` : undefined}
                      onClick={() => {
                        if (item.sections.length > 0) {
                          setExpandedPagePath((current) => current === item.path ? null : item.path);
                        }
                      }}
                      onMouseEnter={() => preloadRoute(item.path)}
                      onFocus={() => preloadRoute(item.path)}
                      onTouchStart={() => preloadRoute(item.path)}
                      style={{ animationDelay: `${index * 80}ms` }}
                      className={({ isActive: isCurrent }) =>
                        `nav-item-enter group relative z-10 flex h-[48px] w-full items-center gap-sm rounded-lg px-lg font-h3 text-[14px] font-medium no-underline transition-[color,background-color,transform] duration-300 motion-reduce:transition-none ${
                          isCollapsed ? 'justify-center px-0' : item.sections.length > 0 ? 'pr-10 pl-lg' : 'px-lg'
                        } ${
                          isCurrent ? 'text-primary bg-transparent' : inactiveColor
                        }`
                      }>
                      <span aria-hidden="true" className={`material-symbols-outlined flex h-9 w-9 shrink-0 items-center justify-center rounded-lg text-[20px] text-primary transition-colors duration-200 motion-reduce:transition-none ${isActive ? 'bg-transparent text-primary' : ''}`}>{item.icon}</span>
                      <span className={`${isCollapsed ? 'lg:sr-only' : ''} whitespace-nowrap ${item.id === 'dashboard-predictif' ? 'text-[13px] tracking-tight' : ''}`}>{item.label}</span>
                      {!isCollapsed && item.sections.length > 0 && (
                        <ChevronDown
                          aria-hidden="true"
                          size={16}
                          className={`ml-auto shrink-0 transition-transform duration-200 ${sectionsExpanded ? 'rotate-180 text-primary' : 'text-text-secondary'}`}
                        />
                      )}
                      {isCollapsed && (
                        <span aria-hidden="true" className="invisible absolute left-full top-1/2 z-50 ml-3 -translate-y-1/2 whitespace-nowrap rounded-xl border border-primary/30 bg-[#141414]/95 px-3 py-2 text-xs font-medium text-white opacity-0 shadow-xl backdrop-blur-md transition-[opacity,visibility] duration-150 group-hover:visible group-hover:opacity-100 group-focus-visible:visible group-focus-visible:opacity-100">
                          {item.label}
                        </span>
                      )}
                    </NavLink>
                  </div>
                  {isActive && !isCollapsed && item.sections.length > 0 && (
                    <div id={`sections-${item.id}`} hidden={!sectionsExpanded} className={`mb-2 ml-6 border-l border-primary/30 py-1 pl-3 ${sectionsExpanded ? 'sidebar-sections-enter' : ''}`}>
                      <nav aria-label={`Sommaire de ${item.label}`} className="flex flex-col gap-1">
                        {item.sections.map((section) => (
                          <a
                            key={section.id}
                            href={`#${section.id}`}
                            aria-current={activeSectionId === section.id ? 'location' : undefined}
                            onClick={() => setActiveSectionId(section.id)}
                            className={`relative rounded-md px-2 py-1.5 text-xs leading-4 transition-colors hover:bg-orange-500/10 hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary ${
                              activeSectionId === section.id ? 'bg-orange-500/10 text-primary' : 'text-gray-400'
                            }`}
                          >
                            {activeSectionId === section.id && <span aria-hidden="true" className="absolute -left-[16px] top-1/2 h-5 w-0.5 -translate-y-1/2 rounded-full bg-primary" />}
                            {section.label}
                          </a>
                        ))}
                      </nav>
                    </div>
                  )}
                </div>
              );
            })}
          </nav>

          <button
            type="button"
            onClick={() => setIsCollapsed((current) => !current)}
            aria-controls="sidebar-nav"
            aria-expanded={!isCollapsed}
            aria-label={isCollapsed ? 'Déployer le menu' : 'Réduire le menu'}
            title={isCollapsed ? 'Déployer le menu' : 'Réduire le menu'}
            className="theme-round-control absolute right-0 top-3 z-50 hidden h-8 w-8 translate-x-1/2 items-center justify-center rounded-full border border-white/10 bg-[#0A0A0A] text-primary transition-colors hover:bg-[#141414] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary lg:flex"
          >
            {isCollapsed
              ? <ChevronRight aria-hidden="true" size={16} />
              : <ChevronLeft aria-hidden="true" size={16} />}
          </button>
        </aside>

        {isMobileViewport && (
          <nav aria-label="Navigation mobile" className="theme-glass-chrome fixed bottom-3 left-1/2 z-50 grid h-[70px] w-[calc(100%-1.5rem)] max-w-[560px] -translate-x-1/2 grid-cols-4 gap-1 rounded-2xl border border-white/10 bg-[#0A0A0A]/95 p-1.5 shadow-2xl backdrop-blur-xl lg:hidden">
            {activePage.sections.length > 0 && (
              <div id="mobile-page-sections" role="region" aria-label={`Sommaire de ${activePage.label}`} hidden={!isMobileSectionsOpen} className={`theme-glass-chrome absolute bottom-full left-0 right-0 mb-2 max-h-[50vh] overflow-y-auto rounded-2xl border border-white/10 bg-[#0A0A0A]/[.98] p-3 shadow-2xl backdrop-blur-xl ${isMobileSectionsOpen ? 'sidebar-sections-enter' : ''}`}>
                <p className="mb-2 px-2 text-[10px] font-semibold uppercase tracking-[0.14em] text-primary">{activePage.label}</p>
                <nav aria-label={`Sommaire de ${activePage.label}`} className="flex flex-col gap-1">
                  {activePage.sections.map((section) => (
                    <a
                      key={section.id}
                      href={`#${section.id}`}
                      onClick={() => {
                        setActiveSectionId(section.id);
                        setIsMobileSectionsOpen(false);
                      }}
                      aria-current={activeSectionId === section.id ? 'location' : undefined}
                      onFocus={() => setActiveSectionId(section.id)}
                      className={`relative rounded-lg px-3 py-2 text-sm transition-colors hover:bg-orange-500/10 hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary ${
                        activeSectionId === section.id ? 'bg-orange-500/10 text-primary' : 'text-gray-300'
                      }`}
                    >
                      {activeSectionId === section.id && <span aria-hidden="true" className="absolute left-1 top-1/2 h-5 w-0.5 -translate-y-1/2 rounded-full bg-primary" />}
                      {section.label}
                    </a>
                  ))}
                </nav>
              </div>
            )}
            <span
              aria-hidden="true"
              data-testid="mobile-selection-indicator"
              data-index={isMobileSectionsOpen ? NAV[mod].length : activeNavIndex}
              className="mobile-selection-indicator"
            />
            {NAV[mod].map((item) => {
              const isActive = location.pathname === item.path;
              return (
                <NavLink
                  key={item.id}
                  to={item.path}
                  aria-label={item.label}
                  onMouseEnter={() => preloadRoute(item.path)}
                  onFocus={() => preloadRoute(item.path)}
                  onTouchStart={() => preloadRoute(item.path)}
                  className={`relative z-10 flex min-w-0 flex-col items-center justify-center gap-0.5 rounded-xl px-1 py-1.5 text-center text-[11px] leading-tight transition-[color,background-color,transform] duration-300 active:scale-[0.98] motion-reduce:transition-none ${
                    isActive ? 'bg-transparent text-white' : 'text-text-secondary'
                  }`}
                >
                  <span aria-hidden="true" className={`material-symbols-outlined flex h-6 w-6 items-center justify-center rounded-lg text-[22px] text-primary ${isActive ? 'bg-transparent text-white' : ''}`}>{item.icon}</span>
                  <span className="max-w-full truncate">{item.mobileLabel}</span>
                </NavLink>
              );
            })}
            <button
              type="button"
              aria-label="Sommaire de la page"
              aria-controls="mobile-page-sections"
              aria-expanded={isMobileSectionsOpen}
              onClick={() => setIsMobileSectionsOpen((current) => !current)}
              className={`relative z-10 flex min-w-0 flex-col items-center justify-center gap-0.5 rounded-xl px-1 py-1.5 text-center text-[11px] leading-tight transition-colors motion-reduce:transition-none ${
                isMobileSectionsOpen ? 'text-white' : 'text-text-secondary'
              }`}
            >
              <List aria-hidden="true" className="h-6 w-6 text-primary" />
              <span className="max-w-full truncate">Sommaire</span>
            </button>
          </nav>
        )}

        {/* Main Content */}
        <main className="min-w-0 flex-1 flex justify-center px-3 py-4 pb-24 sm:p-xl sm:pb-xl">
          <div className="flex w-full max-w-7xl min-w-0 flex-col gap-4 sm:gap-lg">
            <Suspense fallback={<PageLoading />}>
              <PageContentTransition key={location.pathname} />
            </Suspense>
          </div>
        </main>
      </div>
      </div>
    </div>
  );
}
