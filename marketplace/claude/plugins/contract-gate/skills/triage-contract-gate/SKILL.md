---
name: triage-contract-gate
description: Explain and resolve a failing Contract Gate check. Use when a pull request fails the API breaking-change gate or the event schema gate, or someone pastes a contract-gate report and asks what to do.
---

# Triage a failing Contract Gate check

1. Read the report (PR comment, job summary, or run the CLI locally with `--report text`).
2. For each blocking finding, look up the rule and choose a fix from the table.
3. Prefer a **compatible change** over approving a break. Approve only when consumers are coordinated.

## API rules

| Rule | Meaning | Compatible alternative |
| --- | --- | --- |
| API001 operation-removed | An endpoint, GraphQL root field or rpc disappeared | Keep it, mark it deprecated, remove in the next major |
| API002 response-status-removed | A status code clients handle is gone (for example 200 -> 201) | Keep returning the old status, or version the endpoint |
| API004 required-parameter-added | New required input | Make it optional with a server-side default |
| API005 parameter-became-required | Optional input is now required | Keep it optional, validate softly |
| API007 request-body-became-required | Body now required | Accept an empty body with defaults |
| API010 property-removed (response) | Readers lose a field | Keep the field (deprecated), fill it from the new source |
| API011 type-changed | Type differs (for example string -> integer) | Add a new field with the new type |
| API012 property-requiredness-changed | Request field now required, or response field no longer guaranteed | Keep the old guarantee |
| API013 required-request-property-added | New required body field | Make it optional with a default |
| API014 enum-changed | Accepted values removed, or new response values | Keep old values; document new ones and make clients tolerant |
| API015 constraint-changed | maxLength/minimum/pattern narrowed for requests | Keep the old bounds, validate the new ones as warnings |
| API016 nullability-changed | Request rejects null, or response may return null | Keep the old nullability |
| API021 media-type-removed | A content type disappeared | Keep serving it |
| API030 field-number-changed | protobuf field renumbered | Never renumber; add a new field and `reserved` the old number |

If the break is intended: bump the contract's major version (`info.version` 1.x -> 2.0.0, or the
protobuf package `v1` -> `v2`), or add the `semver:major` label, and tell the consumers.

## Event rules

| Rule | Meaning | Fix |
| --- | --- | --- |
| EVT001 published-version-modified | A merged `vN.schema.json` changed | Revert it and add `vN+1` |
| EVT002 published-version-removed | A version was deleted before being sunset | Mark it `deprecated`, then `sunset`, then delete |
| EVT003 version-gap | Versions are not contiguous | Rename the new file to the next number |
| EVT004 status-regressed | Status moved backwards | Statuses only move forward |
| EVT005 schema-missing | `event.json` lists a version without a schema | Add the schema or remove the entry |
| EVT007 event-removed | An event folder was removed while live | Sunset every version first |
| CON001 consumer-missing-active-version | A consumer cannot handle a live version | Add a handler (often an upcaster to the newest version) |
| CON003/CON004 | Consumer references an unknown event or version | Fix the declaration or publish the event first |

Warnings (CON002, API003, API006, ...) do not block unless the policy sets `failOn: "warning"`.
