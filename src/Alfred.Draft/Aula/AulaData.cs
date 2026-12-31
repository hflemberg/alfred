using System.Net;
using System.Text.RegularExpressions;

// What the page shows, and nothing more.
public sealed record AulaLesson(string Start, string End, string Subject, bool Cancelled);
public sealed record AulaPlan(string Subject, string Text);
public sealed record AulaClosed(DateOnly From, DateOnly To, string Name);
public sealed record AulaPost(string Title, string From, DateOnly? Date, string Text);
public sealed record AulaMail(string Subject, string From, DateOnly? Date, string Url);

// One fetch. A part that could not be read is null, and what was stored before stays.
public sealed record AulaHarvest(
    IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<DateOnly, List<AulaLesson>>>? Lessons,
    IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<DateOnly, List<AulaPlan>>> Plans,
    List<AulaClosed>? Closed, List<AulaPost>? Posts, List<AulaMail>? Mail, bool Incomplete)
{
    public bool Empty => Lessons == null && Plans.Count == 0 && Closed == null && Posts == null && Mail == null;
}

public static partial class AulaText
{
    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();
    [GeneratedRegex(@"<\s*(br|/p|/div|/li|/h[1-6]|/tr|/blockquote)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Break();
    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tag();

    // Aula writes HTML. Only its words are kept, one line per paragraph.
    public static string Plain(string? html, int limit = 4000)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var text = Tag().Replace(Break().Replace(Hidden().Replace(html, ""), "\n"), "");
        var lines = WebUtility.HtmlDecode(text).Split('\n')
            .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(line => line.Length > 0);
        return Cut(string.Join('\n', lines), limit);
    }

    public static string Cut(string? text, int limit)
    {
        text = (text ?? "").Trim();
        return text.Length <= limit ? text : text[..(limit - 1)] + "…";
    }

    public static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}
