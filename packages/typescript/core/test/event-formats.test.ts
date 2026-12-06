import { describe, expect, it } from 'vitest';
import {
  AsyncApiDocument,
  asyncApiConsumerManifest,
  CheckEvents,
  ConfluentSchemaRegistrySource,
  EventRegistry,
  FetchLike,
} from '../src';

const AVRO_V1 = { type: 'record', name: 'OrderPlaced', fields: [{ name: 'orderId', type: 'string' }] };
const AVRO_V2 = { ...AVRO_V1, fields: [...AVRO_V1.fields, { name: 'currency', type: 'string', default: 'EUR' }] };

/** A fake Confluent Schema Registry: subjects -> versions -> registered schema entries. */
function fakeRegistry(subjects: Record<string, Record<number, { schema: string; schemaType?: string; metadata?: unknown }>>, calls: string[] = []): FetchLike {
  return async (url, init) => {
    calls.push(`${url} ${init?.headers?.Authorization ?? ''}`);
    const path = new URL(url).pathname;
    const body = (() => {
      if (path === '/subjects') return Object.keys(subjects);
      const m = /^\/subjects\/([^/]+)\/versions(?:\/(\d+))?$/.exec(path);
      if (!m) return undefined;
      const subject = subjects[decodeURIComponent(m[1])];
      if (!subject) return undefined;
      return m[2] ? { subject: m[1], version: Number(m[2]), id: 100 + Number(m[2]), ...subject[Number(m[2])] } : Object.keys(subject).map(Number);
    })();
    return { ok: body !== undefined, status: body === undefined ? 404 : 200, json: async () => body };
  };
}

describe('ConfluentSchemaRegistrySource', () => {
  it('reads subjects and versions as an event registry, with auth and status metadata', async () => {
    const calls: string[] = [];
    const source = new ConfluentSchemaRegistrySource({
      url: 'https://registry.example.com/',
      username: 'key',
      password: 'secret',
      fetch: fakeRegistry(
        {
          'OrderPlaced-value': {
            1: { schema: JSON.stringify(AVRO_V1), metadata: { properties: { 'contract-gate.status': 'deprecated' } } },
            2: { schema: JSON.stringify(AVRO_V2) },
          },
          'OrderPlaced-key': { 1: { schema: '"string"' } },
          'Shipment-value': { 1: { schema: 'syntax = "proto3"; message Shipment { string id = 1; }', schemaType: 'PROTOBUF' } },
        },
        calls,
      ),
    });
    const registry = await source.load();
    expect(Object.keys(registry.events).sort()).toEqual(['OrderPlaced', 'Shipment']);
    expect(registry.events.OrderPlaced.versions.map((v) => `${v.version}:${v.status}`)).toEqual(['1:deprecated', '2:active']);
    expect(typeof registry.events.Shipment.versions[0].schema).toBe('string');
    expect(calls[0]).toBe(`https://registry.example.com/subjects Basic ${Buffer.from('key:secret').toString('base64')}`);
  });

  it('proves the repository matches what is registered (registry as base)', async () => {
    const base = new ConfluentSchemaRegistrySource({ url: 'https://r', fetch: fakeRegistry({ 'OrderPlaced-value': { 1: { schema: JSON.stringify(AVRO_V1) } } }) });
    const head = (schema: unknown) => ({ description: 'repo', load: async (): Promise<EventRegistry> => {
      const { canonicalJson } = await import('../src');
      const { createHash } = await import('node:crypto');
      return { events: { OrderPlaced: { name: 'OrderPlaced', versions: [{ version: 1, status: 'active', schema, schemaHash: createHash('sha256').update(canonicalJson(schema)).digest('hex') }] } } };
    } });
    expect((await new CheckEvents().execute({ base, head: head(AVRO_V1) })).outcome).toBe('pass');
    const changed = await new CheckEvents().execute({ base, head: head(AVRO_V2) });
    expect(changed.violations.map((v) => v.ruleId)).toEqual(['EVT001']);
  });

  it('reports HTTP failures', async () => {
    const source = new ConfluentSchemaRegistrySource({ url: 'https://r', fetch: async () => ({ ok: false, status: 401, json: async () => ({}) }) });
    await expect(source.load()).rejects.toThrow(/HTTP 401/);
  });
});

describe('AsyncAPI identity', () => {
  it('reads versions from x- extensions, key suffixes and v2 inline messages', () => {
    const doc = new AsyncApiDocument({
      asyncapi: '2.6.0',
      info: { title: 'svc' },
      channels: {
        a: { publish: { message: { name: 'OrderPlaced.v3', payload: {} } } },
        b: { publish: { message: { 'x-event-name': 'Refunded', 'x-event-version': 4, payload: {} } } },
        c: { publish: { message: { payload: {} } } },
      },
    });
    expect(doc.receivedMessages().map(({ name, message }) => doc.identity(message, name))).toEqual([
      { event: 'OrderPlaced', version: 3, status: 'active' },
      { event: 'Refunded', version: 4, status: 'active' },
      { event: 'c', version: 1, status: 'active' },
    ]);
  });

  it('needs a service name', () => {
    expect(() => asyncApiConsumerManifest('{"asyncapi":"3.0.0","info":{}}')).toThrow(/info.title/);
  });
});
