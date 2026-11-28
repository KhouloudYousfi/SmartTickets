using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartTickets.Core.DTOs.Analytics;
using SmartTickets.Core.Interfaces;

namespace SmartTickets.Api.Controllers;

[ApiController]
[Route("api/analytics")]
[Authorize]
public sealed class AnalyticsController : ControllerBase
{
    private readonly IAnalyticsService _analyticsService;
    private readonly ISlaRiskTrendService _slaRiskTrendService;

    public AnalyticsController(
        IAnalyticsService analyticsService,
        ISlaRiskTrendService slaRiskTrendService)
    {
        _analyticsService = analyticsService ?? throw new ArgumentNullException(nameof(analyticsService));
        _slaRiskTrendService = slaRiskTrendService ?? throw new ArgumentNullException(nameof(slaRiskTrendService));
    }

    [HttpGet("dashboard")]
    [ProducesResponseType(typeof(AnalyticsDashboardResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AnalyticsDashboardResponse>> GetDashboard(
        [FromQuery] AnalyticsDashboardRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _analyticsService.GetDashboardAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = "InvalidAnalyticsRequest", message = exception.Message });
        }
    }

    [HttpGet("sla-risk-trend")]
    [ProducesResponseType(typeof(SlaRiskTrendResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SlaRiskTrendResponse>> GetSlaRiskTrend(
        CancellationToken cancellationToken)
    {
        return Ok(await _slaRiskTrendService.GetAsync(cancellationToken));
    }
}
