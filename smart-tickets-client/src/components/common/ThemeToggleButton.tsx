import { Moon, Sun } from 'lucide-react';
import { useTheme } from '../../contexts/ThemeContext';

interface ThemeToggleButtonProps {
  className?: string;
}

export function ThemeToggleButton({ className = '' }: ThemeToggleButtonProps) {
  const { theme, toggleTheme } = useTheme();
  const actionLabel = theme === 'dark' ? 'Activer le mode clair' : 'Activer le mode sombre';

  return (
    <button
      type="button"
      onClick={(event) => {
        const bounds = event.currentTarget.getBoundingClientRect();
        toggleTheme({ x: bounds.left + bounds.width / 2, y: bounds.top + bounds.height / 2 });
      }}
      aria-label={actionLabel}
      aria-pressed={theme === 'light'}
      title={theme === 'dark' ? 'Mode clair' : 'Mode sombre'}
      className={`theme-toggle-button relative flex h-9 w-9 items-center justify-center rounded-full border border-white/10 bg-white/[0.03] text-gray-300 transition-colors hover:border-primary/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary ${className}`.trim()}
    >
      <Sun aria-hidden="true" className="theme-toggle-icon theme-toggle-icon--sun h-4 w-4" />
      <Moon aria-hidden="true" className="theme-toggle-icon theme-toggle-icon--moon h-4 w-4" />
    </button>
  );
}
