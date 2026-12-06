// The page of the Unity player in a post: the poster, the functions of the page for the jslibs of the platform reddit and
// the loading of Unity. A game calls `runPage` once from its script.ts (app-template/src/client/script.ts). The build
// is the one tools/scripts/reddit/devvit-pack.sh puts into public/Build (Game.* names).

import { context, getShareData, navigateTo, requestExpandedMode, showForm, showLoginPrompt, showShareSheet, showToast } from '@devvit/web/client';
import { installBridge } from './bridge';
import { canvasPixelRatio, type PixelRatioLimits } from './canvasPixelRatio';
import { type EarlyRequest, startEarlyRequests } from './earlyRequests';
import { playTarget } from './playTarget';
import { createPoster, installLoadingScreen, type Poster, posterDom } from './poster';
import { filesProgress, isGameStage, stageProgress } from './startupStages';
import { canStreamGzippedWasm, emptyCodeUrl, type InstantiateWasm, streamGzippedWasm } from './wasmStreaming';

export type PageOptions = {
  companyName: string;
  productName: string;
  productVersion: string;
  pixelRatio: PixelRatioLimits;
  // The requests of the game at its start, sent at PLAY (earlyRequests.ts).
  earlyRequests: readonly EarlyRequest[];
  // 'play': Unity loads by PLAY on the poster (the inline view keeps Lighthouse > 80); 'now': at once with the page (the
  // page of the game opened by the PLAY of a splash in the expanded view, splash.ts; measurements).
  load: 'play' | 'now';
  // With 'play': the entrypoint of devvit.json the PLAY of a phone opens in the expanded view (playTarget.ts) instead of
  // starting Unity in the post; its page runs `load: 'now'`. Undefined: PLAY starts Unity in the post everywhere.
  phoneEntry?: string;
};

type UnityConfig = {
  dataUrl: string;
  frameworkUrl: string;
  codeUrl: string;
  streamingAssetsUrl: string;
  companyName: string;
  productName: string;
  productVersion: string;
  devicePixelRatio: number;
  showBanner: (message: string, type: 'error' | 'warning' | 'info') => void;
  instantiateWasm?: InstantiateWasm;
};

declare function createUnityInstance(canvas: HTMLCanvasElement, config: UnityConfig, onProgress?: (progress: number) => void): Promise<unknown>;

declare global {
  // A stage of the startup reported by a game that has them (startupStages.ts); 'ready' hides the poster.
  var devvitStartupStage: (stage: string) => void;
}

const LOADER_URL = 'Build/Game.loader.js';
// Gzip as Unity writes it: the CDN sends it as application/gzip without Content-Encoding (wasmStreaming.ts).
const WASM_URL = 'Build/Game.wasm.unityweb';
// Unpacked: the CDN gzips text/plain on the fly and the browser unpacks it (devvit-pack.sh).
const DATA_URL = 'Build/Game.data.txt';
const FRAMEWORK_URL = 'Build/Game.framework.js';

// The files of Unity are fetched at a low priority a while after the page loaded (after the poster is painted), so PLAY
// starts from the HTTP cache (the streamed wasm too: it fetches the same url).
const PREFETCH_DELAY_MS = 3000;

// Also the splash (splash.ts) before it opens the page of the game.
export function prefetchUnity(): void {
  for (const file of [LOADER_URL, FRAMEWORK_URL, WASM_URL, DATA_URL]) {
    const link = document.createElement('link');
    link.rel = 'prefetch';
    link.href = file;
    document.head.appendChild(link);
  }
}

// Starts the download and the compilation of the wasm beside the loader script, where the browser can unpack it; the bar
// shows the mean of its download and of the files of the loader. Without DecompressionStream (Safari before 16.4) the
// loader of Unity downloads the wasm and unpacks it with pako.
function wasmStart(config: UnityConfig, poster: Poster): (unityProgress: number) => void {
  if (!canStreamGzippedWasm()) return (value) => poster.progress(filesProgress(value));

  let wasm = 0;
  let unity = 0;
  const show = () => poster.progress(filesProgress((wasm + unity) / 2));
  config.codeUrl = emptyCodeUrl();
  config.instantiateWasm = streamGzippedWasm(
    fetch,
    WASM_URL,
    (value) => {
      wasm = value;
      show();
    },
    (reason) => config.showBanner(String(reason), 'error')
  );
  return (value) => {
    unity = value;
    show();
  };
}

export function startUnity(canvas: HTMLCanvasElement, config: UnityConfig, poster: Poster, earlyRequests: readonly EarlyRequest[]): void {
  startEarlyRequests(fetch, earlyRequests);
  const onProgress = wasmStart(config, poster);
  const loader = document.createElement('script');
  loader.src = LOADER_URL;
  loader.onload = () => {
    createUnityInstance(canvas, config, onProgress)
      .then(() => {
        performance.mark('page.unity-ready');
        poster.progress(stageProgress('engine'));
      })
      .catch((message: unknown) => config.showBanner(String(message), 'error'));
  };
  document.body.appendChild(loader);
}

export function runPage(options: PageOptions): void {
  // Marks of the startup (performance.getEntriesByType('mark') of this frame, read by reddit-check --timing).
  performance.mark('page.loader');

  const poster = createPoster(posterDom());
  installLoadingScreen(window, poster);
  installBridge({ showForm, showShareSheet, getShareData, showLoginPrompt, showToast, navigateTo });

  const canvas = document.getElementById('game-canvas');
  if (!(canvas instanceof HTMLCanvasElement)) throw new Error('#game-canvas is missing in index.html');

  const config: UnityConfig = {
    dataUrl: DATA_URL,
    frameworkUrl: FRAMEWORK_URL,
    codeUrl: WASM_URL,
    streamingAssetsUrl: 'StreamingAssets',
    companyName: options.companyName,
    productName: options.productName,
    productVersion: options.productVersion,
    // Read once: a later zoom of the browser keeps the ratio of the start (the canvas still fills its box).
    devicePixelRatio: canvasPixelRatio(window.devicePixelRatio, options.pixelRatio),
    // window.alert is not available in a Devvit webview: errors go on top of the canvas, warnings to the console.
    showBanner: (message, type) => (type === 'error' ? poster.fail(message) : console.warn(message)),
  };

  globalThis.devvitStartupStage = (stage) => {
    if (!isGameStage(stage)) throw new Error(`devvitStartupStage: unknown stage ${stage}`);
    performance.mark(`page.${stage}`);
    poster.progress(stageProgress(stage));
    if (stage === 'ready') poster.hide();
  };

  const start = () => startUnity(canvas, config, poster, options.earlyRequests);

  if (options.load === 'now') {
    // After the first frame of the poster: requests started before it would count into its paint (LCP).
    requestAnimationFrame(() => requestAnimationFrame(start));
    return;
  }

  window.addEventListener('load', () => setTimeout(prefetchUnity, PREFETCH_DELAY_MS), { once: true });
  const expanded =
    options.phoneEntry !== undefined &&
    playTarget({ nativeClient: context.client !== undefined, userAgent: navigator.userAgent, maxTouchPoints: navigator.maxTouchPoints }) === 'expanded';
  // A phone: every PLAY opens the expanded view (closing it brings the post back with PLAY).
  const play = (): Promise<void> =>
    poster.waitForPlay().then((event) => {
      if (!expanded) return start();
      requestExpandedMode(event, options.phoneEntry as string);
      return play();
    });
  play().catch((reason: unknown) => poster.fail(String(reason)));
}
