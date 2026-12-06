# Contract Gate for Python

The four PyPI packages (`contract-gate`, `contract-gate-fastapi`, `contract-gate-flask` and
`contract-gate-django`) share one version and this changelog. Add your bullet under `## Unreleased`, in the
section for its bump; see [CONTRIBUTING.md](../../CONTRIBUTING.md#changelogs).

## Unreleased

## 0.1.0

### Minor Changes

- First release: `contract-gate`, the library and `contract-gate` CLI with the API breaking-change gate (rules
  API001 to API030 for OpenAPI 3.0/3.1, GraphQL SDL and protobuf) and the event schema gate (JSON Schema, Avro,
  AsyncAPI 2/3, Confluent Schema Registry).
- Adapters: `contract-gate-fastapi` (FastAPI, with an exporter CLI), `contract-gate-flask` (flask-openapi3,
  flask-smorest, apispec, undocumented-route check) and `contract-gate-django` (Django Ninja, DRF with
  drf-spectacular).
