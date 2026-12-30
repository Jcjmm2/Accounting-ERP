#nullable enable
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Tyted.API.Helpers;

/// <summary>
/// Emite y valida tokens HMAC-SHA256 de corta duración para autorizaciones de
/// supervisor en POS Comercial (cambio de tarifa P2/P3 o precio MANUAL).
/// </summary>
public static class AutorizacionPrecioPosHelper
{
    private static readonly byte[] FallbackKey = RandomNumberGenerator.GetBytes(32);

    private static byte[] ObtenerClave(IConfiguration? config)
    {
        var key = config?["Jwt:Key"];
        return !string.IsNullOrWhiteSpace(key)
            ? Encoding.UTF8.GetBytes(key)
            : FallbackKey;
    }

    public static string GenerarToken(
        int empresaId,
        string supervisorUsername,
        IConfiguration? config = null,
        TimeSpan? vigencia = null)
    {
        var expUnix = DateTimeOffset.UtcNow.Add(vigencia ?? TimeSpan.FromMinutes(30)).ToUnixTimeSeconds();
        var userClean = (supervisorUsername ?? string.Empty).Trim();
        var payload = $"{empresaId}|{userClean}|{expUnix}";
        var payloadB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
        using var hmac = new HMACSHA256(ObtenerClave(config));
        var sigB64 = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64)));
        return $"{payloadB64}.{sigB64}";
    }

    public static bool ValidarToken(
        string? token,
        int empresaId,
        out string supervisorUsername,
        IConfiguration? config = null)
    {
        supervisorUsername = string.Empty;
        if (string.IsNullOrWhiteSpace(token)) return false;
        var partes = token.Trim().Split('.');
        if (partes.Length != 2) return false;

        try
        {
            var payloadB64 = partes[0];
            var sigBytes = Convert.FromBase64String(partes[1]);
            using var hmac = new HMACSHA256(ObtenerClave(config));
            var expected = hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64));
            if (!CryptographicOperations.FixedTimeEquals(sigBytes, expected))
                return false;

            var payload = Encoding.UTF8.GetString(Convert.FromBase64String(payloadB64));
            var campos = payload.Split('|');
            if (campos.Length != 3) return false;
            if (!int.TryParse(campos[0], out var empToken) || empToken != empresaId) return false;
            if (!long.TryParse(campos[2], out var expUnix)) return false;
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expUnix) return false;
            if (string.IsNullOrWhiteSpace(campos[1])) return false;

            supervisorUsername = campos[1].Trim();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
