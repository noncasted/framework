import { describe, expect, it } from 'vitest';
import { canvasPixelRatio } from './canvasPixelRatio';

describe('canvasPixelRatio', () => {
  const limits = { min: 2, max: 3 };

  it('is at least the minimum on a screen of a lower density', () => {
    expect(canvasPixelRatio(1, limits)).toBe(2);
    expect(canvasPixelRatio(1.5, limits)).toBe(2);
    expect(canvasPixelRatio(0, limits)).toBe(2);
  });

  it('is the ratio of the screen between the limits, the maximum above them', () => {
    expect(canvasPixelRatio(2.5, limits)).toBe(2.5);
    expect(canvasPixelRatio(4, limits)).toBe(3);
  });

  it('refuses limits that are not a range', () => {
    expect(() => canvasPixelRatio(1, { min: 3, max: 2 })).toThrow('bad limits');
  });
});
