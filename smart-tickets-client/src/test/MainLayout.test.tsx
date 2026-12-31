import { act, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { lazy, type ComponentType } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MainLayout } from '../components/layout/MainLayout';
import { ThemeProvider } from '../contexts/ThemeProvider';

const { useAuthMock } = vi.hoisted(() => ({
  useAuthMock: vi.fn(),
}));

vi.mock('../hooks/useAuth', () => ({
  useAuth: useAuthMock,
}));

vi.mock('../config/msalConfig', () => ({
  isMicrosoftLoginEnabled: true,
}));

vi.mock('../components/auth/LinkMicrosoftAccountButton', () => ({
  LinkMicrosoftAccountButton: () => <button type="button">Lier un compte Microsoft</button>,
}));

vi.mock('../components/layout/GridCanvas', () => ({
  GridCanvas: () => null,
}));

vi.mock('../components/common/ParticleField', () => ({
  ParticleField: () => <canvas data-testid="particle-field" />,
}));

describe('MainLayout navigation', () => {
  beforeEach(() => {
    window.innerWidth = 1280;
    useAuthMock.mockReturnValue({ logout: vi.fn(), user: null });
  });

  afterEach(() => {
    vi.restoreAllMocks();
    Reflect.deleteProperty(document, 'startViewTransition');
    window.localStorage.removeItem('smart-tickets-theme');
    delete document.documentElement.dataset.theme;
    document.documentElement.classList.remove('dark');
    document.documentElement.style.removeProperty('color-scheme');
    document.documentElement.style.removeProperty('--theme-origin-x');
    document.documentElement.style.removeProperty('--theme-origin-y');
    document.documentElement.style.removeProperty('--theme-reveal-radius');
  });

  it('does not render ambient particles on main application pages', () => {
    render(
      <MemoryRouter initialEntries={['/predictif/dashboard']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route path="/predictif/dashboard" element={<p>Dashboard</p>} />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    expect(screen.queryByTestId('particle-field')).not.toBeInTheDocument();
  });

  it('switches the theme with an accessible icon button and persists the selection', async () => {
    const user = userEvent.setup();
    const startViewTransition = vi.fn((update: () => void) => {
      update();
      return { ready: Promise.resolve() };
    });

    Object.defineProperty(document, 'startViewTransition', {
      configurable: true,
      value: startViewTransition,
    });

    const application = (
      <ThemeProvider>
        <MemoryRouter initialEntries={['/predictif/dashboard']}>
          <Routes>
            <Route element={<MainLayout />}>
              <Route path="/predictif/dashboard" element={<p>Dashboard</p>} />
            </Route>
          </Routes>
        </MemoryRouter>
      </ThemeProvider>
    );
    const view = render(application);

    const themeButton = screen.getByRole('button', { name: 'Activer le mode clair' });
    vi.spyOn(themeButton, 'getBoundingClientRect').mockReturnValue({
      left: 30,
      top: 40,
      width: 36,
      height: 36,
      right: 66,
      bottom: 76,
      x: 30,
      y: 40,
      toJSON: () => ({}),
    } as DOMRect);
    expect(themeButton).toHaveAttribute('aria-pressed', 'false');
    expect(document.documentElement.dataset.theme).toBe('dark');

    await user.click(themeButton);

    expect(startViewTransition).toHaveBeenCalledTimes(1);
    expect(document.documentElement.style.getPropertyValue('--theme-origin-x')).toBe('48px');
    expect(document.documentElement.style.getPropertyValue('--theme-origin-y')).toBe('58px');
    expect(screen.getByRole('button', { name: 'Activer le mode sombre' })).toHaveAttribute('aria-pressed', 'true');
    expect(document.documentElement.dataset.theme).toBe('light');
    expect(window.localStorage.getItem('smart-tickets-theme')).toBe('light');

    view.unmount();
    render(application);

    expect(screen.getByRole('button', { name: 'Activer le mode sombre' })).toHaveAttribute('aria-pressed', 'true');
    expect(document.documentElement.dataset.theme).toBe('light');
  });

  it('shows Microsoft linking only for an unlinked local account', () => {
    const renderLayout = () => render(
      <MemoryRouter initialEntries={['/predictif/dashboard']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route path="/predictif/dashboard" element={<p>Dashboard</p>} />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    useAuthMock.mockReturnValue({
      logout: vi.fn(),
      user: { authProvider: 'Local', isEmailVerified: false },
    });
    const unlinked = renderLayout();
    expect(screen.getByRole('button', { name: 'Lier un compte Microsoft' })).toBeInTheDocument();
    unlinked.unmount();

    useAuthMock.mockReturnValue({
      logout: vi.fn(),
      user: { authProvider: 'Local', isEmailVerified: true },
    });
    renderLayout();
    expect(screen.queryByRole('button', { name: 'Lier un compte Microsoft' })).not.toBeInTheDocument();
  });

  it('opens Priorisation and Reports at the top after navigating from another page', async () => {
    const user = userEvent.setup();
    const scrollTo = vi.spyOn(window, 'scrollTo').mockImplementation(() => {});

    render(
      <MemoryRouter initialEntries={['/predictif/dashboard']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route path="/predictif/dashboard" element={<p>Dashboard prédictif</p>} />
            <Route path="/predictif/priorisation" element={<p>Priorisation ouverte</p>} />
            <Route path="/analytics/dashboard" element={<p>Dashboard analytique</p>} />
            <Route path="/analytics/report" element={<p>Rapport ouvert</p>} />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    await user.click(screen.getByRole('link', { name: 'Priorisation' }));
    expect(await screen.findByText('Priorisation ouverte')).toBeInTheDocument();
    expect(scrollTo).toHaveBeenLastCalledWith({ top: 0, left: 0, behavior: 'instant' });

    scrollTo.mockClear();
    await user.click(screen.getByRole('button', { name: 'Pilotage' }));
    expect(await screen.findByText('Dashboard analytique')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Rapports' }));
    expect(await screen.findByText('Rapport ouvert')).toBeInTheDocument();
    expect(scrollTo).toHaveBeenLastCalledWith({ top: 0, left: 0, behavior: 'instant' });
  });

  it('collapses the desktop sidebar while keeping its links accessible', async () => {
    const user = userEvent.setup();

    render(
      <MemoryRouter initialEntries={['/predictif/dashboard']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route path="/predictif/dashboard" element={<p>Dashboard</p>} />
            <Route path="/predictif/sla" element={<p>Risque SLA</p>} />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    expect(document.querySelector('header')).toHaveClass('sticky', 'top-0');
    expect(document.querySelector('#sidebar')).toHaveClass('sticky', 'top-[88px]');
    expect(document.querySelector('#sidebar')).toHaveClass('bg-[#0A0A0A]/95');
    const collapseButton = screen.getByRole('button', { name: 'Réduire le menu' });
    expect(collapseButton.closest('#sidebar')).not.toBeNull();
    expect(collapseButton).toHaveAttribute('aria-expanded', 'true');
    const activeLink = screen.getByRole('link', { name: "Vue d'Anticipation" });
    expect(activeLink).toHaveClass('text-primary', 'bg-transparent');
    expect(activeLink.querySelector('span.whitespace-nowrap')).toHaveTextContent("Vue d'Anticipation");
    expect(activeLink).toHaveAttribute('aria-expanded', 'true');
    const refreshButton = screen.getByRole('button', { name: 'Actualiser la page' });
    expect(refreshButton).toBeInTheDocument();
    expect(refreshButton.querySelector('svg')).toHaveClass('group-hover:rotate-[360deg]', 'group-hover:text-primary');
    expect(refreshButton).toHaveClass('header-tool-button');
    expect(screen.getByRole('button', { name: 'Activer le mode clair' })).toHaveClass('header-tool-button');
    expect(screen.getByRole('button', { name: 'Alertes critiques' })).toHaveClass('header-tool-button');
    const profileIcon = document.querySelector('.theme-icon-surface');
    expect(profileIcon).toHaveClass('h-9', 'w-9');
    expect(profileIcon?.querySelector('.material-symbols-outlined')).toHaveClass('text-[16px]');
    expect(activeLink).not.toHaveClass('bg-white/5', 'backdrop-blur-md');
    expect(screen.getByTestId('sidebar-selection-indicator')).toHaveStyle({ transform: 'translateY(0px)' });
    expect(activeLink.className).not.toContain('border');
    expect(activeLink.className).not.toContain('hover:');
    expect(activeLink.querySelector('.material-symbols-outlined')).toHaveClass('bg-transparent', 'text-primary', 'h-9', 'w-9', 'text-[20px]');
    expect(collapseButton).toHaveClass('bg-[#0A0A0A]', 'text-primary');
    expect(
      within(screen.getByRole('navigation', { name: "Sommaire de Vue d'Anticipation" }))
        .getByRole('link', { name: 'Analyses prédictives' }),
    ).toHaveAttribute('href', '#predictive-analysis');

    await user.click(activeLink);
    expect(activeLink).toHaveAttribute('aria-expanded', 'false');
    await user.click(activeLink);
    expect(activeLink).toHaveAttribute('aria-expanded', 'true');

    await user.click(collapseButton);

    const expandButton = screen.getByRole('button', { name: 'Déployer le menu' });
    expect(expandButton).toHaveAttribute('aria-expanded', 'false');
    const collapsedLink = screen.getByRole('link', { name: "Vue d'Anticipation" });
    expect(collapsedLink).not.toHaveAttribute('title');
    const tooltip = collapsedLink.querySelector('span.invisible');
    expect(tooltip).toHaveTextContent("Vue d'Anticipation");
    expect(tooltip).toHaveClass('rounded-xl', 'border-primary/30', 'group-hover:visible', 'group-focus-visible:visible');

    await user.click(expandButton);

    expect(screen.getByRole('button', { name: 'Réduire le menu' })).toHaveAttribute('aria-expanded', 'true');

    await user.click(screen.getByRole('link', { name: 'Prédiction SLA' }));
    expect(await screen.findByText('Risque SLA')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Prédiction SLA' })).toHaveAttribute('aria-current', 'page');
    expect(screen.getByTestId('sidebar-selection-indicator')).toHaveStyle({ transform: 'translateY(52px)' });
    expect(screen.getByRole('navigation', { name: 'Sommaire de Prédiction SLA' })).toBeInTheDocument();
    const sectionNavigation = screen.getByRole('navigation', { name: 'Sommaire de Prédiction SLA' });
    expect(within(sectionNavigation).getAllByRole('link').map((link) => link.textContent)).toEqual([
      'Synthèse du risque SLA',
      'Exposition et facteurs de risque',
      'Évolution et projections',
      'Tickets à examiner',
    ]);
    const firstSection = within(sectionNavigation).getByRole('link', { name: 'Synthèse du risque SLA' });
    expect(firstSection).toHaveAttribute('href', '#sla-kpis');
    expect(firstSection).toHaveAttribute('aria-current', 'location');

    const riskSection = within(sectionNavigation).getByRole('link', { name: 'Exposition et facteurs de risque' });
    await user.click(riskSection);
    expect(riskSection).toHaveAttribute('aria-current', 'location');
    expect(firstSection).not.toHaveAttribute('aria-current');
  });

  it('uses the animated module switcher and bottom navigation on narrow screens', async () => {
    window.innerWidth = 390;
    const user = userEvent.setup();

    render(
      <MemoryRouter initialEntries={['/predictif/dashboard']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route path="/predictif/dashboard" element={<p>Dashboard prédictif</p>} />
            <Route path="/predictif/sla" element={<p>Risque SLA</p>} />
            <Route path="/analytics/dashboard" element={<p>Dashboard analytique</p>} />
            <Route path="/analytics/satisfaction" element={<p>Satisfaction</p>} />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    const moduleButton = screen.getByRole('button', { name: 'Pilotage' });
    expect(moduleButton).toHaveAttribute('aria-pressed', 'false');
    expect(screen.getByRole('navigation', { name: 'Navigation mobile' })).toHaveClass('h-[70px]', 'max-w-[560px]');
    const predictiveMobileNavigation = within(screen.getByRole('navigation', { name: 'Navigation mobile' }));
    expect(predictiveMobileNavigation.getByRole('link', { name: "Vue d'Anticipation" }).querySelector('span.max-w-full')).toHaveTextContent('Anticiper');
    expect(predictiveMobileNavigation.getByRole('link', { name: 'Prédiction SLA' }).querySelector('span.max-w-full')).toHaveTextContent('Risque SLA');

    await user.click(moduleButton);

    expect(await screen.findByText('Dashboard analytique')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Pilotage' })).toHaveAttribute('aria-pressed', 'true');
    const mobileNavigation = within(screen.getByRole('navigation', { name: 'Navigation mobile' }));
    await user.click(mobileNavigation.getByRole('button', { name: 'Sommaire de la page' }));
    const sectionNavigation = within(mobileNavigation.getByRole('navigation', { name: "Sommaire de Vue de Pilotage" }));
    const sectionToggle = mobileNavigation.getByRole('button', { name: 'Sommaire de la page' });
    expect(sectionToggle).toHaveAttribute('aria-controls', 'mobile-page-sections');
    expect(sectionToggle).toHaveTextContent('Sommaire');
    expect(sectionNavigation.getByRole('link', { name: 'Périmètre temporel' })).toHaveAttribute('href', '#analytics-period');
    expect(sectionNavigation.getByRole('link', { name: 'Synthèse du portefeuille' })).toHaveAttribute('href', '#analytics-kpis');
    expect(sectionNavigation.getByRole('link', { name: 'Composition et performance du portefeuille' })).toHaveAttribute('href', '#analytics-portfolio-profile');
    expect(sectionNavigation.getAllByRole('link').map((link) => link.textContent)).toEqual([
      'Périmètre temporel',
      'Synthèse du portefeuille',
      'Activité et charge opérationnelle',
      'Composition et performance du portefeuille',
      'Surveillance du portefeuille actif',
    ]);
    expect(sectionNavigation.getAllByRole('link').map((link) => link.getAttribute('href'))).toEqual([
      '#analytics-period',
      '#analytics-kpis',
      '#analytics-activity',
      '#analytics-portfolio-profile',
      '#analytics-active-portfolio',
    ]);
    await user.click(sectionNavigation.getByRole('link', { name: 'Activité et charge opérationnelle' }));
    expect(mobileNavigation.getByRole('button', { name: 'Sommaire de la page' })).toHaveAttribute('aria-expanded', 'false');
    await user.click(mobileNavigation.getByRole('button', { name: 'Sommaire de la page' }));
    await user.keyboard('{Escape}');
    expect(mobileNavigation.getByRole('button', { name: 'Sommaire de la page' })).toHaveAttribute('aria-expanded', 'false');
    await user.click(within(screen.getByRole('navigation', { name: 'Navigation mobile' })).getByRole('link', { name: 'Satisfaction' }));
    expect(await within(screen.getByRole('main')).findByText('Satisfaction')).toBeInTheDocument();
    expect(screen.getByTestId('mobile-selection-indicator')).toHaveAttribute('data-index', '1');
    const satisfactionNavigation = within(screen.getByRole('navigation', { name: 'Sommaire de Satisfaction' }));
    expect(satisfactionNavigation.getAllByRole('link').map((link) => link.textContent)).toEqual([
      'Synthèse de satisfaction',
      'Portrait de satisfaction prévisionnelle',
      'Interactions et comparaison des résultats',
      'Tendances historiques',
      'Tickets à examiner',
    ]);
    expect(satisfactionNavigation.getByRole('link', { name: 'Portrait de satisfaction prévisionnelle' })).toHaveAttribute('href', '#satisfaction-predictions');
    expect(satisfactionNavigation.getByRole('link', { name: 'Interactions et comparaison des résultats' })).toHaveAttribute('href', '#satisfaction-prediction-analysis');
    expect(satisfactionNavigation.getByRole('link', { name: 'Tendances historiques' })).toHaveAttribute('href', '#satisfaction-history');
    expect(satisfactionNavigation.getByRole('link', { name: 'Tickets à examiner' })).toHaveAttribute('href', '#satisfaction-ticket-review');
  });

  it('stagger-animates page cards in document order', () => {
    render(
      <MemoryRouter initialEntries={['/predictif/dashboard']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route
              path="/predictif/dashboard"
              element={(
                <>
                  <section className="glass-panel">First card</section>
                  <div className="dashboard-chart-card">Second card</div>
                </>
              )}
            />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    const cards = document.querySelectorAll<HTMLElement>('.page-transition .glass-panel, .page-transition .dashboard-chart-card');
    expect(cards).toHaveLength(2);
    expect(cards[0]?.style.getPropertyValue('--page-stagger-delay')).toBe('0ms');
    expect(cards[1]?.style.getPropertyValue('--page-stagger-delay')).toBe('65ms');
  });

  it('keeps navigation visible while a lazy page loads, then animates the route content', async () => {
    let resolveReport: ((module: { default: ComponentType }) => void) | undefined;
    const LazyReport = lazy(
      () => new Promise<{ default: ComponentType }>((resolve) => {
        resolveReport = resolve;
      }),
    );

    render(
      <MemoryRouter initialEntries={['/analytics/report']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route path="/analytics/dashboard" element={<p>Analytics</p>} />
            <Route path="/analytics/report" element={<LazyReport />} />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    expect(await screen.findByRole('status')).toHaveTextContent('Chargement de la page');
    expect(screen.getByRole('navigation', { name: 'Navigation principale' })).toBeInTheDocument();

    await act(async () => {
      resolveReport?.({ default: () => <p>Rapport chargé</p> });
    });

    const report = await screen.findByText('Rapport chargé');
    expect(report.parentElement).toHaveClass('page-transition');
    expect(screen.getByRole('link', { name: 'Rapports' })).toHaveAttribute('aria-current', 'page');
    const reportNavigation = within(screen.getByRole('navigation', { name: 'Sommaire de Rapports' }));
    expect(
      reportNavigation.getByRole('link', { name: 'Périmètre du rapport' }),
    ).toHaveAttribute('href', '#report-filters');
    expect(reportNavigation.getByRole('link', { name: 'Retour de satisfaction enregistré' })).toHaveAttribute('href', '#report-real-satisfaction-notes');
  });
});
