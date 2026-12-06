# Working on Contract Gate

- Nx monorepo. Run `npx nx affected -t validate lint test build` before finishing a change.
- `conformance/RULES.md` is the spec. A rule change touches RULES.md, the fixtures, and the
  TypeScript, Python and .NET implementations in the same change.
- Layering in every language: domain (pure) <- application (use cases, ports) <- infrastructure
  (parsers, sources, reports) <- adapters (frameworks). New frameworks are adapters only.
- Python commands need the virtualenv: `. .venv/bin/activate`.
- Marketplace skills are edited under `marketplace/claude/...` and synced with `node tools/sync-marketplace.mjs`.
