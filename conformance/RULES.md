# Contract Gate rule catalog

This file is the specification that every language implementation follows. The fixtures in
`conformance/api` and `conformance/events` are executed by the test suite of **every** library
(TypeScript, Python, .NET). A change to a rule is made here first, then in each language.

## Normalized contract model

Every schema source (OpenAPI, GraphQL SDL, protobuf, framework generators) is converted by an
infrastructure adapter into the same domain model:

- `ApiContract { format, title, version, operations }`
- `Operation { id, parameters[], requestBody?, responses{status -> media -> schema} }`
- `Parameter { name, in, required, schema }`
- `SchemaNode { type, nullable, enum, properties, required, items, constraints, ref, fieldNumber }`

How each schema language maps onto the model (identical in every language):

| Source | Operation id | Parameters | Request | Responses |
| --- | --- | --- | --- | --- |
| OpenAPI 3.0/3.1 | `GET /orders/{id}` | path, query, header, cookie | `requestBody` per media type | per status, per media type |
| GraphQL SDL | `query order`, `mutation placeOrder` | arguments (`argument`), non-null without default = required | none | `data` / `graphql` = return type; non-null = not nullable, non-null fields = required |
| protobuf | `rpc orders.v1.OrderService/GetOrder` | none | `protobuf` = request message (required) | `ok` / `protobuf` = response message; every field carries its field number |

The contract version is `info.version` (OpenAPI), the `version: x` text in the GraphQL schema
description, or the proto package (`orders.v2` is a major bump from `orders.v1`).

Recursive schemas are cut at the first repeat: the repeated node keeps its `ref` name but no
properties, so recursion never loops and each change is reported once per usage.

## API rules

Direction matters: a *request* schema is written by clients, a *response* schema is read by clients.

| Rule | Name | Severity |
| --- | --- | --- |
| API001 | operation-removed | breaking |
| API002 | response-status-removed | breaking |
| API003 | response-status-added | warning |
| API004 | required-parameter-added | breaking |
| API005 | parameter-became-required | breaking |
| API006 | parameter-removed | warning |
| API007 | request-body-became-required | breaking |
| API008 | optional-parameter-added | info |
| API010 | property-removed | response: breaking, request: warning |
| API011 | type-changed | breaking; info when a request widens (integer to number) or a response narrows (number to integer) |
| API012 | property-requiredness-changed | breaking when a request property becomes required or a response property becomes optional |
| API013 | required-request-property-added | breaking |
| API014 | enum-changed | request values removed (or enum introduced): breaking; response values added (or enum dropped): warning |
| API015 | constraint-changed | request narrowed (maxLength, maximum, maxItems lowered or added; minLength, minimum, minItems raised or added; pattern added or changed): breaking. Response widened: warning |
| API016 | nullability-changed | breaking when a request stops accepting null or a response starts returning null |
| API017 | property-added | info (unless API013 applies) |
| API020 | operation-added | info |
| API021 | media-type-removed | breaking |
| API030 | field-number-changed | breaking (protobuf only) |

Once a type change is reported (API011) the algorithm does not descend into that node.
Removed operations and removed statuses are not descended into either.

## Gate policy (API)

```
blocking = changes whose severity >= policy.failOn (default "breaking") and whose rule is not ignored
pass      if blocking is empty
pass (waived) if a PR label is in policy.allowBreakingLabels (default ["semver:major", "breaking-change-approved"])
pass (waived) if policy.allowOnMajorVersionBump and major(head.version) > major(base.version)
fail      otherwise
```

`major(v)` is the first integer in the version string: `1.4.0 -> 1`, `v2 -> 2`, `orders.v3 -> 3`.

## Event registry layout

```
events/
  OrderPlaced/
    event.json          { "name": "OrderPlaced", "versions": { "1": { "status": "active" } } }
    v1.schema.json      immutable once merged to the default branch
    v2.schema.json
```

`status` is `active`, `deprecated` or `sunset`, and can only move forward. A schema file with no
entry in `event.json` is `active`. Every file in the base branch is *published*.

Consumers declare what they handle in a manifest (generated from code by each language's helper):

```json
{ "service": "billing", "consumes": { "OrderPlaced": [1, 2] } }
```

### Event schema formats

All three implementations read the same sources; the rules below do not depend on the format.

| Source | Location | Versions and status |
| --- | --- | --- |
| Folder | `events/<Name>/v<N>.schema.json`, `.yaml`, `.yml` or Avro `v<N>.avsc`, plus optional `event.json` | file name, `event.json` |
| AsyncAPI 2.x / 3.x document | path to a `.yaml`/`.json` file | messages from `components.messages`, v3 `channels.*.messages`, v2 `channels.*.publish/subscribe.message` (single or `oneOf`). Name and version from `x-event-name` / `x-event-version`, else a key suffix such as `OrderPlacedV2` or `order-placed.v2`, else v1. Status from `x-status`, else `deprecated: true` |
| Confluent Schema Registry | `confluent:https://host` | subjects through TopicNameStrategy by default (`orders-value` is event `orders`, `-key` subjects are skipped); the registry version is the event version; status from the schema metadata property `contract-gate.status`. Credentials from `SCHEMA_REGISTRY_USERNAME` / `SCHEMA_REGISTRY_PASSWORD` |

Payloads are compared by canonical JSON hash (Protobuf schemas from Confluent by text), so EVT001
catches any edit to a published version whatever the format. A consumer may also be described by
its own AsyncAPI document: the messages it **receives** (v3 operations with `action: receive`, v2
`publish` operations) are the versions it handles, and the service name is `info.x-service` or
`info.title`.

## Event rules

| Rule | Name | Severity |
| --- | --- | --- |
| EVT001 | published-version-modified (canonical JSON hash differs) | error |
| EVT002 | published-version-removed | error; info when the base status was `sunset` |
| EVT003 | version-gap (versions of an event must be contiguous) | error |
| EVT004 | status-regressed | error |
| EVT005 | schema-missing (listed in event.json, no schema file) | error |
| EVT007 | event-removed while a version is not sunset | error |
| EVT010 | version-added | info |
| CON001 | consumer-missing-active-version | error |
| CON002 | consumer-missing-deprecated-version | warning |
| CON003 | consumer-unknown-event | error |
| CON004 | consumer-unknown-version | error |
| CON005 | consumer-handles-sunset-version | info |

The event gate fails when any `error` violation remains after `ignoreRules`.

## Fixture format

`conformance/api/<case>/case.json`

```json
{ "base": "base.json", "head": "head.json", "labels": [], "expect": { "outcome": "fail", "changes": [{ "rule": "API001", "severity": "breaking" }] } }
```

`conformance/events/<case>/` holds `base/` (optional), `head/`, `manifests/` (optional) and
`case.json` with `expect.outcome` and `expect.violations`. A case may set `base`, `head` and
`manifests` (paths inside the case folder) when the registry is a single AsyncAPI document. Changes and violations are compared as
multisets of `rule + severity`.
