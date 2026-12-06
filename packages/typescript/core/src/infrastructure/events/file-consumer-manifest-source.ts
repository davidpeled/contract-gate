import { promises as fs } from 'node:fs';
import * as path from 'node:path';
import { ConsumerManifestSource } from '../../application/ports';
import { ConsumerManifest } from '../../domain/events';
import { asyncApiConsumerManifest, isAsyncApiFile } from './asyncapi';

/**
 * Loads consumer manifests: contract-gate *.consumer.json files, or AsyncAPI documents (the
 * messages the service receives). Directories are scanned for *.consumer.json and *.asyncapi.{yaml,yml,json}.
 */
export class FileConsumerManifestSource implements ConsumerManifestSource {
  constructor(private readonly locations: string[]) {}

  async load(): Promise<ConsumerManifest[]> {
    const out: ConsumerManifest[] = [];
    for (const loc of this.locations) {
      const stat = await fs.stat(loc).catch(() => undefined);
      if (!stat) throw new Error(`Consumer manifest not found: ${loc}`);
      const files = stat.isDirectory()
        ? (await fs.readdir(loc)).filter((f) => f.endsWith('.consumer.json') || /\.asyncapi\.(ya?ml|json)$/.test(f)).sort().map((f) => path.join(loc, f))
        : [loc];
      for (const f of files) {
        const text = await fs.readFile(f, 'utf8');
        out.push(isAsyncApiFile(f) ? asyncApiConsumerManifest(text, f) : validateManifest(JSON.parse(text), f));
      }
    }
    return out;
  }
}

export function validateManifest(raw: any, origin = 'manifest'): ConsumerManifest {
  if (!raw || typeof raw.service !== 'string' || typeof raw.consumes !== 'object') {
    throw new Error(`${origin}: a consumer manifest needs "service" and "consumes".`);
  }
  for (const [event, versions] of Object.entries(raw.consumes)) {
    if (!Array.isArray(versions) || !versions.every((v) => Number.isInteger(v))) {
      throw new Error(`${origin}: consumes.${event} must be an array of integers.`);
    }
  }
  return { service: raw.service, consumes: raw.consumes };
}
