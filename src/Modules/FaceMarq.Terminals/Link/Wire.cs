using System.Text;

namespace FaceMarq.Terminals.Link;

/// <summary>The other side sent something that is not this protocol. The connection is closed.</summary>
public sealed class WireException(string message) : Exception(message);

/// <summary>The light scrambling Hanvon terminals use when a communication password is set. It keeps mistakes out, not attackers.</summary>
public static class Cipher
{
    /// <summary>Eight bytes from a password of 1 to 8 digits. No password, no key.</summary>
    public static byte[]? Key(string? password)
    {
        if (string.IsNullOrEmpty(password)) return null;
        if (password.Length > 8 || password.Any(c => c is < '0' or > '9')) throw new ArgumentException("The communication password is 1 to 8 digits.");
        var key = new byte[8];
        for (var i = 0; i < 8; i++) key[i] = (byte)((i < password.Length ? password[i] : 0) + ((1 << i) >> 1));
        return key;
    }

    /// <summary>Scrambles and unscrambles. The key starts again with every message.</summary>
    public static byte[] Apply(ReadOnlySpan<byte> data, byte[]? key)
    {
        var output = data.ToArray();
        if (key is not null) for (var i = 0; i < output.Length; i++) output[i] ^= key[i % 8];
        return output;
    }
}

/// <summary>
/// Cuts the byte stream into messages. The protocol has no length field, so the end has to be found:
/// text messages, Word(key="value" ...), end at the first bracket outside quotes; JSON messages at the matching brace.
/// Looking at single bytes is safe in GBK, because the second byte of a character is never a quote or a bracket.
/// </summary>
public sealed class MessageReader(byte[]? key = null)
{
    private const int LongestWord = 40;
    private byte[] _buffer = new byte[4096];
    private int _length, _depth;
    private bool _json, _quote, _escape, _opened;

    /// <summary>Largest message accepted, in bytes.</summary>
    public int Limit { get; set; } = 1024 * 1024;
    /// <summary>A message has begun and is not complete yet.</summary>
    public bool Pending => _length > 0;

    public List<byte[]> Feed(ReadOnlySpan<byte> chunk)
    {
        List<byte[]> done = [];
        foreach (var raw in chunk)
        {
            // line breaks between messages are sent as they are, even with a password
            if (_length == 0 && raw is (byte)'\r' or (byte)'\n') continue;
            var b = key is null ? raw : (byte)(raw ^ key[_length % 8]);
            if (_length == 0)
            {
                if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0) continue;
                _json = b == '{';
                if (!_json && !char.IsAsciiLetter((char)b)) throw new WireException("The message does not begin like one.");
            }
            if (_length >= Limit) throw new WireException($"The message is larger than {Limit / 1024} KB.");
            if (_length == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
            _buffer[_length++] = b;
            if (!Ends(b)) continue;
            done.Add(_buffer.AsSpan(0, _length).ToArray());
            Reset();
        }
        return done;
    }

    private bool Ends(byte b)
    {
        if (_json)
        {
            if (_quote)
            {
                if (_escape) _escape = false;
                else if (b == '\\') _escape = true;
                else if (b == '"') _quote = false;
                return false;
            }
            if (b == '"') _quote = true;
            else if (b == '{') _depth++;
            else if (b == '}') return --_depth == 0;
            return false;
        }
        if (!_opened)
        {
            if (b == '(') _opened = true;
            else if (_length > LongestWord || !(char.IsAsciiLetterOrDigit((char)b) || b is (byte)'_' or (byte)' ')) throw new WireException("The message has no command word.");
            return false;
        }
        if (b == '"') _quote = !_quote;
        return b == ')' && !_quote;
    }

    private void Reset()
    {
        (_length, _depth, _json, _quote, _escape, _opened) = (0, 0, false, false, false, false);
        // a large picture should not keep its memory for the life of the connection
        if (_buffer.Length > 256 * 1024) _buffer = new byte[4096];
    }
}

public static class Charsets
{
    /// <summary>What the text family uses. It cannot hold Bengali or Hindi letters.</summary>
    public static readonly Encoding Gbk = Load();
    private static readonly UTF8Encoding Strict = new(false, true);

    private static Encoding Load()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding("gbk", new EncoderReplacementFallback("?"), new DecoderReplacementFallback("?"));
    }

    /// <summary>JSON terminals should send UTF-8, but older firmware may use GBK for names.</summary>
    public static string Json(byte[] message)
    {
        try { return Strict.GetString(message); }
        catch (DecoderFallbackException) { return Gbk.GetString(message); }
    }
}
