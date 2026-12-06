---
applyTo: "**/openapi*.{json,yaml,yml},**/swagger*.json,**/*.graphql,**/*.proto,**/events/**/*.schema.json,**/events/**/event.json,**/contract-gate*.json"
---

# Contract Gate rules for API contracts and event schemas

This repository gates pull requests with Contract Gate. When editing these files:

- Do not remove operations, response status codes or response properties; deprecate them instead.
- Do not add required request parameters or properties; add them as optional with a default.
- Do not narrow request types or constraints (number to integer, smaller maxLength, new pattern).
- Do not make response properties nullable or optional when they were guaranteed.
- In protobuf, never renumber or reuse field numbers; use `reserved`.
- An intentional break needs a major version bump of the contract (`info.version`, proto package `vN`)
  or the `semver:major` label on the pull request.
- Event schemas under `events/<Name>/vN.schema.json` are immutable once merged. Add `vN+1` instead,
  keep version numbers contiguous, and only move statuses forward (active, deprecated, sunset).
- Every consumer must handle every `active` version; regenerate `contract-gate.consumer.json` from
  code after changing handlers.
