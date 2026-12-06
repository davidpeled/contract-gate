import { Change, SEVERITY_RANK } from '../api/change';
import { ContractVersion } from './contract-version';
import { ApiGatePolicy } from './gate-policy';

export type Outcome = 'pass' | 'fail';

export interface GateDecision {
  outcome: Outcome;
  waived: boolean;
  reason: string;
  blocking: Change[];
}

/** Context of the change request being gated, such as the PR labels. */
export interface ChangeContext {
  labels: string[];
}

/** Applies the API policy to classified changes. Pure domain logic. */
export function decideApiGate(
  changes: Change[],
  baseVersion: string,
  headVersion: string,
  context: ChangeContext,
  policy: ApiGatePolicy,
): GateDecision {
  const threshold = SEVERITY_RANK[policy.failOn];
  const blocking = changes.filter(
    (c) => !policy.ignoreRules.includes(c.ruleId) && SEVERITY_RANK[c.severity] >= threshold,
  );
  if (blocking.length === 0) {
    return { outcome: 'pass', waived: false, reason: `No ${policy.failOn} changes.`, blocking };
  }
  const label = context.labels.find((l) => policy.allowBreakingLabels.includes(l));
  if (label) {
    return { outcome: 'pass', waived: true, reason: `${blocking.length} blocking change(s) approved by label "${label}".`, blocking };
  }
  const base = ContractVersion.parse(baseVersion);
  const head = ContractVersion.parse(headVersion);
  if (policy.allowOnMajorVersionBump && head.isMajorBumpFrom(base)) {
    return {
      outcome: 'pass',
      waived: true,
      reason: `${blocking.length} blocking change(s) accepted by the major version bump ${base.raw} -> ${head.raw}.`,
      blocking,
    };
  }
  return {
    outcome: 'fail',
    waived: false,
    reason: `${blocking.length} blocking change(s). Bump the major version or add one of these labels: ${policy.allowBreakingLabels.join(', ')}.`,
    blocking,
  };
}
