using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ContractGate.Domain.Api;

namespace ContractGate.Adapters.AspNetCore;

/// <summary>Describes CLR types as normalized <see cref="SchemaNode"/>s, the way System.Text.Json serializes them.</summary>
public sealed class ClrSchemaBuilder
{
    private readonly JsonSerializerOptions _json;
    private readonly NullabilityInfoContext _nullability = new();

    public ClrSchemaBuilder(JsonSerializerOptions? json = null)
    {
        var options = new JsonSerializerOptions(json ?? new JsonSerializerOptions(JsonSerializerDefaults.Web));
        options.TypeInfoResolver ??= new DefaultJsonTypeInfoResolver();
        _json = options;
    }

    public SchemaNode Build(Type type) => Build(type, new Stack<Type>());

    private SchemaNode Build(Type type, Stack<Type> stack)
    {
        var underlying = System.Nullable.GetUnderlyingType(type);
        if (underlying is not null) return Build(underlying, stack) with { Nullable = true };

        if (type.IsEnum) return EnumNode(type);
        var primitive = Primitive(type);
        if (primitive is not null) return new SchemaNode { Type = primitive };
        if (type == typeof(object) || type == typeof(JsonElement) || type.FullName?.StartsWith("System.Text.Json.Nodes.", StringComparison.Ordinal) == true)
            return new SchemaNode();

        var info = _json.GetTypeInfo(type);
        switch (info.Kind)
        {
            case JsonTypeInfoKind.Dictionary:
                return new SchemaNode { Type = "object" };
            case JsonTypeInfoKind.Enumerable:
                return new SchemaNode { Type = "array", Items = ElementType(type) is { } element ? Build(element, stack) : new SchemaNode() };
            case JsonTypeInfoKind.Object:
                var name = FriendlyName(type);
                if (stack.Contains(type)) return new SchemaNode { Type = "object", Ref = name };
                stack.Push(type);
                try
                {
                    var properties = new SortedDictionary<string, SchemaNode>(StringComparer.Ordinal);
                    var required = new List<string>();
                    foreach (var p in info.Properties)
                    {
                        if (p.Get is null) continue;
                        var member = p.AttributeProvider as MemberInfo;
                        var node = Annotate(Build(p.PropertyType, stack), p.PropertyType, member);
                        properties[p.Name] = node;
                        if (p.IsRequired || member?.GetCustomAttribute<RequiredAttribute>() is not null) required.Add(p.Name);
                    }
                    required.Sort(StringComparer.Ordinal);
                    return new SchemaNode { Type = "object", Properties = properties, Required = required, Ref = name };
                }
                finally { stack.Pop(); }
            default:
                return new SchemaNode();
        }
    }

    private SchemaNode Annotate(SchemaNode node, Type type, MemberInfo? member)
    {
        if (member is null) return node;
        var nullable = member switch
        {
            PropertyInfo pi => _nullability.Create(pi).ReadState == NullabilityState.Nullable,
            FieldInfo fi => _nullability.Create(fi).ReadState == NullabilityState.Nullable,
            _ => false,
        };
        var constraints = new Dictionary<string, object>(node.Constraints);
        var isArray = node.Type == "array";
        foreach (var attribute in member.GetCustomAttributes<ValidationAttribute>())
        {
            switch (attribute)
            {
                case StringLengthAttribute s:
                    constraints["maxLength"] = (double)s.MaximumLength;
                    if (s.MinimumLength > 0) constraints["minLength"] = (double)s.MinimumLength;
                    break;
                case MaxLengthAttribute m when m.Length >= 0:
                    constraints[isArray ? "maxItems" : "maxLength"] = (double)m.Length;
                    break;
                case MinLengthAttribute m:
                    constraints[isArray ? "minItems" : "minLength"] = (double)m.Length;
                    break;
                case RangeAttribute r:
                    if (TryDouble(r.Minimum, out var min)) constraints["minimum"] = min;
                    if (TryDouble(r.Maximum, out var max)) constraints["maximum"] = max;
                    break;
                case RegularExpressionAttribute rx:
                    constraints["pattern"] = rx.Pattern;
                    break;
            }
        }
        return node with { Nullable = node.Nullable || nullable, Constraints = constraints };
    }

    private SchemaNode EnumNode(Type type)
    {
        var asString = _json.Converters.Any(c => c.GetType().Name.StartsWith("JsonStringEnumConverter", StringComparison.Ordinal))
            || type.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType?.Name.StartsWith("JsonStringEnumConverter", StringComparison.Ordinal) == true;
        var values = asString
            ? Enum.GetNames(type).ToList()
            : Enum.GetValues(type).Cast<object>().Select(v => Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)).ToList();
        return new SchemaNode { Type = asString ? "string" : "integer", Enum = values, Ref = type.Name };
    }

    private static string? Primitive(Type t)
    {
        if (t == typeof(string) || t == typeof(char) || t == typeof(Guid) || t == typeof(DateTime) || t == typeof(DateTimeOffset)
            || t == typeof(DateOnly) || t == typeof(TimeOnly) || t == typeof(TimeSpan) || t == typeof(Uri) || t == typeof(byte[]))
            return "string";
        if (t == typeof(bool)) return "boolean";
        if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(sbyte)
            || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort))
            return "integer";
        if (t == typeof(float) || t == typeof(double) || t == typeof(decimal)) return "number";
        return null;
    }

    private static Type? ElementType(Type type)
    {
        if (type.IsArray) return type.GetElementType();
        var enumerable = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
            ? type
            : type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return enumerable?.GetGenericArguments()[0] ?? (typeof(IEnumerable).IsAssignableFrom(type) ? typeof(object) : null);
    }

    private static bool TryDouble(object? value, out double result)
    {
        result = 0;
        if (value is null) return false;
        return double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    private static string FriendlyName(Type type) =>
        !type.IsGenericType ? type.Name : $"{type.Name[..type.Name.IndexOf('`')]}Of{string.Join("And", type.GetGenericArguments().Select(FriendlyName))}";
}
