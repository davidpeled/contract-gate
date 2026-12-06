# @contract-gate/nestjs

NestJS schema source for Contract Gate, built on `@nestjs/swagger`.

```ts
import { NestFactory } from '@nestjs/core';
import { CheckApiCompatibility, FileContractSource } from '@contract-gate/core';
import { NestJsContractSource, writeNestJsOpenApi } from '@contract-gate/nestjs';

// In a test:
const report = await new CheckApiCompatibility().execute({
  base: FileContractSource.fromLocation('git:origin/main:openapi.json'),
  head: new NestJsContractSource(() => NestFactory.create(AppModule, { logger: false }), {
    configure: (b) => b.setTitle('Orders').setVersion('1.4.0'),
  }),
});

// Or export for the CI gate:
await writeNestJsOpenApi(await NestFactory.create(AppModule, { logger: false }), 'openapi.json');
```
