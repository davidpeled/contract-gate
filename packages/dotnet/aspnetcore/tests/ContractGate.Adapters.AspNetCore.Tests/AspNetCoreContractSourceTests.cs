using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using ContractGate.Application;
using ContractGate.Domain.Api;
using ContractGate.Domain.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ContractGate.Adapters.AspNetCore.Tests;

public sealed record Line(string Sku, [property: Range(1, 100)] int Quantity);
public sealed record Order(string Id, decimal Total, string? Note, IReadOnlyList<Line> Lines, Order? Replaces);
public sealed class CreateOrder
{
    [MaxLength(64)] public required string CustomerId { get; init; }
    [JsonIgnore] public string? Internal { get; init; }
    public string? Channel { get; init; }
}
public sealed class CreateOrderV2
{
    [MaxLength(32)] public required string CustomerId { get; init; }
    [JsonRequired] public string? Channel { get; init; }
}

public class AspNetCoreContractSourceTests
{
    private static async Task<WebApplication> BuildApp(bool v2)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddEndpointsApiExplorer();
        var app = builder.Build();
        app.MapGet("/orders/{id:int}", (int id, string? expand) => new Order("1", 1m, null, [], null));
        if (v2) app.MapPost("/orders", (CreateOrderV2 body) => TypedResults.Ok(new Order("1", 1m, null, [], null)));
        else app.MapPost("/orders", (CreateOrder body) => TypedResults.Ok(new Order("1", 1m, null, [], null)));
        if (!v2) app.MapDelete("/orders/{id:int}", (int id) => Results.NoContent());
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task DescribesMinimalApisFromApiExplorer()
    {
        await using var app = await BuildApp(v2: false);
        var contract = await new AspNetCoreContractSource(app.Services, "1.0.0").LoadAsync();

        Assert.Equal(["DELETE /orders/{id}", "GET /orders/{id}", "POST /orders"], contract.Operations.Keys);
        var get = contract.Operations["GET /orders/{id}"];
        Assert.Contains(get.Parameters, p => p is { Name: "id", In: "path", Required: true } && p.Schema!.Type == "integer");
        Assert.Contains(get.Parameters, p => p is { Name: "expand", In: "query", Required: false });

        var order = get.Responses["200"]["application/json"]!;
        Assert.Equal(["id", "lines", "note", "replaces", "total"], order.Properties!.Keys);
        Assert.True(order.Properties["note"].Nullable);
        Assert.Equal(100d, order.Properties["lines"].Items!.Properties!["quantity"].Constraints["maximum"]);
        Assert.Equal("Order", order.Properties["replaces"].Ref); // recursion is cut

        var body = contract.Operations["POST /orders"].RequestBody!.Content["application/json"]!;
        Assert.Equal(["channel", "customerId"], body.Properties!.Keys);
        Assert.Equal(["customerId"], body.Required);
        Assert.Equal(64d, body.Properties["customerId"].Constraints["maxLength"]);
        Assert.Equal("Order", contract.Operations["POST /orders"].Responses["200"]["application/json"]!.Ref);
    }

    [Fact]
    public async Task GatesBetweenTwoVersionsOfTheService()
    {
        await using var v1 = await BuildApp(v2: false);
        await using var v2 = await BuildApp(v2: true);

        var report = await new CheckApiCompatibility().ExecuteAsync(
            new AspNetCoreContractSource(v1.Services, "1.0.0"), new AspNetCoreContractSource(v2.Services, "1.1.0"));

        Assert.Equal(["API001", "API012", "API015"], report.Changes.Where(c => c.Severity == Severity.Breaking).Select(c => c.RuleId).Order(StringComparer.Ordinal));
        Assert.Equal(Outcome.Fail, report.Outcome);
    }

    [Theory]
    [InlineData("orders/{id:int}", "orders/{id}")]
    [InlineData("files/{*path}", "files/{path}")]
    [InlineData("items/{id:guid?}/{page=1}", "items/{id}/{page}")]
    public void NormalizesRouteTemplates(string route, string expected) =>
        Assert.Equal(expected, AspNetCoreContractSource.NormalizeRoute(route));
}
