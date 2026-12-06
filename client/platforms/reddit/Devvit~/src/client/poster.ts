// The poster of the page: the HTML the game draws at once over the canvas (the inline view must show content in under a
// second), with the progress of the startup, the PLAY button (Unity loads on the tap: Lighthouse of the inline view, the
// gesture for the sound) and the error line. Its look is the game's (index.html, css); the kit drives it by the ids
// #game-poster, #poster-progress (role progressbar), #game-progress (its fill), #poster-play, #game-error.
// window.loadingScreen / window.loadingStatus are the cover of the web template the startup of a game drives
// (StartupPage.jslib of the game: hide on the first frame of the first screen, showInstantly + startFailed on a failure).

// The parts of the DOM the controller touches; HTMLElements of the page, plain objects in the tests.
export type PosterDom = {
  root: { classList: { add(name: string): void; remove(name: string): void } };
  progressBar: { hidden: HTMLElement['hidden']; setAttribute(name: string, value: string): void };
  progressFill: { style: { transform: string } };
  play: { hidden: HTMLElement['hidden']; addEventListener(type: 'click', listener: (event: MouseEvent) => void, options: { once: boolean }): void };
  error: { textContent: string | null; style: { display: string } };
};

export type Poster = {
  // The progress of the startup, 0..1; it never goes back.
  progress: (value: number) => void;
  // PLAY instead of the progress bar; resolves with the first press (a user gesture: sound may start after it, the expanded
  // view may be requested with it).
  waitForPlay: () => Promise<MouseEvent>;
  hide: () => void;
  show: () => void;
  // The error line over the poster.
  fail: (message: string) => void;
};

declare global {
  interface Window {
    loadingScreen: { hide: () => void; showInstantly: () => void; fail: (message: string) => void };
    loadingStatus: { startFailed: () => void };
  }
}

export const startFailedText = 'The game failed to start. Reload the page.';

function element<T extends HTMLElement>(id: string): T {
  const found = document.getElementById(id);
  if (!found) throw new Error(`#${id} is missing in index.html`);
  return found as T;
}

export function posterDom(): PosterDom {
  return {
    root: element('game-poster'),
    progressBar: element('poster-progress'),
    progressFill: element('game-progress'),
    play: element<HTMLButtonElement>('poster-play'),
    error: element('game-error'),
  };
}

export function createPoster(dom: PosterDom): Poster {
  let shown = 0;

  return {
    progress: (value) => {
      shown = Math.max(shown, Math.min(value, 1));
      // A transform: its transition runs on the compositor, also during the long frames of the engine.
      dom.progressFill.style.transform = `scaleX(${shown})`;
      dom.progressBar.setAttribute('aria-valuenow', String(Math.round(shown * 100)));
    },
    waitForPlay: () =>
      new Promise((resolve) => {
        dom.progressBar.hidden = true;
        dom.play.hidden = false;
        dom.play.addEventListener(
          'click',
          (event) => {
            dom.play.hidden = true;
            dom.progressBar.hidden = false;
            resolve(event);
          },
          { once: true }
        );
      }),
    hide: () => dom.root.classList.add('hidden'),
    show: () => dom.root.classList.remove('hidden'),
    fail: (message) => {
      dom.error.textContent = message;
      dom.error.style.display = 'block';
    },
  };
}

// The cover of the game is the poster.
export function installLoadingScreen(target: Pick<Window, 'loadingScreen' | 'loadingStatus'>, poster: Poster): void {
  target.loadingScreen = { hide: poster.hide, showInstantly: poster.show, fail: poster.fail };
  target.loadingStatus = { startFailed: () => poster.fail(startFailedText) };
}
