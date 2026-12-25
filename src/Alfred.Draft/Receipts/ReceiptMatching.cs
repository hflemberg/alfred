using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// Links a receipt to a booked posting only when exactly one of each fits the other.
// Exact is the sum of the lines when the total was rounded as cash is. A rival is a held picture whose total is not
// trusted: it takes no posting, but stops another receipt from getting one that it fits by date, amount and shop name.
public sealed record MatchReceipt(long Id, DateOnly? Date, decimal? Total, string? Currency, bool DirectionUncertain, bool Eligible,
    decimal? Exact = null, bool Rival = false, string? Merchant = null);
public sealed record MatchPosting(long Id, DateOnly Booked, decimal Amount, string Currency, string Text = "");

public static class ReceiptMatching
{
    // Card payments are booked on the purchase day or up to a few days later, over weekends and holidays.
    public const int DaysAfter = 4;
    // The owner may match a booking that came later than that.
    public const int OwnerDaysAfter = 7;

    // Danish cash totals are rounded to 50 øre, so only such a total can differ from its lines by rounding.
    public const decimal CashSlack = 0.25m;

    static bool Kroner(string? currency) => (currency?.Trim() ?? "DKK") == "DKK";

    // The line sum, when the total is that sum rounded as cash is. The bank may show either.
    public static decimal? Exact(IReadOnlyCollection<decimal?> lines, decimal? total, string? currency)
    {
        if (total is not { } t || lines.Count == 0 || lines.Any(a => a == null) || !Kroner(currency) || t * 2 % 1 != 0) return null;
        var sum = lines.Sum(a => a!.Value);
        return Math.Abs(sum - t) is >= 0.01m and <= CashSlack ? sum : null;
    }

    public static bool AddsUp(IReadOnlyCollection<decimal?> lines, decimal? total, string? currency) =>
        total is { } t && lines.Count > 0 && lines.All(a => a != null)
        && (Math.Abs(t - lines.Sum(a => a!.Value)) < 0.01m || Exact(lines, t, currency) != null);

    // Phrases that mean money back. Return policy and bottle deposit wording is deliberately not listed.
    public static bool RefundWords(string text) => Regex.IsMatch(text,
        @"\b(kreditnota|refusion|refunderet|refund|tilbagebetaling|returbon|retursalg)\b", RegexOptions.IgnoreCase);

    // A purchase is a debit of the total. A negative total is money back and is a deposit.
    // A reading without a currency is treated as Danish kroner.
    public static bool Fits(MatchReceipt receipt, MatchPosting posting, int days = DaysAfter) =>
        receipt is { Date: { } date, Total: { } total } && total != 0 && (posting.Amount == -total || posting.Amount == -receipt.Exact)
        && (receipt.Currency ?? "DKK") == posting.Currency
        && posting.Booked >= date && posting.Booked <= date.AddDays(days);

    // What the owner may match by hand. A receipt in another currency is matched only so: to kroner, whatever the amount,
    // since the bank has converted it.
    public static bool Choosable(MatchReceipt receipt, MatchPosting posting) => Fits(receipt, posting, OwnerDaysAfter)
        || !Kroner(receipt.Currency) && Kroner(posting.Currency) && receipt is { Date: { } date, Total: { } total } && total != 0
        && Math.Sign(posting.Amount) == -Math.Sign(total)
        && posting.Booked >= date && posting.Booked <= date.AddDays(OwnerDaysAfter);

    // Words that many shops share, so they say nothing about which shop it is.
    static readonly HashSet<string> General = ["aps", "den", "det", "the", "and", "butik", "butikken", "cafe", "kiosk", "restaurant",
        "super", "supermarked", "market", "marked", "center", "shop", "store", "city", "bageri", "bageren", "slagter", "slagteren",
        "apotek", "pizza", "hotel", "bar", "grill", "torvet"];
    // Card terminals, payment providers and card wording that stand in bank texts beside the shop, or instead of it.
    static readonly HashSet<string> Payment = ["nets", "sumup", "izettle", "zettle", "stripe", "paypal", "mobilepay", "flatpay",
        "worldline", "bambora", "clearhaus", "shift4", "adyen", "swedbank", "pay", "vipps", "viva", "vivawallet", "square", "sq",
        "verifone", "revolut", "epay", "quickpay", "reepay", "frisbii", "onpay", "pensopay", "nexi", "wallee", "mypos", "payex",
        "freepay", "scanpay", "dibs", "softpay", "pp", "iz", "dankort", "visa", "mastercard", "kort", "kortkoeb", "kortkob", "koeb",
        "kob", "nota", "betaling", "terminal", "dk", "dkk", "danmark", "kl", "nr", "www", "com"];

    // The words of a text with Danish letters written out, and again with the plain letters some systems use instead.
    static string[][] Spellings(string? text) => new[] { ("ae", "oe", "aa"), ("a", "o", "a") }.Select(letters =>
    {
        var plain = (text ?? "").ToLowerInvariant().Replace("æ", letters.Item1).Replace("ø", letters.Item2).Replace("å", letters.Item3)
            .Normalize(NormalizationForm.FormD);
        return Regex.Split(new string(plain.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()),
            "[^a-z0-9]+").Where(word => word.Any(char.IsLetter)).ToArray();
    }).ToArray();

    // Whether a posting text names this shop. Null when it names none, only a terminal or payment provider.
    // Tolerant, since banks cut names off: only the first distinctive word of the shop name has to be found, whole or
    // at least four letters of it, also written together with the word after it. Towns and second words do not count
    // on their own, only beside a shortened shop name.
    public static bool? NamesShop(string? merchant, string text)
    {
        var found = false;
        foreach (var bank in Spellings(text))
        {
            var words = bank.Where(word => !Payment.Contains(word)).ToArray();
            if (words.Length == 0) continue;
            found = true;
            foreach (var shop in Spellings(merchant))
            {
                var distinct = shop.Where(word => word.Length >= 2 && !General.Contains(word) && !Payment.Contains(word)).ToArray();
                // A name made of general words only has to be found word for word.
                if (distinct.Length == 0 ? shop.Any(words.Contains) : words.Any(word => Alike(distinct[0], word))
                    || Alike(string.Concat(shop), string.Concat(words)) || Shortened(distinct, words)) return true;
            }
        }
        return found ? false : null;
    }

    // Chains shorten their name and add the branch, as "XYZTESTBY" for a receipt headed "Xyzzy Testby". Three letters
    // of the name say too little alone, so another word of the receipt's name must follow or stand as its own word.
    static bool Shortened(string[] shop, string[] words) => shop.Length > 1 && shop[0].Length > 3
        && words.Any(word => word.Length >= 3 && word.StartsWith(shop[0][..3], StringComparison.Ordinal)
            && shop.Skip(1).Where(branch => branch.Length >= 4).Any(branch => words.Contains(branch)
                || Enumerable.Range(3, Math.Max(0, word.Length - 6)).Any(cut => Alike(branch, word[cut..]))));

    static bool Alike(string a, string b) => a == b && (a.Length >= 3 || a.Any(char.IsDigit))
        || Math.Min(a.Length, b.Length) >= 4 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal));

    // All unlinked receipts take part, so one that is not yet accepted still makes a posting ambiguous.
    public static Dictionary<long, long> Match(IReadOnlyList<MatchReceipt> receipts, IReadOnlyList<MatchPosting> postings)
    {
        var byAmount = postings.ToLookup(p => p.Amount);
        var fits = receipts.Where(r => r.Total != null).ToDictionary(r => r, r => byAmount[-r.Total!.Value]
            .Concat(r.Exact is { } exact ? byAmount[-exact] : [])
            .Where(p => Fits(r, p) && (!r.Rival || NamesShop(r.Merchant, p.Text) != false)).ToList());
        var claims = fits.Values.SelectMany(v => v).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.Count());
        return fits.Where(f => f.Key is { Eligible: true, DirectionUncertain: false } && f.Value.Count == 1 && claims[f.Value[0].Id] == 1)
            .ToDictionary(f => f.Key.Id, f => f.Value[0].Id);
    }
}
