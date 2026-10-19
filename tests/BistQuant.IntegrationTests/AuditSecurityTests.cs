using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BistQuant.Application.Common.Models;
using BistQuant.Application.DTOs.Auth;
using BistQuant.Application.DTOs.Backtests;
using BistQuant.Application.DTOs.PaperTrading;
using BistQuant.Domain.Enums;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BistQuant.IntegrationTests;

public class AuditSecurityTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public AuditSecurityTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private async Task<HttpClient> UserAsync()
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest($"audit_{Guid.NewGuid():N}@example.test", "TestPassword123!", "Audit"));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponseDto>>())!.Data!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    private static async Task<PaperPortfolioDto> PortfolioAsync(HttpClient client, bool forward = false) =>
        (await client.GetFromJsonAsync<ApiResponse<PaperPortfolioDto>>(forward ? "/api/paper-portfolios/forward-test" : "/api/paper-portfolios"))!.Data!;

    [Fact]
    public async Task ForwardPortfolios_ArePrivate_AndSeparateFromManualPortfolios()
    {
        using var a = await UserAsync();
        using var b = await UserAsync();
        var forwardA = await PortfolioAsync(a, true);
        var forwardB = await PortfolioAsync(b, true);
        Assert.NotEqual(forwardA.Id, forwardB.Id);
        Assert.NotEqual(forwardA.UserId, forwardB.UserId);
        Assert.NotEqual(forwardA.Id, (await PortfolioAsync(a)).Id);
        Assert.False((await b.GetAsync($"/api/paper-portfolios/{forwardA.Id}/positions")).IsSuccessStatusCode);
        var response = await a.PostAsJsonAsync("/api/paper-portfolios/orders", new CreatePaperOrderRequest(forwardA.Id, "ASELS", OrderSide.Buy, OrderType.Market, 1));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(0)]
    [InlineData(0.5)]
    public async Task InvalidQuantities_DoNotChangeCash(decimal quantity)
    {
        using var client = await UserAsync();
        var before = await PortfolioAsync(client);
        var response = await client.PostAsJsonAsync("/api/paper-portfolios/orders", new CreatePaperOrderRequest(before.Id, "ASELS", OrderSide.Buy, OrderType.Market, quantity));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before.CashBalance, (await PortfolioAsync(client)).CashBalance);
    }

    [Fact]
    public async Task IdempotencyKey_CannotBeReusedWithDifferentQuantity()
    {
        using var client = await UserAsync();
        var portfolio = await PortfolioAsync(client);
        var request = new CreatePaperOrderRequest(portfolio.Id, "ASELS", OrderSide.Buy, OrderType.Market, 1, ClientOrderId: "same-key");
        (await client.PostAsJsonAsync("/api/paper-portfolios/orders", request)).EnsureSuccessStatusCode();
        var cash = (await PortfolioAsync(client)).CashBalance;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/paper-portfolios/orders", request with { Quantity = 2 })).StatusCode);
        Assert.Equal(cash, (await PortfolioAsync(client)).CashBalance);
    }

    [Fact]
    public async Task BacktestResults_AreOwnerOnly()
    {
        using var a = await UserAsync();
        using var b = await UserAsync();
        var response = await a.PostAsJsonAsync("/api/backtests", new BacktestRunRequest(null, "THYAO", Timeframe.Daily, InitialCapital: 100000m, CommissionRate: 0.0015m, SlippageRate: 0.001m));
        response.EnsureSuccessStatusCode();
        var run = (await response.Content.ReadFromJsonAsync<ApiResponse<BacktestRunDto>>())!.Data!;
        foreach (var suffix in new[] { "", "/trades" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/backtests/{run.Id}{suffix}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/api/backtests/{run.Id}{suffix}")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync($"/api/backtests/{run.Id}{suffix}")).StatusCode);
        }
    }
}
