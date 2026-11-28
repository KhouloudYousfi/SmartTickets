using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Core.Interfaces;

public interface IReportNarrativeService
{
    ReportNarrativeDto Generate(ReportNarrativeContextDto context);
}
