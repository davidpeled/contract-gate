using System.ComponentModel.DataAnnotations;
using ContractGate.Application;
using ContractGate.Domain.Policy;
using ContractGate.Infrastructure.Sources;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;

namespace ContractGate.Adapters.Swashbuckle.Tests;

public sealed record Order(string Id, decimal Total, string? Note);
public sealed record CreateOrder([property: MaxLength(64)] string CustomerId);
public sealed record CreateOrderV2([property: MaxLength(32)] string CustomerId);

public class SwashbuckleContractSourceTests
{
    /// <summary>
    /// Endpoints are wired when the app starts, so the adapter needs the services of a started app:
    /// a WebApplicationFactory in integration tests, or StartAsync on a loopback port as here.
    /// </summary>
    private static async Task<WebApplication> BuildApp(string version, bool withDelete, bool narrowed = false)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new OpenApiInfo { Title = "Orders", Version = version }));
        var app = builder.Build();
        app.MapGet("/orders/{id}", (string id) => new Order(id, 1m, null)).Produces<Order>();
        if (narrowed) app.MapPost("/orders", (CreateOrderV2 body) => new Order("1", 1m, null)).Produces<Order>();
        else app.MapPost("/orders", (CreateOrder body) => new Order("1", 1m, null)).Produces<Order>();
        if (withDelete) app.MapDelete("/orders/{id}", (string id) => Results.NoContent());
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task NormalizesTheSwaggerDocument()
    {
        await using var app = await BuildApp("1.0.0", withDelete: true);
        var contract = await new SwashbuckleContractSource(app.Services).LoadAsync();
        Assert.Equal("1.0.0", contract.Version);
        Assert.Equal(["DELETE /orders/{id}", "GET /orders/{id}", "POST /orders"], contract.Operations.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GatesBetweenTwoVersionsOfTheService()
    {
        await using var v1 = await BuildApp("1.0.0", withDelete: true);
        await using var v2 = await BuildApp("1.1.0", withDelete: false, narrowed: true);
        var baseline = await new SwashbuckleContractSource(v1.Services).LoadAsync();

        var report = await new CheckApiCompatibility().ExecuteAsync(new InMemoryContractSource(baseline, "main"), new SwashbuckleContractSource(v2.Services));

        Assert.Contains(report.Changes, c => c.RuleId == "API001");
        Assert.Equal(Outcome.Fail, report.Outcome);
    }

    [Fact]
    public async Task WritesTheDocumentForCi()
    {
        await using var app = await BuildApp("1.0.0", withDelete: true);
        var path = Path.Combine(Path.GetTempPath(), $"openapi-{Guid.NewGuid():N}.json");
        await new SwashbuckleContractSource(app.Services).WriteAsync(path);
        var reloaded = await FileContractSource.FromLocation(path).LoadAsync();
        Assert.Equal(3, reloaded.Operations.Count);
    }
}
