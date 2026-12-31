using System.Security.Cryptography;
using System.Text;

namespace FaceMarq.Data;

/// <summary>Stored encrypted. Not searchable, and masked in the audit trail.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SealedAttribute : Attribute;

/// <summary>
/// Encrypts identity numbers, faces, files and secrets with AES-GCM. The key lives outside the database,
/// so a stolen copy of the database does not give them away. Without the key file they cannot be read again.
/// </summary>
public static class Vault
{
    private const int Nonce = 12, Tag = 16;
    private static byte[]? _key;

    /// <summary>Loads the key, making a new one the first time.</summary>
    public static void Open(string file)
    {
        if (File.Exists(file)) _key = Convert.FromBase64String(File.ReadAllText(file).Trim());
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            var fresh = RandomNumberGenerator.GetBytes(32);
            using (var f = new StreamWriter(new FileStream(file, FileMode.CreateNew))) f.Write(Convert.ToBase64String(fresh));
            _key = fresh;
        }
        if (_key.Length != 32) throw new InvalidOperationException($"{file} is not a FaceMarq key");
    }

    public static byte[] Seal(ReadOnlySpan<byte> plain)
    {
        var output = new byte[Nonce + Tag + plain.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, Nonce));
        using var aes = new AesGcm(Key, Tag);
        aes.Encrypt(output.AsSpan(0, Nonce), plain, output.AsSpan(Nonce + Tag), output.AsSpan(Nonce, Tag));
        return output;
    }

    public static byte[] Unseal(ReadOnlySpan<byte> box)
    {
        var plain = new byte[box.Length - Nonce - Tag];
        using var aes = new AesGcm(Key, Tag);
        try { aes.Decrypt(box[..Nonce], box[(Nonce + Tag)..], box.Slice(Nonce, Tag), plain); }
        catch (AuthenticationTagMismatchException e) { throw new InvalidOperationException("This was stored with another key file. Put back the facemarq.key that belongs to this database.", e); }
        return plain;
    }

    public static string Seal(string plain) => Convert.ToBase64String(Seal(Encoding.UTF8.GetBytes(plain)));
    public static string Unseal(string box) => Encoding.UTF8.GetString(Unseal(Convert.FromBase64String(box)));

    /// <summary>The same input always gives the same result, but only on this installation.</summary>
    public static string Fingerprint(string text) => Convert.ToHexStringLower(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes(text)));

    private static byte[] Key => _key ?? throw new InvalidOperationException("The key file has not been loaded");
}
