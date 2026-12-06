---
name: setup-event-gate
description: Add the Contract Gate event schema gate to a repository. Use when someone wants versioned domain events with an immutable schema registry, or wants CI to prove that every consumer handles every published event version.
---

# Set up the event schema gate

The gate enforces two things:

1. **Published event versions are immutable.** Everything in the registry on the base branch is
   published. Editing a published `vN` schema, deleting a version that is not sunset, skipping a
   version number, or moving a status backwards fails the PR. Changes become a new `vN+1`.
2. **Consumers handle every live version.** Each consumer declares what it handles in a manifest.
   Missing an `active` version fails; missing a `deprecated` version warns; `sunset` versions may be
   dropped.

## 1. Create the registry

```
events/
  OrderPlaced/
    event.json          { "name": "OrderPlaced", "versions": { "1": { "status": "deprecated" }, "2": { "status": "active" } } }
    v1.schema.json      JSON Schema, with "examples" holding sample payloads
    v2.schema.json
```

- One folder per event, one `v<N>.schema.json` (or `.yaml`) per version.
- `event.json` is optional; a version without an entry is `active`.
- Status moves only forward: `active` -> `deprecated` -> `sunset`. A sunset version can then be deleted.
- Put realistic payloads in `examples`: consumers replay them in contract tests.

**Other registry formats.** Pick the one the team already uses; the gate is the same:

- Avro: put `v<N>.avsc` files in the event folder instead of `v<N>.schema.json`.
- AsyncAPI 2.x or 3.x: point `registry-path` at the document. Each message is an event version:
  name it with `x-event-name` / `x-event-version` or a key suffix (`OrderPlacedV2`), and mark
  `x-status: deprecated` (or `deprecated: true`). Payloads are compared after `$ref`s are inlined.
- Confluent Schema Registry: `registry-path: confluent:https://registry.example.com`, with
  `SCHEMA_REGISTRY_USERNAME` / `SCHEMA_REGISTRY_PASSWORD` as secrets. Subjects map to events by
  TopicNameStrategy (`orders-value` is `orders`). Set the status with the schema metadata property
  `contract-gate.status`. Since Confluent already keeps versions immutable, the gate here mainly adds
  consumer coverage; compare `--base` with a saved snapshot to catch deleted or soft-deleted versions.

In a multi-repo setup keep the registry in one shared repository and run the gate there, with the
consumer manifests published by each service (for example as build artifacts or a nightly sync).

## 2. Generate consumer manifests from code

Never hand-write the manifest; derive it from the handlers so it cannot drift.

**.NET** (`ContractGate.Infrastructure`):

```csharp
[EventContract("OrderPlaced", 2)] public sealed record OrderPlacedV2(string OrderId, decimal Total, string Currency);

public sealed class OrderPlacedHandler : IConsumer<OrderPlacedV2> { ... }   // detected through [EventContract]

[ConsumesEvent("OrderPlaced", 1)]                                           // or declare explicitly
public sealed class LegacyOrderPlacedHandler { ... }

// In a test or build step:
ConsumerManifestBuilder.Write(ConsumerManifestBuilder.FromAssemblies("billing", typeof(Program).Assembly));
```

**Python** (`contract-gate`):

```python
from contract_gate.infrastructure import consumes, build_consumer_manifest, write_consumer_manifest

@consumes("OrderPlaced", 1, 2)
def on_order_placed(event): ...

write_consumer_manifest(build_consumer_manifest("billing", [handlers_module]))
```

**TypeScript** (`@contract-gate/core`):

```ts
class OrderHandlers {
  @ConsumesEvent('OrderPlaced', 1) onV1(e: OrderPlacedV1) {}
  @ConsumesEvent('OrderPlaced', 2) onV2(e: OrderPlacedV2) {}
}
// or a typed handler map: { OrderPlaced: { 1: onV1, 2: onV2 } }
writeFileSync('contract-gate.consumer.json', JSON.stringify(buildConsumerManifest('billing', [OrderHandlers]), null, 2));
```

Also add a test that the committed manifest equals the generated one.

A service that already publishes an AsyncAPI document can pass that document as its manifest instead:
the messages it receives are the versions it handles (`info.x-service` or `info.title` is its name).

## 3. Contract tests

Replay every example of every version through the handler:

- .NET: `FileEventRegistrySource.Examples(registry)`
- Python: `registry_examples(registry)`
- TypeScript: `registryExamples(registry)`

## 4. Add the workflow

```yaml
name: event-gate
on:
  pull_request:
jobs:
  events:
    uses: davidpeled/contract-gate/.github/workflows/event-gate.yml@v1
    permissions: { contents: read, pull-requests: write }
    with:
      registry-path: events
      manifests: services/*/contract-gate.consumer.json
```

Policy (`contract-gate.json`) can list `events.ignoreRules`, but do not ignore `EVT001`: editing a
published schema is exactly what the gate exists to stop.

## 5. Verify locally

```bash
npx -p @contract-gate/core contract-gate events --base git:origin/main:events --head events --manifest services
```
