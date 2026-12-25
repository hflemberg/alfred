using Microsoft.EntityFrameworkCore;

// Made-up accounts, postings and one matched receipt around 16 December 2026.
static class SyntheticSpending
{
    public const string Folder = "folder";

    public static async Task Seed(AlfredDb db)
    {
        var bank = new SourceConnection { Provider = "synthetic", ExternalId = "bank", Name = "Testbank" };
        var drive = new SourceConnection { Provider = "synthetic", ExternalId = "drive", Name = "Testmappe" };
        db.AddRange(bank, drive);
        await db.SaveChangesAsync();
        var accounts = new[] { "Mad & husholdning", "Budget", "Diverse", "Løn" }.Select((name, i) => new Account
        { ConnectionId = bank.ConnectionId, ExternalAccountId = "a" + i, Name = name, Position = i, Balance = 1000 }).ToList();
        db.AddRange(accounts);
        await db.SaveChangesAsync();
        var (food, budget, other, pay) = (accounts[0], accounts[1], accounts[2], accounts[3]);
        var number = 0;
        Posting Add(Account account, int month, int day, decimal amount, string text)
        {
            var posting = new Posting { AccountId = account.AccountId, ExternalPostingId = "p" + ++number,
                BookingDate = new DateOnly(2026, month, day), Amount = amount, Description = text };
            db.Add(posting);
            return posting;
        }
        var receipt = Add(food, 12, 15, -100, "Debitcard DK NETTO TESTBY");
        Add(food, 12, 10, -250, "DK           FOETEX TESTBY 123");
        Add(food, 12, 9, -90, "Debitcard DK MCDTESTBY");
        Add(food, 11, 12, -80, "DK           NETTO TESTBY");
        Add(budget, 12, 1, -5000, "BS TOTALKREDIT A/S");
        Add(budget, 11, 2, -5000, "BS TOTALKREDIT A/S");
        Add(other, 12, 5, -400, "DK           CIRCLE K TESTBY");
        Add(other, 12, 4, -200, "DK           MAGASIN TESTBY");
        Add(other, 12, 14, 50, "DK           MAGASIN TESTBY");
        Add(other, 12, 8, -210, "MobilePay: Person A");
        Add(other, 12, 12, -190, "MobilePay: Person A");
        // Left out: a named transfer, a pair between own accounts, and income.
        Add(budget, 12, 2, -3000, "Til Budget");
        Add(pay, 12, 3, -700, "Flytning 1");
        Add(other, 12, 3, 700, "Flytning 2");
        Add(pay, 12, 1, 30000, "Lønoverførsel");
        Add(pay, 12, 7, 120, "Ukendt indbetaling");
        await db.SaveChangesAsync();

        var document = new Receipt { GroupingState = "Auto", PostingId = receipt.PostingId, MatchState = "Auto" };
        db.Add(document);
        await db.SaveChangesAsync();
        db.Add(new ReceiptImage { ConnectionId = drive.ConnectionId, FolderId = Folder, FileId = "f1", Revision = "1",
            FileName = "Netto.png", Status = "Read", ReceiptId = document.ReceiptId, Position = 1 });
        var reading = new ReceiptExtraction { ReceiptId = document.ReceiptId, GroupingRevision = 1, MergeVersion = "single-1",
            ReviewState = "Confirmed", MergedJson = "{}", Merchant = "Netto", PurchaseDate = new(2026, 12, 15), Total = 100, Currency = "DKK" };
        db.Add(reading);
        await db.SaveChangesAsync();
        db.AddRange(new ReceiptLine { ExtractionId = reading.ExtractionId, Position = 1, OriginalText = "Rugbrød", Amount = 70 },
            new ReceiptLine { ExtractionId = reading.ExtractionId, Position = 2, OriginalText = "Opvaskemiddel", Amount = 30 });
        await db.SaveChangesAsync();
    }

    public static async Task Clear(AlfredDb db)
    {
        await db.LineClassifications.ExecuteDeleteAsync();
        await db.ReceiptLines.ExecuteDeleteAsync();
        await db.Receipts.ExecuteUpdateAsync(u => u.SetProperty(r => r.CurrentExtractionId, (long?)null));
        await db.ReceiptExtractions.ExecuteDeleteAsync();
        await db.ReceiptImages.ExecuteDeleteAsync();
        await db.Receipts.ExecuteDeleteAsync();
        await db.Postings.ExecuteDeleteAsync();
        await db.CategoryRules.Where(r => r.Source != CategoryRule.Builtin).ExecuteDeleteAsync();
        await db.Accounts.ExecuteDeleteAsync();
        await db.SourceConnections.ExecuteDeleteAsync();
    }
}
