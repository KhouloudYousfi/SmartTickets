using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class ReportPreviousPeriodTests
{
    [Theory]
    [InlineData(2026, 3, 10, 2026, 3, 12, 2026, 3, 6, 2026, 3, 9)]
    [InlineData(2026, 3, 31, 2026, 4, 2, 2026, 3, 27, 2026, 3, 30)]
    [InlineData(2026, 12, 31, 2027, 1, 2, 2026, 12, 27, 2026, 12, 30)]
    [InlineData(2024, 2, 28, 2024, 3, 1, 2024, 2, 24, 2024, 2, 27)]
    [InlineData(2026, 3, 1, 2026, 3, 1, 2026, 2, 27, 2026, 2, 28)]
    [InlineData(2026, 3, 1, 2026, 3, 31, 2026, 1, 28, 2026, 2, 28)]
    public void ResolvePreviousCustomPeriodUsesExactAdjacentTunisCivilWindow(
        int fromYear,
        int fromMonth,
        int fromDay,
        int toYear,
        int toMonth,
        int toDay,
        int expectedPreviousFromYear,
        int expectedPreviousFromMonth,
        int expectedPreviousFromDay,
        int expectedPreviousToYear,
        int expectedPreviousToMonth,
        int expectedPreviousToDay)
    {
        var from = new DateTime(fromYear, fromMonth, fromDay);
        var to = new DateTime(toYear, toMonth, toDay);
        var current = ReportPeriodHelper.Resolve(
            from,
            to,
            ReportPeriodHelper.DefaultTimeZone,
            Utc(2027, 1, 1, 12));

        var previous = ReportPeriodHelper.ResolvePreviousPeriod(
            current.From,
            current.To,
            ReportPeriodHelper.DefaultTimeZone);

        Assert.Equal(Utc(fromYear, fromMonth, fromDay).AddHours(-1), current.From);
        Assert.Equal(Utc(toYear, toMonth, toDay).AddDays(1).AddHours(-1), current.To);
        Assert.Equal(Utc(expectedPreviousFromYear, expectedPreviousFromMonth, expectedPreviousFromDay, 23), previous.From);
        Assert.Equal(Utc(expectedPreviousToYear, expectedPreviousToMonth, expectedPreviousToDay, 23), previous.To);
        Assert.Equal(current.From, previous.To);
    }

    [Fact]
    public void DefaultPreviousPeriodKeepsThreeCompleteCivilMonths()
    {
        var current = ReportPeriodHelper.Resolve(
            null,
            null,
            ReportPeriodHelper.DefaultTimeZone,
            Utc(2026, 5, 21, 12));

        var previous = ReportPeriodHelper.ResolvePreviousThreeMonths(
            current.From,
            current.To,
            ReportPeriodHelper.DefaultTimeZone);

        Assert.Equal(Utc(2025, 10, 31, 23), previous.From);
        Assert.Equal(Utc(2026, 1, 31, 23), previous.To);
    }

    [Fact]
    public async Task CustomTunisReportComparisonUsesAdjacentHalfOpenPeriods()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, Utc(2026, 2, 25, 23)),
            Ticket(2, TicketStatus.Clos, Utc(2026, 2, 28, 23)),
            Ticket(3, TicketStatus.Ouvert, Utc(2026, 3, 3, 23)));
        await db.SaveChangesAsync();

        var response = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 3, 1),
                To = new DateTime(2026, 3, 3),
                TimeZone = ReportPeriodHelper.DefaultTimeZone
            });

        Assert.Equal(Utc(2026, 2, 28, 23), response.Metadata.From);
        Assert.Equal(Utc(2026, 3, 3, 23), response.Metadata.To);
        Assert.Equal(1d, FindKpi(response, "TotalTickets").Value);
        Assert.Equal(1d, FindKpi(response, "TotalTickets").PreviousValue);
        Assert.Equal(0d, FindKpi(response, "ActiveTickets").Value);
        Assert.Equal(1d, FindKpi(response, "ActiveTickets").PreviousValue);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static Ticket Ticket(int id, TicketStatus status, DateTime created)
        => new()
        {
            Id = id,
            Titre = $"Ticket {id}",
            Description = "Test",
            ClientId = 1,
            Statut = status,
            Priorite = TicketPriority.High,
            CategorieId = (int)TicketCategory.HelpDeskSupport,
            DateCreation = created,
            DateFermeture = status == TicketStatus.Clos ? created.AddHours(1) : null
        };

    private static ReportKpiDto FindKpi(ReportResponseDto response, string key)
        => Assert.Single(response.Kpis.Items, item => item.Key == key);

    private static DateTime Utc(int year, int month, int day, int hour = 0)
        => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);
}
