# ContractGate.Adapters.AspNetCore

Contract Gate adapter (top layer) for ASP.NET Core **minimal APIs** (and controllers) that builds the contract straight from ApiExplorer, without Swashbuckle or NSwag. CLR types are described through the app's own System.Text.Json options, so property names, `[JsonIgnore]`, `[JsonRequired]`, `required` members, nullable reference types and DataAnnotations (`[MaxLength]`, `[StringLength]`, `[Range]`, `[RegularExpression]`, `[Required]`) match what goes over the wire.

```csharp
builder.Services.AddEndpointsApiExplorer();
// ...
await app.StartAsync(); // or WebApplicationFactory in an integration test
var contract = await new AspNetCoreContractSource(app.Services, version: "1.4.0").LoadAsync();
```

Route constraints are dropped from operation ids (`/orders/{id:int}` becomes `GET /orders/{id}`), so adding a constraint does not look like a removed endpoint. Filter endpoints with `include: api => api.GroupName == "public"`.

If you already use Swashbuckle or NSwag, prefer `ContractGate.Adapters.Swashbuckle` or `ContractGate.Adapters.NSwag`, which gate the exact document you publish.
