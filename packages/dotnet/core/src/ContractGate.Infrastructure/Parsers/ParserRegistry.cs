using ContractGate.Application;
using ContractGate.Domain.Api;

namespace ContractGate.Infrastructure.Parsers;

/// <summary>Picks a parser by explicit format or by sniffing. New schema languages register here.</summary>
public sealed class ParserRegistry
{
    private readonly List<IContractParser> _parsers;

    public ParserRegistry(IEnumerable<IContractParser>? parsers = null) => _parsers = (parsers ?? [new ProtoParser(), new GraphQlParser(), new OpenApiParser()]).ToList();

    public ParserRegistry Register(IContractParser parser)
    {
        _parsers.Insert(0, parser);
        return this;
    }

    public IReadOnlyList<string> Formats => _parsers.Select(p => p.Format).ToList();

    public ApiContract Parse(string text, string fileName, string format = "auto")
    {
        var parser = format == "auto" ? _parsers.FirstOrDefault(p => p.CanParse(fileName, text)) : _parsers.FirstOrDefault(p => p.Format == format);
        return parser is null
            ? throw new NotSupportedException($"No parser for {fileName} (format \"{format}\"). Known formats: {string.Join(", ", Formats)}.")
            : parser.Parse(text, fileName);
    }
}
