import { fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ThemeToggleButton } from '../components/common/ThemeToggleButton';
import { ThemeProvider } from '../contexts/ThemeProvider';
import { useTheme } from '../contexts/ThemeContext';

function ThemeStatus() {
  const { theme } = useTheme();
  return (
    <>
      <span data-testid="theme">{theme}</span>
      <ThemeToggleButton />
    </>
  );
}

describe('ThemeProvider', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  beforeEach(() => {
    window.localStorage.clear();
    document.documentElement.removeAttribute('data-theme');
    document.documentElement.classList.remove('dark');
    document.documentElement.style.removeProperty('color-scheme');
  });

  it('restores and persists the selected theme', () => {
    window.localStorage.setItem('smart-tickets-theme', 'light');

    render(
      <ThemeProvider>
        <ThemeStatus />
      </ThemeProvider>,
    );

    expect(screen.getByTestId('theme')).toHaveTextContent('light');
    expect(document.documentElement).toHaveAttribute('data-theme', 'light');

    fireEvent.click(screen.getByRole('button', { name: 'Activer le mode sombre' }));

    expect(screen.getByTestId('theme')).toHaveTextContent('dark');
    expect(window.localStorage.getItem('smart-tickets-theme')).toBe('dark');
  });

  it('continues with the default theme when browser storage access is denied', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('Storage access denied', 'SecurityError');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('Storage access denied', 'SecurityError');
    });

    render(
      <ThemeProvider>
        <ThemeStatus />
      </ThemeProvider>,
    );

    expect(screen.getByTestId('theme')).toHaveTextContent('dark');
    expect(document.documentElement).toHaveAttribute('data-theme', 'dark');
  });
});
