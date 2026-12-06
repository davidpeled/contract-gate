---
name: add-schema-adapter
description: Extend Contract Gate itself with a new schema source adapter (a framework, schema language or external diff tool) in the .NET, Python or TypeScript library. Use when contributing to the Contract Gate repository.
---

# Add a schema source adapter to Contract Gate

Every library uses the same layering; adapters are the only per-source code:

```
domain          SchemaNode / ApiContract model, ContractDiffer, policy, event rules      (never changes for a new source)
application     ports (IApiContractSource / ApiContractSource, ContractParser) + use cases
infrastructure  parsers (OpenAPI, GraphQL, proto), file/git sources, registry files, reports
adapters        framework packages: Swashbuckle, NSwag, FastAPI, Flask, NestJS, tRPC, ...                      (new code goes here)
```

## Two kinds of adapter

1. **Schema language** (for example RAML, Smithy, TypeSpec): implement the parser port and register it.
   - TS: `class RamlParser implements ContractParser`, then `new ParserRegistry().register(new RamlParser())`.
   - Python: an object with `format`, `can_parse`, `parse`, then `ParserRegistry().register(...)`.
   - .NET: `IContractParser`, then `new ParserRegistry().Register(...)`.
   Map the source onto `SchemaNode`: `type`, `nullable`, `enum`, `properties` + `required`, `items`,
   `constraints`, `ref` (name of the named type; cut recursion at the first repeat), `fieldNumber`.
2. **Framework** (for example Litestar, Fastify, Hono): implement the contract source port by
   producing an OpenAPI document in-process and handing it to `OpenApiParser.fromDocument` /
   `from_document` / `FromDocument`. See `packages/dotnet/swashbuckle`, `packages/dotnet/nswag`,
   `packages/python/fastapi`, `packages/python/flask`, `packages/typescript/nestjs` and
   `packages/typescript/express-zod`. When the framework has no OpenAPI generator, build the model
   directly: `packages/dotnet/aspnetcore` reads ApiExplorer and `packages/typescript/trpc` converts
   validators with `jsonSchemaToNode`.
3. **Event registry** (for example Apicurio, AWS Glue): implement `EventRegistrySource` returning
   events, versions, statuses and payload hashes. See the Confluent source in each core.

## Checklist

- New Nx project under `packages/<language>/<adapter>` with a `project.json` that has
  `implicitDependencies` on the core project of that language and tags `lang:<language>`, `layer:adapter`.
- A test project that builds a tiny app in two versions and asserts the gate result (see the existing adapter tests).
- No change to the domain layer. If the new source needs a new rule, add it to `conformance/RULES.md`,
  add fixtures under `conformance/`, and implement it in **all three** languages in the same PR.
- `npx nx affected -t lint test build` must pass.
