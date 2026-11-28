using SmartTickets.Core.DTOs.Satisfaction;

namespace SmartTickets.Core.Interfaces;

public interface ISatisfactionDashboardService
{
    Task<SatisfactionDashboardResponse> GetAsync(
        SatisfactionTicketQuery? query = null,
        CancellationToken cancellationToken = default);
}
