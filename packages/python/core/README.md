# contract-gate (Python)

Python implementation of Contract Gate. See the [repository README](../../../README.md).

```bash
pip install "contract-gate[graphql]"
contract-gate api --base git:origin/main:openapi.json --head openapi.json --labels "$PR_LABELS"
contract-gate events --base git:origin/main:events --head events --manifest contract-gate.consumer.json
```

Layers: `contract_gate.domain` (model, diff, policy, event rules), `contract_gate.application`
(use cases and ports), `contract_gate.infrastructure` (OpenAPI, GraphQL, protobuf, git, registry files).
GraphQL needs the `graphql` extra; protobuf uses a built-in parser with no extra dependency.
Framework adapters, such as `contract-gate-fastapi`, build on top.
