using SmartTickets.Core.DTOs.Analytics;

namespace SmartTickets.Core.Interfaces;

public interface IAnalyticsService
{
    Task<AnalyticsDashboardResponse> GetDashboardAsync(
        AnalyticsDashboardRequest request,
        CancellationToken cancellationToken = default);
}
