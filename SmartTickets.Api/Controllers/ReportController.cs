using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Interfaces;

namespace SmartTickets.Api.Controllers;

[ApiController]
[Route("api/report")]
[Authorize]
public sealed class ReportController : ControllerBase
{
    private readonly IReportService _reportService;

    public ReportController(IReportService reportService)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
    }

    [HttpGet]
    [ProducesResponseType(typeof(ReportResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ReportResponseDto>> GetReport(
        [FromQuery] ReportRequestDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _reportService.GetReportAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = "InvalidReportRequest", message = exception.Message });
        }
    }

    [HttpGet("risk-tickets")]
    [ProducesResponseType(typeof(ReportPredictiveSlaDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ReportPredictiveSlaDto>> GetSlaRiskTickets(
        [FromQuery] ReportRequestDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _reportService.GetSlaRiskTicketsAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = "InvalidReportRequest", message = exception.Message });
        }
    }
}
