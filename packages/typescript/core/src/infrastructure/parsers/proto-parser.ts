import * as protobuf from 'protobufjs';
import { ContractParser } from '../../application/ports';
import { ApiContract, Operation, SchemaNode } from '../../domain/api';

const SCALARS: Record<string, string> = {
  double: 'number', float: 'number',
  int32: 'integer', int64: 'integer', uint32: 'integer', uint64: 'integer', sint32: 'integer', sint64: 'integer',
  fixed32: 'integer', fixed64: 'integer', sfixed32: 'integer', sfixed64: 'integer',
  bool: 'boolean', string: 'string', bytes: 'string',
};

/**
 * Adapter: protobuf (.proto) to the normalized contract.
 * Each rpc becomes an operation; messages become objects whose properties carry field numbers.
 * In proto3 every field is optional on the wire, so presence is not compared, but removal,
 * type changes and renumbering are.
 */
export class ProtoParser implements ContractParser {
  readonly format = 'proto';

  canParse(fileName: string, text: string): boolean {
    return /\.proto$/i.test(fileName) || /^\s*syntax\s*=\s*"proto[23]"/m.test(text);
  }

  parse(text: string): ApiContract {
    const parsed = protobuf.parse(text, { keepCase: true });
    const root = parsed.root.resolveAll();
    const operations: Record<string, Operation> = {};
    for (const service of this.all(root, protobuf.Service)) {
      for (const method of Object.values(service.methods)) {
        const id = `rpc ${service.fullName.replace(/^\./, '')}/${method.name}`;
        operations[id] = {
          id,
          parameters: [],
          requestBody: { required: true, content: { protobuf: this.message(method.resolvedRequestType!, []) } },
          responses: { ok: { content: { protobuf: this.message(method.resolvedResponseType!, []) } } },
        };
      }
    }
    return { format: 'proto', title: parsed.package ?? '', version: parsed.package ?? '', operations };
  }

  private all<T extends protobuf.ReflectionObject>(ns: protobuf.NamespaceBase, ctor: new (...a: any[]) => T): T[] {
    const out: T[] = [];
    for (const nested of ns.nestedArray) {
      if (nested instanceof ctor) out.push(nested as T);
      if (nested instanceof protobuf.Namespace) out.push(...this.all(nested, ctor));
    }
    return out;
  }

  private message(type: protobuf.Type, stack: string[]): SchemaNode {
    if (stack.includes(type.fullName)) return { type: 'object', ref: type.fullName };
    const properties: Record<string, SchemaNode> = {};
    for (const field of type.fieldsArray) {
      let node: SchemaNode;
      if (field.resolvedType instanceof protobuf.Type) node = this.message(field.resolvedType, [...stack, type.fullName]);
      else if (field.resolvedType instanceof protobuf.Enum) node = { type: 'string', enum: Object.keys(field.resolvedType.values), ref: field.resolvedType.fullName };
      else node = { type: SCALARS[field.type] ?? 'string' };
      node = { ...node, fieldNumber: field.id };
      if (field.repeated) node = { type: 'array', items: { ...node, fieldNumber: undefined }, fieldNumber: field.id };
      if (field.map) node = { type: 'object', fieldNumber: field.id };
      properties[field.name] = node;
    }
    return { type: 'object', properties, required: [], ref: type.fullName.replace(/^\./, '') };
  }
}
