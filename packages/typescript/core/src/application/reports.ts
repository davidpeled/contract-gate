import { Change } from '../domain/api';
import { GateDecision, Outcome } from '../domain/policy';
import { Violation } from '../domain/events';

export interface ApiGateReport {
  kind: 'api';
  base: { source: string; version: string };
  head: { source: string; version: string };
  changes: Change[];
  decision: GateDecision;
}

export interface EventGateReport {
  kind: 'events';
  violations: Violation[];
  outcome: Outcome;
  reason: string;
}

export type GateReport = ApiGateReport | EventGateReport;
