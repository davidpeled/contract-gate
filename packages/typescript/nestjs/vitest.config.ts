import * as path from 'node:path';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  // The tests use legacy TypeScript decorators, and tsconfig.json covers only src.
  oxc: { decorator: { legacy: true, emitDecoratorMetadata: true } },
  resolve: { alias: { '@contract-gate/core': path.resolve(__dirname, '../core/src/index.ts') } },
  test: { include: ['test/**/*.test.ts'], environment: 'node' },
});
