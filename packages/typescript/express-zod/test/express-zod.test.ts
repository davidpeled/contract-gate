import { extendZodWithOpenApi, OpenAPIRegistry } from '@asteasolutions/zod-to-openapi';
import express from 'express';
import { describe, expect, it } from 'vitest';
import { z } from 'zod';
import { CheckApiCompatibility, InMemoryContractSource } from '@contract-gate/core';
import { listExpressRoutes, undocumentedRoutes, ZodRegistryContractSource } from '../src';

extendZodWithOpenApi(z);

function registryFor(variant: 'v1' | 'v2') {
  const registry = new OpenAPIRegistry();
  const Order = registry.register('Order', z.object({ id: z.string(), total: z.number(), note: z.string().optional() }));
  const CreateOrder = z.object({ customerId: z.string().max(variant === 'v1' ? 64 : 32) });
  registry.registerPath({
    method: 'get',
    path: '/orders/{id}',
    request: { params: z.object({ id: z.string() }) },
    responses: { 200: { description: 'ok', content: { 'application/json': { schema: Order } } } },
  });
  registry.registerPath({
    method: 'post',
    path: '/orders',
    request: { body: { required: true, content: { 'application/json': { schema: CreateOrder } } } },
    responses: { 200: { description: 'ok', content: { 'application/json': { schema: Order } } } },
  });
  if (variant === 'v1') registry.registerPath({ method: 'delete', path: '/orders/{id}', request: { params: z.object({ id: z.string() }) }, responses: { 204: { description: 'deleted' } } });
  return registry;
}

describe('ZodRegistryContractSource', () => {
  it('normalizes the zod registry', async () => {
    const c = await new ZodRegistryContractSource(registryFor('v1'), { version: '1.0.0' }).load();
    expect(Object.keys(c.operations).sort()).toEqual(['DELETE /orders/{id}', 'GET /orders/{id}', 'POST /orders']);
    expect(c.operations['POST /orders'].requestBody?.content['application/json']?.properties?.customerId.constraints).toEqual({ maxLength: 64 });
  });

  it('gates two versions of the registry', async () => {
    const base = await new ZodRegistryContractSource(registryFor('v1'), { version: '1.0.0' }).load();
    const report = await new CheckApiCompatibility().execute({
      base: new InMemoryContractSource(base),
      head: new ZodRegistryContractSource(registryFor('v2'), { version: '1.1.0', openapi: '3.1.0' }),
    });
    expect(report.changes.filter((c) => c.severity === 'breaking').map((c) => c.ruleId).sort()).toEqual(['API001', 'API015']);
    expect(report.decision.outcome).toBe('fail');
  });
});

describe('Express routes', () => {
  it('finds routes that the contract does not describe', async () => {
    const app = express();
    const orders = express.Router();
    orders.get('/:id', (_req, res) => { res.json({}); });
    orders.post('/', (_req, res) => { res.json({}); });
    app.use('/orders', orders);
    app.get('/health', (_req, res) => { res.send('ok'); });

    expect(listExpressRoutes(app).map((r) => `${r.method} ${r.path}`).sort()).toEqual(['GET /health', 'GET /orders/:id', 'POST /orders/']);
    const contract = await new ZodRegistryContractSource(registryFor('v1'), { version: '1.0.0' }).load();
    expect(undocumentedRoutes(app, contract).map((r) => `${r.method} ${r.path}`).sort()).toEqual(['GET /health', 'POST /orders/']);
  });
});
