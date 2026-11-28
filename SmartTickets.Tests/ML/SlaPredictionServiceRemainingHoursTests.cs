using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Services;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Tests.ML;

public class SlaPredictionServiceRemainingHoursTests
{
    private static readonly DateTime Reference = new(2025, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void RecentTicket_ReturnsNearlyFullThreshold()
    {
        var result = SlaPredictionService.CalculateHeuresRestantes(
            Reference.AddMinutes(-30), 8, Reference);

        Assert.Equal(7.5, result, precision: 6);
    }

    [Fact]
    public void PartiallyConsumedSla_ReturnsReducedRemainingTime()
    {
        var result = SlaPredictionService.CalculateHeuresRestantes(
            Reference.AddHours(-3), 8, Reference);

        Assert.Equal(5, result);
    }

    [Fact]
    public void ExpiredSla_IsBoundedAtZero()
    {
        var result = SlaPredictionService.CalculateHeuresRestantes(
            Reference.AddHours(-10), 8, Reference);

        Assert.Equal(0, result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void NonPositiveThreshold_IsBoundedAtZero(double threshold)
    {
        var result = SlaPredictionService.CalculateHeuresRestantes(
            Reference.AddHours(-1), threshold, Reference);

        Assert.Equal(0, result);
    }

    [Fact]
    public void FutureCreationDate_DoesNotIncreaseRemainingTime()
    {
        var result = SlaPredictionService.CalculateHeuresRestantes(
            Reference.AddHours(2), 8, Reference);

        Assert.Equal(8, result);
    }

    [Fact]
    public void FutureCreatedOpenTicket_IsNotEligibleForSlaPredictionAtEarlierAsOf()
    {
        var ticket = new Ticket
        {
            Id = 17,
            Statut = TicketStatus.Ouvert,
            DateCreation = Reference.AddMinutes(1)
        };

        var exception = Assert.Throws<PredictionNotApplicableException>(
            () => ticket.EnsureOpenTicketProductionEligibility("SlaRisk", Reference));

        Assert.Contains("before ticket creation", exception.Message, StringComparison.Ordinal);
    }
}
