import { describe, expect, it } from 'vitest';
import { installSplash, type SplashDom } from './splash';

function dom() {
  const clicks: ((event: MouseEvent) => void)[] = [];
  const parts = {
    play: { hidden: true, addEventListener: (_type: 'click', listener: (event: MouseEvent) => void) => void clicks.push(listener) },
    error: { textContent: '' as string | null, style: { display: 'none' } },
  } satisfies SplashDom;
  return { parts, click: (event: MouseEvent) => clicks.forEach((listener) => listener(event)) };
}

describe('the splash', () => {
  it('shows PLAY and opens the entry of the game on every press, with the event of the press', () => {
    const page = dom();
    const opened: [MouseEvent, string][] = [];
    installSplash(page.parts, (event, entry) => opened.push([event, entry]), { gameEntry: 'game' });

    expect(page.parts.play.hidden).toBe(false);

    const first = { type: 'click' } as MouseEvent;
    const second = { type: 'click' } as MouseEvent;
    page.click(first);
    page.click(second);

    expect(opened).toEqual([
      [first, 'game'],
      [second, 'game'],
    ]);
  });

  it('shows the refusal of the expanded view on the error line', () => {
    const page = dom();
    installSplash(
      page.parts,
      () => {
        throw new Error('no expanded view');
      },
      { gameEntry: 'game' }
    );

    page.click({ type: 'click' } as MouseEvent);

    expect(page.parts.error).toEqual({ textContent: 'Error: no expanded view', style: { display: 'block' } });
  });
});
