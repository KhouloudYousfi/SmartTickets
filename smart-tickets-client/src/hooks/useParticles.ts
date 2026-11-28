/**
 * useParticles — Système de particules interactives
 * Port exact du JS de code.html vers React hooks
 */
import { useEffect, useRef, useCallback } from 'react';

interface Particle {
  el: HTMLDivElement;
  x: number;
  y: number;
  vx: number;
  vy: number;
  offsetX: number;
  offsetY: number;
}

export function useParticles(containerRef: React.RefObject<HTMLDivElement | null>, count = 25) {
  const particlesRef = useRef<Particle[]>([]);
  const mouseRef = useRef({ x: window.innerWidth / 2, y: window.innerHeight / 2 });
  const rafRef = useRef(0);

  const init = useCallback(() => {
    const container = containerRef.current;
    if (!container) return;

    // Nettoyer les anciennes particules DOM
    particlesRef.current.forEach(p => p.el.remove());
    particlesRef.current = [];

    for (let i = 0; i < count; i++) {
      const el = document.createElement('div');
      const size = 2 + Math.random() * 2;
      const isWhite = Math.random() > 0.5;

      el.style.cssText = `
        position: absolute;
        width: ${size}px;
        height: ${size}px;
        border-radius: 50%;
        background-color: ${isWhite ? '#FFFFFF' : '#F05A28'};
        box-shadow: 0 0 4px ${isWhite ? '#FFFFFF' : '#FF6A2C'};
        transition: transform 0.5s cubic-bezier(0.25, 0.46, 0.45, 0.94);
        pointer-events: none;
      `;

      const x = Math.random() * 100;
      const y = Math.random() * 100;
      el.style.left = `${x}%`;
      el.style.top = `${y}%`;
      container.appendChild(el);

      particlesRef.current.push({
        el,
        x,
        y,
        vx: (Math.random() - 0.5) * 0.05,
        vy: (Math.random() - 0.5) * 0.05,
        offsetX: 0,
        offsetY: 0,
      });
    }
  }, [containerRef, count]);

  useEffect(() => {
    init();

    const handleMouseMove = (e: MouseEvent) => {
      mouseRef.current = { x: e.clientX, y: e.clientY };
    };
    window.addEventListener('mousemove', handleMouseMove);

    const animate = () => {
      particlesRef.current.forEach(p => {
        p.x += p.vx;
        p.y += p.vy;

        if (p.x < 0) p.x = 100;
        if (p.x > 100) p.x = 0;
        if (p.y < 0) p.y = 100;
        if (p.y > 100) p.y = 0;

        const rect = p.el.getBoundingClientRect();
        const pX = rect.left + rect.width / 2;
        const pY = rect.top + rect.height / 2;
        const dx = mouseRef.current.x - pX;
        const dy = mouseRef.current.y - pY;
        const dist = Math.sqrt(dx * dx + dy * dy);
        const maxDist = 150;

        if (dist < maxDist && dist > 0) {
          const force = (maxDist - dist) / maxDist;
          p.offsetX = -(dx / dist) * force * 30;
          p.offsetY = -(dy / dist) * force * 30;
        } else {
          p.offsetX *= 0.9;
          p.offsetY *= 0.9;
        }

        p.el.style.left = `${p.x}%`;
        p.el.style.top = `${p.y}%`;
        p.el.style.transform = `translate(${p.offsetX}px, ${p.offsetY}px)`;
      });

      rafRef.current = requestAnimationFrame(animate);
    };

    rafRef.current = requestAnimationFrame(animate);

    return () => {
      window.removeEventListener('mousemove', handleMouseMove);
      cancelAnimationFrame(rafRef.current);
      particlesRef.current.forEach(p => p.el.remove());
      particlesRef.current = [];
    };
  }, [init]);
}
