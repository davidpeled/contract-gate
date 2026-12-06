import { EventRegistry, STATUS_RANK, Violation } from './event-registry';

/** Checks that the registry only evolves in allowed ways: published versions are immutable. */
export class RegistryEvolutionChecker {
  /** Integrity of a single registry snapshot. */
  checkIntegrity(registry: EventRegistry): Violation[] {
    const out: Violation[] = [];
    for (const def of Object.values(registry.events)) {
      const versions = [...def.versions].sort((a, b) => a.version - b.version);
      for (const v of versions) {
        if (v.schemaHash === undefined) {
          out.push({ ruleId: 'EVT005', severity: 'error', subject: `${def.name}/v${v.version}`, message: `${def.name} v${v.version} is listed but has no schema file.` });
        }
      }
      for (let i = 1; i < versions.length; i++) {
        if (versions[i].version !== versions[i - 1].version + 1) {
          out.push({
            ruleId: 'EVT003',
            severity: 'error',
            subject: `${def.name}/v${versions[i].version}`,
            message: `${def.name} jumps from v${versions[i - 1].version} to v${versions[i].version}; versions must be contiguous.`,
          });
        }
      }
    }
    return out;
  }

  /** Compares the published registry (base) with the proposed one (head). */
  checkEvolution(base: EventRegistry, head: EventRegistry): Violation[] {
    const out: Violation[] = [];
    for (const [name, bDef] of Object.entries(base.events)) {
      const hDef = head.events[name];
      if (!hDef) {
        const live = bDef.versions.some((v) => v.status !== 'sunset');
        if (live) out.push({ ruleId: 'EVT007', severity: 'error', subject: name, message: `Event ${name} was removed while some versions are not sunset.` });
        continue;
      }
      const hVersions = new Map(hDef.versions.map((v) => [v.version, v]));
      for (const bv of bDef.versions) {
        const subject = `${name}/v${bv.version}`;
        const hv = hVersions.get(bv.version);
        if (!hv) {
          if (bv.status === 'sunset') out.push({ ruleId: 'EVT002', severity: 'info', subject, message: `Sunset version ${subject} was removed.` });
          else out.push({ ruleId: 'EVT002', severity: 'error', subject, message: `Published version ${subject} was removed before being sunset.` });
          continue;
        }
        if (bv.schemaHash !== undefined && hv.schemaHash !== undefined && bv.schemaHash !== hv.schemaHash) {
          out.push({ ruleId: 'EVT001', severity: 'error', subject, message: `Published schema ${subject} was modified. Add v${Math.max(...hDef.versions.map((v) => v.version)) + 1} instead.` });
        }
        if (STATUS_RANK[hv.status] < STATUS_RANK[bv.status]) {
          out.push({ ruleId: 'EVT004', severity: 'error', subject, message: `${subject} status moved back from ${bv.status} to ${hv.status}.` });
        }
      }
    }
    for (const [name, hDef] of Object.entries(head.events)) {
      const bVersions = new Set((base.events[name]?.versions ?? []).map((v) => v.version));
      for (const hv of hDef.versions) {
        if (!bVersions.has(hv.version)) {
          out.push({ ruleId: 'EVT010', severity: 'info', subject: `${name}/v${hv.version}`, message: `${name} v${hv.version} was added.` });
        }
      }
    }
    return out;
  }
}
