using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

// Upgrade and rollback of the ReceiptPipeline migration with rows already stored.
static class MigrationCheck
{
    // Later migrations only go forward, so the rollback is tried from the last one that can be rolled back.
    const string Before = "PartialImport", Reversible = "AccountNames";

    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Migration check failed: " + check); }

    public static async Task Run()
    {
        var database = "AlfredReceiptMigration_" + Guid.NewGuid().ToString("N");
        await using var db = new AlfredDb(new DbContextOptionsBuilder<AlfredDb>()
            .UseSqlServer($@"Server=(localdb)\MSSQLLocalDB;Database={database};Integrated Security=true").Options);
        var migrator = db.GetService<IMigrator>();
        async Task<long> Scalar(string sql) => (await db.Database.SqlQueryRaw<long>(sql).ToListAsync()).Single();
        Task<long> Kept() => Scalar("SELECT COUNT_BIG(*) AS [Value] FROM Receipt r JOIN ReceiptExtraction e ON e.ExtractionId = r.CurrentExtractionId");
        Task<long> Sequences() => Scalar("SELECT COUNT_BIG(*) AS [Value] FROM sys.sequences WHERE name = N'ReceiptSequence'");
        Task<long> Insert() => Scalar("""
            DECLARE @added TABLE (Id bigint);
            INSERT Receipt (GroupingState, GroupingRevision) OUTPUT inserted.ReceiptId INTO @added VALUES (N'Pending', 1);
            SELECT Id AS [Value] FROM @added
            """);
        try
        {
            await migrator.MigrateAsync(Before);
            // IDs could only be supplied explicitly before the sequence, including the 0 that EF sent.
            await db.Database.ExecuteSqlRawAsync("""
                INSERT Receipt (ReceiptId, GroupingState, GroupingRevision) VALUES (0, N'Pending', 1), (41, N'Pending', 1);
                INSERT ReceiptExtraction (ReceiptId, GroupingRevision, MergeVersion, ReviewState, MergedJson, CreatedUtc)
                    VALUES (0, 1, N'test', N'Pending', N'synthetic', SYSUTCDATETIME()), (41, 1, N'test', N'Pending', N'synthetic', SYSUTCDATETIME());
                UPDATE r SET CurrentExtractionId = e.ExtractionId FROM Receipt r JOIN ReceiptExtraction e ON e.ReceiptId = r.ReceiptId;
                """);

            await migrator.MigrateAsync(Reversible);
            Require(await Insert() == 42 && await Kept() == 2);

            await migrator.MigrateAsync(Before);
            Require(await Kept() == 2 && await Sequences() == 0);
            Require(await Scalar("SELECT COUNT_BIG(*) AS [Value] FROM Receipt") == 3);

            await migrator.MigrateAsync(Reversible);
            Require(await Insert() == 43 && await Kept() == 2);

            // Files that could not be read before are queued again, and earlier readings stay.
            await migrator.MigrateAsync("ReceiptPipeline");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT SourceConnection (Provider, ExternalId, Name, Status) VALUES (N'test', N'x', N'test', N'Connected');
                INSERT ReceiptImage (ConnectionId, FolderId, FileId, Revision, FileName, IsCurrent, Status)
                    SELECT ConnectionId, N'folder', N'file', N'1', N'Stor.heic', 1, N'Unsupported' FROM SourceConnection;
                """);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT ReceiptSubmission (ReceiptImageId, SubmittedUtc) SELECT ReceiptImageId, SYSUTCDATETIME() FROM ReceiptImage;
                """);
            await migrator.MigrateAsync();
            Require(await Scalar("SELECT COUNT_BIG(*) AS [Value] FROM ReceiptImage WHERE Status = N'Pending'") == 1 && await Kept() == 2);
            // Earlier sends do not count as lost readings.
            Require(await Scalar("SELECT COUNT_BIG(*) AS [Value] FROM ReceiptSubmission WHERE Result = N'Read'") == 1);
            // The newest columns are added empty over the rows already stored, and the app's own insert still works.
            var receipt = new Receipt();
            db.Add(receipt);
            await db.SaveChangesAsync();
            Require(receipt.ReceiptId > 43 && await Kept() == 2
                && await Scalar("SELECT COUNT_BIG(*) AS [Value] FROM Receipt WHERE Comment IS NULL") == 5);
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
