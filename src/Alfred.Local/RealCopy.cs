using System.Data;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

// A one-way copy of another Alfred database into LocalDB. The source is only read, inside one snapshot, and the rows
// stream straight into the copy, so no export file exists. A copy that fails leaves the previous copy as it was.
public static class RealCopy
{
    // Not needed to show the data: the keys that protect provider sessions, and the sign-in tables.
    static readonly Type[] Skipped = [typeof(DataProtectionKey), typeof(AppUser), typeof(ExternalIdentity), typeof(SectionGrant)];
    // The bank session and the state of the synchronization are never read.
    static readonly string[] Withheld = ["ProtectedSession", "LeaseId", "LeaseUntilUtc", "NextDueUtc"];

    public static string LocalDatabase(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"\AAlfred[A-Za-z0-9_]{1,60}\z") && name != "AlfredLocal"
            ? $@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true"
            : throw new ArgumentException("The copy needs its own local database whose name starts with Alfred.");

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

        var tables = model.GetEntityTypes().Where(t => t.GetTableName() != null).ToList();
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
            var columns = type.GetProperties().Where(p => !p.IsConcurrencyToken)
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
