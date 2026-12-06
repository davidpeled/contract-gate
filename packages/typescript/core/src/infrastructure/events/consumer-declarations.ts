import { ConsumerManifest } from '../../domain/events';

/**
 * Code-first consumer declarations. Mark handlers with @ConsumesEvent and build the manifest
 * from code, so the manifest can never drift from what the service actually handles.
 *
 *   class OrderPlacedHandler {
 *     @ConsumesEvent('OrderPlaced', 1) onV1(e: OrderPlacedV1) {}
 *     @ConsumesEvent('OrderPlaced', 2) onV2(e: OrderPlacedV2) {}
 *   }
 *   buildConsumerManifest('billing', [OrderPlacedHandler]);
 */
const DECLARATIONS = Symbol.for('contract-gate:consumes');

type Declared = { event: string; version: number }[];

export function ConsumesEvent(event: string, ...versions: number[]) {
  return (target: object, _propertyKey?: string | symbol, _descriptor?: PropertyDescriptor): void => {
    const owner = (typeof target === 'function' ? target : target.constructor) as unknown as Record<symbol, Declared>;
    const own = Object.prototype.hasOwnProperty.call(owner, DECLARATIONS) ? owner[DECLARATIONS] : [];
    owner[DECLARATIONS] = [...own, ...versions.map((version) => ({ event, version }))];
  };
}

/** A typed handler map is the decorator-free alternative: { OrderPlaced: { 1: fn, 2: fn } }. */
export type HandlerMap = Record<string, Record<number, unknown>>;

export function buildConsumerManifest(service: string, handlers: (Function | HandlerMap)[]): ConsumerManifest {
  const consumes: Record<string, Set<number>> = {};
  const add = (event: string, version: number) => (consumes[event] ??= new Set()).add(version);
  for (const h of handlers) {
    if (typeof h === 'function') {
      for (const d of ((h as unknown as Record<symbol, Declared>)[DECLARATIONS] ?? [])) add(d.event, d.version);
    } else {
      for (const [event, versions] of Object.entries(h)) for (const v of Object.keys(versions)) add(event, Number(v));
    }
  }
  return {
    service,
    consumes: Object.fromEntries(
      Object.entries(consumes)
        .sort(([a], [b]) => a.localeCompare(b))
        .map(([e, s]) => [e, [...s].sort((a, b) => a - b)]),
    ),
  };
}
