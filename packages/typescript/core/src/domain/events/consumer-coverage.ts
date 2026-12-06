import { ConsumerManifest, EventRegistry, Violation } from './event-registry';

/** Checks that each consumer handles every live version of the events it consumes. */
export class ConsumerCoverageChecker {
  check(registry: EventRegistry, manifests: ConsumerManifest[]): Violation[] {
    const out: Violation[] = [];
    for (const m of manifests) {
      for (const [event, handled] of Object.entries(m.consumes)) {
        const def = registry.events[event];
        const subject = `${m.service} -> ${event}`;
        if (!def) {
          out.push({ ruleId: 'CON003', severity: 'error', subject, message: `${m.service} consumes ${event}, which is not in the registry.` });
          continue;
        }
        const known = new Map(def.versions.map((v) => [v.version, v]));
        for (const version of handled) {
          const v = known.get(version);
          if (!v) out.push({ ruleId: 'CON004', severity: 'error', subject: `${subject}/v${version}`, message: `${m.service} handles ${event} v${version}, which is not in the registry.` });
          else if (v.status === 'sunset') out.push({ ruleId: 'CON005', severity: 'info', subject: `${subject}/v${version}`, message: `${m.service} still handles sunset ${event} v${version}; the handler can be removed.` });
        }
        const handledSet = new Set(handled);
        for (const v of def.versions) {
          if (handledSet.has(v.version)) continue;
          if (v.status === 'active') out.push({ ruleId: 'CON001', severity: 'error', subject: `${subject}/v${v.version}`, message: `${m.service} does not handle active ${event} v${v.version}.` });
          else if (v.status === 'deprecated') out.push({ ruleId: 'CON002', severity: 'warning', subject: `${subject}/v${v.version}`, message: `${m.service} does not handle deprecated ${event} v${v.version}.` });
        }
      }
    }
    return out;
  }
}
