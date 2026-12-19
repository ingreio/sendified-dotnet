using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Sendified;

public static class WebhookVerifier
{
    // Without a replay window, captured signed requests can be replayed indefinitely.
    // The default 300 seconds accommodates normal clock skew and retries.
    public const int DefaultWebhookTolerance = 300;
    private static readonly Regex Timestamp = new(@"\A-?[0-9]+\z");

    /// <summary>Check the Sendified-Signature header against the raw body. A negative tolerance disables the timestamp check.</summary>
    public static bool VerifyWebhook(byte[] payload, string signatureHeader, string secret,
        long toleranceSeconds = DefaultWebhookTolerance, DateTimeOffset? now = null)
    {
        if (string.IsNullOrEmpty(signatureHeader) || string.IsNullOrEmpty(secret)) return false;
        string? stamp = null;
        long timestamp = 0;
        var candidates = new List<string>();
        foreach (string part in signatureHeader.Split(','))
        {
            var pair = part.Split(new[] { '=' }, 2);
            string value = pair.Length == 2 ? pair[1].Trim() : "";
            switch (pair[0].Trim())
            {
                case "t":
                    if ((stamp != null && stamp != value) || !Timestamp.IsMatch(value) ||
                        !long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out timestamp))
                        return false;
                    stamp = value;
                    break;
                case "v1":
                    candidates.Add(value);
                    break;
            }
        }
        if (stamp is null || candidates.Count == 0) return false;

        using var mac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        using var signed = new CryptoStream(Stream.Null, mac, CryptoStreamMode.Write);
        byte[] prefix = Encoding.ASCII.GetBytes(stamp + ".");
        signed.Write(prefix, 0, prefix.Length);
        signed.Write(payload, 0, payload.Length);
        signed.FlushFinalBlock();

        byte[] expected = mac.Hash!;
        bool matches = false;
        foreach (string candidate in candidates)
        {
            var signature = new byte[expected.Length];
            if (DecodeHex(candidate, signature))
                matches |= CryptographicOperations.FixedTimeEquals(expected, signature);
        }
        long current = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        return matches && (toleranceSeconds < 0 || Math.Abs((decimal)current - timestamp) <= toleranceSeconds);
    }

    private static bool DecodeHex(string value, byte[] bytes)
    {
        if (value.Length != bytes.Length * 2) return false;
        for (int i = 0; i < bytes.Length; i++)
            if (!byte.TryParse(value.AsSpan(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
                return false;
        return true;
    }
}
