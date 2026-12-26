using Microsoft.AspNetCore.Mvc;
using StockMonitor.Api.Services;

namespace StockMonitor.Api.Controllers;

/// <summary>持仓管理</summary>
[ApiController]
[Route("api/portfolio")]
public class PortfolioController : ControllerBase
{
    private readonly PortfolioService _portfolio;
    public PortfolioController(PortfolioService portfolio) { _portfolio = portfolio; }

    [HttpGet]
    public async Task<ActionResult<PortfolioSummaryDto>> GetSummary(CancellationToken ct)
        => await _portfolio.GetSummaryAsync(ct);

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] AddHoldingRequest req, CancellationToken ct)
    {
        var h = await _portfolio.AddAsync(req.Code, req.BuyDate, req.BuyPrice, req.Shares, req.Reason, req.Note, ct);
        return Ok(h);
    }

    [HttpPost("{id}/close")]
    public async Task<IActionResult> Close(long id, [FromBody] CloseHoldingRequest req, CancellationToken ct)
    {
        var h = await _portfolio.CloseAsync(id, req.SellDate, req.SellPrice, ct);
        return h == null ? NotFound() : Ok(h);
    }

    [HttpPut("{id}/reason")]
    public async Task<IActionResult> UpdateReason(long id, [FromBody] UpdateReasonRequest req, CancellationToken ct)
    {
        var h = await _portfolio.UpdateReasonAsync(id, req.Reason, req.ReasonStatus, ct);
        return h == null ? NotFound() : Ok(h);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => await _portfolio.DeleteAsync(id, ct) ? Ok() : NotFound();
}

public record AddHoldingRequest(string Code, DateTime BuyDate, double BuyPrice, double Shares, string? Reason, string? Note);
public record CloseHoldingRequest(DateTime SellDate, double SellPrice);
public record UpdateReasonRequest(string? Reason, string? ReasonStatus);
