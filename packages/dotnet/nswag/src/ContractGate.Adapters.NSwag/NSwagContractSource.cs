using System.Text.Json.Nodes;
using ContractGate.Application;
using ContractGate.Domain.Api;
using ContractGate.Infrastructure.Parsers;
using Microsoft.Extensions.DependencyInjection;
using NSwag.Generation;

namespace ContractGate.Adapters.NSwag;

/// <summary>
/// Infrastructure adapter (schema source) for ASP.NET Core applications that document themselves with
/// NSwag (<c>services.AddOpenApiDocument()</c>). It asks NSwag's document generator in the service
/// provider for the document, so no HTTP request and no file export are needed. Pass the services of a
/// started application, because ASP.NET Core wires endpoints at startup.
/// Diff, policy and reports come from the shared core.
/// </summary>
public sealed class NSwagContractSource(IServiceProvider services, string documentName = "v1", string? description = null) : IApiContractSource
{
    public string Description => description ?? $"NSwag document \"{documentName}\"";

    /// <summary>The document as JSON (OpenAPI 3 unless the registration asks for Swagger 2), for example to commit or upload.</summary>
    public async Task<string> GetOpenApiJsonAsync()
    {
        var generator = services.GetRequiredService<IOpenApiDocumentGenerator>();
        var document = await generator.GenerateAsync(documentName).ConfigureAwait(false);
        return document.ToJson();
    }

    public async Task<ApiContract> LoadAsync(CancellationToken cancellationToken = default)
    {
        var json = JsonNode.Parse(await GetOpenApiJsonAsync().ConfigureAwait(false)) as JsonObject
            ?? throw new InvalidOperationException("NSwag produced no document.");
        return new OpenApiParser().FromDocument(json);
    }

    /// <summary>Writes the document to disk, typically from a test or a build step so CI can diff it.</summary>
    public async Task WriteAsync(string path, CancellationToken cancellationToken = default) =>
        await File.WriteAllTextAsync(path, await GetOpenApiJsonAsync().ConfigureAwait(false) + Environment.NewLine, cancellationToken).ConfigureAwait(false);
}
