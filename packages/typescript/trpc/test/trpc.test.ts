import { initTRPC } from '@trpc/server';
import { describe, expect, it } from 'vitest';
import { z } from 'zod';
import { CheckApiCompatibility } from '@contract-gate/core';
import { TrpcContractSource } from '../src';

const t = initTRPC.create();
const Order = z.object({ id: z.string(), total: z.number(), lines: z.array(z.object({ sku: z.string() })) });

function routerFor(variant: 'v1' | 'v2') {
  const orders = t.router({
    get: t.procedure.input(z.object({ id: z.string() })).output(Order).query(() => ({ id: '1', total: 1, lines: [] })),
    create: t.procedure
      .input(z.object({ customerId: z.string() }))
      .input(variant === 'v1' ? z.object({ note: z.string().optional() }) : z.object({ note: z.string() }))
      .output(Order)
      .mutation(() => ({ id: '1', total: 1, lines: [] })),
    ...(variant === 'v1' ? { cancel: t.procedure.input(z.object({ id: z.string() })).mutation(() => true) } : {}),
  });
  return t.router({ orders, health: t.procedure.query(() => 'ok') });
}

describe('TrpcContractSource', () => {
  it('normalizes procedures, merged inputs and outputs', async () => {
    const c = await new TrpcContractSource(routerFor('v1'), { version: '1.0.0' }).load();
    expect(Object.keys(c.operations)).toEqual(['query health', 'mutation orders.cancel', 'mutation orders.create', 'query orders.get']);
    const create = c.operations['mutation orders.create'];
    expect(Object.keys(create.requestBody!.content.trpc!.properties!)).toEqual(['customerId', 'note']);
    expect(create.requestBody!.content.trpc!.required).toEqual(['customerId']);
    expect(c.operations['query orders.get'].responses['200'].content.trpc!.properties!.lines.items!.properties!.sku.type).toBe('string');
  });

  it('gates a router change', async () => {
    const report = await new CheckApiCompatibility().execute({
      base: new TrpcContractSource(routerFor('v1'), { version: '1.0.0' }),
      head: new TrpcContractSource(routerFor('v2'), { version: '1.1.0' }),
    });
    const breaking = report.changes.filter((c) => c.severity === 'breaking').map((c) => `${c.ruleId} ${c.location}`);
    expect(breaking.sort()).toEqual(['API001 mutation orders.cancel', 'API012 mutation orders.create request body trpc.note']);
    expect(report.decision.outcome).toBe('fail');
    const ok = await new CheckApiCompatibility().execute({
      base: new TrpcContractSource(routerFor('v1'), { version: '1.0.0' }),
      head: new TrpcContractSource(routerFor('v2'), { version: '2.0.0' }),
    });
    expect(ok.decision.outcome).toBe('pass');
  });
});
