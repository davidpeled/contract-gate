import { promises as fs } from 'node:fs';
import { GatePolicy, resolvePolicy } from '../../domain/policy';

/** Reads contract-gate.json (if present) and merges it over the default policy. */
export async function loadPolicy(file = 'contract-gate.json'): Promise<GatePolicy> {
  try {
    return resolvePolicy(JSON.parse(await fs.readFile(file, 'utf8')));
  } catch (e: any) {
    if (e?.code === 'ENOENT') return resolvePolicy();
    throw new Error(`Cannot read policy file ${file}: ${e.message}`);
  }
}
