import { devvit } from '@devvit/start/vite';
import { defineConfig } from 'vite';

// The page (src/client/index.html) and the server (src/server/index.ts) of the app, built by the plugin of Devvit into
// dist/client and dist/server/index.cjs (devvit.json). The kit comes as TypeScript sources (`file:` dependency).
export default defineConfig({
  plugins: [devvit()],
});
