using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BistQuant.Application.Common.Models;
using BistQuant.Application.DTOs.Auth;
using BistQuant.Application.DTOs.PaperTrading;
using BistQuant.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BistQuant.IntegrationTests;

public class SessionSecurityTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private async Task<(HttpClient Client, AuthResponseDto Auth)> RegisterAsync(bool browser = false)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        if (browser) client.DefaultRequestHeaders.Add("X-Bist-Browser", "1");
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"session_{Guid.NewGuid():N}@example.test", "SessionPassword123!", "Session test"));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponseDto>>())!.Data!;
        if (browser)
        {
            var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(string.Empty, auth.Token);
            client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        }
        else client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth);
    }

    [Fact]
    public async Task ManualScan_DoesNotOverlapWorkerLease()
    {
        var (client, _) = await RegisterAsync();
        using (client)
        {
            var leases = factory.Services.GetRequiredService<BistQuant.Infrastructure.Services.Coordination.DatabaseLeaseProvider>();
            await using var lease = await leases.TryAcquireAsync("market-scan:Daily", CancellationToken.None);
            Assert.NotNull(lease);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/scanner/run?timeframe=Daily", null)).StatusCode);
        }
    }

    [Fact]
    public async Task BrowserCookie_RequiresCustomHeader_AndLogoutRevokesReplay()
    {
        var (client, _) = await RegisterAsync(true);
        using (client)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
            client.DefaultRequestHeaders.Remove("X-Bist-Browser");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
            client.DefaultRequestHeaders.Add("X-Bist-Browser", "1");
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisabledOrRoleChangedUser_CannotReuseIssuedToken(bool disable)
    {
        var (client, auth) = await RegisterAsync();
        using (client)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BistQuantDbContext>();
            if (disable) await db.Users.Where(u => u.Id == auth.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));
            else await db.Users.Where(u => u.Id == auth.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, "Admin"));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        }
    }

    [Fact]
    public async Task ConcurrentPortfolioRequests_ReturnOnePortfolioPerKind()
    {
        var (client, _) = await RegisterAsync();
        using (client)
        {
            foreach (var endpoint in new[] { "/api/paper-portfolios", "/api/paper-portfolios/forward-test" })
            {
                var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                    client.GetFromJsonAsync<ApiResponse<PaperPortfolioDto>>(endpoint)));
                Assert.Single(results.Select(r => r!.Data!.Id).Distinct());
            }
        }
    }
}
