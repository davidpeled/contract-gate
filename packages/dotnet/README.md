# Contract Gate for .NET

| Package | Layer |
| --- | --- |
| `ContractGate.Domain` | Contract model, `ContractDiffer`, `ApiGate` policy, event registry rules. No I/O. |
| `ContractGate.Application` | `CheckApiCompatibility`, `CheckEvents`, ports `IApiContractSource`, `IContractParser`, ... |
| `ContractGate.Infrastructure` | OpenAPI 3.0/3.1 JSON+YAML, GraphQL SDL (Hot Chocolate parser) and protobuf parsers, file and git sources, registry and manifest files, `[ConsumesEvent]`, `[EventContract]`, reports, `contract-gate.json` |
| `ContractGate.Tool` | `contract-gate` dotnet tool (same CLI as TypeScript and Python) |
| `ContractGate.Adapters.Swashbuckle` | In-process Swagger document from an ASP.NET Core app |
| `ContractGate.Adapters.NSwag` | In-process NSwag document (`AddOpenApiDocument`) |
| `ContractGate.Adapters.AspNetCore` | Minimal APIs / controllers straight from ApiExplorer, no OpenAPI generator |

```bash
dotnet tool install -g ContractGate.Tool
contract-gate api --base git:origin/main:openapi.json --head openapi.json --labels semver:major
```

```csharp
public class ContractTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task ApiHasNoUnapprovedBreakingChanges()
    {
        _ = factory.CreateClient(); // starts the host so endpoints are registered
        var report = await new CheckApiCompatibility().ExecuteAsync(
            FileContractSource.FromLocation("git:origin/main:openapi.json"),
            new SwashbuckleContractSource(factory.Services));
        Assert.True(report.Outcome == Outcome.Pass, ReportRenderer.Render(report, "text"));
    }
}
```

Other generators (NSwag, `Microsoft.AspNetCore.OpenApi` build-time documents, `dotnet swagger tofile`)
work through `FileContractSource` or `CommandContractSource` today; dedicated adapters can be added
as new projects next to `swashbuckle/`.
