import { ApiContract, ContentMap, Operation, Parameter } from './api-contract';
import { Change, Severity } from './change';
import { ApiRuleId } from './rules';
import { LOWER_BOUNDS, SchemaNode, UPPER_BOUNDS } from './schema-node';

type Direction = 'request' | 'response';

/**
 * Domain service that classifies every difference between two normalized contracts.
 * It knows nothing about OpenAPI, GraphQL or protobuf: adapters normalize first.
 */
export class ContractDiffer {
  diff(base: ApiContract, head: ApiContract): Change[] {
    const changes: Change[] = [];
    const add = (ruleId: ApiRuleId, severity: Severity, location: string, message: string) =>
      changes.push({ ruleId, severity, location, message });

    for (const id of Object.keys(base.operations)) {
      if (!(id in head.operations)) add('API001', 'breaking', id, `Operation ${id} was removed.`);
    }
    for (const id of Object.keys(head.operations)) {
      if (!(id in base.operations)) add('API020', 'info', id, `Operation ${id} was added.`);
    }
    for (const id of Object.keys(base.operations)) {
      const h = head.operations[id];
      if (h) this.diffOperation(base.operations[id], h, add);
    }
    return changes;
  }

  private diffOperation(b: Operation, h: Operation, add: Adder): void {
    const key = (p: Parameter) => `${p.in}:${p.name}`;
    const bParams = new Map(b.parameters.map((p) => [key(p), p]));
    const hParams = new Map(h.parameters.map((p) => [key(p), p]));

    for (const [k, p] of bParams) {
      if (!hParams.has(k)) add('API006', 'warning', `${b.id} parameter ${k}`, `Parameter ${p.name} was removed.`);
    }
    for (const [k, p] of hParams) {
      if (bParams.has(k)) continue;
      if (p.required) add('API004', 'breaking', `${b.id} parameter ${k}`, `Required parameter ${p.name} was added.`);
      else add('API008', 'info', `${b.id} parameter ${k}`, `Optional parameter ${p.name} was added.`);
    }
    for (const [k, bp] of bParams) {
      const hp = hParams.get(k);
      if (!hp) continue;
      const loc = `${b.id} parameter ${k}`;
      if (!bp.required && hp.required) add('API005', 'breaking', loc, `Parameter ${bp.name} became required.`);
      this.diffSchema(bp.schema, hp.schema, loc, 'request', add);
    }

    if (h.requestBody?.required && !b.requestBody?.required) {
      add('API007', 'breaking', `${b.id} request body`, 'The request body became required.');
    }
    if (b.requestBody && h.requestBody) {
      this.diffContent(b.requestBody.content, h.requestBody.content, `${b.id} request body`, 'request', add);
    }

    for (const status of Object.keys(b.responses)) {
      if (!(status in h.responses)) {
        add('API002', 'breaking', `${b.id} response ${status}`, `Response status ${status} was removed.`);
      }
    }
    for (const status of Object.keys(h.responses)) {
      if (!(status in b.responses)) {
        add('API003', 'warning', `${b.id} response ${status}`, `Response status ${status} was added.`);
      }
    }
    for (const status of Object.keys(b.responses)) {
      const hr = h.responses[status];
      if (hr) this.diffContent(b.responses[status].content, hr.content, `${b.id} response ${status}`, 'response', add);
    }
  }

  private diffContent(b: ContentMap, h: ContentMap, loc: string, dir: Direction, add: Adder): void {
    for (const media of Object.keys(b)) {
      if (!(media in h)) add('API021', 'breaking', `${loc} ${media}`, `Media type ${media} was removed.`);
    }
    for (const media of Object.keys(b)) {
      if (media in h) this.diffSchema(b[media], h[media], `${loc} ${media}`, dir, add);
    }
  }

  private diffSchema(b: SchemaNode | undefined, h: SchemaNode | undefined, loc: string, dir: Direction, add: Adder): void {
    if (!b || !h) return;

    if (b.type !== undefined && h.type !== undefined && b.type !== h.type) {
      const widening = b.type === 'integer' && h.type === 'number';
      const narrowing = b.type === 'number' && h.type === 'integer';
      const safe = (dir === 'request' && widening) || (dir === 'response' && narrowing);
      add('API011', safe ? 'info' : 'breaking', loc, `Type changed from ${b.type} to ${h.type} in the ${dir}.`);
      return;
    }

    if (b.fieldNumber !== undefined && h.fieldNumber !== undefined && b.fieldNumber !== h.fieldNumber) {
      add('API030', 'breaking', loc, `Field number changed from ${b.fieldNumber} to ${h.fieldNumber}.`);
    }

    const bNull = b.nullable === true;
    const hNull = h.nullable === true;
    if (dir === 'request' && bNull && !hNull) add('API016', 'breaking', loc, 'The request no longer accepts null.');
    if (dir === 'response' && !bNull && hNull) add('API016', 'breaking', loc, 'The response can now return null.');

    this.diffEnum(b, h, loc, dir, add);
    this.diffConstraints(b, h, loc, dir, add);
    this.diffProperties(b, h, loc, dir, add);

    if (b.items && h.items) this.diffSchema(b.items, h.items, `${loc}[]`, dir, add);
  }

  private diffEnum(b: SchemaNode, h: SchemaNode, loc: string, dir: Direction, add: Adder): void {
    if (b.enum && h.enum) {
      const hs = new Set(h.enum.map(String));
      const bs = new Set(b.enum.map(String));
      const removed = b.enum.filter((v) => !hs.has(String(v)));
      const added = h.enum.filter((v) => !bs.has(String(v)));
      if (dir === 'request' && removed.length) {
        add('API014', 'breaking', loc, `Accepted enum values removed: ${removed.join(', ')}.`);
      }
      if (dir === 'response' && added.length) {
        add('API014', 'warning', loc, `New enum values may be returned: ${added.join(', ')}.`);
      }
    } else if (!b.enum && h.enum && dir === 'request') {
      add('API014', 'breaking', loc, 'The request value is now restricted to an enum.');
    } else if (b.enum && !h.enum && dir === 'response') {
      add('API014', 'warning', loc, 'The response value is no longer restricted to an enum.');
    }
  }

  private diffConstraints(b: SchemaNode, h: SchemaNode, loc: string, dir: Direction, add: Adder): void {
    const bc = b.constraints ?? {};
    const hc = h.constraints ?? {};
    for (const k of UPPER_BOUNDS) {
      const bv = bc[k];
      const hv = hc[k];
      if (dir === 'request' && hv !== undefined && (bv === undefined || hv < bv)) {
        add('API015', 'breaking', loc, `${k} narrowed from ${bv ?? 'none'} to ${hv}.`);
      }
      if (dir === 'response' && bv !== undefined && (hv === undefined || hv > bv)) {
        add('API015', 'warning', loc, `${k} widened from ${bv} to ${hv ?? 'none'}.`);
      }
    }
    for (const k of LOWER_BOUNDS) {
      const bv = bc[k];
      const hv = hc[k];
      if (dir === 'request' && hv !== undefined && (bv === undefined || hv > bv)) {
        add('API015', 'breaking', loc, `${k} narrowed from ${bv ?? 'none'} to ${hv}.`);
      }
      if (dir === 'response' && bv !== undefined && (hv === undefined || hv < bv)) {
        add('API015', 'warning', loc, `${k} widened from ${bv} to ${hv ?? 'none'}.`);
      }
    }
    if (dir === 'request' && hc.pattern !== undefined && hc.pattern !== bc.pattern) {
      add('API015', 'breaking', loc, `pattern changed to ${hc.pattern}.`);
    }
  }

  private diffProperties(b: SchemaNode, h: SchemaNode, loc: string, dir: Direction, add: Adder): void {
    const bp = b.properties ?? {};
    const hp = h.properties ?? {};
    const bReq = new Set(b.required ?? []);
    const hReq = new Set(h.required ?? []);

    for (const name of Object.keys(bp)) {
      if (name in hp) continue;
      add('API010', dir === 'response' ? 'breaking' : 'warning', `${loc}.${name}`, `Property ${name} was removed from the ${dir}.`);
    }
    for (const name of Object.keys(hp)) {
      if (name in bp) continue;
      if (dir === 'request' && hReq.has(name)) {
        add('API013', 'breaking', `${loc}.${name}`, `Required request property ${name} was added.`);
      } else {
        add('API017', 'info', `${loc}.${name}`, `Property ${name} was added to the ${dir}.`);
      }
    }
    for (const name of Object.keys(bp)) {
      if (!(name in hp)) continue;
      const ploc = `${loc}.${name}`;
      if (dir === 'request' && !bReq.has(name) && hReq.has(name)) {
        add('API012', 'breaking', ploc, `Request property ${name} became required.`);
      }
      if (dir === 'response' && bReq.has(name) && !hReq.has(name)) {
        add('API012', 'breaking', ploc, `Response property ${name} is no longer guaranteed.`);
      }
      this.diffSchema(bp[name], hp[name], ploc, dir, add);
    }
  }
}

type Adder = (ruleId: ApiRuleId, severity: Severity, location: string, message: string) => void;
