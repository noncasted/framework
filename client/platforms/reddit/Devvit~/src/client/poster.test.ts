import { describe, expect, it } from 'vitest';
import { createPoster, installLoadingScreen, type PosterDom, startFailedText } from './poster';

function dom() {
  const classes = new Set<string>();
  const attributes = new Map<string, string>();
  const clicks: ((event: MouseEvent) => void)[] = [];
  const parts = {
    root: { classList: { add: (name: string) => void classes.add(name), remove: (name: string) => void classes.delete(name) } },
    progressBar: { hidden: false, setAttribute: (name: string, value: string) => void attributes.set(name, value) },
    progressFill: { style: { transform: '' } },
    play: { hidden: true, addEventListener: (_type: 'click', listener: (event: MouseEvent) => void) => void clicks.push(listener) },
    error: { textContent: '' as string | null, style: { display: 'none' } },
  } satisfies PosterDom;
  return { parts, classes, attributes, click: () => clicks.shift()?.({ type: 'click' } as MouseEvent) };
}

describe('the poster', () => {
  it('moves the bar only forward, up to the full bar', () => {
    const page = dom();
    const poster = createPoster(page.parts);
    poster.progress(0.4);
    poster.progress(0.2);

    expect(page.parts.progressFill.style.transform).toBe('scaleX(0.4)');
    expect(page.attributes.get('aria-valuenow')).toBe('40');

    poster.progress(3);
    expect(page.parts.progressFill.style.transform).toBe('scaleX(1)');
  });

  it('shows PLAY instead of the bar until the first press', async () => {
    const page = dom();
    const played = createPoster(page.parts).waitForPlay();

    expect([page.parts.play.hidden, page.parts.progressBar.hidden]).toEqual([false, true]);
    page.click();
    await played;
    expect([page.parts.play.hidden, page.parts.progressBar.hidden]).toEqual([true, false]);
  });

  it('is the loading cover of the game: hide, show again, the failed start', () => {
    const page = dom();
    const target = {} as Pick<Window, 'loadingScreen' | 'loadingStatus'>;
    installLoadingScreen(target, createPoster(page.parts));

    target.loadingScreen.hide();
    expect(page.classes.has('hidden')).toBe(true);
    target.loadingScreen.showInstantly();
    expect(page.classes.has('hidden')).toBe(false);
    target.loadingStatus.startFailed();
    expect([page.parts.error.textContent, page.parts.error.style.display]).toEqual([startFailedText, 'block']);
    target.loadingScreen.fail('no wasm');
    expect(page.parts.error.textContent).toBe('no wasm');
  });
});
