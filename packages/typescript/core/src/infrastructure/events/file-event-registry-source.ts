import { createHash } from 'node:crypto';
import * as path from 'node:path';
import { EventRegistrySource } from '../../application/ports';
import { canonicalJson, EventDefinition, EventRegistry, EventVersion, VersionStatus } from '../../domain/events';
import { FileTree, resolveLocation } from '../files/file-tree';
import { parseStructured } from '../parsers/structured-text';

const SCHEMA_FILE = /^v(\d+)\.(schema\.(json|ya?ml)|avsc)$/;

/**
 * Loads a registry laid out as <dir>/<EventName>/v<N>.schema.json (JSON Schema, JSON or YAML) or
 * <dir>/<EventName>/v<N>.avsc (Avro), plus an optional event.json
 * holding version statuses. Works on the working tree or on a git revision.
 */
export class FileEventRegistrySource implements EventRegistrySource {
  constructor(private readonly tree: FileTree, private readonly dir: string) {}

  static fromLocation(location: string): FileEventRegistrySource {
    const { tree, path: dir } = resolveLocation(location);
    return new FileEventRegistrySource(tree, dir);
  }

  get description(): string {
    return `${this.dir} (${this.tree.label})`;
  }

  async load(): Promise<EventRegistry> {
    const files = await this.tree.list(this.dir);
    const prefix = this.dir.replace(/\\/g, '/').replace(/^\.\//, '').replace(/\/$/, '');
    const byEvent = new Map<string, string[]>();
    for (const f of files) {
      const rel = path.posix.relative(prefix, f);
      const parts = rel.split('/');
      if (parts.length !== 2) continue;
      byEvent.set(parts[0], [...(byEvent.get(parts[0]) ?? []), parts[1]]);
    }
    const events: Record<string, EventDefinition> = {};
    for (const [folder, names] of byEvent) {
      const metaText = names.includes('event.json') ? await this.tree.read(path.posix.join(prefix, folder, 'event.json')) : undefined;
      const meta = metaText ? (JSON.parse(metaText) as { name?: string; versions?: Record<string, { status?: VersionStatus }> }) : {};
      const name = meta.name ?? folder;
      const versions = new Map<number, EventVersion>();
      for (const [v, info] of Object.entries(meta.versions ?? {})) {
        versions.set(Number(v), { version: Number(v), status: info.status ?? 'active' });
      }
      for (const file of names) {
        const m = SCHEMA_FILE.exec(file);
        if (!m) continue;
        const version = Number(m[1]);
        const text = (await this.tree.read(path.posix.join(prefix, folder, file)))!;
        const schema = parseStructured(text);
        const entry = versions.get(version) ?? { version, status: 'active' as VersionStatus };
        entry.schema = schema;
        entry.schemaHash = createHash('sha256').update(canonicalJson(schema)).digest('hex');
        versions.set(version, entry);
      }
      events[name] = { name, versions: [...versions.values()].sort((a, b) => a.version - b.version) };
    }
    return { events };
  }
}

/** Yields every (event, version, example payload) of a registry, for consumer contract tests. */
export function* registryExamples(registry: EventRegistry): Generator<{ event: string; version: number; status: VersionStatus; payload: unknown }> {
  for (const def of Object.values(registry.events)) {
    for (const v of def.versions) {
      const examples = (v.schema as { examples?: unknown[] } | undefined)?.examples ?? [];
      for (const payload of examples) yield { event: def.name, version: v.version, status: v.status, payload };
    }
  }
}
