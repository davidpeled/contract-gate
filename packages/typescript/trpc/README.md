# @contract-gate/trpc

Contract Gate adapter (top layer) for [tRPC](https://trpc.io) routers. It walks the router's procedures and turns each into an operation of the normalized contract, so the API gate's rules apply to tRPC the same way they apply to OpenAPI, GraphQL and proto.

| tRPC | Normalized model |
| --- | --- |
| `orders.get` query | operation `query orders.get` |
| `orders.create` mutation | operation `mutation orders.create` |
| `.input(...)` (chained inputs are merged) | request body, media type `trpc` |
| `.output(...)` | `200` response, media type `trpc` |

Removing a procedure is API001, a new required input field is API012, a narrowed output type is a breaking response change, and so on. Procedures without `.output()` have no response schema to compare, so declare outputs on the procedures you want gated.

```ts
import { TrpcContractSource } from '@contract-gate/trpc';
import { CheckApiCompatibility, FileContractSource } from '@contract-gate/core';
import { appRouter } from './router';

// Write the snapshot that the gate compares (commit it, or generate it in CI on base and head):
const contract = await new TrpcContractSource(appRouter, { version: '1.4.0' }).load();
```

Validators are converted with zod v4's `z.toJSONSchema`. For other validators pass `toJsonSchema: (validator, io) => jsonSchema`.
