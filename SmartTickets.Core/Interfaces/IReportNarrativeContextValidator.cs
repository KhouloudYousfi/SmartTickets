using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Core.Interfaces;

public interface IReportNarrativeContextValidator
{
    IReadOnlyList<string> Validate(ReportNarrativeContextDto context);
}
