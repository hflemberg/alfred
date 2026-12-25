// Pure grouping, overlap and matching rules. Synthetic readings only.
static class GroupingChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Grouping check failed: " + check); }

    static readonly DateOnly Day = new(2026, 1, 5);
    static ReadLine L(string text, decimal? amount) => new(text, 1, amount, amount);
    static PhotoReading Photo(long id, string? merchant, DateOnly? date, decimal? total, params ReadLine[] lines) =>
        new(id, merchant, date, total, total == null ? null : "DKK", 0.95m, [.. lines]);
    static PhotoReading Top(long id = 1) => Photo(id, "Testmarkedet", Day, null, L("Havregryn", 10), L("Banan", 8), L("Ost", 32));
    static PhotoReading Bottom(long id = 2) => Photo(id, null, null, 65, L("Banan", 8), L("Ost", 32), L("Te", 15));
    static PhotoReading Whole(long id, decimal total = 37.5m) => Photo(id, "Testkøbmanden", Day, total, L("Mælk", total - 25), L("Rugbrød", 25));
    static string Shape(List<ProposedReceipt> proposals) => string.Join(" ", proposals.OrderBy(p => p.Images.Min())
        .Select(p => string.Join("+", p.Images) + (p.Accepted ? "" : ":" + p.Hold)));
    static string Group(params PhotoReading[] photos) => Shape(ReceiptGrouping.Group(photos));

    public static void Run()
    {
        // One complete photo stands alone. Its lines must add up, even for one photo.
        Require(Group(Whole(1)) == "1");
        Require(Group(Photo(1, "Butik", Day, 100, L("Kage", 40))) == "1:Sum");
        Require(Group(Photo(1, null, Day, 40, L("Kage", 40))) == "1:Incomplete");
        Require(Group(Whole(1) with { Confidence = 0.6m }) == "1:Uncertain");
        Require(Group(Whole(1) with { Truncated = true }) == "1:Truncated");

        // Overlap is found from the lines, whatever order the files arrived in.
        Require(Group(Bottom(1), Top(2)) == "2+1");
        var merged = ReceiptGrouping.Merge([Top(), Bottom()]);
        Require(merged is { Merchant: "Testmarkedet", Total: 65, Currency: "DKK", LinesAddUp: true } && merged.Date == Day);
        Require(string.Join(",", merged.Lines.Select(l => l.Line.Text)) == "Havregryn,Banan,Ost,Te");
        Require(string.Join(",", merged.Lines[1].Sources.Select(s => s.ImageId + "/" + s.Line)) == "1/2,2/1");

        // Three photos of one long receipt.
        Require(Group(
            Photo(1, "Butik", Day, null, L("A", 1), L("B", 2), L("C", 3)),
            Photo(2, null, null, null, L("B", 2), L("C", 3), L("D", 4), L("E", 5)),
            Photo(3, null, null, 21, L("D", 4), L("E", 5), L("F", 6))) == "1+2+3");

        // Two equal purchases on one photo stay two lines.
        Require(ReceiptGrouping.Merge([Photo(1, "B", Day, 20, L("Kaffe", 10), L("Kaffe", 10))]).Lines.Count == 2);

        // One shared line, or none, is not proof. Neither is a pair that does not add up.
        Require(Group(Photo(1, "B", Day, null, L("A", 1), L("B", 2)), Photo(2, null, null, 6, L("B", 2), L("C", 3))) == "1:Incomplete 2:Incomplete");
        Require(Group(Top(), Bottom() with { Total = 99 }) == "1+2:Sum");
        // Different stores or dates never merge.
        Require(Group(Top(), Bottom() with { Merchant = "Anden butik" }) == "1:Incomplete 2:Incomplete");
        Require(Group(Top(), Bottom() with { Date = Day.AddDays(1) }) == "1:Incomplete 2:Incomplete");
        // Two possible continuations: the owner decides.
        Require(Group(Top(1), Bottom(2), Bottom(3)) == "1:Ambiguous 2:Ambiguous 3:Ambiguous");
        // The same purchase photographed twice, in one round or later.
        Require(Group(Whole(1), Whole(2)) == "1:Ambiguous 2:Ambiguous");
        var one = Photo(1, "Kiosk", Day, 10, L("Kaffe", 10));
        Require(Group(one, one with { ImageId = 2 }) == "1:Duplicate 2:Duplicate");
        Require(Shape(ReceiptGrouping.Group([one with { ImageId = 2 }], [ReceiptGrouping.Merge([one])])) == "2:Duplicate");
        // A document is one purchase on its own and is never chained with photos.
        Require(Group(Top(1), Bottom(2) with { Document = true }) == "1:Incomplete 2:Incomplete");

        Matching();
    }

    static void Matching()
    {
        static MatchReceipt R(long id, decimal total, bool eligible = true, bool directionUncertain = false, string? currency = "DKK") =>
            new(id, Day, total, currency, directionUncertain, eligible);
        static MatchPosting P(long id, decimal amount, int days = 0, string currency = "DKK") => new(id, Day.AddDays(days), amount, currency);
        static string Match(MatchReceipt[] receipts, params MatchPosting[] postings) =>
            string.Join(" ", ReceiptMatching.Match(receipts, postings).OrderBy(m => m.Key).Select(m => m.Key + ">" + m.Value));

        Require(ReceiptMatching.DaysAfter == 4);
        Require(Match([R(1, 65)], P(10, -65)) == "1>10");
        Require(Match([R(1, 65)], P(10, -65, 4)) == "1>10");
        Require(Match([R(1, 65)], P(10, -65, 5)) == "" && Match([R(1, 65)], P(10, -65, -1)) == "");
        Require(Match([R(1, 65)], P(10, 65)) == "" && Match([R(1, 65)], P(10, -65.5m)) == "");
        Require(Match([R(1, 65)], P(10, -65, currency: "EUR")) == "" && Match([R(1, 65, currency: null)], P(10, -65)) == "1>10");
        // A refund is a deposit of the same size.
        Require(Match([R(1, -65)], P(10, 65), P(11, -65)) == "1>10");
        // A refund word with a positive total leaves the direction open.
        Require(Match([R(1, 65, directionUncertain: true)], P(10, -65)) == "");
        // Ambiguity on either side means no link, also when the rival receipt is not accepted yet.
        Require(Match([R(1, 65)], P(10, -65), P(11, -65, 1)) == "");
        Require(Match([R(1, 65), R(2, 65)], P(10, -65)) == "");
        Require(Match([R(1, 65), R(2, 65, eligible: false)], P(10, -65)) == "");
        Require(ReceiptMatching.RefundWords("KREDITNOTA 12") && ReceiptMatching.RefundWords("Refusion"));
        Require(!ReceiptMatching.RefundWords("Byttepenge retur 5,00\n14 dages returret\nReturpant"));
    }
}
