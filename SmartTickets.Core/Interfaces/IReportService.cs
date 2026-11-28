using SmartTickets.Core.DTOs.Analytics;
using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Core.Interfaces;

public interface IReportService
{
    Task<ReportResponseDto> GetReportAsync(
        ReportRequestDto request,
        CancellationToken cancellationToken = default);

    Task<ReportPredictiveSlaDto> GetSlaRiskTicketsAsync(
        ReportRequestDto request,
        CancellationToken cancellationToken = default);
}

public interface IReportDataQueryService
{
    Task<ReportDataContext> GetSnapshotAsync(
        ReportRequestDto request,
        DateTime referenceTime,
        CancellationToken cancellationToken = default);

    Task<AnalyticsReportSummaryDto> GetAnalyticsSummaryAsync(
        ReportRequestDto request,
        DateTime referenceTime,
        CancellationToken cancellationToken = default);
}
