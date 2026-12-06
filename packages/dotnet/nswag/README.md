# ContractGate.Adapters.NSwag

Contract Gate adapter (top layer) for ASP.NET Core apps documented with [NSwag](https://github.com/RicoSuter/NSwag) (`services.AddOpenApiDocument()`). It asks NSwag's in-process document generator for the document, so no HTTP call or file export is needed.

```csharp
await app.StartAsync(); // or WebApplicationFactory in an integration test
var source = new NSwagContractSource(app.Services, documentName: "v1");
var contract = await source.LoadAsync();
await source.WriteAsync("openapi.json"); // snapshot for the CLI / GitHub Action
```
