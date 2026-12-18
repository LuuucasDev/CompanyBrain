using System.Globalization;
using System.Text;

namespace CompanyBrain.Core.Knowledge;

public static class TextNormalizer
{
    private static readonly HashSet<string> StopWords =
    [
        "a", "an", "the", "and", "or", "of", "to", "in", "on", "for", "is", "are", "was", "be", "by", "with", "as", "at",
        "it", "this", "that", "from", "can", "do", "does", "i", "we", "you", "our", "my", "what", "how", "when", "which",
        "o", "os", "as", "um", "uma", "de", "do", "da", "dos", "das", "e", "em", "no", "na", "para", "por", "com", "que", "se", "qual",
    ];

    /// <summary>Lower-case, accent-free word tokens without stop words.</summary>
    public static IReadOnlyList<string> Tokenize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 1 && !StopWords.Contains(t))
            .Select(Stem)
            .ToList();
    }

    /// <summary>Very light suffix stripping (plural/-ing/-ed) — enough to match "refunds" with "refund".</summary>
    private static string Stem(string t) =>
        t.Length > 5 && t.EndsWith("ing", StringComparison.Ordinal) ? t[..^3]
        : t.Length > 4 && t.EndsWith("ed", StringComparison.Ordinal) ? t[..^2]
        : t.Length > 3 && t.EndsWith('s') && !t.EndsWith("ss", StringComparison.Ordinal) ? t[..^1]
        : t;
}
