using System.Text.RegularExpressions;

namespace StudentEscrow.Application.Ai;

// GĐ 13. Everything sent to the AI provider passes through here first. Gemini's free tier may keep prompts and let people read them,
// so no account data leaves the app: names and emails of the parties become their role, and anything that looks like a contact,
// an identity number, a bank account, a wallet or a link is replaced by a placeholder. Only the work itself (what to build, criteria,
// what each side argues) is sent.
public sealed partial class PrivacyFilter
{
    private readonly List<(Regex Pattern, string Label)> known = [];

    // Values known to belong to people in this conversation (full names, emails), each with the label that replaces it, such as "Buyer".
    public PrivacyFilter(IEnumerable<(string? Value, string Label)>? people = null)
    {
        foreach (var (value, label) in people ?? [])
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length < 3) continue;
            known.Add((new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(text) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), label));
            // The part before @ is often used as a handle in chat.
            var at = text.IndexOf('@');
            if (at >= 3) known.Add((new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(text[..at]) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase), label));
        }
        // Longest first, so "Nguyễn Văn An" is replaced before a shorter name inside it.
        known.Sort((left, right) => right.Pattern.ToString().Length.CompareTo(left.Pattern.ToString().Length));
    }

    public const string Email = "[email]";
    public const string Link = "[liên kết]";
    public const string Wallet = "[mã ví hoặc hash]";
    public const string Phone = "[số điện thoại]";
    public const string Identity = "[dãy số định danh]";
    public const string Handle = "[tài khoản mạng xã hội]";

    public string Clean(string? text, int maxLength = 4000)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var value = text.Length > maxLength * 2 ? text[..(maxLength * 2)] : text;
        foreach (var (pattern, label) in known) value = pattern.Replace(value, label);
        value = EmailPattern().Replace(value, Email);
        value = LinkPattern().Replace(value, Link);
        value = HexPattern().Replace(value, Wallet);
        value = GroupedIdPattern().Replace(value, Identity);
        value = PhonePattern().Replace(value, Phone);
        value = LongNumberPattern().Replace(value, Identity);
        value = HandlePattern().Replace(value, Handle);
        value = ControlPattern().Replace(value, " ");
        return value.Length > maxLength ? value[..maxLength] + "…" : value;
    }

    [GeneratedRegex(@"[\p{L}\p{N}._%+-]+@[\p{L}\p{N}-]+(\.[\p{L}\p{N}-]+)+", RegexOptions.IgnoreCase)]
    private static partial Regex EmailPattern();
    [GeneratedRegex(@"(https?://|www\.)\S+|\b(zalo\.me|t\.me|fb\.com|facebook\.com|m\.me)/\S*", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();
    [GeneratedRegex(@"\b0x[0-9a-fA-F]{8,}\b")]
    private static partial Regex HexPattern();
    // A CCCD or account number written in groups, such as 001 203 004 567.
    [GeneratedRegex(@"(?<!\d)\d{3,4}([ -]\d{3,4}){2,4}(?!\d)")]
    private static partial Regex GroupedIdPattern();
    // Vietnamese mobile numbers: 0 or +84, then 9 digits, with optional separators.
    [GeneratedRegex(@"(?<!\d)(\+?84|0)[ .-]?\d{2,3}([ .-]?\d{3}){2}(?!\d)|(?<!\d)(\+?84|0)\d{9}(?!\d)")]
    private static partial Regex PhonePattern();
    // CCCD (12), student and bank account numbers, even before a comma or full stop. Prices written with dots every three digits stay.
    [GeneratedRegex(@"(?<!\d|\d[.,])\d{8,}(?!\d|[.,]\d)")]
    private static partial Regex LongNumberPattern();
    [GeneratedRegex(@"(?<![\p{L}\p{N}.])@[A-Za-z0-9_.]{3,}")]
    private static partial Regex HandlePattern();
    [GeneratedRegex(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F]")]
    private static partial Regex ControlPattern();
}
