using Azure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

public static class DataSetup
{
    // Alfred only runs with a database.
    public static void AddAlfredData(this IServiceCollection services, IConfiguration config, bool cloud)
    {
        var connection = config["Alfred:Database"];
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("Alfred:Database is required. Alfred only runs with a database.");
        services.AddDbContextFactory<AlfredDb>(o => o.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));
        var protection = services.AddDataProtection().SetApplicationName("Alfred").PersistKeysToDbContext<AlfredDb>();
        if (Uri.TryCreate(config["Alfred:DataProtectionKey"], UriKind.Absolute, out var key))
            protection.ProtectKeysWithAzureKeyVault(key, new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));
        else if (!cloud && OperatingSystem.IsWindows())
            protection.ProtectKeysWithDpapi();
        else
            throw new InvalidOperationException("Alfred:DataProtectionKey is required to store provider sessions.");
    }

    // What the app identity may do with data. The name must already be quoted.
    public static string Access(string quoted) => $"""
        ALTER ROLE db_datareader ADD MEMBER {quoted};
        ALTER ROLE db_datawriter ADD MEMBER {quoted};
        """;

    // Run by the deployment operator, never by the web app: applies migrations and grants the app identity data access.
    public static async Task Migrate(IConfiguration config)
    {
        var connection = config["Alfred:Database"] ?? throw new InvalidOperationException("Set Alfred:Database.");
        await using var sqlConnection = new SqlConnection(connection);
        // The operator passes a short-lived Azure CLI token; LocalDB uses integrated security.
        if (Environment.GetEnvironmentVariable("ALFRED_SQL_TOKEN") is { Length: > 0 } token) sqlConnection.AccessToken = token;
        await using var db = new AlfredDb(new DbContextOptionsBuilder<AlfredDb>()
            .UseSqlServer(sqlConnection, sql => sql.EnableRetryOnFailure()).Options);
        await db.Database.MigrateAsync();
        Console.WriteLine("Migrations applied.");
        var name = config["runtime-user"];
        if (string.IsNullOrEmpty(name)) return;
        // SID from the identity's application ID avoids a directory lookup by the SQL server.
        var sid = "0x" + Convert.ToHexString(Guid.Parse(config["runtime-client-id"]!).ToByteArray());
        var quoted = new SqlCommandBuilder().QuoteIdentifier(name);
        var literal = "N'" + name.Replace("'", "''") + "'";
        var sql = $"""
            IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = {literal} AND sid <> {sid}) DROP USER {quoted};
            IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = {literal}) CREATE USER {quoted} WITH SID = {sid}, TYPE = E;
            {Access(quoted)}
            """;
        await db.Database.ExecuteSqlRawAsync(sql);
        Console.WriteLine("Runtime user ready.");
    }
}
