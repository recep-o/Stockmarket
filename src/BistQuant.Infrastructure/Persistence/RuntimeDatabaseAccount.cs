using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;

namespace BistQuant.Infrastructure.Persistence;

public static class RuntimeDatabaseAccount
{
    // Only the explicitly invoked migration process receives the administrative connection.
    public static async Task ProvisionAsync(BistQuantDbContext db, string? password)
    {
        if (string.IsNullOrEmpty(password) || !db.Database.IsSqlServer()) return;
        if (password.Length < 16 || password.Length > 128)
            throw new ArgumentException("Runtime database password must contain 16–128 characters.");
        const string sql = """
            DECLARE @statement nvarchar(max);
            IF SUSER_ID(N'bistquant_app') IS NULL
                SET @statement = N'CREATE LOGIN [bistquant_app] WITH PASSWORD = ' + QUOTENAME(@password, '''') + N', CHECK_POLICY = ON';
            ELSE
                SET @statement = N'ALTER LOGIN [bistquant_app] WITH PASSWORD = ' + QUOTENAME(@password, '''');
            EXEC (@statement);
            IF USER_ID(N'bistquant_app') IS NULL CREATE USER [bistquant_app] FOR LOGIN [bistquant_app];
            GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO [bistquant_app];
            """;
        await db.Database.ExecuteSqlRawAsync(sql, new SqlParameter("@password", password));
    }
}
