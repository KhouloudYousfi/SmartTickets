import { fireEvent, render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { PointerHalo } from '../components/common/PointerHalo';

describe('PointerHalo', () => {
  it('follows pointer movement without intercepting interaction', () => {
    const { container } = render(<PointerHalo />);
    const halo = container.firstElementChild as HTMLDivElement;

    fireEvent.pointerMove(window, { clientX: 240, clientY: 120 });

    expect(halo.style.opacity).toBe('1');
    expect(halo.style.transform).toContain('translate3d(240px, 120px, 0)');
    expect(halo).toHaveAttribute('aria-hidden', 'true');
  });
});
