using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProjectManagerWeb.GitHub;

/// <summary>
/// The short-lived JWT a GitHub App signs with its private key to call /app endpoints,
/// such as exchanging it for an installation token.
/// </summary>
public static class GitHubAppJwt
{
    public static string Create(string clientId, RSA privateKey, DateTimeOffset now)
    {
        var header = new { alg = "RS256", typ = "JWT" };
        var payload = new
        {
            // Backdated a minute to allow for clock drift; GitHub allows at most 10 minutes.
            iat = now.AddSeconds(-60).ToUnixTimeSeconds(),
            exp = now.AddMinutes(9).ToUnixTimeSeconds(),
            iss = clientId,
        };

        var unsigned = $"{Encode(header)}.{Encode(payload)}";
        var signature = privateKey.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{unsigned}.{Base64Url.EncodeToString(signature)}";
    }

    private static string Encode<T>(T value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));
}
