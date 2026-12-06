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
- A user-facing change to a library needs a release note: a changeset for the npm packages
  (`npm run changeset`), a bullet under `## Unreleased` for Python and .NET ([Changelogs](#changelogs)).
- Use [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `docs:` ...).
- By contributing you agree that your contribution is licensed under the MIT License.
- Be kind. This project follows the [Code of Conduct](CODE_OF_CONDUCT.md).

## Versioning

The libraries follow [Semantic Versioning](https://semver.org/). Each language ships its packages in lockstep,
with one version for the whole language, so an adapter and the core it was tested with always carry the same
number. The languages are versioned on their own: a Python fix does not bump the npm or NuGet packages.

| Language | Packages | Version lives in | Release |
| --- | --- | --- | --- |
| TypeScript | `@contract-gate/core`, `/nestjs`, `/express-zod`, `/trpc` | each `package.json` (a fixed Changesets group) | Changesets version PR, `release.yml` |
| Python | `contract-gate`, `contract-gate-fastapi`, `-flask`, `-django` | every `packages/python/*/pyproject.toml` | `python-v<version>` tag, `release-python.yml` |
| .NET | `ContractGate.Domain`, `.Application`, `.Infrastructure`, `ContractGate.Tool`, `ContractGate.Adapters.*` | `<Version>` in `packages/dotnet/Directory.Build.props` | `dotnet-v<version>` tag, `release-dotnet.yml` |

All three start at **0.1.0** and stay **pre-1.0** while the rules settle:

| Change | Before 1.0 | From 1.0 |
| --- | --- | --- |
| A rule reports more or different changes, an option or API is renamed or removed | minor | major |
| A new rule, adapter, schema format or option | minor | minor |
| A bug fix, a false positive removed, a doc fix | patch | patch |

A breaking change before 1.0 starts its changelog line with **Breaking:** and says how to migrate. A rule change
lands in all three languages (see [the golden rule](#the-golden-rule-one-rule-set-three-languages)), so it
usually means a release of each, with matching changelog lines.

The GitHub Action, the reusable workflows and the container image are versioned separately, with `v<version>`
tags (`release-container.yml`); the root [CHANGELOG.md](CHANGELOG.md) covers them.

### Changelogs

Every changelog has the same shape: `# <title>`, then one `## x.y.z` per release, newest first, each with
`### Major Changes`, `### Minor Changes` or `### Patch Changes` and one bullet per change.
`node tools/check-changelogs.mjs` (run by CI and the release workflows) fails when a changelog is out of shape,
when the packages of one language do not share a version, or when the newest version is not that version.

- **npm** (`packages/typescript/*/CHANGELOG.md`): do not edit them. Add a changeset (`npm run changeset`); the
  version PR writes the entries.
- **Python and .NET** (`packages/python/CHANGELOG.md`, `packages/dotnet/CHANGELOG.md`, one per language): add
  your bullet under `## Unreleased`, in the section for its bump, in the same PR as the change. A release
  renames `## Unreleased` to the new version and adds an empty `## Unreleased` above it.

## Release process

### npm packages

Releases are automated with [Changesets](https://github.com/changesets/changesets) and the `Release (npm)`
workflow (`.github/workflows/release.yml`):

1. PRs with changesets merge to `main`.
2. The workflow opens (or updates) a **"chore: version packages"** PR that bumps the four packages to the same
   new version and writes their `CHANGELOG.md` entries.
3. Merging that PR runs the workflow again. It runs the TypeScript checks, then publishes every version that is
   not on npm yet, with provenance, and pushes `@contract-gate/<name>@<version>` tags and GitHub releases.

### Python packages

Changesets only handles npm packages. To release the PyPI packages:

1. In a PR, bump `version` in all four `packages/python/*/pyproject.toml` files and, in
   `packages/python/CHANGELOG.md`, rename `## Unreleased` to the new version and add an empty `## Unreleased`
   above it.
2. After it merges, tag the merge commit and push the tag:
   `git tag python-v<version> && git push origin python-v<version>`.
3. `.github/workflows/release-python.yml` checks that the tag matches every package version and that the
   changelog has an entry for it, runs the conformance and Python checks, builds the sdists and wheels, and
   publishes them to PyPI with trusted publishing and attestations.

### .NET packages

Changesets does not handle NuGet either. To release the NuGet packages:

1. In a PR, bump `<Version>` in `packages/dotnet/Directory.Build.props` and, in `packages/dotnet/CHANGELOG.md`,
   rename `## Unreleased` to the new version and add an empty `## Unreleased` above it.
2. When it merges, `.github/workflows/tag-dotnet.yml` sees a version with no `dotnet-v<version>` tag, tags the
   merge commit and starts the release. Merges that leave `<Version>` alone do nothing. (Pushing the tag by hand,
   `git tag dotnet-v<version> && git push origin dotnet-v<version>`, still works.)
3. `.github/workflows/release-dotnet.yml` checks that the tag matches the version and that the changelog has an
   entry for it, runs the conformance and .NET checks, packs all seven packages, and pushes them to nuget.org
   with trusted publishing.

### Action and container image

Push a `v<version>` tag; `.github/workflows/release-container.yml` builds and pushes
`ghcr.io/davidpeled/contract-gate:<tag>` and `:latest`.

### One-time setup (maintainers)

1. **Workflow permissions**: Settings > Actions > General > Workflow permissions > "Read and write permissions"
   and "Allow GitHub Actions to create and approve pull requests" (the npm version PR and the .NET tag need them).
2. **npm scope**: the packages are published under `@contract-gate`, so create the `contract-gate` organization
   on npmjs.com (free for public packages) with your npm account as owner.
3. **First npm publish** (the packages do not exist on npm yet, and trusted publishing can only be configured
   for an existing package):
   - Create a granular npm access token with read and write access to the `@contract-gate` scope and "bypass
     2FA" enabled, and save it as the `NPM_TOKEN` secret of the `npm` environment (Settings > Environments >
     npm, created on the first Release run, or create it yourself).
   - The first push to `main` with no pending changesets publishes 0.1.0 of all four packages.
4. **Switch npm to trusted publishing** (no long-lived token): on npmjs.com, open each of the four packages >
   Settings > Trusted publishing > GitHub Actions, with owner `davidpeled`, repository `contract-gate`, workflow
   `release.yml`, environment `npm`. Then delete the `NPM_TOKEN` secret and revoke the token. Optionally set
   "Require two-factor authentication and disallow tokens" in each package's publishing access.
5. **Optional, recommended**: add a `RELEASE_PR_TOKEN` secret (fine-grained PAT or GitHub App token with
   contents and pull-requests write on this repo). PRs opened with the default `GITHUB_TOKEN` do not trigger
   workflows, so without it the version PR has no CI runs.
6. **PyPI**: on pypi.org, add a pending trusted publisher for each of `contract-gate`, `contract-gate-fastapi`,
   `contract-gate-flask` and `contract-gate-django`, with owner `davidpeled`, repository `contract-gate`, workflow
   `release-python.yml` and environment `pypi`. Create the `pypi` environment in the repository settings
   (optionally with required reviewers). No API token is needed.
7. **nuget.org**: add a trusted publishing policy (account menu > Trusted Publishing) with owner `davidpeled`,
   repository `contract-gate` and workflow `release-dotnet.yml`. Create the `nuget` environment in the repository
   settings with a `NUGET_USER` secret holding your nuget.org profile name (not your email); give it required
   reviewers and a deployment tag rule of `dotnet-v*`. No API key is stored: `NuGet/login` exchanges the
   workflow's OIDC token for a short-lived one. Optionally reserve the `ContractGate.` ID prefix on nuget.org.
