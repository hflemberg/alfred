// Decides which readings may become a receipt without the owner, from what is visible on the files only.
// Bank entries and upload metadata play no part. See docs/data-model.md.
public sealed record PhotoReading(long ImageId, string? Merchant, DateOnly? Date, decimal? Total, string? Currency,
    decimal? Confidence, List<ReadLine> Lines, bool Document = false, bool Truncated = false,
    // The picture's lines from the second pass, when the service's do not add up and those do.
    List<ReadLine>? Second = null);
public sealed record MergedLine(ReadLine Line, List<(long ImageId, int Line)> Sources);
public sealed record MergedReceipt(string? Merchant, DateOnly? Date, decimal? Total, string? Currency,
    List<MergedLine> Lines, bool LinesAddUp, bool Overlapping = true);
// With names the pictures that share lines with this one.
public sealed record ProposedReceipt(List<long> Images, bool Accepted, string? Hold, List<long>? With = null);

public static class ReceiptGrouping
{
    public const string Incomplete = "Incomplete", Uncertain = "Uncertain", Sum = "Sum", Conflict = "Conflict",
        Ambiguous = "Ambiguous", Duplicate = "Duplicate", Truncated = "Truncated";
    public const decimal MinimumConfidence = 0.9m;
    // One shared line can be two equal purchases, so an automatic merge needs two.
    const int MinimumOverlap = 2;

    static string Words(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    static bool Same(ReadLine a, ReadLine b) => a.Amount == b.Amount && Words(a.Text) == Words(b.Text);
    static bool Agree<T>(T? a, T? b) => a == null || b == null || a.Equals(b);
    static bool Compatible(PhotoReading a, PhotoReading b) => !a.Document && !b.Document
        && Agree(a.Merchant == null ? null : Words(a.Merchant), b.Merchant == null ? null : Words(b.Merchant))
        && Agree<object>(a.Date, b.Date) && Agree<object>(a.Total, b.Total) && Agree(a.Currency, b.Currency);

    // How many lines at the end of the first can also be the start of the second.
    static List<int> Overlaps(List<ReadLine> first, List<ReadLine> second) => Enumerable.Range(1, Math.Min(first.Count, second.Count))
        .Where(k => Enumerable.Range(0, k).All(i => Same(first[first.Count - k + i], second[i]))).ToList();

    static bool AddsUp(IEnumerable<ReadLine> lines, decimal? total, string? currency) =>
        ReceiptMatching.AddsUp(lines.Select(l => l.Amount).ToList(), total, currency);
    // Choosing between overlaps takes no rounding.
    static bool Exactly(IEnumerable<ReadLine> lines, decimal? total) =>
        AddsUp(lines, total, null) && Math.Abs(lines.Sum(l => l.Amount!.Value) - total!.Value) < 0.01m;

    // Photos in reading order. Where several overlaps are possible, the one that matches the total wins.
    public static MergedReceipt Merge(IReadOnlyList<PhotoReading> photos)
    {
        var totals = photos.Where(p => p.Total != null).Select(p => p.Total!.Value).Distinct().ToList();
        decimal? total = totals.Count == 1 ? totals[0] : null;
        var candidates = photos.Skip(1).Select((p, i) => Overlaps(photos[i].Lines, p.Lines).Prepend(0).ToList()).ToList();

        List<MergedLine> Lines(IReadOnlyList<int> overlaps)
        {
            var lines = new List<MergedLine>();
            for (var p = 0; p < photos.Count; p++)
            {
                var shared = p == 0 ? 0 : overlaps[p - 1];
                for (var i = 0; i < photos[p].Lines.Count; i++)
                {
                    if (i < shared) lines[^(shared - i)].Sources.Add((photos[p].ImageId, i + 1));
                    else lines.Add(new(photos[p].Lines[i], [(photos[p].ImageId, i + 1)]));
                }
            }
            return lines;
        }

        var longest = candidates.Select(c => c.Where(k => k >= MinimumOverlap).DefaultIfEmpty(0).Max()).ToList();
        IEnumerable<List<int>> choices = [[]];
        foreach (var options in candidates) choices = choices.SelectMany(c => options.Select(k => c.Append(k).ToList()));
        var fitting = choices.Take(2000).Where(c => Exactly(Lines(c).Select(l => l.Line), total)).Take(2).ToList();
        var chosen = fitting.Count == 1 ? fitting[0] : longest;
        var merged = Lines(chosen);
        return new(photos.Select(p => p.Merchant).FirstOrDefault(m => m != null),
            photos.Select(p => p.Date).FirstOrDefault(d => d != null), total,
            photos.Select(p => p.Currency).FirstOrDefault(c => c != null), merged,
            AddsUp(merged.Select(l => l.Line), total, photos.Select(p => p.Currency).FirstOrDefault(c => c != null)),
            chosen.All(k => k >= MinimumOverlap));
    }

    // What still needs the owner's eyes on a picture that stands on its own. The lines have to equal the total to the
    // last cent: no cash rounding.
    static string? Doubt(PhotoReading photo, MergedReceipt merged)
    {
        if (photo.Truncated) return Truncated;
        if (merged.Merchant == null || merged.Date == null || merged.Total == null) return Incomplete;
        if (photo.Confidence is not >= MinimumConfidence) return Uncertain;
        return merged.Lines.Count > 0 && merged.Lines.All(l => l.Line.Amount != null)
            && merged.Lines.Sum(l => l.Line.Amount!.Value) == merged.Total ? null : Sum;
    }

    // accepted holds receipts already approved, so a second photo of one of them is not counted twice.
    public static List<ProposedReceipt> Group(IReadOnlyList<PhotoReading> photos, IReadOnlyList<MergedReceipt>? accepted = null)
    {
        var sorted = photos.OrderBy(p => p.ImageId).ToList();
        var linked = sorted.ToDictionary(p => p.ImageId, _ => new List<PhotoReading>());
        foreach (var a in sorted)
        foreach (var b in sorted)
            if (a != b && Compatible(a, b) && Overlaps(a.Lines, b.Lines).Any(k => k >= MinimumOverlap))
            {
                linked[a.ImageId].Add(b);
                linked[b.ImageId].Add(a);
            }

        var proposals = new List<(ProposedReceipt Proposal, MergedReceipt Merged)>();
        foreach (var photo in sorted)
        {
            var merged = Merge([photo]);
            // Photos that share lines may be one receipt. Only the owner puts them together.
            var doubt = linked[photo.ImageId].Count > 0 ? Ambiguous : Doubt(photo, merged);
            // Only past the line check: every other reason still holds the picture.
            if (doubt == Sum && photo.Second is { } second)
            {
                var again = photo with { Lines = second };
                merged = Merge([again]);
                doubt = Doubt(again, merged);
            }
            var with = linked[photo.ImageId].Select(p => p.ImageId).Distinct().Order().ToList();
            proposals.Add((new([photo.ImageId], doubt == null, doubt, with), merged));
        }

        static string? Fingerprint(MergedReceipt r) => r.Merchant == null || r.Date == null || r.Total == null ? null
            : $"{Words(r.Merchant)}|{r.Date:O}|{r.Total:0.00}|{string.Join(";", r.Lines.Select(l => Words(l.Line.Text) + l.Line.Amount?.ToString("0.00")))}";
        var taken = (accepted ?? []).Select(Fingerprint).OfType<string>().ToHashSet();
        var repeated = proposals.Where(p => p.Proposal.Accepted).GroupBy(p => Fingerprint(p.Merged))
            .Where(g => g.Count() > 1).Select(g => g.Key!).ToHashSet();
        return proposals.Select(p => p.Proposal.Accepted && Fingerprint(p.Merged) is { } print && (taken.Contains(print) || repeated.Contains(print))
            ? p.Proposal with { Accepted = false, Hold = Duplicate } : p.Proposal).ToList();
    }
}
