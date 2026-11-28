import { ReactNode } from 'react';

interface GlassCardProps {
  children: ReactNode;
  className?: string;
  maxWidth?: string;
}

export function GlassCard({ children, className = '', maxWidth = '480px' }: GlassCardProps) {
  return (
    <div
      style={{
        position: 'relative',
        zIndex: 20,
        width: '100%',
        maxWidth,
        padding: '40px',
        background: 'rgba(20, 20, 20, 0.9)',
        backdropFilter: 'blur(12px)',
        WebkitBackdropFilter: 'blur(12px)',
        border: '1px solid rgba(255, 255, 255, 0.05)',
        borderRadius: '16px',
        boxShadow: '0 25px 50px -12px rgba(0, 0, 0, 0.7)',
      }}
      className={className}
    >
      {children}
    </div>
  );
}
