---
name: setup-api-gate
description: Add the Contract Gate API breaking-change gate to a repository. Use when someone wants CI to fail on breaking OpenAPI, Swagger, GraphQL or protobuf changes, or asks to "add a breaking change check" to a .NET, Python or Node/TypeScript service.
---

# Set up the API breaking-change gate

The gate compares the service's contract on the pull request with the contract on the base branch
and fails on breaking changes (removed operations, removed or changed status codes, removed
response fields, narrowed request types, new required inputs, ...) unless the PR carries an
approval label (default `semver:major` or `breaking-change-approved`) or bumps the contract's major
version (`info.version` in OpenAPI, the package suffix such as `orders.v2` in protobuf).

The examples use `davidpeled/contract-gate`, the repository that hosts Contract Gate.

## 1. Find the contract source

Inspect the repository and pick the first that applies:

| Stack | Signal | Contract source |
| --- | --- | --- |
| ASP.NET Core + Swashbuckle | `Swashbuckle.AspNetCore` in a `.csproj` | `dotnet swagger tofile` (Swashbuckle CLI) or the `ContractGate.Adapters.Swashbuckle` NuGet package in a test |
| ASP.NET Core + NSwag | `NSwag.*` packages, `nswag.json` | `nswag run` output, or `NSwagContractSource(app.Services)` from `ContractGate.Adapters.NSwag` in a test |
| ASP.NET Core minimal APIs / controllers, no generator | `MapGet`/`MapPost` or controllers, no Swashbuckle/NSwag | `AspNetCoreContractSource(app.Services, version)` from `ContractGate.Adapters.AspNetCore` (needs `AddEndpointsApiExplorer()`) |
| ASP.NET Core 9+ built-in OpenAPI | `Microsoft.AspNetCore.OpenApi` + `Microsoft.Extensions.ApiDescription.Server` | the document generated at build time (`obj/*.json`, or set `OpenApiDocumentsDirectory`) |
| FastAPI | `fastapi` dependency | `contract-gate-fastapi module:app --output openapi.json` |
| Flask | `flask-openapi3`, `flask-smorest` or `apispec` | `export_openapi(app_or_api, 'openapi.json')` from `contract-gate-flask`; also assert `undocumented_routes(app, contract) == []` |
| Django | `django-ninja` or `djangorestframework` + `drf-spectacular` | `python manage.py spectacular --file openapi.yaml`, or `NinjaContractSource(api)` / `DrfSpectacularContractSource()` from `contract-gate-django` |
| NestJS | `@nestjs/swagger` | `writeNestJsOpenApi(app, 'openapi.json')` from `@contract-gate/nestjs` in a small script |
| Express + zod | `@asteasolutions/zod-to-openapi` | `generateZodOpenApiDocument(registry, { version })` from `@contract-gate/express-zod`; also assert `undocumentedRoutes(app, contract)` is empty |
| tRPC | `@trpc/server` | `new TrpcContractSource(appRouter, { version }).load()` from `@contract-gate/trpc`, written to `contract.json`; declare `.output()` on procedures to gate responses |
| tsoa | `tsoa.json` | `tsoa spec` output (`swagger.json`, OpenAPI 3) |
| GraphQL | `*.graphql` schema or code-first server | committed SDL, or a script that prints the schema |
| gRPC | `*.proto` | the `.proto` file itself |
| Committed spec | `openapi.yaml` / `openapi.json` already in git | the file itself |

Prefer **generating the contract in CI** from code over trusting a committed file. If a committed
file is used, also add a check that it is up to date (regenerate and `git diff --exit-code`).

## 2. Add the policy file

Create `contract-gate.json` at the repository root (all keys optional):

```json
{
  "api": {
    "failOn": "breaking",
    "allowBreakingLabels": ["semver:major", "breaking-change-approved"],
    "allowOnMajorVersionBump": true,
    "ignoreRules": []
  }
}
```

`failOn: "warning"` is stricter (also blocks removed request properties, new response enum values,
new status codes). Rule ids are documented in `conformance/RULES.md` of Contract Gate.

## 3. Add the workflow

`.github/workflows/contract-gate.yml`:

```yaml
name: contract-gate
on:
  pull_request:
    types: [opened, synchronize, reopened, labeled, unlabeled]
jobs:
  api:
    uses: davidpeled/contract-gate/.github/workflows/api-gate.yml@v1
    permissions: { contents: read, pull-requests: write }
    with:
      contract-path: openapi.json
      # Only when the contract is generated from code:
      generate-command: <command that writes openapi.json>
      # setup-dotnet: "8.0.x"     | setup-python: "3.12"
      # install-command: "dotnet tool restore" | "pip install -e ." | "npm ci"
```

The `labeled`/`unlabeled` triggers matter: adding the approval label must re-run the gate.

Generation commands by stack:

- Swashbuckle: add the tool (`dotnet new tool-manifest; dotnet tool install Swashbuckle.AspNetCore.Cli`), then
  `dotnet build -c Release && dotnet swagger tofile --output openapi.json <path to Api.dll> v1`.
- FastAPI: `pip install contract-gate-fastapi && contract-gate-fastapi myservice.main:app --output openapi.json`.
- NestJS: a script `scripts/openapi.ts` that creates the app with `NestFactory.create(AppModule, { logger: false })`
  and calls `writeNestJsOpenApi(app, 'openapi.json')`; run it with `npx ts-node` or after `npm run build`.

## 4. Optional: gate inside the test suite

Teams that prefer a unit test over a workflow can use the libraries directly:

- .NET: `new CheckApiCompatibility().ExecuteAsync(FileContractSource.FromLocation("git:origin/main:openapi.json"), new SwashbuckleContractSource(factory.Services))`
- Python: `CheckApiCompatibility().execute(FileContractSource.from_location("git:origin/main:openapi.json"), FastApiContractSource(app))`
- TypeScript: `new CheckApiCompatibility().execute({ base: FileContractSource.fromLocation('git:origin/main:openapi.json'), head: new NestJsContractSource(() => NestFactory.create(AppModule)) })`

## 5. Verify

Run the CLI locally before pushing (any implementation works, they share one rule set):

```bash
npx -p @contract-gate/core contract-gate api --base git:origin/main:openapi.json --head openapi.json
# or: pipx run contract-gate api ...   or: dotnet tool run contract-gate api ...
```

Exit code 0 passes, 1 means the gate failed, 2 means bad input (for example a missing base file on
the very first PR: commit the contract to the base branch first).
