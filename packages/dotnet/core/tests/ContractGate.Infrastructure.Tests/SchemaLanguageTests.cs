using ContractGate.Domain.Api;
using ContractGate.Infrastructure.Parsers;

namespace ContractGate.Infrastructure.Tests;

public class GraphQlParserTests
{
    private const string Sdl = """
        "version: 1.0.0"
        schema { query: Query mutation: Mutation }
        type Query { order(id: ID!): Order  orders(first: Int, after: String! = ""): [Order!]! }
        type Mutation { placeOrder(input: PlaceOrder!): Order! }
        type Order { id: ID! total: Float! status: Status! parent: Order note: String placedAt: DateTime }
        scalar DateTime
        enum Status { PLACED PAID }
        input PlaceOrder { customerId: String! coupon: String }
        extend type Query { health: Boolean! }
        """;

    private static List<string> Ids(IEnumerable<Change> changes) =>
        changes.Select(c => $"{c.RuleId}/{c.Severity.ToString().ToLowerInvariant()}").Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void MapsRootFieldsArgumentsAndExtensions()
    {
        var c = new GraphQlParser().Parse(Sdl);
        Assert.Equal(["mutation placeOrder", "query health", "query order", "query orders"], c.Operations.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("1.0.0", c.Version);
        var orders = c.Operations["query orders"];
        Assert.False(orders.Parameters.Single(p => p.Name == "after").Required); // non-null with a default
        var order = c.Operations["query order"].Responses["data"]["graphql"]!;
        Assert.True(order.Nullable);
        Assert.Equal("DateTime", order.Properties!["placedAt"].Ref);
        Assert.Equal("object", order.Properties["parent"].Type); // recursion is cut
        Assert.Null(order.Properties["parent"].Properties);
    }

    [Fact]
    public void ClassifiesBreakingChanges()
    {
        var head = Sdl.Replace("note: String ", "").Replace("total: Float!", "total: Float").Replace("orders(first: Int,", "orders(first: Int!,");
        var expected = new List<string> { "API005/breaking" };
        expected.AddRange(Enumerable.Repeat("API010/breaking", 3));
        expected.AddRange(Enumerable.Repeat("API012/breaking", 3));
        expected.AddRange(Enumerable.Repeat("API016/breaking", 4));
        Assert.Equal(expected.Order(StringComparer.Ordinal), Ids(new ContractDiffer().Diff(new GraphQlParser().Parse(Sdl), new GraphQlParser().Parse(head))));
    }
}

public class ProtoParserTests
{
    private const string Proto = """
        syntax = "proto3";
        package orders.v1;
        import "google/protobuf/timestamp.proto";
        option csharp_namespace = "Orders.V1";
        service OrderService { rpc GetOrder (GetOrderRequest) returns (Order) { option deprecated = true; } }
        message GetOrderRequest { string id = 1 [json_name = "orderId"]; }
        /* block comment */
        message Order { string id = 1; double total = 2; repeated Line lines = 3; Status status = 4; reserved 9; }
        message Line { string sku = 1; int32 qty = 2; }   // trailing comment
        enum Status { PLACED = 0; PAID = 1; }
        """;

    [Fact]
    public void ParsesAndDetectsWireBreaks()
    {
        var p = new ProtoParser();
        var c = p.Parse(Proto);
        Assert.Equal("orders.v1", c.Version);
        var total = c.Operations["rpc orders.v1.OrderService/GetOrder"].Responses["ok"]["protobuf"]!.Properties!["total"];
        Assert.Equal(("number", 2), (total.Type, total.FieldNumber!.Value));

        var head = Proto.Replace("double total = 2;", "double total = 5;").Replace("int32 qty = 2;", "string qty = 2;").Replace(" Status status = 4;", "");
        Assert.Equal(["API010", "API011", "API030"], new ContractDiffer().Diff(c, p.Parse(head)).Select(x => x.RuleId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void RegistrySniffsEveryFormat()
    {
        var r = new ParserRegistry();
        Assert.Equal("proto", r.Parse(Proto, "orders.proto").Format);
        Assert.Equal("graphql", r.Parse("type Query { a: Int }", "schema.graphql").Format);
        Assert.Equal("openapi", r.Parse("""{"openapi":"3.0.0","info":{"title":"x","version":"1"},"paths":{}}""", "a.json").Format);
    }
}
