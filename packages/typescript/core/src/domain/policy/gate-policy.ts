import { Severity } from '../api/change';

export interface ApiGatePolicy {
  /** The lowest severity that blocks a merge. */
  failOn: Severity;
  /** PR labels that approve a breaking change. */
  allowBreakingLabels: string[];
  /** Treat a major bump of the contract version as an approved breaking change. */
  allowOnMajorVersionBump: boolean;
  /** Rule ids that never block. */
  ignoreRules: string[];
}

export interface EventGatePolicy {
  ignoreRules: string[];
}

export interface GatePolicy {
  api: ApiGatePolicy;
  events: EventGatePolicy;
}

export const DEFAULT_POLICY: GatePolicy = {
  api: {
    failOn: 'breaking',
    allowBreakingLabels: ['semver:major', 'breaking-change-approved'],
    allowOnMajorVersionBump: true,
    ignoreRules: [],
  },
  events: { ignoreRules: [] },
};

/** Merges a partial policy (for example from contract-gate.json) over the defaults. */
export function resolvePolicy(partial?: { api?: Partial<ApiGatePolicy>; events?: Partial<EventGatePolicy> }): GatePolicy {
  return {
    api: { ...DEFAULT_POLICY.api, ...(partial?.api ?? {}) },
    events: { ...DEFAULT_POLICY.events, ...(partial?.events ?? {}) },
  };
}
