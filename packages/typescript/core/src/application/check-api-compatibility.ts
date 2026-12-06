import { ContractDiffer } from '../domain/api';
import { ApiGatePolicy, ChangeContext, decideApiGate, DEFAULT_POLICY } from '../domain/policy';
import { ApiContractSource } from './ports';
import { ApiGateReport } from './reports';

export interface CheckApiCompatibilityInput {
  base: ApiContractSource;
  head: ApiContractSource;
  context?: ChangeContext;
  policy?: ApiGatePolicy;
}

/** Use case: is the proposed contract compatible with the published one? */
export class CheckApiCompatibility {
  constructor(private readonly differ = new ContractDiffer()) {}

  async execute(input: CheckApiCompatibilityInput): Promise<ApiGateReport> {
    const [base, head] = await Promise.all([input.base.load(), input.head.load()]);
    const changes = this.differ.diff(base, head);
    const decision = decideApiGate(
      changes,
      base.version,
      head.version,
      input.context ?? { labels: [] },
      input.policy ?? DEFAULT_POLICY.api,
    );
    return {
      kind: 'api',
      base: { source: input.base.description, version: base.version },
      head: { source: input.head.description, version: head.version },
      changes,
      decision,
    };
  }
}
