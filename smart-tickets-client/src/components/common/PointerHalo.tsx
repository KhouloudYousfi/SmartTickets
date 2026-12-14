import { useEffect, useRef } from 'react';

export function PointerHalo() {
  const haloRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const halo = haloRef.current;
    if (!halo) return undefined;

    const onPointerMove = (event: PointerEvent) => {
      halo.style.transform = `translate3d(${event.clientX}px, ${event.clientY}px, 0) translate(-50%, -50%)`;
      halo.style.opacity = '1';
    };

    window.addEventListener('pointermove', onPointerMove, { passive: true });
    return () => window.removeEventListener('pointermove', onPointerMove);
  }, []);

  return <div ref={haloRef} className="pointer-follow-halo" aria-hidden="true" />;
}
