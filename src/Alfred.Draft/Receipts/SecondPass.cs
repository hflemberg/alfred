using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

// Reads the stored words and positions of one picture again, for when the service's item lines do not add up.
// Only the right-hand amount column above the total counts, and the result is used only when it adds up.
// Nothing is picked away to reach the total. See docs/receipts.md.
public static class SecondPass
{
    static readonly Regex Money = new(@"^(?:DKK|KR\.?)?([-−]?)(\d{1,3}(?:\.\d{3})+,\d{2}|\d{1,3}(?:,\d{3})+\.\d{2}|\d{1,12}[.,]\d{2})([-−]?)(?:KR\.?|DKK)?$", RegexOptions.IgnoreCase);
    static readonly Regex Whole = new(@"^([-−]?)(\d{1,5})([-−]?)$");
    static readonly Regex Currency = new(@"^(KR\.?|DKK)$", RegexOptions.IgnoreCase);
    static readonly Regex Total = new(@"\b(total|totalt|totalbeløb|at betale|i alt|ialt|subtotal|sum|amount due|betalt)\b", RegexOptions.IgnoreCase);
    static readonly Regex Heading = new(@"(produkt|vare|beskrivelse|afregningsbeløb|beløb|pris|antal|\bant\b|\bstk\b|total|moms|dato|reference|forbrug)", RegexOptions.IgnoreCase);
    // A discount or quantity line, whose product stands on the line above.
    static readonly Regex Under = new(@"^\s*(rabat\b|\d+\s*[aà@x×]\s*\d+[.,]\d{2}\s*$)", RegexOptions.IgnoreCase);

    sealed record Word(string Text, double Left, double Right, double Y, double Height, int Page);
    sealed record Row(List<Word> Words) { public string Text => string.Join(" ", Words.Select(w => w.Text)); }
    sealed record Amount(decimal Value, double Right, int At);

    // Null unless the lines found add up to the total.
    public static List<ReadLine>? Read(string json, decimal? total, string? currency)
    {
        if (total is not { } sum) return null;
        List<Row> rows;
        try { rows = Rows(json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { return null; }
        var whole = sum % 1 == 0;
        bool States(Row r, decimal slack) => Total.IsMatch(r.Text) && Amounts(r, whole).Any(a => Math.Abs(a.Value - sum) <= slack);
        // The row that states the total: exact first, then as rounded as cash is.
        var end = rows.FindIndex(r => States(r, 0));
        var rounded = rows.FindIndex(r => States(r, ReceiptMatching.CashSlack));
        if (rounded >= 0 && (end < 0 || rounded < end)) end = rounded;
        if (end < 0) return null;
        // Numbers without decimals are amounts only when the total itself is printed that way.
        whole = whole && !Amounts(rows[end], false).Any();
        // Items follow the column headings when that adds up, else everything above the total is read.
        for (var head = end - 1; head >= 0; head--)
            if (!Amounts(rows[head], false).Any() && Heading.Matches(rows[head].Text).Count >= 2
                && Column(rows, head + 1, end, whole) is { } after && AddsUp(after, sum, currency)) return after;
        return Column(rows, 0, end, whole) is { } all && AddsUp(all, sum, currency) ? all : null;
    }

    static bool AddsUp(List<ReadLine> lines, decimal total, string? currency) =>
        ReceiptMatching.AddsUp(lines.Select(l => l.Amount).ToList(), total, currency);

    static List<ReadLine>? Column(List<Row> rows, int start, int end, bool whole)
    {
        var above = rows.Take(end).Skip(start).Where(r => !Total.IsMatch(r.Text)).ToList();
        var page = rows[end].Words[0].Page;
        var all = above.Append(rows[end]).Where(r => r.Words[0].Page == page).SelectMany(r => Amounts(r, whole)).ToList();
        if (all.Count == 0) return null;
        var words = rows.Where(r => r.Words[0].Page == page).SelectMany(r => r.Words).ToList();
        var slack = (words.Max(w => w.Right) - words.Min(w => w.Left)) * 0.07;
        var most = all.Max(a => a.Right);
        var column = all.Where(a => a.Right > most - slack).Select(a => a.Right).Order().ToList();
        var edge = column[column.Count / 2];
        var lines = new List<ReadLine>();
        foreach (var row in above)
        {
            var amounts = Amounts(row, whole).ToList();
            if (amounts.LastOrDefault(a => Math.Abs(a.Right - edge) <= slack) is not { } paid) continue;
            // A zero at the end of a row of other amounts sums a column; it is not a line.
            if (paid.Value == 0 && amounts.Any(a => a.Value != 0)) continue;
            var name = string.Join(" ", row.Words.Take(paid.At).Select(w => w.Text));
            var index = rows.IndexOf(row);
            if (index > 0 && Under.IsMatch(name) && !Amounts(rows[index - 1], whole).Any(a => Math.Abs(a.Right - edge) <= slack))
                name = string.Join(" ", rows[index - 1].Words.Where(w => !Money.IsMatch(w.Text)).Select(w => w.Text));
            lines.Add(new(name.Length > 1000 ? name[..1000] : name, null, null, paid.Value));
        }
        return lines.Count > 0 ? lines : null;
    }

    // The amounts of a row with where they end. A following currency word or minus belongs to the amount.
    static IEnumerable<Amount> Amounts(Row row, bool whole)
    {
        for (var i = 0; i < row.Words.Count; i++)
        {
            var match = Money.Match(row.Words[i].Text);
            if (!match.Success && whole) match = Whole.Match(row.Words[i].Text);
            if (!match.Success) continue;
            var number = match.Groups[2].Value;
            number = number.Length > 2 && number[^3] is '.' or ','
                ? number[..^3].Replace(".", "").Replace(",", "") + "." + number[^2..] : number;
            var value = decimal.Parse(number, CultureInfo.InvariantCulture);
            var minus = match.Groups[1].Value != "" || match.Groups[3].Value != "" || i > 0 && row.Words[i - 1].Text is "-" or "−";
            var right = row.Words[i].Right;
            var next = i + 1;
            if (next < row.Words.Count && row.Words[next].Text is "-" or "−") { minus = true; right = row.Words[next].Right; next++; }
            if (next < row.Words.Count && Currency.IsMatch(row.Words[next].Text)) right = row.Words[next].Right;
            yield return new(minus ? -value : value, right, i);
        }
    }

    // The printed rows, top to bottom and page by page.
    static List<Row> Rows(string json)
    {
        var rows = new List<Row>();
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("pages", out var pages)) return rows;
        var page = 0;
        foreach (var sheet in pages.EnumerateArray())
        {
            page++;
            if (!sheet.TryGetProperty("words", out var list)) continue;
            var words = list.EnumerateArray()
                .Select(w => (Text: w.GetProperty("content").GetString() ?? "", Box: w.GetProperty("polygon").EnumerateArray().Select(v => v.GetDouble()).ToArray()))
                .Where(w => w.Box.Length == 8).ToList();
            if (words.Count == 0) continue;
            // The slope of the print. Print behind a receipt may slope another way, so amounts and totals decide when there are some.
            var sure = words.Where(w => w.Text.Length >= 4 && (Money.IsMatch(w.Text) || Total.IsMatch(w.Text))).ToList();
            var slopes = (sure.Count >= 3 ? sure : words.Where(w => w.Text.Length >= 4).ToList())
                .Where(w => w.Box[2] != w.Box[0]).Select(w => Math.Atan2(w.Box[3] - w.Box[1], w.Box[2] - w.Box[0])).Order().ToList();
            var angle = slopes.Count > 0 ? slopes[slopes.Count / 2] : 0;
            double cos = Math.Cos(-angle), sin = Math.Sin(-angle);
            var turned = words.Select(w =>
            {
                var at = Enumerable.Range(0, 4).Select(i => (X: w.Box[2 * i] * cos - w.Box[2 * i + 1] * sin, Y: w.Box[2 * i] * sin + w.Box[2 * i + 1] * cos)).ToArray();
                return new Word(w.Text, at.Min(p => p.X), at.Max(p => p.X), at.Average(p => p.Y),
                    (Math.Abs(at[3].Y - at[0].Y) + Math.Abs(at[2].Y - at[1].Y)) / 2, page);
            }).ToList();
            var height = turned.Select(w => w.Height).Order().ElementAt(turned.Count / 2);
            // A word joins the row whose last word is at the same height, so a bent receipt follows along.
            var found = new List<List<Word>>();
            foreach (var word in turned.OrderBy(w => w.Left))
            {
                var row = found.Where(r => Math.Abs(r[^1].Y - word.Y) < height * 0.55 && word.Left >= r[^1].Right - height)
                    .OrderBy(r => Math.Abs(r[^1].Y - word.Y)).FirstOrDefault();
                if (row == null) found.Add([word]); else row.Add(word);
            }
            rows.AddRange(found.OrderBy(r => r.Average(w => w.Y)).Select(r => new Row(r)));
        }
        return rows;
    }
}
