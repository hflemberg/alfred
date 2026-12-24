using System.Text.RegularExpressions;

// Links a receipt to a booked posting only when exactly one of each fits the other.
public sealed record MatchReceipt(long Id, DateOnly? Date, decimal? Total, string? Currency, bool DirectionUncertain, bool Eligible);
public sealed record MatchPosting(long Id, DateOnly Booked, decimal Amount, string Currency);

public static class ReceiptMatching
{
    // Card payments are booked on the purchase day or up to a few days later, over weekends and holidays.
    public const int DaysAfter = 4;
    // The owner may match a booking that came later than that.
    public const int OwnerDaysAfter = 7;

    // Phrases that mean money back. Return policy and bottle deposit wording is deliberately not listed.
    public static bool RefundWords(string text) => Regex.IsMatch(text,
        @"\b(kreditnota|refusion|refunderet|refund|tilbagebetaling|returbon|retursalg)\b", RegexOptions.IgnoreCase);

    // A purchase is a debit of the total. A negative total is money back and is a deposit.
    // A reading without a currency is treated as Danish kroner.
    public static bool Fits(MatchReceipt receipt, MatchPosting posting, int days = DaysAfter) =>
        receipt is { Date: { } date, Total: { } total } && total != 0 && posting.Amount == -total
        && (receipt.Currency ?? "DKK") == posting.Currency
        && posting.Booked >= date && posting.Booked <= date.AddDays(days);

    // All unlinked receipts take part, so one that is not yet accepted still makes a posting ambiguous.
    public static Dictionary<long, long> Match(IReadOnlyList<MatchReceipt> receipts, IReadOnlyList<MatchPosting> postings)
    {
        var byAmount = postings.ToLookup(p => p.Amount);
        var fits = receipts.Where(r => r.Total != null)
            .ToDictionary(r => r, r => byAmount[-r.Total!.Value].Where(p => Fits(r, p)).ToList());
        var claims = fits.Values.SelectMany(v => v).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.Count());
        return fits.Where(f => f.Key is { Eligible: true, DirectionUncertain: false } && f.Value.Count == 1 && claims[f.Value[0].Id] == 1)
            .ToDictionary(f => f.Key.Id, f => f.Value[0].Id);
    }
}
