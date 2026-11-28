using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Core.Interfaces;

public interface IReportNarrativeCoverageValidator
{
    IReadOnlyList<string> Validate(ReportResponseDto report, ReportNarrativeContextDto context);
}
