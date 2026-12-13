import type { ReactNode } from 'react';

interface SmartTicketsWordmarkProps {
  children?: ReactNode;
  className?: string;
}

export function SmartTicketsWordmark({ children, className = '' }: SmartTicketsWordmarkProps) {
  return (
    <span className={`smart-tickets-wordmark ${className}`.trim()}>
      <span className="smart-tickets-wordmark__smart">SMART</span>{' '}
      <span className="smart-tickets-wordmark__tickets">TICKETS</span>
      {children && <> {children}</>}
    </span>
  );
}
