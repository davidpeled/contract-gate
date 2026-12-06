export type Severity = 'info' | 'warning' | 'breaking';

export const SEVERITY_RANK: Record<Severity, number> = { info: 0, warning: 1, breaking: 2 };

/** A single classified difference between two contracts. */
export interface Change {
  ruleId: string;
  severity: Severity;
  location: string;
  message: string;
}
