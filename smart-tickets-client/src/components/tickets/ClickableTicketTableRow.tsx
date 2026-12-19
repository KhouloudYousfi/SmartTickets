import type { KeyboardEvent, ReactNode } from 'react';

interface ClickableTicketTableRowProps {
  label: string;
  onActivate: () => void;
  children: ReactNode;
  className?: string;
}

export default function ClickableTicketTableRow({
  label,
  onActivate,
  children,
  className = '',
}: ClickableTicketTableRowProps) {
  const handleKeyDown = (event: KeyboardEvent<HTMLTableRowElement>) => {
    if (event.target !== event.currentTarget || (event.key !== 'Enter' && event.key !== ' ')) return;
    event.preventDefault();
    onActivate();
  };

  return (
    <tr
      aria-label={`Ouvrir les détails du ticket ${label}`}
      tabIndex={0}
      onClick={onActivate}
      onKeyDown={handleKeyDown}
      className={`cursor-pointer transition-colors hover:bg-orange-500/10 focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary ${className}`}
    >
      {children}
    </tr>
  );
}
