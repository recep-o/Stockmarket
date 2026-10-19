using BistQuant.Application.Common.Models;
using BistQuant.Application.DTOs.Backtests;
using BistQuant.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using BistQuant.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BistQuant.API.Controllers;

[ApiController]
[Authorize]
[Route("api/backtests")]
public class BacktestController : ControllerBase
{
    private readonly IBacktestEngine _backtestEngine;
    private readonly IApplicationDbContext _context;
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public BacktestController(IBacktestEngine backtestEngine, IApplicationDbContext context)
    {
        _backtestEngine = backtestEngine;
        _context = context;
    }

    [Authorize]
    [HttpPost]
    public async Task<ActionResult<ApiResponse<BacktestRunDto>>> RunBacktest(
        [FromBody] BacktestRunRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _backtestEngine.RunBacktestAsync(request, cancellationToken, UserId);
        return Ok(ApiResponse<BacktestRunDto>.Ok(result, "Backtest completed successfully."));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<BacktestRunDto>>> GetBacktest(long id, CancellationToken cancellationToken = default)
    {
        if (!await _context.BacktestRuns.AnyAsync(r => r.Id == id && r.UserId == UserId, cancellationToken)) return NotFound();
        var result = await _backtestEngine.GetBacktestByIdAsync(id, cancellationToken);
        if (result == null)
        {
            return NotFound(ApiResponse<BacktestRunDto>.Fail($"Backtest run {id} was not found."));
        }
        return Ok(ApiResponse<BacktestRunDto>.Ok(result));
    }

    [HttpGet("{id}/trades")]
    public async Task<ActionResult<ApiResponse<List<BacktestTradeDto>>>> GetBacktestTrades(long id, CancellationToken cancellationToken = default)
    {
        if (!await _context.BacktestRuns.AnyAsync(r => r.Id == id && r.UserId == UserId, cancellationToken)) return NotFound();
        var trades = await _backtestEngine.GetBacktestTradesAsync(id, cancellationToken);
        return Ok(ApiResponse<List<BacktestTradeDto>>.Ok(trades));
    }
}
