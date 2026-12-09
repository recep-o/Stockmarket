using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BistQuant.Application.Common.Interfaces;
using BistQuant.Application.Common.Models;
using BistQuant.Application.DTOs.Auth;
using BistQuant.Application.DTOs.Backtests;
using BistQuant.Application.DTOs.PaperTrading;
using BistQuant.Application.DTOs.Strategies;
using BistQuant.Application.Services;
using BistQuant.Domain.Enums;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BistQuant.IntegrationTests;

/// <summary>
/// Regression tests for cross-user access: backtests must respect strategy ownership and only be
/// readable by their owner (or an admin); the forward-test portfolio must never resolve to another user's.
/// </summary>
public class BacktestAndForwardTestAuthorizationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public BacktestAndForwardTestAuthorizationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    private async Task<(HttpClient client, long userId)> CreateAuthenticatedClientAsync()
    {
        var client = _factory.CreateClient();
        var email = $"authz_{Guid.NewGuid():N}@test.com";
        var regResp = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, "Pass12345!", "Authz User"));
        var regData = await regResp.Content.ReadFromJsonAsync<ApiResponse<AuthResponseDto>>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", regData!.Data!.Token);
        return (client, regData.Data.UserId);
    }

    private static async Task<int> CreatePrivateStrategyAsync(HttpClient owner)
    {
        var request = new CreateStrategyRequest(
            Name: $"Private Alpha {Guid.NewGuid():N}",
            Description: "Owner-only strategy",
            StrategyType: "Momentum",
            Timeframe: Timeframe.Daily,
            Rules: new List<StrategyRuleDto>
            {
                new(0, "RSI", RuleOperator.GreaterThan, 50, null, null, 25, "Default", true)
            });

        var resp = await owner.PostAsJsonAsync("/api/strategies", request);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var created = await resp.Content.ReadFromJsonAsync<ApiResponse<StrategyDto>>();
        return created!.Data!.Id;
    }

    [Fact]
    public async Task RunBacktest_WithAnotherUsersPrivateStrategy_MustReturn404()
    {
        var (ownerClient, _) = await CreateAuthenticatedClientAsync();
        var (otherClient, _) = await CreateAuthenticatedClientAsync();
        var strategyId = await CreatePrivateStrategyAsync(ownerClient);

        var request = new BacktestRunRequest(StrategyId: strategyId, Symbol: "THYAO");

        var otherResp = await otherClient.PostAsJsonAsync("/api/backtests", request);
        Assert.Equal(HttpStatusCode.NotFound, otherResp.StatusCode);

        var ownerResp = await ownerClient.PostAsJsonAsync("/api/backtests", request);
        Assert.True(ownerResp.IsSuccessStatusCode, await ownerResp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task RunBacktest_WithoutStrategyId_MustNotPickAnotherUsersPrivateStrategy()
    {
        var (ownerClient, _) = await CreateAuthenticatedClientAsync();
        var (otherClient, _) = await CreateAuthenticatedClientAsync();
        var privateStrategyId = await CreatePrivateStrategyAsync(ownerClient);

        var resp = await otherClient.PostAsJsonAsync("/api/backtests", new BacktestRunRequest(StrategyId: null, Symbol: "THYAO"));
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
        var run = await resp.Content.ReadFromJsonAsync<ApiResponse<BacktestRunDto>>();
        Assert.NotEqual(privateStrategyId, run!.Data!.StrategyId);
    }

    [Fact]
    public async Task BacktestResults_AreVisibleToOwnerOnly()
    {
        var (ownerClient, _) = await CreateAuthenticatedClientAsync();
        var (otherClient, _) = await CreateAuthenticatedClientAsync();
        var anonymousClient = _factory.CreateClient();

        var runResp = await ownerClient.PostAsJsonAsync("/api/backtests", new BacktestRunRequest(StrategyId: null, Symbol: "THYAO"));
        Assert.True(runResp.IsSuccessStatusCode, await runResp.Content.ReadAsStringAsync());
        var runId = (await runResp.Content.ReadFromJsonAsync<ApiResponse<BacktestRunDto>>())!.Data!.Id;

        Assert.Equal(HttpStatusCode.OK, (await ownerClient.GetAsync($"/api/backtests/{runId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.GetAsync($"/api/backtests/{runId}/trades")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync($"/api/backtests/{runId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync($"/api/backtests/{runId}/trades")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymousClient.GetAsync($"/api/backtests/{runId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymousClient.GetAsync($"/api/backtests/{runId}/trades")).StatusCode);
    }

    [Fact]
    public async Task ForwardTestPortfolio_MustNeverResolveToAnotherUsersPortfolio()
    {
        // Make sure the seeded admin (historically user #1, which was special-cased) owns a forward-test portfolio.
        long adminId;
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var paper = scope.ServiceProvider.GetRequiredService<IPaperTradingService>();
            adminId = await context.Users.Where(u => u.Role == "Admin").OrderBy(u => u.Id).Select(u => u.Id).FirstAsync();
            await paper.GetOrCreateForwardTestPortfolioAsync(adminId);
        }

        var (client, userId) = await CreateAuthenticatedClientAsync();
        var resp = await client.GetAsync("/api/paper-portfolios/forward-test");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var portfolio = await resp.Content.ReadFromJsonAsync<ApiResponse<PaperPortfolioDto>>();

        Assert.NotEqual(adminId, userId);
        Assert.Equal(userId, portfolio!.Data!.UserId);
    }
}
