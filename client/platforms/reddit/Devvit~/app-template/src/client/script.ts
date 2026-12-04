// The page of the game: everything is the kit, the game gives its names, its pixel ratio and its first requests.
import { runPage } from '@noncasted/devvit-kit/client';

runPage({
  companyName: 'noncasted',
  productName: 'My Game',
  productVersion: '0.1.0',
  pixelRatio: { min: 1, max: 2 },
  // The requests the game sends at its start, with the same method, path and body.
  earlyRequests: [{ method: 'GET', path: '/api/platform/user', body: '' }],
  // `VITE_UNITY_LOAD=now npm run build`: Unity at once with the page (measurements); by PLAY otherwise.
  load: import.meta.env.VITE_UNITY_LOAD === 'now' ? 'now' : 'play',
});
