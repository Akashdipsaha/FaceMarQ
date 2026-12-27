using System.Security.Cryptography;

namespace FaceMarq.Platform;

public static class Passwords
{
    private const int Rounds = 210_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return $"pbkdf2-sha512${Rounds}${Convert.ToBase64String(salt)}${Convert.ToBase64String(Derive(password, salt, Rounds))}";
    }

    public static bool Check(string password, string? hash)
    {
        // an unknown user takes as long as a wrong password, so names cannot be guessed by timing
        var parts = (hash ?? Dummy).Split('$');
        var ok = CryptographicOperations.FixedTimeEquals(Derive(password, Convert.FromBase64String(parts[2]), int.Parse(parts[1])), Convert.FromBase64String(parts[3]));
        return ok && hash is not null;
    }

    private static readonly string Dummy = Hash("nobody");
    private static byte[] Derive(string password, byte[] salt, int rounds) => Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA512, 32);

    public static string RandomKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static string HashKey(string key) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
}
