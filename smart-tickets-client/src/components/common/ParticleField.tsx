import { useRef } from 'react';
import { useParticles } from '../../hooks/useParticles';

/**
 * ParticleField — Container DOM pour les particules interactives.
 * Le hook useParticles injecte les éléments directement dans ce div.
 */
export function ParticleField() {
  const containerRef = useRef<HTMLDivElement>(null);
  useParticles(containerRef, 80);

  return <div ref={containerRef} className="particles-layer" />;
}
