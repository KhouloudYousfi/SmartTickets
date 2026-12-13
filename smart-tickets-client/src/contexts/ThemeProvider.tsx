import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { flushSync } from 'react-dom';
import { ThemeContext, type Theme } from './ThemeContext';

function isStorageAccessDenied(error: unknown): boolean {
  return typeof DOMException !== 'undefined'
    && error instanceof DOMException
    && error.name === 'SecurityError';
}

function getStoredTheme(): Theme {
  try {
    return window.localStorage.getItem('smart-tickets-theme') === 'light' ? 'light' : 'dark';
  } catch (error) {
    if (isStorageAccessDenied(error)) return 'dark';
    throw error;
  }
}

function storeTheme(theme: Theme) {
  try {
    window.localStorage.setItem('smart-tickets-theme', theme);
  } catch (error) {
    if (!isStorageAccessDenied(error)) throw error;
  }
}

export function ThemeProvider({ children }: { children: ReactNode }) {
  const [theme, setTheme] = useState<Theme>(getStoredTheme);

  useEffect(() => {
    const root = document.documentElement;
    root.dataset.theme = theme;
    root.classList.toggle('dark', theme === 'dark');
    root.style.colorScheme = theme;
    storeTheme(theme);
    window.dispatchEvent(new Event('smart-tickets-theme-change'));
  }, [theme]);

  const toggleTheme = useCallback((origin?: { x: number; y: number }) => {
    const nextTheme = theme === 'dark' ? 'light' : 'dark';
    const root = document.documentElement;
    const reducedMotion = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false;
    const startViewTransition = document.startViewTransition;

    if (!origin || reducedMotion || typeof startViewTransition !== 'function') {
      setTheme(nextTheme);
      return;
    }

    const radius = Math.hypot(
      Math.max(origin.x, window.innerWidth - origin.x),
      Math.max(origin.y, window.innerHeight - origin.y),
    );
    root.style.setProperty('--theme-origin-x', `${origin.x}px`);
    root.style.setProperty('--theme-origin-y', `${origin.y}px`);
    root.style.setProperty('--theme-reveal-radius', `${radius}px`);

    startViewTransition.call(document, () => {
      flushSync(() => setTheme(nextTheme));
    });
  }, [theme]);

  const value = useMemo(
    () => ({ theme, toggleTheme }),
    [theme, toggleTheme],
  );

  return <ThemeContext.Provider value={value}>{children}</ThemeContext.Provider>;
}
