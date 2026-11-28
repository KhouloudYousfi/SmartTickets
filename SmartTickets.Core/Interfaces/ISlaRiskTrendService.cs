using SmartTickets.Core.DTOs.Analytics;

namespace SmartTickets.Core.Interfaces;

public interface ISlaRiskTrendService
{
    Task<SlaRiskTrendResponse> GetAsync(CancellationToken cancellationToken = default);
}
