using System.ComponentModel.DataAnnotations;
using ContractGate.Application;
using ContractGate.Domain.Api;
using ContractGate.Domain.Policy;
using ContractGate.Infrastructure.Sources;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ContractGate.Adapters.NSwag.Tests;

public sealed record Order(string Id, decimal Total, string? Note);
public sealed record CreateOrder([property: MaxLength(64)] string CustomerId);
public sealed record CreateOrderV2([property: MaxLength(32)] string CustomerId);

public class NSwagContractSourceTests
{
    private static async Task<WebApplication> BuildApp(string version, bool v2)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddOpenApiDocument(o => { o.DocumentName = "v1"; o.Title = "Orders"; o.Version = version; });
        var app = builder.Build();
        app.MapGet("/orders/{id}", (string id) => new Order(id, 1m, null)).Produces<Order>();
        if (v2) app.MapPost("/orders", (CreateOrderV2 body) => new Order("1", 1m, null)).Produces<Order>();
        else app.MapPost("/orders", (CreateOrder body) => new Order("1", 1m, null)).Produces<Order>();
        if (!v2) app.MapDelete("/orders/{id}", (string id) => Results.NoContent());
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task NormalizesTheNSwagDocument()
    {
        await using var app = await BuildApp("1.0.0", v2: false);
        var contract = await new NSwagContractSource(app.Services).LoadAsync();
        Assert.Equal("1.0.0", contract.Version);
        Assert.Equal(["DELETE /orders/{id}", "GET /orders/{id}", "POST /orders"], contract.Operations.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GatesBetweenTwoVersionsOfTheService()
    {
        await using var v1 = await BuildApp("1.0.0", v2: false);
        await using var v2 = await BuildApp("1.1.0", v2: true);
        var baseline = await new NSwagContractSource(v1.Services).LoadAsync();

        var report = await new CheckApiCompatibility().ExecuteAsync(new InMemoryContractSource(baseline, "main"), new NSwagContractSource(v2.Services));

        Assert.Contains(report.Changes, c => c.RuleId == "API001" && c.Severity == Severity.Breaking);
        Assert.Equal(Outcome.Fail, report.Outcome);
    }

    [Fact]
    public async Task WritesTheDocumentForCi()
    {
        await using var app = await BuildApp("1.0.0", v2: false);
        var path = Path.Combine(Path.GetTempPath(), $"openapi-{Guid.NewGuid():N}.json");
        await new NSwagContractSource(app.Services).WriteAsync(path);
        var reloaded = await FileContractSource.FromLocation(path).LoadAsync();
        Assert.Equal(3, reloaded.Operations.Count);
    }
}
