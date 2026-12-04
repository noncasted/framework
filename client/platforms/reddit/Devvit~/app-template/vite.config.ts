import { devvit } from '@devvit/start/vite';
import { defineConfig } from 'vite';

// The page (src/client/index.html) and the server (src/server/index.ts) of the app, built by the plugin of Devvit into
// dist/client and dist/server/index.cjs (devvit.json). The kit comes as TypeScript sources behind the `file:` symlink in
// node_modules: preserveSymlinks keeps its path there, so its imports (hono, @devvit/web) resolve from the node_modules of
// the app - one copy of each, one `context` of Devvit. Without it they come from the node_modules of the kit folder.
export default defineConfig({
  plugins: [devvit()],
  resolve: { preserveSymlinks: true },
});
