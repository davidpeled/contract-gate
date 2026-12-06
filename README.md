# Contract Gate

[![ci](https://github.com/davidpeled/contract-gate/actions/workflows/ci.yml/badge.svg)](https://github.com/davidpeled/contract-gate/actions/workflows/ci.yml)

Contract Gate stops breaking changes before they merge. It has two CI gates that work the same way
for **.NET**, **Python** and **Node/TypeScript** services:

1. **API breaking-change gate.** Diffs the service contract (OpenAPI/Swagger, GraphQL SDL or
   protobuf) of a pull request against the base branch. It fails on removed operations, removed
   or changed status codes, removed response fields, narrowed types and new required inputs,
   unless the PR is marked as a version bump (a `semver:major` label or a major bump of the
   contract version).
2. **Event schema gate.** Versioned domain events live in a registry where published versions are
   immutable. Every consumer must declare, and handle, every published (non-deprecated) version.

The gates judge **schema artifacts, not code**. Each language library has the same domain model and
rule set and reads all three schema languages (OpenAPI, GraphQL, protobuf), verified by one shared
conformance suite. The only per-framework code is a thin adapter on
top (Swashbuckle, NSwag, minimal APIs, FastAPI, Flask, Django, NestJS, Express + zod, tRPC, ...), so support for new frameworks can grow without touching the rules.

```
                ┌──────────── adapters (per framework, grows over time) ────────────┐
                │ .NET: Swashbuckle · NSwag · minimal APIs (ApiExplorer)              │
                │ Python: FastAPI · Flask · Django (Ninja, DRF)                        │
                │ TS: NestJS · Express + zod · tRPC                    your next one   │
                └───────────────────────────────┬────────────────────────────────────┘
 infrastructure │ OpenAPI 3.0/3.1 · GraphQL SDL · protobuf · JSON Schema · Avro · AsyncAPI 2/3
                │ Confluent Schema Registry · git:REF:path · reports
 application    │ CheckApiCompatibility · CheckEvents · ports (ApiContractSource, ContractParser, ...)
 domain         │ SchemaNode/ApiContract · ContractDiffer · GatePolicy · RegistryEvolution · ConsumerCoverage
```

## Repository layout

| Path | Nx project | What |
| --- | --- | --- |
| `conformance/` | `conformance` | `RULES.md` (the spec) and fixtures every language must pass |
| `packages/typescript/core` | `ts-core` | `@contract-gate/core`: library + `contract-gate` CLI (OpenAPI, GraphQL, protobuf) |
| `packages/typescript/nestjs` | `ts-nestjs` | `@contract-gate/nestjs`: NestJS adapter |
| `packages/typescript/express-zod` | `ts-express-zod` | `@contract-gate/express-zod`: Express + zod (zod-to-openapi) adapter, undocumented-route check |
| `packages/typescript/trpc` | `ts-trpc` | `@contract-gate/trpc`: tRPC router adapter |
| `packages/python/core` | `py-core` | `contract-gate` (PyPI): library + CLI (OpenAPI, GraphQL, protobuf) |
| `packages/python/fastapi` | `py-fastapi` | `contract-gate-fastapi`: FastAPI adapter + exporter |
| `packages/python/flask` | `py-flask` | `contract-gate-flask`: flask-openapi3, flask-smorest and apispec adapter, undocumented-route check |
| `packages/python/django` | `py-django` | `contract-gate-django`: Django Ninja and DRF (drf-spectacular) adapters |
| `packages/dotnet/core` | `dotnet-core` | `ContractGate.Domain`, `.Application`, `.Infrastructure`, `ContractGate.Tool` (dotnet tool) (OpenAPI, GraphQL, protobuf) |
| `packages/dotnet/swashbuckle` | `dotnet-swashbuckle` | `ContractGate.Adapters.Swashbuckle` |
| `packages/dotnet/nswag` | `dotnet-nswag` | `ContractGate.Adapters.NSwag` |
| `packages/dotnet/aspnetcore` | `dotnet-aspnetcore` | `ContractGate.Adapters.AspNetCore`: minimal APIs / controllers straight from ApiExplorer |
| `action.yml` | | Composite GitHub Action |
| `.github/workflows/api-gate.yml`, `event-gate.yml` | | Reusable workflows for other repositories |
| `marketplace/`, `.claude-plugin/` | `marketplace` | Claude Code plugin marketplace and GitHub Copilot agent, instructions, prompt and skills |

Each language project has its own test project, and Nx keeps them separate:

```bash
npm ci
npx nx affected -t lint test build                 # only projects changed since main
npx nx run-many -t test --projects=tag:lang:dotnet # one language
npx nx graph
```

## Use it in another repository

> The examples point at `davidpeled/contract-gate`. A fork can retarget them with `node tools/set-repo.mjs <owner>/<repo>`.

### API gate

```yaml
# .github/workflows/contract-gate.yml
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
      generate-command: contract-gate-fastapi myservice.main:app --output openapi.json   # optional
      install-command: pip install -e . contract-gate-fastapi                            # optional
      setup-python: "3.12"                                                               # optional
```

Without `generate-command` the committed file is compared with the same file on the base branch.
With it, the contract is generated on both the PR and a worktree of the base branch.

### Event gate

```yaml
  events:
    uses: davidpeled/contract-gate/.github/workflows/event-gate.yml@v1
    permissions: { contents: read, pull-requests: write }
    with:
      registry-path: events
      manifests: services/*/contract-gate.consumer.json
```

`registry-path` can be a folder of JSON Schema or Avro (`.avsc`) versions, an AsyncAPI 2/3 document,
or `confluent:https://registry.example.com` (credentials from `SCHEMA_REGISTRY_USERNAME` /
`SCHEMA_REGISTRY_PASSWORD`). Consumers can be `*.consumer.json` manifests or the service's own AsyncAPI
document (the messages it receives). Details are in [conformance/RULES.md](conformance/RULES.md).

### Policy

Optional `contract-gate.json` at the repository root ([example](contract-gate.example.json)):
`failOn` (`breaking` or `warning`), `allowBreakingLabels`, `allowOnMajorVersionBump`, `ignoreRules`.
The same file works for all three implementations.

### CLI (identical in all three languages)

```bash
contract-gate api    --base git:origin/main:openapi.json --head openapi.json --labels "$PR_LABELS" [--report markdown]
contract-gate events --base git:origin/main:events --head events --manifest services/ [--report json]
```

Installed as `npx -p @contract-gate/core contract-gate`, `pip install contract-gate`, or
`dotnet tool install -g ContractGate.Tool`; or run the container built from the `Dockerfile`.
Exit codes: `0` pass, `1` gate failed, `2` usage or input error.

### In-process (tests instead of CI files)

```csharp
// .NET + Swashbuckle, in an integration test with WebApplicationFactory<Program>
var report = await new CheckApiCompatibility().ExecuteAsync(
    FileContractSource.FromLocation("git:origin/main:openapi.json"),
    new SwashbuckleContractSource(factory.Services));
Assert.Equal(Outcome.Pass, report.Outcome);
```

```python
# FastAPI
report = CheckApiCompatibility().execute(FileContractSource.from_location("git:origin/main:openapi.json"), FastApiContractSource(app))
assert report.outcome == "pass", report.decision.reason
```

```ts
// NestJS
const report = await new CheckApiCompatibility().execute({
  base: FileContractSource.fromLocation('git:origin/main:openapi.json'),
  head: new NestJsContractSource(() => NestFactory.create(AppModule, { logger: false })),
});
```

Consumers declare handled event versions in code (`[ConsumesEvent("OrderPlaced", 1)]`,
`[EventContract]` on message types, `@consumes("OrderPlaced", 1)`, `@ConsumesEvent('OrderPlaced', 1)`)
and generate `contract-gate.consumer.json` from it.

## AI assistants: Claude Code and GitHub Copilot

- **Claude Code**: `/plugin marketplace add davidpeled/contract-gate`, then
  `/plugin install contract-gate@contract-gate`. You get the `setup-api-gate`, `setup-event-gate`,
  `triage-contract-gate` and `add-schema-adapter` skills, the `contract-gate-configurator` agent and
  the `/contract-gate-init` command.
- **GitHub Copilot**: run `marketplace/copilot/install.sh /path/to/repo` to copy the custom agent
  (`.github/agents`), path-scoped instructions (`.github/instructions`), the prompt file
  (`.github/prompts`) and the same skills (`.github/skills`) into a repository.

See [marketplace/README.md](marketplace/README.md).

## Support matrix

| Source | TypeScript | Python | .NET |
| --- | --- | --- | --- |
| OpenAPI 3.0 / 3.1 file (JSON, YAML) | ✅ | ✅ | ✅ |
| GraphQL SDL (incl. `extend`, custom scalars, recursion) | ✅ (`graphql`) | ✅ (`graphql-core`, `[graphql]` extra) | ✅ (`HotChocolate.Language`) |
| protobuf `.proto` (proto2/proto3, nested, oneof, map, streams) | ✅ (`protobufjs`) | ✅ (built-in parser) | ✅ (built-in parser) |
| Framework adapters | NestJS (`@nestjs/swagger`), Express + zod (`zod-to-openapi`), tRPC | FastAPI, Flask (flask-openapi3, flask-smorest, apispec), Django (Ninja, drf-spectacular) | Swashbuckle, NSwag, minimal APIs / controllers via ApiExplorer (no generator) |
| Generator output via file or `CommandContractSource` | tsoa, any | any | Microsoft.AspNetCore.OpenApi, `dotnet swagger tofile`, `nswag run` |
| External analyzer | oasdiff findings mapper | | |
| Event registry + consumer coverage | ✅ | ✅ | ✅ |
| Event schemas: JSON Schema, Avro `.avsc` | ✅ | ✅ | ✅ |
| AsyncAPI 2.x / 3.x (registry and consumer) | ✅ | ✅ | ✅ |
| Confluent Schema Registry (Avro, JSON, Protobuf) | ✅ | ✅ | ✅ |
| Code-first consumer manifest | decorator, handler map | decorator, handler map | attributes, `[EventContract]` + handler interfaces |

Swagger 2.0 documents are rejected with a clear message; generate OpenAPI 3.x instead.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) and the [Code of Conduct](CODE_OF_CONDUCT.md). Security
issues: [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE)
