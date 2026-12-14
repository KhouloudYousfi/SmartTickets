import { useRef } from 'react';
import { useParticles } from '../../hooks/useParticles';

interface ParticleFieldProps {
  count?: number;
}

export function ParticleField({ count = 42 }: ParticleFieldProps) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  useParticles(canvasRef, count);

  return <canvas ref={canvasRef} className="particles-canvas" aria-hidden="true" />;
}
