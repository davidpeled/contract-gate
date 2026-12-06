import { describe, expect, it } from 'vitest';
import { ApiContract, ContractDiffer, ContractVersion, decideApiGate, DEFAULT_POLICY, Operation, SchemaNode } from '../src';

const op = (id: string, response: SchemaNode, request?: SchemaNode): Operation => ({
  id,
  parameters: [],
  requestBody: request ? { required: true, content: { 'application/json': request } } : undefined,
  responses: { '200': { content: { 'application/json': response } } },
});
const contract = (version: string, ...ops: Operation[]): ApiContract => ({
  format: 'openapi',
  title: 't',
  version,
  operations: Object.fromEntries(ops.map((o) => [o.id, o])),
});

describe('ContractVersion', () => {
  it.each([
    ['1.4.0', 1],
    ['v2', 2],
    ['orders.v3', 3],
    ['', undefined],
  ])('parses %s', (raw, major) => expect(ContractVersion.parse(raw).major).toBe(major));

  it('detects a major bump only when both majors are known', () => {
    expect(ContractVersion.parse('2.0.0').isMajorBumpFrom(ContractVersion.parse('1.9.9'))).toBe(true);
    expect(ContractVersion.parse('1.10.0').isMajorBumpFrom(ContractVersion.parse('1.9.0'))).toBe(false);
    expect(ContractVersion.parse('2.0.0').isMajorBumpFrom(ContractVersion.parse('dev'))).toBe(false);
  });
});

describe('ContractDiffer', () => {
  const differ = new ContractDiffer();

  it('reports a narrowed pattern and a new minimum in requests', () => {
    const base = contract('1', op('POST /x', {}, { type: 'object', properties: { a: { type: 'string' } }, required: [] }));
    const head = contract('1', op('POST /x', {}, { type: 'object', properties: { a: { type: 'string', constraints: { pattern: '^[a-z]+$', minLength: 2 } } }, required: [] }));
    expect(differ.diff(base, head).map((c) => `${c.ruleId}/${c.severity}`).sort()).toEqual(['API015/breaking', 'API015/breaking']);
  });

  it('reports protobuf field renumbering', () => {
    const base = contract('v1', op('rpc S/M', { type: 'object', properties: { id: { type: 'string', fieldNumber: 1 } } }));
    const head = contract('v1', op('rpc S/M', { type: 'object', properties: { id: { type: 'string', fieldNumber: 2 } } }));
    expect(differ.diff(base, head)[0]).toMatchObject({ ruleId: 'API030', severity: 'breaking' });
  });

  it('does not descend into a node whose type changed', () => {
    const base = contract('1', op('GET /x', { type: 'object', properties: { a: { type: 'string' } } }));
    const head = contract('1', op('GET /x', { type: 'array', items: { type: 'string' } }));
    expect(differ.diff(base, head).map((c) => c.ruleId)).toEqual(['API011']);
  });
});

describe('decideApiGate', () => {
  const breaking = [{ ruleId: 'API001', severity: 'breaking' as const, location: 'GET /x', message: '' }];

  it('fails without approval', () => {
    expect(decideApiGate(breaking, '1.0.0', '1.1.0', { labels: [] }, DEFAULT_POLICY.api).outcome).toBe('fail');
  });
  it('honours ignored rules', () => {
    const policy = { ...DEFAULT_POLICY.api, ignoreRules: ['API001'] };
    expect(decideApiGate(breaking, '1', '1', { labels: [] }, policy)).toMatchObject({ outcome: 'pass', waived: false });
  });
  it('can fail on warnings', () => {
    const warn = [{ ...breaking[0], severity: 'warning' as const }];
    expect(decideApiGate(warn, '1', '1', { labels: [] }, { ...DEFAULT_POLICY.api, failOn: 'warning' }).outcome).toBe('fail');
  });
  it('ignores a version bump when the policy disallows it', () => {
    const policy = { ...DEFAULT_POLICY.api, allowOnMajorVersionBump: false };
    expect(decideApiGate(breaking, '1.0.0', '2.0.0', { labels: [] }, policy).outcome).toBe('fail');
  });
});
