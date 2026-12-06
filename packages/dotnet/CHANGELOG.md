# Contract Gate for .NET

The seven NuGet packages (`ContractGate.Domain`, `ContractGate.Application`, `ContractGate.Infrastructure`,
`ContractGate.Tool` and the `ContractGate.Adapters.*` packages) share one version and this changelog. Add your
bullet under `## Unreleased`, in the section for its bump; see [CONTRIBUTING.md](../../CONTRIBUTING.md#changelogs).

## Unreleased

## 0.1.0

### Minor Changes

- First release: `ContractGate.Domain`, `ContractGate.Application` and `ContractGate.Infrastructure` with the API
  breaking-change gate (rules API001 to API030 for OpenAPI 3.0/3.1, GraphQL SDL and protobuf) and the event
  schema gate (JSON Schema, Avro, AsyncAPI 2/3, Confluent Schema Registry, `[ConsumesEvent]` and
  `[EventContract]` manifests), plus `ContractGate.Tool`, the `contract-gate` dotnet tool.
- Adapters: `ContractGate.Adapters.Swashbuckle`, `ContractGate.Adapters.NSwag` and
  `ContractGate.Adapters.AspNetCore` (minimal APIs and controllers through ApiExplorer).
