# @contract-gate/core

TypeScript implementation of Contract Gate: domain (contract model, diff, policy, event rules),
application (use cases, ports) and infrastructure (OpenAPI 3.0/3.1, GraphQL SDL, protobuf, git
sources, event registry, reports), plus the `contract-gate` CLI.

```bash
npx -p @contract-gate/core contract-gate api --base git:origin/main:openapi.json --head openapi.json
npx -p @contract-gate/core contract-gate events --base git:origin/main:events --head events --manifest services/
```

```ts
import { CheckApiCompatibility, FileContractSource } from '@contract-gate/core';
const report = await new CheckApiCompatibility().execute({
  base: FileContractSource.fromLocation('git:origin/main:schema.graphql'),
  head: FileContractSource.fromLocation('schema.graphql'),
  context: { labels: ['semver:major'] },
});
```

Extend it by implementing `ContractParser` (a schema language) or `ApiContractSource` (a framework)
and registering it with `ParserRegistry`. See the repository README.
