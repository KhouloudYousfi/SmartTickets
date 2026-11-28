using SmartTickets.Core.DTOs.SlaPrediction;

namespace SmartTickets.Core.Interfaces;

public interface ISlaPredictionDashboardService
{
    Task<SlaPredictionDashboardResponse> GetAsync(
        SlaRiskTicketQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<CriticalPriorityNotificationsResponse> GetCriticalPriorityNotificationsAsync(
        DateTimeOffset weekStartUtc,
        CancellationToken cancellationToken = default);
}
