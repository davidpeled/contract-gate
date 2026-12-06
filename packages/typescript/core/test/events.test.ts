import { describe, expect, it } from 'vitest';
import * as path from 'node:path';
import { buildConsumerManifest, ConsumesEvent, FileEventRegistrySource, LocalFileTree, registryExamples, validateManifest } from '../src';

describe('consumer declarations', () => {
  class OrderHandlers {
    @ConsumesEvent('OrderPlaced', 2)
    onV2() {}
    @ConsumesEvent('OrderPlaced', 1)
    onV1() {}
  }
  @ConsumesEvent('OrderShipped', 1)
  class ShippedHandler {}

  it('builds a sorted manifest from decorators and handler maps', () => {
    const manifest = buildConsumerManifest('billing', [OrderHandlers, ShippedHandler, { OrderCancelled: { 1: () => {} } }]);
    expect(manifest).toEqual({ service: 'billing', consumes: { OrderCancelled: [1], OrderPlaced: [1, 2], OrderShipped: [1] } });
  });

  it('validates manifest files', () => {
    expect(() => validateManifest({ service: 'x', consumes: { A: ['1'] } })).toThrow(/integers/);
  });
});

describe('registry examples', () => {
  it('yields every example payload for contract tests', async () => {
    const dir = path.resolve(__dirname, '../../../../conformance/events/valid-new-version');
    const registry = await new FileEventRegistrySource(new LocalFileTree(dir), 'head').load();
    const examples = [...registryExamples(registry)].map((e) => `${e.event}/v${e.version}`);
    expect(examples).toEqual(['OrderPlaced/v1', 'OrderPlaced/v2']);
  });
});
