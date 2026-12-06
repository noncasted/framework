import { defineConfig } from 'eslint/config';
import globals from 'globals';
import js from '@eslint/js';
import tseslint from 'typescript-eslint';

// Every side with the tsconfig of its project (the type-aware rules need it): the page, the server, the two halves of the
// app template.
const side = (files, project, browser) => ({
  extends: [js.configs.recommended, ...tseslint.configs.recommended],
  files,
  languageOptions: {
    ecmaVersion: 2023,
    globals: browser ? globals.browser : globals.node,
    parserOptions: { project: [project], tsconfigRootDir: import.meta.dirname },
  },
});

export default defineConfig([
  { ignores: ['**/node_modules/**', '**/dist/**', 'eslint.config.js', '**/vite.config.ts'] },
  side(['src/client/**/*.ts'], './tools/tsconfig.client.json', true),
  side(['src/server/**/*.ts'], './tools/tsconfig.server.json', false),
  side(['app-template/src/client/**/*.ts'], './tools/tsconfig.template-client.json', true),
  side(['app-template/src/server/**/*.ts'], './tools/tsconfig.template-server.json', false),
  {
    files: ['**/*.ts'],
    rules: {
      '@typescript-eslint/no-floating-promises': 'error',
    },
  },
]);
