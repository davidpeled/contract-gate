import { createHash } from 'node:crypto';
import { EventRegistrySource } from '../../application/ports';
import { canonicalJson, ConsumerManifest, EventDefinition, EventRegistry, EventVersion, VersionStatus } from '../../domain/events';
import { FileTree, resolveLocation } from '../files/file-tree';
import { parseStructured } from '../parsers/structured-text';
import { ConfluentSchemaRegistrySource } from './confluent-schema-registry-source';
import { FileEventRegistrySource } from './file-event-registry-source';

type Json = Record<string, any>;

/**
 * AsyncAPI 2.x / 3.x support for the event gate (an infrastructure adapter, the domain is untouched).
 *
 * Message identity: `x-event-name` / `x-event-version` on the message, otherwise the message key
 * (`OrderPlacedV2`, `OrderPlaced.v2`, `OrderPlaced_v2` -> OrderPlaced v2; no suffix -> v1).
 * Status: `x-status` (active, deprecated, sunset), otherwise `deprecated: true` -> deprecated.
 */
export class AsyncApiDocument {
  constructor(readonly doc: Json) {
    if (!doc || typeof doc.asyncapi !== 'string') throw new Error('Not an AsyncAPI document: the "asyncapi" field is missing.');
  }

  static parse(text: string): AsyncApiDocument {
    return new AsyncApiDocument(parseStructured(text) as Json);
  }

  get majorVersion(): number {
    return Number.parseInt(this.doc.asyncapi, 10);
  }

  pointer(ref: string): any {
    if (!ref.startsWith('#/')) throw new Error(`Only local references are supported: ${ref}`);
    let cur: any = this.doc;
    for (const part of ref.slice(2).split('/')) {
      cur = cur?.[part.replace(/~1/g, '/').replace(/~0/g, '~')];
      if (cur === undefined) throw new Error(`Unresolvable reference ${ref}`);
    }
    return cur;
  }

  /** Follows a $ref chain; the name is the last segment of the last reference followed. */
  follow(node: any, fallbackName: string): { node: Json; name: string } {
    let name = fallbackName;
    const seen = new Set<string>();
    while (node && typeof node.$ref === 'string') {
      if (seen.has(node.$ref)) throw new Error(`Circular reference ${node.$ref}`);
      seen.add(node.$ref);
      name = node.$ref.split('/').pop()!;
      node = this.pointer(node.$ref);
    }
    return { node, name };
  }

  /** Inlines every local $ref (recursion is left as a $ref) so a payload hashes the same wherever it lives. */
  inline(node: any, stack: string[] = []): any {
    if (Array.isArray(node)) return node.map((n) => this.inline(n, stack));
    if (node && typeof node === 'object') {
      if (typeof node.$ref === 'string') {
        if (stack.includes(node.$ref)) return { $ref: node.$ref };
        return this.inline(this.pointer(node.$ref), [...stack, node.$ref]);
      }
      return Object.fromEntries(Object.entries(node).map(([k, v]) => [k, this.inline(v, stack)]));
    }
    return node;
  }

  identity(message: Json, name: string): { event: string; version: number; status: VersionStatus } {
    const m = /^(.*?)[._-]?[vV](\d+)$/.exec(name);
    const event = message['x-event-name'] ?? (m ? m[1] : name);
    const version = Number(message['x-event-version'] ?? (m ? m[2] : 1));
    const status: VersionStatus = message['x-status'] ?? (message.deprecated === true ? 'deprecated' : 'active');
    return { event, version, status };
  }

  /** Every message the document defines or uses, as (name, message). */
  messages(): { name: string; message: Json }[] {
    const out: { name: string; message: Json }[] = [];
    for (const [key, msg] of Object.entries<Json>(this.doc.components?.messages ?? {})) out.push(this.named(msg, key));
    for (const [channelKey, channel] of Object.entries<Json>(this.doc.channels ?? {})) {
      if (this.majorVersion >= 3) {
        for (const [key, msg] of Object.entries<Json>(channel.messages ?? {})) out.push(this.named(msg, key));
      } else {
        for (const op of ['publish', 'subscribe']) out.push(...this.v2Messages(channel[op]?.message, channelKey));
      }
    }
    return out;
  }

  /** Messages the application receives: v3 operations with action "receive"; v2 "publish" operations. */
  receivedMessages(): { name: string; message: Json }[] {
    const out: { name: string; message: Json }[] = [];
    if (this.majorVersion >= 3) {
      for (const op of Object.values<Json>(this.doc.operations ?? {})) {
        if (op.action !== 'receive') continue;
        if (Array.isArray(op.messages) && op.messages.length) {
          for (const ref of op.messages) out.push(this.named(ref, 'message'));
        } else {
          const channel = this.follow(op.channel, 'channel').node;
          for (const [key, msg] of Object.entries<Json>(channel.messages ?? {})) out.push(this.named(msg, key));
        }
      }
    } else {
      for (const [channelKey, channel] of Object.entries<Json>(this.doc.channels ?? {})) {
        out.push(...this.v2Messages(channel.publish?.message, channelKey));
      }
    }
    return out;
  }

  private named(node: Json, key: string): { name: string; message: Json } {
    const { node: message, name } = this.follow(node, key);
    return { name, message };
  }

  private v2Messages(message: Json | undefined, channelKey: string): { name: string; message: Json }[] {
    if (!message) return [];
    const list: Json[] = Array.isArray(message.oneOf) ? message.oneOf : [message];
    return list.map((m) => {
      const r = this.follow(m, channelKey);
      return { name: m.$ref ? r.name : (r.node.name ?? r.node.messageId ?? channelKey), message: r.node };
    });
  }
}

/** Uses an AsyncAPI document (for example the producer's spec) as the event registry. */
export class AsyncApiEventRegistrySource implements EventRegistrySource {
  constructor(private readonly tree: FileTree, private readonly path: string) {}

  get description(): string {
    return `${this.path} (${this.tree.label}, AsyncAPI)`;
  }

  async load(): Promise<EventRegistry> {
    const text = await this.tree.read(this.path);
    if (text === undefined) throw new Error(`AsyncAPI document not found: ${this.description}`);
    const doc = AsyncApiDocument.parse(text);
    const events: Record<string, EventDefinition> = {};
    for (const { name, message } of doc.messages()) {
      const id = doc.identity(message, name);
      const def = (events[id.event] ??= { name: id.event, versions: [] });
      if (def.versions.some((v) => v.version === id.version)) continue;
      const schema = message.payload === undefined ? undefined : doc.inline(message.payload);
      const version: EventVersion = { version: id.version, status: id.status, schema };
      if (schema !== undefined) version.schemaHash = createHash('sha256').update(canonicalJson(schema)).digest('hex');
      def.versions.push(version);
    }
    for (const def of Object.values(events)) def.versions.sort((a, b) => a.version - b.version);
    return { events };
  }
}

/** Derives a consumer manifest from the messages an AsyncAPI document receives. */
export function asyncApiConsumerManifest(text: string, origin = 'AsyncAPI document'): ConsumerManifest {
  const doc = AsyncApiDocument.parse(text);
  const service = doc.doc.info?.['x-service'] ?? doc.doc.info?.title;
  if (!service) throw new Error(`${origin}: info.title or info.x-service is required to name the consumer.`);
  const consumes: Record<string, Set<number>> = {};
  for (const { name, message } of doc.receivedMessages()) {
    const id = doc.identity(message, name);
    (consumes[id.event] ??= new Set()).add(id.version);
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

export function isAsyncApiFile(path: string): boolean {
  return /\.(ya?ml|json)$/i.test(path) && !/\.consumer\.json$/i.test(path) && !/(^|\/)event\.json$/i.test(path);
}

/**
 * A registry location: a directory of schema files, an AsyncAPI document, "git:REF:..." of either,
 * or "confluent:https://host" for a Confluent Schema Registry.
 */
export function registrySourceFromLocation(location: string, cwd = process.cwd()): EventRegistrySource {
  if (location.startsWith('confluent:')) return ConfluentSchemaRegistrySource.fromLocation(location);
  const { tree, path } = resolveLocation(location, cwd);
  return registrySourceFor(tree, path);
}

export function registrySourceFor(tree: FileTree, path: string): EventRegistrySource {
  return isAsyncApiFile(path) ? new AsyncApiEventRegistrySource(tree, path) : new FileEventRegistrySource(tree, path);
}
