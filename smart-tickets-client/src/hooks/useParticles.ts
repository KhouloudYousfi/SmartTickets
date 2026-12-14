import { useEffect, useRef, type RefObject } from 'react';

interface Particle {
  x: number;
  y: number;
  vx: number;
  vy: number;
  radius: number;
}

export function useParticles(canvasRef: RefObject<HTMLCanvasElement | null>, count = 42) {
  const animationFrame = useRef<number | null>(null);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas || typeof CanvasRenderingContext2D === 'undefined') return undefined;
    const context = canvas?.getContext('2d');
    if (!context) return undefined;

    const motionPreference = window.matchMedia?.('(prefers-reduced-motion: reduce)');
    const particles: Particle[] = [];
    const pointer = { x: -1000, y: -1000 };
    let width = 0;
    let height = 0;
    let lastFrameTime = 0;

    const resize = () => {
      const bounds = canvas.getBoundingClientRect();
      const pixelRatio = Math.min(window.devicePixelRatio || 1, 1.5);
      width = bounds.width;
      height = bounds.height;
      canvas.width = Math.round(width * pixelRatio);
      canvas.height = Math.round(height * pixelRatio);
      context.setTransform(pixelRatio, 0, 0, pixelRatio, 0, 0);

      if (particles.length === 0) {
        for (let index = 0; index < count; index += 1) {
          particles.push({
            x: Math.random() * width,
            y: Math.random() * height,
            vx: (Math.random() - 0.5) * 0.32,
            vy: (Math.random() - 0.5) * 0.32,
            radius: 1 + Math.random() * 1.2,
          });
        }
      } else {
        particles.forEach((particle) => {
          particle.x = Math.min(particle.x, width);
          particle.y = Math.min(particle.y, height);
        });
      }
      draw(0, false);
    };

    const draw = (time: number, animate: boolean) => {
      context.clearRect(0, 0, width, height);
      const lightTheme = document.documentElement.dataset.theme === 'light';
      const maxInteractionDistance = 160;

      particles.forEach((particle) => {
        if (animate) {
          particle.x += particle.vx;
          particle.y += particle.vy;

          if (particle.x < 0) particle.x = width;
          if (particle.x > width) particle.x = 0;
          if (particle.y < 0) particle.y = height;
          if (particle.y > height) particle.y = 0;

          const dx = particle.x - pointer.x;
          const dy = particle.y - pointer.y;
          const distance = Math.hypot(dx, dy);
          if (distance > 0 && distance < maxInteractionDistance) {
            const force = (maxInteractionDistance - distance) / maxInteractionDistance;
            particle.x += (dx / distance) * force * 2.8;
            particle.y += (dy / distance) * force * 2.8;
          }
        }

        context.beginPath();
        context.arc(particle.x, particle.y, particle.radius, 0, Math.PI * 2);
        context.fillStyle = lightTheme ? 'rgba(194, 77, 32, 0.68)' : 'rgba(255, 106, 44, 0.84)';
        context.fill();
      });

      context.lineWidth = 0.85;
      for (let first = 0; first < particles.length; first += 1) {
        for (let second = first + 1; second < particles.length; second += 1) {
          const start = particles[first];
          const end = particles[second];
          const distance = Math.hypot(start.x - end.x, start.y - end.y);
          if (distance >= 104) continue;

          context.beginPath();
          context.moveTo(start.x, start.y);
          context.lineTo(end.x, end.y);
          context.strokeStyle = lightTheme
            ? `rgba(194, 77, 32, ${(1 - distance / 104) * 0.2})`
            : `rgba(255, 106, 44, ${(1 - distance / 104) * 0.26})`;
          context.stroke();
        }
      }

      lastFrameTime = time;
    };

    const stop = () => {
      if (animationFrame.current !== null) cancelAnimationFrame(animationFrame.current);
      animationFrame.current = null;
    };

    const render = (time: number) => {
      animationFrame.current = null;
      if (document.visibilityState === 'hidden') return;
      if (time - lastFrameTime < 1000 / 30) {
        animationFrame.current = requestAnimationFrame(render);
        return;
      }
      draw(time, true);
      animationFrame.current = requestAnimationFrame(render);
    };

    const start = () => {
      if (document.visibilityState === 'hidden' || animationFrame.current !== null) return;
      if (motionPreference?.matches) {
        draw(0, false);
        return;
      }
      animationFrame.current = requestAnimationFrame(render);
    };

    const onPointerMove = (event: PointerEvent) => {
      pointer.x = event.clientX;
      pointer.y = event.clientY;
    };
    const onVisibilityChange = () => {
      if (document.visibilityState === 'hidden') stop();
      else start();
    };
    const onMotionPreferenceChange = () => {
      stop();
      if (motionPreference?.matches) window.removeEventListener('pointermove', onPointerMove);
      else window.addEventListener('pointermove', onPointerMove, { passive: true });
      start();
    };
    const onThemeChange = () => {
      if (motionPreference?.matches) draw(0, false);
    };

    resize();
    if (!motionPreference?.matches) window.addEventListener('pointermove', onPointerMove, { passive: true });
    window.addEventListener('resize', resize);
    document.addEventListener('visibilitychange', onVisibilityChange);
    window.addEventListener('smart-tickets-theme-change', onThemeChange);
    motionPreference?.addEventListener('change', onMotionPreferenceChange);
    start();

    return () => {
      stop();
      window.removeEventListener('pointermove', onPointerMove);
      window.removeEventListener('resize', resize);
      document.removeEventListener('visibilitychange', onVisibilityChange);
      window.removeEventListener('smart-tickets-theme-change', onThemeChange);
      motionPreference?.removeEventListener('change', onMotionPreferenceChange);
    };
  }, [canvasRef, count]);
}
