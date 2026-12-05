// The splash of a post: the light page of the inline view (the poster and PLAY, no Unity) whose PLAY opens the game in
// the expanded view of Devvit (a large modal on a desktop, the whole screen on a phone). The game is another entrypoint of
// devvit.json, its page runs `runPage` with `load: 'now'`. The files of Unity are prefetched a while after the splash is
// painted, so the expanded view starts from the HTTP cache. The ids are those of the poster: #poster-play, #game-error.

import { requestExpandedMode } from '@devvit/web/client';
import { prefetchUnity } from './loader';

export type SplashOptions = {
  // The entrypoint of devvit.json the expanded view opens (the page of the game).
  gameEntry: string;
};

// The parts of the DOM the splash touches; HTMLElements of the page, plain objects in the tests.
export type SplashDom = {
  play: { hidden: HTMLElement['hidden']; addEventListener(type: 'click', listener: (event: MouseEvent) => void): void };
  error: { textContent: string | null; style: { display: string } };
};

export type ExpandGame = (event: MouseEvent, entry: string) => void;

const PREFETCH_DELAY_MS = 3000;

// Shows PLAY; every press opens the game (closing the expanded view brings the splash back, PLAY opens it again).
export function installSplash(dom: SplashDom, expand: ExpandGame, options: SplashOptions): void {
  dom.play.hidden = false;
  dom.play.addEventListener('click', (event) => {
    try {
      expand(event, options.gameEntry);
    } catch (reason) {
      dom.error.textContent = String(reason);
      dom.error.style.display = 'block';
    }
  });
}

function element<T extends HTMLElement>(id: string): T {
  const found = document.getElementById(id);
  if (!found) throw new Error(`#${id} is missing in the splash page`);
  return found as T;
}

export function runSplash(options: SplashOptions): void {
  installSplash({ play: element<HTMLButtonElement>('poster-play'), error: element('game-error') }, requestExpandedMode, options);
  window.addEventListener('load', () => setTimeout(prefetchUnity, PREFETCH_DELAY_MS), { once: true });
}
