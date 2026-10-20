using BistQuant.Application.DTOs.Auth;
using BistQuant.Application.Services;
using BistQuant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BistQuant.API.Extensions;

public static class AdminBootstrap
{
    public static async Task CreateAsync(IServiceProvider services, IConfiguration configuration)
    {
        var db = services.GetRequiredService<BistQuantDbContext>();
        if (await db.Users.AnyAsync(u => u.Role == "Admin"))
            throw new InvalidOperationException("An administrator already exists; bootstrap refused.");
        var email = configuration["BootstrapAdmin:Email"];
        var password = configuration["BootstrapAdmin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || password.Length < 16)
            throw new InvalidOperationException("Set BootstrapAdmin__Email and BootstrapAdmin__Password (at least 16 characters) for this one-time command.");

        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var auth = services.GetRequiredService<IAuthService>();
            var created = await auth.RegisterAsync(new RegisterRequest(email, password, "Administrator"));
            var user = await db.Users.SingleAsync(u => u.Id == created.UserId);
            user.Role = "Admin";
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });
        services.GetRequiredService<ILoggerFactory>().CreateLogger("AdminBootstrap").LogInformation("First administrator created. Remove bootstrap credentials from the environment.");
    }
}
