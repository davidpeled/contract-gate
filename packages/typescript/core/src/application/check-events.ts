import { ConsumerCoverageChecker, RegistryEvolutionChecker, Violation } from '../domain/events';
import { DEFAULT_POLICY, EventGatePolicy } from '../domain/policy';
import { ConsumerManifestSource, EventRegistrySource } from './ports';
import { EventGateReport } from './reports';

export interface CheckEventsInput {
  /** The published registry, usually from the default branch. Omit to skip immutability checks. */
  base?: EventRegistrySource;
  head: EventRegistrySource;
  manifests?: ConsumerManifestSource;
  policy?: EventGatePolicy;
}

/** Use case: registry immutability plus consumer coverage, as one gate. */
export class CheckEvents {
  constructor(
    private readonly evolution = new RegistryEvolutionChecker(),
    private readonly coverage = new ConsumerCoverageChecker(),
  ) {}

  async execute(input: CheckEventsInput): Promise<EventGateReport> {
    const policy = input.policy ?? DEFAULT_POLICY.events;
    const head = await input.head.load();
    const violations: Violation[] = [...this.evolution.checkIntegrity(head)];
    if (input.base) violations.push(...this.evolution.checkEvolution(await input.base.load(), head));
    if (input.manifests) violations.push(...this.coverage.check(head, await input.manifests.load()));

    const blocking = violations.filter((v) => v.severity === 'error' && !policy.ignoreRules.includes(v.ruleId));
    return {
      kind: 'events',
      violations,
      outcome: blocking.length ? 'fail' : 'pass',
      reason: blocking.length ? `${blocking.length} blocking violation(s).` : 'Registry and consumers are consistent.',
    };
  }
}
