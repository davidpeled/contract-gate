# Changelog

This changelog covers the GitHub Action, the reusable workflows and the container image (`v<version>` tags).
The libraries have their own: `packages/typescript/*/CHANGELOG.md` (npm), `packages/python/CHANGELOG.md` (PyPI)
and `packages/dotnet/CHANGELOG.md` (NuGet). See [CONTRIBUTING.md](CONTRIBUTING.md#versioning).

## 0.1.0 (unreleased)

- API breaking-change gate with a shared rule catalog (API001 to API030) for OpenAPI 3.0/3.1,
  GraphQL SDL and protobuf, in all three languages, with 57 shared conformance cases.
- Event schema gate: immutable published versions, contiguous versions, forward-only statuses,
  consumer coverage, code-first consumer manifests.
- Libraries for TypeScript, Python and .NET with the same domain / application / infrastructure layering.
- Adapters: NestJS, Express + zod, tRPC; FastAPI, Flask (flask-openapi3, flask-smorest, apispec),
  Django (Ninja, drf-spectacular); Swashbuckle, NSwag, ASP.NET Core minimal APIs via ApiExplorer.
- Event schema formats: JSON Schema, Avro, AsyncAPI 2/3 (registry and consumer side), and a
  Confluent Schema Registry source.
- CLI in all three languages, composite GitHub Action, reusable workflows, container image.
- Claude Code plugin marketplace and GitHub Copilot agent, instructions, prompt and skills.
