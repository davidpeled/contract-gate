import { defineConfig } from 'vitest/config';

export default defineConfig({
  // The tests use legacy TypeScript decorators, and tsconfig.json covers only src.
  oxc: { decorator: { legacy: true, emitDecoratorMetadata: true } },
  test: { include: ['test/**/*.test.ts'], environment: 'node' },
});
