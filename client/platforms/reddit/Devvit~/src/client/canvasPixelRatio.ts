// The device pixels of the Unity canvas per CSS pixel: the ratio of the screen, kept within the limits of the game. A pixel
// art game wants at least 2 (a frame of 620x512 at DPR 1, the inline view of a post on a desktop, gets a whole zoom of 2,
// so a thin font loses no stroke); a heavy game caps it on phones of DPR 3. A ratio the browser does not know counts as 1.
export type PixelRatioLimits = { min: number; max: number };

export function canvasPixelRatio(devicePixelRatio: number, limits: PixelRatioLimits): number {
  if (!(limits.min > 0 && limits.min <= limits.max)) throw new Error(`canvasPixelRatio: bad limits ${limits.min}..${limits.max}`);

  return Math.min(Math.max(devicePixelRatio > 0 ? devicePixelRatio : 1, limits.min), limits.max);
}
