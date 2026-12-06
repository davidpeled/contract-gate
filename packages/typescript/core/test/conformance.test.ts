import { readdirSync, readFileSync, existsSync } from 'node:fs';
import * as path from 'node:path';
import { describe, expect, it } from 'vitest';
import {
  CheckApiCompatibility,
  CheckEvents,
  FileConsumerManifestSource,
  FileContractSource,
  LocalFileTree,
  registrySourceFor,
} from '../src';

/** Runs the shared, language-agnostic fixtures in /conformance. Every language runs the same cases. */
const ROOT = path.resolve(__dirname, '../../../../conformance');
const tally = (items: { rule: string; severity: string }[]) => items.map((i) => `${i.rule}/${i.severity}`).sort();

describe('conformance: api', () => {
  for (const name of readdirSync(path.join(ROOT, 'api')).sort()) {
    const dir = path.join(ROOT, 'api', name);
    const spec = JSON.parse(readFileSync(path.join(dir, 'case.json'), 'utf8'));
    it(`${name}: ${spec.description}`, async () => {
      const tree = new LocalFileTree(dir);
      const report = await new CheckApiCompatibility().execute({
        base: new FileContractSource(tree, spec.base),
        head: new FileContractSource(tree, spec.head),
        context: { labels: spec.labels },
      });
      expect(tally(report.changes.map((c) => ({ rule: c.ruleId, severity: c.severity })))).toEqual(tally(spec.expect.changes));
      expect(report.decision.outcome).toBe(spec.expect.outcome);
    });
  }
});

describe('conformance: events', () => {
  for (const name of readdirSync(path.join(ROOT, 'events')).sort()) {
    const dir = path.join(ROOT, 'events', name);
    const spec = JSON.parse(readFileSync(path.join(dir, 'case.json'), 'utf8'));
    it(`${name}: ${spec.description}`, async () => {
      const tree = new LocalFileTree(dir);
      const base: string | undefined = spec.base ?? (existsSync(path.join(dir, 'base')) ? 'base' : undefined);
      const manifests: string[] | undefined = spec.manifests ?? (existsSync(path.join(dir, 'manifests')) ? ['manifests'] : undefined);
      const report = await new CheckEvents().execute({
        base: base ? registrySourceFor(tree, base) : undefined,
        head: registrySourceFor(tree, spec.head ?? 'head'),
        manifests: manifests ? new FileConsumerManifestSource(manifests.map((m) => path.join(dir, m))) : undefined,
      });
      expect(tally(report.violations.map((v) => ({ rule: v.ruleId, severity: v.severity })))).toEqual(tally(spec.expect.violations));
      expect(report.outcome).toBe(spec.expect.outcome);
    });
  }
});
