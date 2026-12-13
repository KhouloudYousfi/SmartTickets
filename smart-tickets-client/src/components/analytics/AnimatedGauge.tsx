import { useEffect, useState } from 'react';
import { useViewportVisible } from './useViewportVisible';
import { useTheme } from '../../contexts/ThemeContext';

interface AnimatedGaugeProps {
  label: string;
  value: number | null | undefined;
  maximum?: number;
  decimals?: number;
  percentage?: boolean;
}

export default function AnimatedGauge({
  label,
  value,
  maximum = 1,
  decimals = 1,
  percentage = true,
}: AnimatedGaugeProps) {
  const { theme } = useTheme();
  const { ref, visible } = useViewportVisible(0.2);
  const normalized = typeof value === 'number' && Number.isFinite(value)
    ? Math.min(1, Math.max(0, value / maximum))
    : null;
  const [animatedRatio, setAnimatedRatio] = useState(0);

  useEffect(() => {
    if (!visible || normalized === null) {
      setAnimatedRatio(0);
      return undefined;
    }
    const startedAt = performance.now();
    let frame = 0;
    const animate = (now: number) => {
      const progress = Math.min((now - startedAt) / 900, 1);
      setAnimatedRatio(normalized * (1 - Math.pow(1 - progress, 3)));
      if (progress < 1) frame = requestAnimationFrame(animate);
    };
    frame = requestAnimationFrame(animate);
    return () => cancelAnimationFrame(frame);
  }, [normalized, visible]);

  const displayValue = value == null || !Number.isFinite(value)
    ? 'N/A'
    : `${(percentage ? value * 100 : value).toFixed(decimals)}${percentage ? '%' : ''}`;
  const angle = -90 + animatedRatio * 180;

  return (
    <div ref={ref} aria-label={`${label} gauge`} className="grid h-full min-h-[116px] grid-cols-1 items-center gap-1 rounded-xl border p-2 sm:grid-cols-[minmax(0,1.2fr)_minmax(0,.8fr)] sm:gap-0 sm:p-1" style={{ backgroundColor: 'var(--theme-elevated)', borderColor: 'var(--theme-border)' }}>
      {normalized === null ? <div className="flex h-24 items-center justify-center text-sm text-gray-500">N/A</div> : (
        <svg viewBox="0 0 200 120" className="h-24 w-full max-w-[190px] justify-self-center" role="img" aria-label={`${label} ${displayValue}`}>
          <path d="M 18 96 A 82 82 0 0 1 182 96" fill="none" stroke="var(--theme-chart-track)" strokeWidth="15" strokeLinecap="round" />
          <path d="M 18 96 A 82 82 0 0 1 182 96" fill="none" stroke="#f05a28" strokeWidth="15" strokeLinecap="round" pathLength="100" strokeDasharray={`${animatedRatio * 100} 100`} />
          {Array.from({ length: 21 }, (_, index) => {
            const ratio = index / 20;
            const radians = (180 - ratio * 180) * Math.PI / 180;
            const outerRadius = 70;
            const innerRadius = index % 5 === 0 ? 59 : 64;
            const major = index % 5 === 0;
            return (
              <line
                key={index}
                x1={100 + Math.cos(radians) * outerRadius}
                y1={96 - Math.sin(radians) * outerRadius}
                x2={100 + Math.cos(radians) * innerRadius}
                y2={96 - Math.sin(radians) * innerRadius}
                stroke={major ? '#f05a28' : theme === 'light' ? '#b9aa99' : '#74665b'}
                strokeWidth={major ? 2 : 1}
              />
            );
          })}
          <line x1="100" y1="96" x2="100" y2="31" stroke="#f05a28" strokeWidth="3" strokeLinecap="round" style={{ transformOrigin: '100px 96px', transform: `rotate(${angle}deg)` }} />
          <circle cx="100" cy="96" r="6" fill="#f05a28" />
        </svg>
      )}
      <div className="flex min-w-0 flex-col items-center justify-center text-center sm:items-start sm:text-left">
        <strong className="text-text-primary text-lg font-bold">{displayValue}</strong>
        <span className="break-words text-[11px] text-gray-400">{label}</span>
      </div>
    </div>
  );
}
