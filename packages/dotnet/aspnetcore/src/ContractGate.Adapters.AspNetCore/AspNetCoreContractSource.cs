using System.Text.RegularExpressions;
using ContractGate.Application;
using ContractGate.Domain.Api;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace ContractGate.Adapters.AspNetCore;

/// <summary>
/// Infrastructure adapter (schema source) for ASP.NET Core minimal APIs and controllers. It reads the
/// endpoints from ApiExplorer (register it with <c>AddEndpointsApiExplorer()</c>) and describes the CLR
/// types through the app's own System.Text.Json options, so property names, [JsonIgnore], [JsonRequired]
/// and <c>required</c> members match what goes over the wire. No Swashbuckle or NSwag is needed.
/// Pass the services of a started application, because endpoints are wired at startup.
/// </summary>
public sealed partial class AspNetCoreContractSource(
    IServiceProvider services,
    string version,
    string title = "ASP.NET Core API",
    Func<ApiDescription, bool>? include = null,
    string? description = null) : IApiContractSource
{
    public string Description => description ?? "ASP.NET Core ApiExplorer";

    public Task<ApiContract> LoadAsync(CancellationToken cancellationToken = default)
    {
        var explorer = services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        var json = services.GetService<IOptions<HttpJsonOptions>>()?.Value.SerializerOptions;
        var schemas = new ClrSchemaBuilder(json);
        var operations = new SortedDictionary<string, Operation>(StringComparer.Ordinal);

        foreach (var api in explorer.ApiDescriptionGroups.Items.SelectMany(g => g.Items))
        {
            if (api.HttpMethod is null || (include is not null && !include(api))) continue;
            var path = "/" + NormalizeRoute(api.RelativePath ?? string.Empty);
            var id = $"{api.HttpMethod.ToUpperInvariant()} {path}";

            var parameters = new List<Parameter>();
            RequestBody? body = null;
            foreach (var p in api.ParameterDescriptions)
            {
                var source = p.Source;
                if (source == BindingSource.Body || source == BindingSource.Form || source == BindingSource.FormFile)
                {
                    var formats = api.SupportedRequestFormats.Select(f => f.MediaType).DefaultIfEmpty(source == BindingSource.Body ? "application/json" : "multipart/form-data");
                    var node = schemas.Build(p.Type);
                    body = new RequestBody(p.IsRequired, formats.Distinct().ToDictionary(f => f, _ => (SchemaNode?)node));
                    continue;
                }
                var location = source == BindingSource.Path ? "path" : source == BindingSource.Query ? "query" : source == BindingSource.Header ? "header" : null;
                if (location is null) continue; // services, special values, cancellation tokens
                parameters.Add(new Parameter(p.Name, location, location == "path" || p.IsRequired, p.Type is null ? null : schemas.Build(p.Type)));
            }

            var responses = new SortedDictionary<string, IReadOnlyDictionary<string, SchemaNode?>>(StringComparer.Ordinal);
            foreach (var r in api.SupportedResponseTypes)
            {
                var code = r.IsDefaultResponse ? "default" : r.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var hasBody = r.Type is not null && r.Type != typeof(void) && !typeof(Microsoft.AspNetCore.Http.IResult).IsAssignableFrom(r.Type);
                responses[code] = hasBody
                    ? r.ApiResponseFormats.Select(f => f.MediaType).DefaultIfEmpty("application/json").Distinct().ToDictionary(f => f, _ => (SchemaNode?)schemas.Build(r.Type!))
                    : new Dictionary<string, SchemaNode?>();
            }

            operations[id] = new Operation(id, parameters, body, responses);
        }

        return Task.FromResult(new ApiContract("openapi", title, version, operations));
    }

    /// <summary>"orders/{id:int}/{*rest}" to "orders/{id}/{rest}".</summary>
    public static string NormalizeRoute(string route) => RouteParameter().Replace(route, m => "{" + m.Groups[1].Value + "}");

    [GeneratedRegex(@"\{\**([^}:=?]+)[^}]*\}")]
    private static partial Regex RouteParameter();
}
