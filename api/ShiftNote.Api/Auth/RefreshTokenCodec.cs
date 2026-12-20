using System.Security.Cryptography;
using System.Text;

namespace ShiftNote.Api.Auth;

public static class RefreshTokenCodec
{
    public const int TokenBytes = 64;
    public const int HashLength = 64;

    public static string Generate()
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(TokenBytes));
        return raw.Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
