# Contributing to Contract Gate

Thanks for helping. This is an Nx monorepo with three language implementations that must behave
identically, so a few rules keep it healthy.

## Prerequisites

- Node.js 20+ (22 recommended) and npm
- Python 3.10+
- .NET SDK 8.0+
- git

```bash
npm ci                                   # Nx, TypeScript, vitest and the TS workspaces
python -m venv .venv && . .venv/bin/activate
pip install -e "packages/python/core[dev]" -e "packages/python/fastapi[dev]" -e "packages/python/flask[dev]" -e "packages/python/django[dev]"
npx nx run-many -t validate lint test build # everything
```

## Day to day

```bash
npx nx graph                                  # project graph
npx nx affected -t lint test build            # only what your branch changed (base: main)
npx nx run-many -t test --projects=tag:lang:python
npx nx test dotnet-core
```

Projects and tags:

| Project | Path | Tags |
| --- | --- | --- |
| `conformance` | `conformance/` | `type:spec` |
| `ts-core`, `ts-nestjs`, `ts-express-zod`, `ts-trpc` | `packages/typescript/*` | `lang:typescript` |
| `py-core`, `py-fastapi`, `py-flask`, `py-django` | `packages/python/*` | `lang:python` |
| `dotnet-core`, `dotnet-swashbuckle`, `dotnet-shared` | `packages/dotnet/*` | `lang:dotnet` |
| `marketplace` | `marketplace/` | `type:tooling` |

Every core project depends on `conformance`, so changing a fixture or a rule runs all three
languages; changing only Python code runs only the Python projects.

## The golden rule: one rule set, three languages

`conformance/RULES.md` is the specification and `conformance/api` + `conformance/events` are
executable fixtures that every language's test suite runs.

- **Changing or adding a rule:** update `RULES.md`, add or update fixtures, implement in TypeScript,
  Python and .NET in the same pull request. CI fails otherwise.
- **Adding a schema source or framework:** that is an adapter (the top layer). It must not change
  the domain layer. See `marketplace/claude/plugins/contract-gate/skills/add-schema-adapter/SKILL.md`.

## Layering (all languages)

```
domain          model, ContractDiffer, policy, event rules      pure, no I/O
application     use cases and ports                             depends on domain
infrastructure  parsers, file/git sources, registry, reports    depends on application
adapters        Swashbuckle, NSwag, Flask, Django, tRPC, ...    depend on infrastructure
```

Dependencies point inwards only. A domain class never imports a parser, a file system API or a
framework.

## Marketplace

Skills are written once under `marketplace/claude/plugins/contract-gate/skills` and copied to the
Copilot folder with `node tools/sync-marketplace.mjs`. `npx nx validate marketplace` checks they are
in sync.

## Pull requests

- Keep PRs focused; include tests.
- Use [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `docs:` ...).
- By contributing you agree that your contribution is licensed under the MIT License.
- Be kind. This project follows the [Code of Conduct](CODE_OF_CONDUCT.md).
