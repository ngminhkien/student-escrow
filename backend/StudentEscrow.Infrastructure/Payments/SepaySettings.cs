using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace StudentEscrow.Infrastructure.Payments;

// Real bank transfers reported by SePay. Keep the API key in appsettings.Local.json or an environment variable, never in git.
public sealed class SepaySettings
{
    public bool Enabled { get; set; }
    // The key set on the SePay webhook. SePay sends it as "Authorization: Apikey <key>".
    public string ApiKey { get; set; } = "";
    // VietQR bank code or BIN, for example "MB" or "970422".
    public string BankCode { get; set; } = "";
    public string BankName { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string AccountName { get; set; } = "";
    // Every deposit code starts with this. Keep it different from other apps that share the bank account.
    public string CodePrefix { get; set; } = "SE";
    // The ngrok host, for example "abc.ngrok-free.app". Added to AllowedHosts so the webhook is not refused.
    public string PublicHost { get; set; } = "";
    // A bank can report a transfer some minutes after it was made.
    public int LateMinutes { get; set; } = 10;

    public void Validate(bool mockEnabled)
    {
        if (!Enabled) return;
        if (mockEnabled) throw new InvalidOperationException("Turn off Payments:MockEnabled when Sepay:Enabled is on: simulated money could otherwise be withdrawn as real money.");
        if (ApiKey.Trim().Length < 16) throw new InvalidOperationException("Sepay:ApiKey must be set (at least 16 characters).");
        if (string.IsNullOrWhiteSpace(BankCode) || string.IsNullOrWhiteSpace(AccountNumber) || string.IsNullOrWhiteSpace(AccountName))
            throw new InvalidOperationException("Sepay:BankCode, Sepay:AccountNumber and Sepay:AccountName are required.");
        if (!Regex.IsMatch(CodePrefix, "^[A-Z]{2,6}$")) throw new InvalidOperationException("Sepay:CodePrefix must be 2-6 capital letters.");
        if (LateMinutes is < 0 or > 120) throw new InvalidOperationException("Sepay:LateMinutes must be between 0 and 120.");
    }
}

public static class SepayCodes
{
    // No 0/O or 1/I, so a person can type the code from a screen without mistakes.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public const int RandomLength = 8;

    public static string New(string prefix)
    {
        var bytes = RandomNumberGenerator.GetBytes(RandomLength);
        var builder = new StringBuilder(prefix, prefix.Length + RandomLength);
        foreach (var value in bytes) builder.Append(Alphabet[value % Alphabet.Length]);
        return builder.ToString();
    }

    // Banks rewrite transfer descriptions: they add their own text, drop spaces or change case. Every place the pattern
    // occurs is a candidate, overlapping ones included, and only a code that exists in the database counts.
    public static IReadOnlyList<string> Candidates(string prefix, params string?[] texts)
    {
        var pattern = new Regex($"(?=({Regex.Escape(prefix)}[A-Z0-9]{{{RandomLength}}}))");
        var result = new List<string>();
        foreach (var text in texts)
        {
            if (string.IsNullOrEmpty(text)) continue;
            foreach (Match match in pattern.Matches(text.ToUpperInvariant()))
                if (!result.Contains(match.Groups[1].Value)) result.Add(match.Groups[1].Value);
        }
        return result;
    }

    public static bool KeyMatches(string configured, string? authorization)
    {
        if (string.IsNullOrWhiteSpace(authorization)) return false;
        var value = authorization.Trim();
        const string scheme = "Apikey ";
        if (!value.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return false;
        var given = Encoding.UTF8.GetBytes(value[scheme.Length..].Trim());
        var expected = Encoding.UTF8.GetBytes(configured.Trim());
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }

    public static string QrUrl(SepaySettings settings, long amountVnd, string code) =>
        $"https://img.vietqr.io/image/{Uri.EscapeDataString(settings.BankCode)}-{Uri.EscapeDataString(settings.AccountNumber)}-compact2.png" +
        $"?amount={amountVnd}&addInfo={Uri.EscapeDataString(code)}&accountName={Uri.EscapeDataString(settings.AccountName)}";
}
