using System.Reflection;
using System.Text;
using System.Text.Json;

namespace FaceMarq.Platform;

/// <summary>Writes the API's records as TypeScript, so the pages and the server cannot drift apart.</summary>
public static class TypeScript
{
    /// <summary>All public records and enums in namespaces that end in ".Api", with the enums and the shared records they use.</summary>
    public static string From(Assembly assembly)
    {
        var records = assembly.GetExportedTypes().Where(t => t.Namespace?.EndsWith(".Api", StringComparison.Ordinal) == true && !t.IsAbstract).OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        HashSet<Type> enums = [.. records.Where(t => t.IsEnum)];
        HashSet<Type> shared = [];
        var body = new StringBuilder();
        void Write(Type t)
        {
            var name = t.IsGenericType ? $"{t.Name.Split('`')[0]}<{string.Join(", ", t.GetGenericArguments().Select(a => a.Name))}>" : t.Name;
            body.Append($"export interface {name} {{\n");
            var nulls = new NullabilityInfoContext();
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetMethod is not null && p.GetIndexParameters().Length == 0))
                body.Append($"  {JsonNamingPolicy.CamelCase.ConvertName(p.Name)}: {Name(p.PropertyType, nulls.Create(p), enums)}\n");
            body.Append("}\n\n");
            foreach (var p in t.GetProperties().Select(p => p.PropertyType))
                if (p.Assembly != assembly && p.Namespace?.EndsWith(".Api", StringComparison.Ordinal) == true && !p.IsEnum && shared.Add(p)) Write(p);
        }
        foreach (var t in records.Where(t => !t.IsEnum)) Write(t);
        var head = new StringBuilder("// Made from the C# records of the server by \"npm run types\". Do not edit.\n\n");
        foreach (var e in enums.OrderBy(e => e.Name, StringComparer.Ordinal)) head.Append($"export type {e.Name} = {string.Join(" | ", Enum.GetNames(e).Select(n => $"'{n}'"))}\n");
        if (enums.Count > 0) head.Append('\n');
        return head.Append(body.ToString().TrimEnd()).Append('\n').ToString();
    }

    private static string Name(Type t, NullabilityInfo? info, HashSet<Type> enums)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return Name(inner, null, enums) + " | null";
        var suffix = !t.IsValueType && info?.ReadState == NullabilityState.Nullable ? " | null" : "";
        return Plain() + suffix;

        string Plain()
        {
            if (t.IsEnum) { enums.Add(t); return t.Name; }
            if (t == typeof(string) || t == typeof(Guid) || t == typeof(DateOnly) || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(byte[])) return "string";
            if (t == typeof(bool)) return "boolean";
            if (t.IsPrimitive || t == typeof(decimal)) return "number";
            if (t == typeof(object) || t == typeof(JsonElement)) return "unknown";
            if (t.IsGenericParameter) return t.Name;
            if (t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)) is { } map)
                return $"Record<{Name(map.GetGenericArguments()[0], null, enums)}, {Name(map.GetGenericArguments()[1], info?.GenericTypeArguments.ElementAtOrDefault(1), enums)}>";
            if (t.IsArray) return Many(Name(t.GetElementType()!, info?.ElementType, enums));
            if (t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)) is { } list)
                return Many(Name(list.GetGenericArguments()[0], info?.GenericTypeArguments.ElementAtOrDefault(0), enums));
            return t.IsGenericType ? $"{t.Name.Split('`')[0]}<{string.Join(", ", t.GetGenericArguments().Select((a, i) => Name(a, info?.GenericTypeArguments.ElementAtOrDefault(i), enums)))}>" : t.Name;
        }
        static string Many(string item) => item.Contains('|') ? $"({item})[]" : $"{item}[]";
    }
}
