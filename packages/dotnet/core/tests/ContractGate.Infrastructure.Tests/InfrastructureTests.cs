using System.Diagnostics;
using ContractGate.Cli;
using ContractGate.Infrastructure.Configuration;
using ContractGate.Infrastructure.Events;
using ContractGate.Infrastructure.Files;
using ContractGate.Infrastructure.Parsers;

namespace ContractGate.Infrastructure.Tests;

public class ParserTests
{
    [Fact]
    public void RejectsSwagger2() => Assert.Throws<NotSupportedException>(() => new OpenApiParser().Parse("""{"swagger":"2.0"}"""));

    [Fact]
    public void ParsesYamlScalarsWithTypes()
    {
        var c = new OpenApiParser().Parse("""
            openapi: 3.0.3
            info: { title: x, version: '2' }
            paths:
              /a:
                get:
                  parameters:
                    - { name: n, in: query, required: true, schema: { type: integer, maximum: 10 } }
                  responses: { '200': { description: ok } }
            """);
        var p = Assert.Single(c.Operations["GET /a"].Parameters);
        Assert.True(p.Required);
        Assert.Equal(10d, p.Schema!.Constraints["maximum"]);
        Assert.Equal("2", c.Version);
    }

    [Fact]
    public void PolicyFileUsesTheSharedShape()
    {
        var p = PolicyFile.Parse("""{ "api": { "failOn": "warning", "allowBreakingLabels": ["major"], "allowOnMajorVersionBump": false } }""");
        Assert.Equal(Domain.Api.Severity.Warning, p.Api.FailOn);
        Assert.Equal(["major"], p.Api.AllowBreakingLabels);
        Assert.False(p.Api.AllowOnMajorVersionBump);
    }
}

[EventContract("OrderPlaced", 2)] public sealed record OrderPlacedV2(string OrderId);
public interface IHandle<T> { void Handle(T message); }

[ConsumesEvent("OrderShipped", 1)]
public sealed class ShippedHandler;

public sealed class OrderHandlers : IHandle<OrderPlacedV2>
{
    [ConsumesEvent("OrderPlaced", 1)] public void OnV1(object e) { }
    public void Handle(OrderPlacedV2 message) { }
}

public class ConsumerDeclarationTests
{
    [Fact]
    public void BuildsManifestFromAttributesAndHandlerInterfaces()
    {
        var m = ConsumerManifestBuilder.FromTypes("billing", [typeof(OrderHandlers), typeof(ShippedHandler), typeof(OrderPlacedV2)]);
        Assert.Equal([1, 2], m.Consumes["OrderPlaced"]);
        Assert.Equal([1], m.Consumes["OrderShipped"]);
        Assert.Equal(m.Consumes, ConsumerManifests.Parse(ConsumerManifests.ToJson(m)).Consumes);
    }

    [Fact]
    public async Task YieldsRegistryExamples()
    {
        var reg = await new FileEventRegistrySource(new LocalFileTree(Path.Combine(ConformanceTests.Root, "events", "valid-new-version")), "head").LoadAsync();
        Assert.Equal(["OrderPlaced/1", "OrderPlaced/2"], FileEventRegistrySource.Examples(reg).Select(e => $"{e.Event}/{e.Version}"));
    }
}

[Collection("cwd")]
public class CliTests
{
    private static void Git(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private static void CopyDir(string from, string to)
    {
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, true);
        }
    }

    [Fact]
    public async Task GatesAgainstAGitBase()
    {
        var conf = ConformanceTests.Root;
        var repo = Directory.CreateTempSubdirectory("cg-git-").FullName;
        Git(repo, "init", "-q", "-b", "main");
        Git(repo, "config", "user.email", "ci@example.com");
        Git(repo, "config", "user.name", "ci");
        File.Copy(Path.Combine(conf, "api", "operation-removed", "base.json"), Path.Combine(repo, "openapi.json"));
        CopyDir(Path.Combine(conf, "events", "published-version-modified", "base"), Path.Combine(repo, "events"));
        Git(repo, "add", ".");
        Git(repo, "commit", "-q", "-m", "base");
        File.Copy(Path.Combine(conf, "api", "operation-removed", "head.json"), Path.Combine(repo, "openapi.json"), true);
        CopyDir(Path.Combine(conf, "events", "published-version-modified", "head"), Path.Combine(repo, "events"));

        var previous = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(repo);
        try
        {
            var o = new StringWriter();
            Assert.Equal(1, await GateCommand.RunAsync(["api", "--base", "git:main:openapi.json", "--head", "openapi.json"], o, o));
            Assert.Equal(0, await GateCommand.RunAsync(["api", "--base", "git:main:openapi.json", "--head", "openapi.json", "--labels", "x, semver:major", "--report", "json"], o, o));
            Assert.Equal(1, await GateCommand.RunAsync(["events", "--base", "git:main:events", "--head", "events", "--report", "markdown"], o, o));
            Assert.Contains("EVT001", o.ToString());
            Assert.Equal(0, await GateCommand.RunAsync(["events", "--base", "git:main:events", "--head", "git:main:events"], o, o));
            Assert.Equal(2, await GateCommand.RunAsync(["api", "--head", "openapi.json"], o, o));
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
        }
    }
}
