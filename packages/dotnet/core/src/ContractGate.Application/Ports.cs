using ContractGate.Domain.Api;
using ContractGate.Domain.Events;

namespace ContractGate.Application;

/// <summary>
/// Port: anything that can produce a normalized API contract. Implemented per schema source:
/// an OpenAPI file, a git revision, an in-process Swashbuckle document, NSwag output, ...
/// </summary>
public interface IApiContractSource
{
    string Description { get; }
    Task<ApiContract> LoadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Port: turns schema text of one schema language into a normalized contract.</summary>
public interface IContractParser
{
    string Format { get; }
    bool CanParse(string fileName, string text);
    ApiContract Parse(string text, string fileName = "");
}

public interface IEventRegistrySource
{
    string Description { get; }
    Task<EventRegistry> LoadAsync(CancellationToken cancellationToken = default);
}

public interface IConsumerManifestSource
{
    Task<IReadOnlyList<ConsumerManifest>> LoadAsync(CancellationToken cancellationToken = default);
}
