using System.Security.Cryptography;
using System.Text;

namespace RIN.Core.Security;

/// <summary>
/// Authenticator-app codes (RFC 6238: HMAC-SHA1, 6 digits, 30-second steps), written by hand
/// so that any ordinary authenticator app works and no extra package is needed.
/// </summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int StepSeconds = 30;
    private const int Digits = 6;

    /// <summary>A new random secret: 20 random bytes as 32 Base32 characters, no padding.</summary>
    public static string NewSecret() => Base32Encode(RandomNumberGenerator.GetBytes(20));

    /// <summary>The 30-second step number a moment falls in.</summary>
    public static long StepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    /// <summary>The 6-digit code for one step, leading zeros kept.</summary>
    public static string CodeAt(string base32Secret, long step)
    {
        var counter = new byte[8];
        for (var i = 7; i >= 0; i--)
        {
            counter[i] = (byte)(step & 0xFF);
            step >>= 8;
        }

        var hash = HMACSHA1.HashData(Base32Decode(base32Secret), counter);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
                     | (hash[offset + 1] << 16)
                     | (hash[offset + 2] << 8)
                     | hash[offset + 3];
        return (binary % 1_000_000).ToString("D" + Digits);
    }

    /// <summary>
    /// Checks a typed code against the step now and the one either side (a phone clock a little off
    /// still works). Returns the step that matched, or null. A step at or below
    /// <paramref name="lastUsedStep"/> is refused so a code cannot be used twice.
    /// </summary>
    public static long? Verify(string base32Secret, string? typed, DateTimeOffset now, long lastUsedStep)
    {
        if (typed is null)
        {
            return null;
        }

        var clean = typed.Replace(" ", "").Replace("-", "");
        if (clean.Length != Digits || !clean.All(c => c >= '0' && c <= '9'))
        {
            return null;
        }

        var typedBytes = Encoding.ASCII.GetBytes(clean);
        var current = StepAt(now);
        long? match = null;

        // Check all three steps without stopping early, so timing does not show which one matched.
        for (var step = current - 1; step <= current + 1; step++)
        {
            var expected = Encoding.ASCII.GetBytes(CodeAt(base32Secret, step));
            if (CryptographicOperations.FixedTimeEquals(expected, typedBytes) && step > lastUsedStep)
            {
                match = step;
            }
        }

        return match;
    }

    /// <summary>The otpauth link the authenticator app reads from the QR code.</summary>
    public static string SetupUri(string issuer, string accountLabel, string base32Secret)
    {
        var i = Uri.EscapeDataString(issuer);
        var l = Uri.EscapeDataString(accountLabel);
        return $"otpauth://totp/{i}:{l}?secret={base32Secret}&issuer={i}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }

    private static string Base32Encode(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return sb.ToString();
    }

    private static byte[] Base32Decode(string text)
    {
        var bytes = new List<byte>(text.Length * 5 / 8);
        var buffer = 0;
        var bits = 0;
        foreach (var raw in text)
        {
            var c = char.ToUpperInvariant(raw);
            if (c == '=' || c == ' ')
            {
                continue;
            }

            var value = Alphabet.IndexOf(c);
            if (value < 0)
            {
                throw new FormatException("Not a Base32 secret.");
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return bytes.ToArray();
    }
}
