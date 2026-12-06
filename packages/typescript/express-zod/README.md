# @contract-gate/express-zod

Contract Gate adapter (top layer) for Express services that describe their routes with [zod](https://zod.dev) through [`@asteasolutions/zod-to-openapi`](https://github.com/asteasolutions/zod-to-openapi). The same zod schemas validate requests and define the contract.

```ts
import { ZodRegistryContractSource, undocumentedRoutes } from '@contract-gate/express-zod';
import { registry } from './openapi-registry';
import { app } from './app';

const source = new ZodRegistryContractSource(registry, { version: '1.4.0' }); // openapi: '3.1.0' is optional
const contract = await source.load();

// In a test: every Express route must be in the contract, or it escapes the gate.
expect(undocumentedRoutes(app, contract)).toEqual([]);
```

- `generateZodOpenApiDocument(registry, options)` returns the OpenAPI document if you want to commit it as a snapshot and gate it with the CLI.
- `listExpressRoutes(app)` works with Express 4 and 5, including mounted routers.
