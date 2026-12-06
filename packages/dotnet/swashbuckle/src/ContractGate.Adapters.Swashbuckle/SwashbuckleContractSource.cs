using System.Text.Json.Nodes;
using ContractGate.Application;
using ContractGate.Domain.Api;
using ContractGate.Infrastructure.Parsers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.Swagger;

namespace ContractGate.Adapters.Swashbuckle;

/// <summary>
/// Infrastructure adapter (schema source) for ASP.NET Core applications that use Swashbuckle.
/// It asks the service provider for the Swagger document, so no HTTP request and no file export
/// are needed. Pass the services of a started application (WebApplicationFactory in integration
/// tests, or a host started on a loopback port), because ASP.NET Core wires endpoints at startup.
/// Diff, policy and reports come from the shared core.
/// </summary>
public sealed class SwashbuckleContractSource(IServiceProvider services, string documentName = "v1", string? description = null) : IApiContractSource
{
    public string Description => description ?? $"Swashbuckle document \"{documentName}\"";

    /// <summary>The document serialized as OpenAPI 3 JSON, for example to commit or upload.</summary>
    public string GetOpenApiJson()
    {
        var provider = services.GetRequiredService<ISwaggerProvider>();
        var document = provider.GetSwagger(documentName);
        using var writer = new StringWriter();
        document.SerializeAsV3(new OpenApiJsonWriter(writer));
        return writer.ToString();
    }

    public Task<ApiContract> LoadAsync(CancellationToken cancellationToken = default)
    {
        var json = JsonNode.Parse(GetOpenApiJson()) as JsonObject ?? throw new InvalidOperationException("Swashbuckle produced no document.");
        return Task.FromResult(new OpenApiParser().FromDocument(json));
    }

    /// <summary>Writes the document to disk, typically from a test or a build step so CI can diff it.</summary>
    public async Task WriteAsync(string path, CancellationToken cancellationToken = default) =>
        await File.WriteAllTextAsync(path, GetOpenApiJson() + Environment.NewLine, cancellationToken).ConfigureAwait(false);
}
