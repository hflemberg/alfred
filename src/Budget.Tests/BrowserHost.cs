using Microsoft.EntityFrameworkCore;

// Økonomi and Indstillinger over a throwaway LocalDB database.
static class BrowserHost
{
    public static async Task Run(string connection, string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
        builder.Configuration["Alfred:Database"] = connection;
        builder.Services.AddAlfredData(builder.Configuration, cloud: false);
        var app = builder.Build();
        app.UseOwnerGuard(azure: false, local: true, owner: null);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }
        var bank = app.MapBankRoutes();
        app.MapSections(bank.Notice, null, bank.Settings);
        // Only here: each browser test starts from the same synthetic accounts, without a budget.
        app.MapPost("/test/reset", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await db.BudgetLinks.ExecuteDeleteAsync(ct);
            await db.BudgetSuppressed.ExecuteDeleteAsync(ct);
            await db.BudgetLocks.ExecuteDeleteAsync(ct);
            await db.BudgetSettings.ExecuteDeleteAsync(ct);
            await db.BudgetAmounts.ExecuteDeleteAsync(ct);
            await db.BudgetCosts.Where(x => x.ParentCostId != null).ExecuteDeleteAsync(ct);
            await db.BudgetCosts.ExecuteDeleteAsync(ct);
            await db.BudgetSections.ExecuteDeleteAsync(ct);
            await db.BudgetMonths.ExecuteDeleteAsync(ct);
            await db.BudgetYears.ExecuteDeleteAsync(ct);
            await db.Postings.ExecuteDeleteAsync(ct);
            await db.Accounts.ExecuteDeleteAsync(ct);
            await Synthetic.Seed(factory);
        });
        await app.RunAsync("http://127.0.0.1:53261");
    }
}

static class Synthetic
{
    // A budget account with four made-up postings around May 2026 and one on another account.
    public static async Task<(long Budget, long Salary, long[] Postings)> Seed(IDbContextFactory<AlfredDb> factory)
    {
        await using var db = await factory.CreateDbContextAsync();
        var budget = db.Accounts.Add(new() { Name = "Budget" }).Entity;
        var salary = db.Accounts.Add(new() { Name = "Løn" }).Entity;
        await db.SaveChangesAsync();
        Posting Row(Account account, int month, int day, string text, decimal amount) =>
            db.Postings.Add(new() { AccountId = account.AccountId, BookingDate = new(2026, month, day), Description = text, Amount = amount }).Entity;
        Posting[] rows = [Row(budget, 5, 1, "Testudlejer husleje", -150), Row(budget, 5, 4, "Testnet abonnement", -299),
            Row(budget, 4, 30, "Overførsel til budget", 500), Row(budget, 1, 12, "Testmarked", -42), Row(salary, 5, 6, "Testløn", 1000)];
        foreach (var row in rows) await db.SaveChangesAsync();
        return (budget.AccountId, salary.AccountId, [.. rows.Select(r => r.PostingId)]);
    }
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 5, 15, 8, 0, 0, TimeSpan.Zero);
}
