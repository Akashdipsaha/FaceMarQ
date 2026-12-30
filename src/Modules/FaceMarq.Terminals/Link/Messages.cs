using System.Text;
using System.Text.Json;

namespace FaceMarq.Terminals.Link;

/// <summary>One message of either family, as a word and its fields. Repeated fields are kept in order.</summary>
public sealed class LinkMessage(TerminalFamily family, string word, IReadOnlyList<KeyValuePair<string, string>> fields, IReadOnlyList<IReadOnlyList<KeyValuePair<string, string>>>? rows = null)
{
    public TerminalFamily Family => family;
    public string Word => word;
    public IReadOnlyList<KeyValuePair<string, string>> Fields => fields;
    public string? this[string name] => fields.FirstOrDefault(f => f.Key == name).Value;
    public IEnumerable<string> All(string name) => fields.Where(f => f.Key == name).Select(f => f.Value);
    public bool Succeeded => string.Equals(this["result"], "success", StringComparison.OrdinalIgnoreCase);

    /// <summary>The punches in the answer to GetRecord. In the text family each one begins at "time".</summary>
    public IReadOnlyList<LinkMessage> Records()
    {
        if (rows is not null) return [.. rows.Select(r => new LinkMessage(family, word, r))];
        List<LinkMessage> found = [];
        List<KeyValuePair<string, string>>? one = null;
        foreach (var f in fields)
        {
            if (f.Key == "time") found.Add(new LinkMessage(family, word, one = []));
            one?.Add(f);
        }
        return found;
    }

    public static LinkMessage Read(byte[] message) => message[0] == '{' ? Vf.Read(Charsets.Json(message)) : Fa.Read(Charsets.Gbk.GetString(message));
}

/// <summary>Word(key="value" ...), spoken by FT200W, F710X and relatives.</summary>
public static class Fa
{
    public const int NameBytes = 16;

    public static LinkMessage Read(string text)
    {
        var open = text.IndexOf('(');
        var end = text.LastIndexOf(')');
        if (open <= 0 || end < open) throw new WireException("The message is not complete.");
        var word = text[..open].Trim();
        List<KeyValuePair<string, string>> fields = [];
        var i = open + 1;
        while (i < end)
        {
            if (!IsName(text[i])) { i++; continue; }
            var from = i;
            while (i < end && IsName(text[i])) i++;
            var name = text[from..i];
            while (i < end && char.IsWhiteSpace(text[i])) i++;
            if (i >= end || text[i] != '=') continue;
            i++;
            while (i < end && char.IsWhiteSpace(text[i])) i++;
            string value;
            if (i < end && text[i] == '"')
            {
                var close = text.IndexOf('"', i + 1);
                if (close < 0) close = end;
                (value, i) = (text[(i + 1)..close], close + 1);
            }
            else
            {
                // some firmware leaves the quotes out for numbers
                from = i;
                while (i < end && !char.IsWhiteSpace(text[i])) i++;
                value = text[from..i];
            }
            fields.Add(new(name, value));
        }
        return new LinkMessage(TerminalFamily.Fa, word, fields);
    }

    private static bool IsName(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.';

    public static string Write(string word, params IEnumerable<(string Key, string Value)> fields)
    {
        var text = new StringBuilder(word).Append('(');
        var first = true;
        foreach (var (key, value) in fields)
        {
            // nothing can be escaped in this protocol, so a quote would end the value early
            if (value.Contains('"')) throw new ArgumentException($"'{key}' must not contain a quote.");
            text.Append(first ? "" : " ").Append(key).Append("=\"").Append(value).Append('"');
            first = false;
        }
        return text.Append(')').ToString();
    }

    /// <summary>A name as these terminals expect it: 16 bytes, filled up with blanks. Falls back to the number when the letters are not known there.</summary>
    public static string Name(string name, string fallback)
    {
        var clean = Clean(name);
        if (!Charsets.Gbk.GetString(Charsets.Gbk.GetBytes(clean)).Equals(clean, StringComparison.Ordinal)) clean = Clean(fallback);
        while (Charsets.Gbk.GetByteCount(clean) > NameBytes) clean = clean[..^1];
        return clean + new string(' ', NameBytes - Charsets.Gbk.GetByteCount(clean));
    }

    private static string Clean(string s) => new([.. s.Trim().Select(c => c is '"' or '(' or ')' or '=' || char.IsControl(c) ? ' ' : c)]);
}

/// <summary>JSON, spoken by VF100X and relatives.</summary>
public static class Vf
{
    public static LinkMessage Read(string text)
    {
        JsonDocument json;
        try { json = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16, AllowTrailingCommas = true }); }
        catch (JsonException e) { throw new WireException($"The JSON cannot be read: {e.Message}"); }
        using (json)
        {
            var root = json.RootElement;
            var word = root.TryGetProperty("COMMAND", out var c) || root.TryGetProperty("RETURN", out c) ? Plain(c) : "";
            List<KeyValuePair<string, string>> fields = [];
            List<IReadOnlyList<KeyValuePair<string, string>>>? rows = null;
            if (root.TryGetProperty("PARAM", out var param) && param.ValueKind == JsonValueKind.Object)
                foreach (var p in param.EnumerateObject())
                {
                    if (p.Value.ValueKind != JsonValueKind.Array) { fields.Add(new(p.Name, Plain(p.Value))); continue; }
                    foreach (var item in p.Value.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.Object) (rows ??= []).Add([.. item.EnumerateObject().Select(x => new KeyValuePair<string, string>(x.Name, Plain(x.Value)))]);
                        else fields.Add(new(p.Name, Plain(item)));
                }
            return new LinkMessage(TerminalFamily.Vf, word, fields, rows);
        }
    }

    private static string Plain(JsonElement e) => e.ValueKind switch { JsonValueKind.String => e.GetString()!, JsonValueKind.Null => "", _ => e.GetRawText() };

    /// <summary>Letters outside ASCII are written as \u codes, so the character set of the terminal does not matter.</summary>
    public static string Answer(string to, string? command = null, IEnumerable<KeyValuePair<string, object>>? more = null)
    {
        Dictionary<string, object> param = new() { ["result"] = "success", ["reason"] = "" };
        if (command is not null) param["command"] = command;
        foreach (var (key, value) in more ?? []) param[key] = value;
        return JsonSerializer.Serialize(new Dictionary<string, object> { ["RETURN"] = to, ["PARAM"] = param });
    }
}
