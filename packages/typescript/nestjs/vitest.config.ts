import * as path from 'node:path';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  resolve: { alias: { '@contract-gate/core': path.resolve(__dirname, '../core/src/index.ts') } },
  test: { include: ['test/**/*.test.ts'], environment: 'node' },
});
