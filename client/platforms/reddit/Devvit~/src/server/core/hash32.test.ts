import { describe, expect, it } from 'vitest';
import { hash32 } from './hash32';

// Fixed vectors: a C# port of the game checks itself against the same numbers.
describe('hash32', () => {
  it('gives the fixed vectors', () => {
    expect(hash32('daily', 20261114)).toBe(890179088);
    expect(hash32('daily', 20261115)).toBe(4219840661);
    expect(hash32('daily', 20261208)).toBe(2993110429);
    expect(hash32('daily', 20261115) | 0).toBe(-75126635);
    expect(hash32('daily', 20261208) | 0).toBe(-1301856867);
  });
});
