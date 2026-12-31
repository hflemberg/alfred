using System.Data;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

// A one-way copy of another Alfred database into LocalDB. The source is only read, inside one snapshot, and the rows
// stream straight into the copy, so no export file exists. A copy that fails leaves the previous copy as it was.
public static class RealCopy
{
    // Not needed to show the data: the keys that protect provider sessions, the sign-in tables, and the Aula session,
    // which must only ever be renewed by one place.
    static readonly Type[] Skipped = [typeof(DataProtectionKey), typeof(AppUser), typeof(ExternalIdentity), typeof(SectionGrant), typeof(AulaConnection)];
    static readonly Type[] TripLogTables = [typeof(Trip), typeof(TripEnd), typeof(KnownPlace), typeof(GeocodeEntry)];
    static readonly Type[] TrainingTables = [typeof(Exercise), typeof(WorkoutTemplate), typeof(TemplateExercise), typeof(Workout), typeof(WorkoutExercise)];
    static readonly Type[] BudgetTables = [typeof(BudgetYear), typeof(BudgetMonth), typeof(BudgetSection), typeof(BudgetCost), typeof(BudgetAmount),
        typeof(BudgetLink), typeof(BudgetSetting)];
    static readonly Type[] ChatTables = [typeof(ChatThread), typeof(ChatMessage)];
    // The bank session and the state of the synchronization are never read.
    static readonly string[] Withheld = ["ProtectedSession", "LeaseId", "LeaseUntilUtc", "NextDueUtc"];

    public static string LocalDatabase(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"\AAlfred[A-Za-z0-9_]{1,60}\z") && name != "AlfredLocal"
            ? $@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true"
            : throw new ArgumentException("The copy needs its own local database whose name starts with Alfred.");

    const string Organised = "AlfredLocalOrganisation";

    // Remembered in the database itself: the owner has arranged groups, names or order in this copy.
    public static async Task MarkOrganised(string database)
    {
        await using var connection = new SqlConnection(LocalDatabase(database));
        await connection.OpenAsync();
        await using var command = new SqlCommand($"IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = N'{Organised}') "
            + $"EXEC sp_addextendedproperty N'{Organised}', N'yes'", connection);
        await command.ExecuteNonQueryAsync();
    }

    // What was arranged locally is set aside before the copy and put back on the same accounts afterwards.
    const string Keep = """
        SELECT AccountGroupId, Name, Position INTO #Group FROM AccountGroup;
        SELECT AccountId, ExternalAccountId, CustomName, AccountGroupId, Position INTO #Account FROM Account;
        """;
    const string PutBack = """
        UPDATE Account SET AccountGroupId = 1;
        DELETE FROM AccountGroup;
        SET IDENTITY_INSERT AccountGroup ON;
        INSERT INTO AccountGroup (AccountGroupId, Name, Position) SELECT AccountGroupId, Name, Position FROM #Group;
        SET IDENTITY_INSERT AccountGroup OFF;
        UPDATE a SET CustomName = k.CustomName, AccountGroupId = k.AccountGroupId, Position = k.Position
            FROM Account a JOIN #Account k ON k.ExternalAccountId = a.ExternalAccountId
            OR (k.AccountId = a.AccountId AND NOT EXISTS (SELECT 1 FROM #Account x WHERE x.ExternalAccountId = a.ExternalAccountId)
                AND NOT EXISTS (SELECT 1 FROM Account y WHERE y.ExternalAccountId = k.ExternalAccountId));
        DROP TABLE #Group, #Account;
        """;

    // Categories and the choices made about them. A receipt line's choice follows the same line, by its text and amount.
    const string KeepCategories = """
        SELECT CategoryId, ParentCategoryId, Name, IsRetired INTO #Category FROM Category;
        SELECT CategoryRuleId, CategoryId, Pattern, Priority, Revision, IsActive, Source INTO #Rule FROM CategoryRule;
        SELECT a.ExternalAccountId, p.ExternalPostingId, p.CategoryId INTO #Choice
            FROM Posting p JOIN Account a ON a.AccountId = p.AccountId WHERE p.ManualCategory = 1;
        SELECT c.ReceiptLineId, l.OriginalText, l.Amount, c.CategoryId, c.Source, c.CreatedUtc, c.IsActive INTO #Line
            FROM LineClassification c JOIN ReceiptLine l ON l.ReceiptLineId = c.ReceiptLineId;
        """;
    // Built-in exercises the owner has renamed, deleted or given another weight choice. The names are the app's own constants.
    static readonly string EditedExercises = "SELECT Name COLLATE Latin1_General_BIN2, Side FROM Exercise WHERE Own = 0 AND Deleted = 0 EXCEPT SELECT Name, Side FROM (VALUES "
        + string.Join(",", TrainingModel.Builtin.Select(x => $"(N'{x.Name}', N'{x.Side}')")) + ") AS seed(Name, Side)";
    const string CategorisedHere = """
        SELECT CASE WHEN EXISTS (SELECT 1 FROM CategoryRule WHERE Source <> N'Builtin')
            OR EXISTS (SELECT 1 FROM Posting WHERE ManualCategory = 1) OR EXISTS (SELECT 1 FROM LineClassification) THEN 1 ELSE 0 END
        """;
    // The local categories and rules replace the source's when choices were made here, or when the source has none.
    static string PutCategoriesBack(bool local) => $"""
        IF {(local ? "1 = 1" : "NOT EXISTS (SELECT 1 FROM Category)")}
        BEGIN
            UPDATE Posting SET CategoryId = NULL, CategoryRuleId = NULL, RuleRevision = NULL, ManualCategory = 0;
            DELETE FROM LineClassification;
            DELETE FROM CategoryRule;
            DELETE FROM Category;
            SET IDENTITY_INSERT Category ON;
            INSERT INTO Category (CategoryId, ParentCategoryId, Name, IsRetired) SELECT CategoryId, ParentCategoryId, Name, IsRetired FROM #Category;
            SET IDENTITY_INSERT Category OFF;
            SET IDENTITY_INSERT CategoryRule ON;
            INSERT INTO CategoryRule (CategoryRuleId, CategoryId, Pattern, Priority, Revision, IsActive, Source)
                SELECT CategoryRuleId, CategoryId, Pattern, Priority, Revision, IsActive, Source FROM #Rule;
            SET IDENTITY_INSERT CategoryRule OFF;
            UPDATE p SET CategoryId = k.CategoryId, ManualCategory = 1 FROM Posting p
                JOIN Account a ON a.AccountId = p.AccountId
                JOIN #Choice k ON k.ExternalAccountId = a.ExternalAccountId AND k.ExternalPostingId = p.ExternalPostingId;
            INSERT INTO LineClassification (ReceiptLineId, CategoryId, Source, CreatedUtc, IsActive)
                SELECT k.ReceiptLineId, k.CategoryId, k.Source, k.CreatedUtc, k.IsActive FROM #Line k
                JOIN ReceiptLine l ON l.ReceiptLineId = k.ReceiptLineId AND l.OriginalText = k.OriginalText
                    AND ISNULL(l.Amount, 0) = ISNULL(k.Amount, 0);
        END
        DROP TABLE #Category, #Rule, #Choice, #Line;
        """;

    // Comments and links written in this copy are set aside and put back: on the same posting by the bank's ids, and on
    // the same receipt by its pictures. What only the source has is taken from there.
    const string KeepNotes = """
        SELECT p.PostingId, a.ExternalAccountId, p.ExternalPostingId, p.Comment, p.LinkedPostingId INTO #Note
            FROM Posting p JOIN Account a ON a.AccountId = p.AccountId WHERE p.Comment IS NOT NULL OR p.LinkedPostingId IS NOT NULL;
        SELECT i.FileId, r.Comment INTO #Written FROM Receipt r JOIN ReceiptImage i ON i.ReceiptId = r.ReceiptId WHERE r.Comment IS NOT NULL;
        SELECT ReceiptLineId, OriginalText, Amount, Comment INTO #LineNote FROM ReceiptLine WHERE Comment IS NOT NULL;
        """;
    const string PutNotesBack = """
        SELECT k.PostingId AS Old, p.PostingId AS New INTO #Map FROM #Note k
            JOIN Posting p ON p.ExternalPostingId = k.ExternalPostingId OR (k.ExternalPostingId IS NULL AND p.ExternalPostingId IS NULL AND p.PostingId = k.PostingId)
            JOIN Account a ON a.AccountId = p.AccountId AND ISNULL(a.ExternalAccountId, N'') = ISNULL(k.ExternalAccountId, N'');
        UPDATE r SET Comment = w.Comment FROM Receipt r JOIN ReceiptImage i ON i.ReceiptId = r.ReceiptId JOIN #Written w ON w.FileId = i.FileId;
        UPDATE l SET Comment = k.Comment FROM ReceiptLine l
            JOIN #LineNote k ON k.ReceiptLineId = l.ReceiptLineId AND k.OriginalText = l.OriginalText AND ISNULL(k.Amount, 0) = ISNULL(l.Amount, 0);
        -- A posting that has a receipt by now has its comment there.
        UPDATE r SET Comment = CASE WHEN r.Comment IS NULL THEN k.Comment
                WHEN CHARINDEX(k.Comment, r.Comment) > 0 THEN r.Comment ELSE r.Comment + NCHAR(10) + k.Comment END
            FROM Receipt r JOIN #Map m ON m.New = r.PostingId JOIN #Note k ON k.PostingId = m.Old WHERE k.Comment IS NOT NULL;
        UPDATE p SET Comment = k.Comment FROM Posting p JOIN #Map m ON m.New = p.PostingId JOIN #Note k ON k.PostingId = m.Old
            WHERE k.Comment IS NOT NULL;
        UPDATE p SET Comment = NULL FROM Posting p WHERE p.Comment IS NOT NULL AND EXISTS (SELECT 1 FROM Receipt r WHERE r.PostingId = p.PostingId);
        -- A link made here replaces what the source says about either of its postings.
        SELECT m.New AS Posting, o.New AS Other INTO #Link FROM #Note k
            JOIN #Map m ON m.Old = k.PostingId JOIN #Map o ON o.Old = k.LinkedPostingId;
        UPDATE Posting SET LinkedPostingId = NULL WHERE PostingId IN (SELECT Posting FROM #Link) OR LinkedPostingId IN (SELECT Posting FROM #Link);
        UPDATE p SET LinkedPostingId = l.Other FROM Posting p JOIN #Link l ON l.Posting = p.PostingId;
        DROP TABLE #Note, #Written, #LineNote, #Map, #Link;
        """;

    // A budget kept in this copy keeps its links and its account: by the bank's ids, as the rows around them are replaced.
    const string KeepBudget = """
        SELECT l.PostingId, l.Year, l.Month, l.BudgetCostId, a.ExternalAccountId, p.ExternalPostingId INTO #Paid
            FROM BudgetLink l JOIN Posting p ON p.PostingId = l.PostingId JOIN Account a ON a.AccountId = p.AccountId;
        SELECT s.AccountId, a.ExternalAccountId INTO #Budgeted FROM BudgetSetting s JOIN Account a ON a.AccountId = s.AccountId;
        DELETE FROM BudgetLink;
        DELETE FROM BudgetSetting;
        """;
    const string PutBudgetBack = """
        INSERT INTO BudgetLink (PostingId, Year, Month, BudgetCostId) SELECT p.PostingId, k.Year, k.Month, k.BudgetCostId FROM #Paid k
            JOIN Posting p ON p.ExternalPostingId = k.ExternalPostingId OR (k.ExternalPostingId IS NULL AND p.ExternalPostingId IS NULL AND p.PostingId = k.PostingId)
            JOIN Account a ON a.AccountId = p.AccountId AND ISNULL(a.ExternalAccountId, N'') = ISNULL(k.ExternalAccountId, N'');
        INSERT INTO BudgetSetting (Id, AccountId) SELECT 1, a.AccountId FROM #Budgeted k
            JOIN Account a ON a.ExternalAccountId = k.ExternalAccountId OR (k.ExternalAccountId IS NULL AND a.ExternalAccountId IS NULL AND a.AccountId = k.AccountId);
        DROP TABLE #Paid, #Budgeted;
        """;

    // Returns the number of rows copied into each table.
    public static async Task<List<(string Table, int Rows)>> Run(string sourceConnection, string? token, string database,
        CancellationToken ct = default)
    {
        var target = LocalDatabase(database);
        var options = new DbContextOptionsBuilder<AlfredDb>().UseSqlServer(target).Options;
        IModel model;
        await using (var db = new AlfredDb(options))
        {
            await db.Database.MigrateAsync(ct);
            model = db.Model;
        }

        await using var source = new SqlConnection(sourceConnection);
        if (token is { Length: > 0 }) source.AccessToken = token;
        await source.OpenAsync(ct);
        await using var read = (SqlTransaction)await source.BeginTransactionAsync(IsolationLevel.Snapshot, ct);
        await using var copy = new SqlConnection(target);
        await copy.OpenAsync(ct);
        await using var write = (SqlTransaction)await copy.BeginTransactionAsync(ct);

        async Task Execute(string sql)
        {
            await using var command = new SqlCommand(sql, copy, write) { CommandTimeout = 600 };
            await command.ExecuteNonQueryAsync(ct);
        }

        bool keep;
        await using (var command = new SqlCommand($"SELECT COUNT(*) FROM sys.extended_properties WHERE class = 0 AND name = N'{Organised}'", copy, write))
            keep = (int)(await command.ExecuteScalarAsync(ct))! > 0;
        if (keep) await Execute(Keep);
        bool categorised;
        await using (var command = new SqlCommand(CategorisedHere, copy, write))
            categorised = (int)(await command.ExecuteScalarAsync(ct))! > 0;
        await Execute(KeepCategories);
        await Execute(KeepNotes);

        // Trips and known places typed in this copy are the owner's only record of them, so a copy that has any keeps
        // them. Otherwise the source's are taken.
        bool logged;
        await using (var command = new SqlCommand("SELECT CASE WHEN EXISTS (SELECT 1 FROM Trip) OR EXISTS (SELECT 1 FROM KnownPlace) THEN 1 ELSE 0 END", copy, write))
            logged = (int)(await command.ExecuteScalarAsync(ct))! > 0;

        // Training typed in this copy is kept in the same way. A source from before the training tables leaves the copy's
        // alone too, as the built-in exercises would otherwise be emptied.
        bool trained;
        await using (var command = new SqlCommand("SELECT CASE WHEN EXISTS (SELECT 1 FROM WorkoutTemplate) OR EXISTS (SELECT 1 FROM Workout) OR EXISTS (SELECT 1 FROM Exercise WHERE Own = 1 OR Deleted = 1) OR EXISTS (" + EditedExercises + ") THEN 1 ELSE 0 END", copy, write))
            trained = (int)(await command.ExecuteScalarAsync(ct))! > 0;
        await using (var command = new SqlCommand("SELECT CASE WHEN OBJECT_ID(N'Exercise') IS NULL THEN 1 ELSE 0 END", source, read))
            trained |= (int)(await command.ExecuteScalarAsync(ct))! > 0;

        // And the budget typed in this copy.
        bool budgeted;
        await using (var command = new SqlCommand("SELECT CASE WHEN EXISTS (SELECT 1 FROM BudgetYear) OR EXISTS (SELECT 1 FROM BudgetSetting) THEN 1 ELSE 0 END", copy, write))
            budgeted = (int)(await command.ExecuteScalarAsync(ct))! > 0;
        if (budgeted) await Execute(KeepBudget);

        // Likewise the chats held in this copy.
        bool chatted;
        await using (var command = new SqlCommand("SELECT CASE WHEN EXISTS (SELECT 1 FROM ChatThread) THEN 1 ELSE 0 END", copy, write))
            chatted = (int)(await command.ExecuteScalarAsync(ct))! > 0;

        var tables = model.GetEntityTypes().Where(t => t.GetTableName() != null && !(logged && TripLogTables.Contains(t.ClrType))
            && !(trained && TrainingTables.Contains(t.ClrType)) && !(chatted && ChatTables.Contains(t.ClrType))
            && !(budgeted && BudgetTables.Contains(t.ClrType))).ToList();
        // Receipts and their readings point at each other, so the keys are checked once everything is in place.
        foreach (var type in tables) await Execute($"ALTER TABLE [{type.GetTableName()}] NOCHECK CONSTRAINT ALL");
        foreach (var type in tables) await Execute($"DELETE FROM [{type.GetTableName()}]");

        var counts = new List<(string, int)>();
        foreach (var type in tables.Where(t => !Skipped.Contains(t.ClrType)))
        {
            var table = type.GetTableName()!;
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = new SqlCommand("SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @table", source, read))
            {
                command.Parameters.AddWithValue("@table", table);
                await using var names = await command.ExecuteReaderAsync(ct);
                while (await names.ReadAsync(ct)) known.Add(names.GetString(0));
            }
            // A source that is a migration behind simply lacks the newest columns. Row versions are made by the copy itself.
            var columns = type.GetProperties().Where(p => !(p.IsConcurrencyToken && p.ValueGenerated == ValueGenerated.OnAddOrUpdate))
                .Select(p => p.GetColumnName(StoreObjectIdentifier.Table(table, type.GetSchema()))!)
                .Where(c => known.Contains(c) && !Withheld.Contains(c)).ToList();
            if (columns.Count == 0) continue;

            await using var select = new SqlCommand($"SELECT {string.Join(",", columns.Select(c => $"[{c}]"))} FROM [{table}]", source, read)
            { CommandTimeout = 600 };
            await using var rows = await select.ExecuteReaderAsync(ct);
            using var bulk = new SqlBulkCopy(copy, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls, write)
            { DestinationTableName = $"[{table}]", BulkCopyTimeout = 600, EnableStreaming = true, BatchSize = 500 };
            foreach (var column in columns) bulk.ColumnMappings.Add(column, column);
            await bulk.WriteToServerAsync(rows, ct);
            counts.Add((table, bulk.RowsCopied));
        }

        if (keep) await Execute(PutBack);
        await Execute(PutCategoriesBack(categorised));
        await Execute(PutNotesBack);
        if (budgeted) await Execute(PutBudgetBack);
        foreach (var type in tables) await Execute($"ALTER TABLE [{type.GetTableName()}] WITH CHECK CHECK CONSTRAINT ALL");
        // Receipts made locally must not collide with copied ones.
        await Execute("""
            DECLARE @next bigint = (SELECT ISNULL(MAX(ReceiptId), 0) + 1 FROM Receipt);
            DECLARE @sql nvarchar(200) = N'ALTER SEQUENCE ReceiptSequence RESTART WITH ' + CAST(@next AS nvarchar(20));
            EXEC (@sql);
            """);
        await write.CommitAsync(ct);
        await read.RollbackAsync(ct);
        return counts;
    }
}
