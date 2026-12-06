import { describe, expect, it } from 'vitest';
import { ContractDiffer, GraphQlParser, OpenApiParser, ParserRegistry, ProtoParser } from '../src';

const ids = (changes: { ruleId: string; severity: string }[]) => changes.map((c) => `${c.ruleId}/${c.severity}`).sort();

describe('GraphQlParser', () => {
  const parser = new GraphQlParser();
  const base = `
    """version: 1.0.0"""
    schema { query: Query mutation: Mutation }
    type Query { order(id: ID!): Order  orders(first: Int): [Order!]! }
    type Mutation { placeOrder(input: PlaceOrder!): Order! }
    type Order { id: ID! total: Float! status: Status! parent: Order note: String }
    enum Status { PLACED PAID }
    input PlaceOrder { customerId: String! coupon: String }`;

  it('maps root fields, arguments and nullability', () => {
    const c = parser.parse(base);
    expect(Object.keys(c.operations).sort()).toEqual(['mutation placeOrder', 'query order', 'query orders']);
    expect(c.version).toBe('1.0.0');
    const order = c.operations['query order'];
    expect(order.parameters[0]).toMatchObject({ name: 'id', required: true });
    expect(order.responses.data.content.graphql).toMatchObject({ nullable: true, ref: 'Order' });
  });

  it('classifies breaking GraphQL changes', () => {
    const head = base
      .replace('note: String', '')
      .replace('total: Float!', 'total: Float')
      .replace('orders(first: Int)', 'orders(first: Int!)')
      .replace('coupon: String', 'coupon: String channel: String!');
    expect(ids(new ContractDiffer().diff(parser.parse(base), parser.parse(head)))).toEqual(
      // Order is returned by three operations, so each Order change is reported three times;
      // the orders(first) argument turning non-null adds API005 and a fourth API016.
      ['API005/breaking', 'API013/breaking', ...Array(3).fill('API010/breaking'), ...Array(3).fill('API012/breaking'), ...Array(4).fill('API016/breaking')].sort(),
    );
  });
});

describe('ProtoParser', () => {
  const parser = new ProtoParser();
  const base = `syntax = "proto3";
    package orders.v1;
    service OrderService { rpc GetOrder (GetOrderRequest) returns (Order); }
    message GetOrderRequest { string id = 1; }
    message Order { string id = 1; double total = 2; repeated Line lines = 3; Status status = 4; }
    message Line { string sku = 1; int32 qty = 2; }
    enum Status { PLACED = 0; PAID = 1; }`;

  it('maps services and messages with field numbers', () => {
    const c = parser.parse(base);
    expect(c.version).toBe('orders.v1');
    const op = c.operations['rpc orders.v1.OrderService/GetOrder'];
    expect(op.responses.ok.content.protobuf?.properties?.total).toMatchObject({ type: 'number', fieldNumber: 2 });
  });

  it('detects renumbering, removal and type changes', () => {
    const head = base.replace('double total = 2;', 'double total = 5;').replace('int32 qty = 2;', 'string qty = 2;').replace(' Status status = 4;', '');
    expect(ids(new ContractDiffer().diff(parser.parse(base), parser.parse(head)))).toEqual(['API010/breaking', 'API011/breaking', 'API030/breaking']);
  });

  it('accepts a package major bump as a version bump', () => {
    expect(parser.parse(base.replace('orders.v1', 'orders.v2')).version).toBe('orders.v2');
  });
});

describe('ParserRegistry', () => {
  it('sniffs the format', () => {
    const r = new ParserRegistry();
    expect(r.parse('{"openapi":"3.0.0","info":{"title":"x","version":"1"},"paths":{}}', 'a.json').format).toBe('openapi');
    expect(r.parse('type Query { a: Int }', 'schema.graphql').format).toBe('graphql');
    expect(r.parse('syntax = "proto3"; message A { int32 a = 1; }', 'a.proto').format).toBe('proto');
  });

  it('rejects Swagger 2.0 with a clear message', () => {
    expect(() => new OpenApiParser().parse('{"swagger":"2.0"}')).toThrow(/Swagger 2.0/);
  });
});

describe('jsonSchemaToNode', () => {
  it('resolves $defs and "#" self references', async () => {
    const { jsonSchemaToNode } = await import('../src');
    const node = jsonSchemaToNode({
      title: 'Tree',
      type: 'object',
      required: ['label'],
      properties: { label: { $ref: '#/$defs/Label' }, children: { type: 'array', items: { $ref: '#' } } },
      $defs: { Label: { type: 'string', maxLength: 10 } },
    });
    expect(node.properties!.label).toMatchObject({ type: 'string', constraints: { maxLength: 10 }, ref: 'Label' });
    expect(node.properties!.children.items!.type).toBe('object');
  });
});
