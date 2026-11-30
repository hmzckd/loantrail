using System.Security.Cryptography;
using System.Text;

namespace LoanTrail.Api.Privacy;

public sealed class NationalIdIndex(byte[] key)
{
    public const string ConfigurationKey = "Privacy:IndexKey";

    public byte[] Hash(string nationalId) => HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(nationalId));

    public static NationalIdIndex FromConfiguration(IConfiguration configuration)
    {
        var value = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"{ConfigurationKey} is missing. Generate one with: openssl rand -base64 32");
        }

        var key = new byte[value.Length];
        if (!Convert.TryFromBase64String(value, key, out var length) || length < 32)
        {
            throw new InvalidOperationException($"{ConfigurationKey} must be at least 32 bytes written in base64.");
        }

        return new NationalIdIndex(key[..length]);
    }
}
