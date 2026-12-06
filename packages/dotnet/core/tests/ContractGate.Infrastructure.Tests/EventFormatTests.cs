using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ContractGate.Application;
using ContractGate.Domain.Events;
using ContractGate.Domain.Policy;
using ContractGate.Infrastructure.Events;

namespace ContractGate.Infrastructure.Tests;

/// <summary>A fake Confluent Schema Registry: subject -> version -> registered entry (JSON).</summary>
internal sealed class FakeSchemaRegistry(Dictionary<string, Dictionary<int, JsonObject>> subjects) : HttpMessageHandler
{
    public List<string> Calls { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls.Add($"{request.RequestUri} {request.Headers.Authorization}");
        var parts = request.RequestUri!.AbsolutePath.Trim('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
        JsonNode? body = null;
        if (parts is ["subjects"]) body = new JsonArray(subjects.Keys.Select(k => (JsonNode?)k).ToArray());
        else if (parts is ["subjects", var s, "versions"] && subjects.TryGetValue(s, out var vs)) body = new JsonArray(vs.Keys.Select(v => (JsonNode?)v).ToArray());
        else if (parts is ["subjects", var s2, "versions", var v2] && subjects.TryGetValue(s2, out var vs2) && vs2.TryGetValue(int.Parse(v2), out var entry)) body = entry.DeepClone();
        return Task.FromResult(body is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") });
    }
}

public class ConfluentSchemaRegistrySourceTests
{
    private const string AvroV1 = """{"type":"record","name":"OrderPlaced","fields":[{"name":"orderId","type":"string"}]}""";
    private const string AvroV2 = """{"type":"record","name":"OrderPlaced","fields":[{"name":"orderId","type":"string"},{"name":"currency","type":"string","default":"EUR"}]}""";

    private static JsonObject Entry(string schema, string? type = null, string? status = null)
    {
        var o = new JsonObject { ["schema"] = schema };
        if (type is not null) o["schemaType"] = type;
        if (status is not null) o["metadata"] = new JsonObject { ["properties"] = new JsonObject { ["contract-gate.status"] = status } };
        return o;
    }

    [Fact]
    public async Task ReadsSubjectsAsEvents()
    {
        var fake = new FakeSchemaRegistry(new()
        {
            ["OrderPlaced-value"] = new() { [1] = Entry(AvroV1, status: "deprecated"), [2] = Entry(AvroV2) },
            ["OrderPlaced-key"] = new() { [1] = Entry("\"string\"") },
            ["Shipment-value"] = new() { [1] = Entry("syntax = \"proto3\"; message Shipment { string id = 1; }", "PROTOBUF") },
        });
        var source = new ConfluentSchemaRegistrySource(new ConfluentSchemaRegistryOptions { Url = "https://registry.example.com/", Username = "key", Password = "secret" }, new HttpClient(fake));
        var registry = await source.LoadAsync();

        Assert.Equal(["OrderPlaced", "Shipment"], registry.Events.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([VersionStatus.Deprecated, VersionStatus.Active], registry.Events["OrderPlaced"].Versions.Select(v => v.Status));
        Assert.Equal($"https://registry.example.com/subjects Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes("key:secret"))}", fake.Calls[0]);
    }

    [Fact]
    public async Task RegistryAsBaseCatchesAChangedRegisteredSchema()
    {
        var dir = Directory.CreateTempSubdirectory("cg-avro-").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "OrderPlaced"));
        File.WriteAllText(Path.Combine(dir, "OrderPlaced", "v1.avsc"), AvroV2); // differs from what is registered
        var fake = new FakeSchemaRegistry(new() { ["OrderPlaced-value"] = new() { [1] = Entry(AvroV1) } });
        var registry = new ConfluentSchemaRegistrySource(new ConfluentSchemaRegistryOptions { Url = "https://r" }, new HttpClient(fake));

        var report = await new CheckEvents().ExecuteAsync(new FileEventRegistrySource(new Files.LocalFileTree(dir), "."), registry);
        Assert.Equal(Outcome.Fail, report.Outcome);
        Assert.Equal("EVT001", Assert.Single(report.Violations).RuleId);
    }

    [Fact]
    public async Task ReportsHttpFailures()
    {
        var fake = new FakeSchemaRegistry(new());
        await Assert.ThrowsAsync<HttpRequestException>(() => new ConfluentSchemaRegistrySource(new ConfluentSchemaRegistryOptions { Url = "https://r/nope" }, new HttpClient(fake)).LoadAsync());
    }
}

public class AsyncApiIdentityTests
{
    [Fact]
    public void ReadsVersionsFromExtensionsSuffixesAndInlineMessages()
    {
        var doc = new AsyncApiDocument(JsonNode.Parse("""
            { "asyncapi": "2.6.0", "info": { "title": "svc" }, "channels": {
              "a": { "publish": { "message": { "name": "OrderPlaced.v3", "payload": {} } } },
              "b": { "publish": { "message": { "x-event-name": "Refunded", "x-event-version": 4, "payload": {} } } },
              "c": { "publish": { "message": { "payload": {} } } } } }
            """));
        Assert.Equal(
            [("OrderPlaced", 3, VersionStatus.Active), ("Refunded", 4, VersionStatus.Active), ("c", 1, VersionStatus.Active)],
            doc.ReceivedMessages().Select(m => AsyncApiDocument.Identity(m.Message, m.Name)));
    }

    [Fact]
    public void ManifestNeedsAServiceName() =>
        Assert.Throws<FormatException>(() => AsyncApiDocument.ToConsumerManifest("""{"asyncapi":"3.0.0","info":{}}"""));
}
