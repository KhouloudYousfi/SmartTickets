using System;
using System.Collections.Generic;
using Xunit;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Tests.ML
{
    public class AgentMetricsCalculatorPointInTimeTests
    {
        [Fact]
        public void Compute_PointInTime_DoesNotSeeFutureTickets()
        {
            var tickets = new List<AgentMetricsCalculator.TicketSnapshot>
            {
                new AgentMetricsCalculator.TicketSnapshot(1, new DateTime(2020,1,1), new DateTime(2020,1,2), 60.0),
                new AgentMetricsCalculator.TicketSnapshot(2, new DateTime(2020,2,1), new DateTime(2020,2,2), 120.0),
                new AgentMetricsCalculator.TicketSnapshot(3, new DateTime(2020,3,1), new DateTime(2020,3,2), 180.0)
            };

            var asOf = new DateTime(2020, 1, 15);

            var metrics = AgentMetricsCalculator.Compute(tickets, asOf, excludeTicketId: null);

            // Seul le ticket de janvier doit être pris en compte
            Assert.Equal(60f, metrics.AvgResolutionMin);
            Assert.Equal(0f, metrics.OpenTickets); // fermé
            // 1 résolution sur les 4 dernières semaines = 1/4 = 0.25
            Assert.Equal(0.25f, metrics.Velocity);
        }

        [Fact]
        public void Compute_PointInTime_IncludesCreationAndClosureAtAsOf()
        {
            var asOf = new DateTime(2020, 2, 1);
            var tickets = new List<AgentMetricsCalculator.TicketSnapshot>
            {
                new(1, new DateTime(2020, 1, 15), asOf, 60),
                new(2, asOf, asOf, 120),
                new(3, new DateTime(2020, 1, 20), asOf.AddTicks(1), 240),
                new(4, asOf.AddTicks(1), null, null)
            };

            var metrics = AgentMetricsCalculator.Compute(tickets, asOf, excludeTicketId: null);

            Assert.Equal(90f, metrics.AvgResolutionMin);
            Assert.Equal(2f, metrics.Experience);
            Assert.Equal(1f, metrics.OpenTickets);
            Assert.Equal(0.5f, metrics.Velocity);
        }

        [Fact]
        public void Compute_PointInTime_FutureClosureIsOpenButNotResolvedAndFutureCreationIsExcluded()
        {
            var asOf = new DateTime(2024, 2, 1);
            var tickets = new[]
            {
                new AgentMetricsCalculator.TicketSnapshot(1, asOf.AddDays(-4), asOf.AddDays(-1), 40),
                new AgentMetricsCalculator.TicketSnapshot(2, asOf.AddDays(-3), asOf, 60),
                new AgentMetricsCalculator.TicketSnapshot(3, asOf.AddDays(-2), asOf.AddTicks(1), 100),
                new AgentMetricsCalculator.TicketSnapshot(4, asOf.AddTicks(1), null, null)
            };

            var metrics = AgentMetricsCalculator.Compute(tickets, asOf);

            Assert.Equal(1f, metrics.OpenTickets);
            Assert.Equal(2f, metrics.Experience);
            Assert.Equal(50f, metrics.AvgResolutionMin);
            Assert.Equal(0.5f, metrics.Velocity);
        }

        [Fact]
        public void Compute_PointInTime_UsesEachLandmarksAsOfIndependently()
        {
            var creation = new DateTime(2024, 1, 1);
            var ticket = new AgentMetricsCalculator.TicketSnapshot(
                1,
                creation,
                creation.AddDays(3),
                180);
            var firstLandmark = AgentMetricsCalculator.Compute([ticket], creation.AddDays(1));
            var secondLandmark = AgentMetricsCalculator.Compute([ticket], creation.AddDays(2));
            var thirdLandmark = AgentMetricsCalculator.Compute([ticket], creation.AddDays(4));

            Assert.Equal(1f, firstLandmark.OpenTickets);
            Assert.Equal(1f, secondLandmark.OpenTickets);
            Assert.Equal(0f, thirdLandmark.OpenTickets);
            Assert.Equal(0f, firstLandmark.Experience);
            Assert.Equal(0f, secondLandmark.Experience);
            Assert.Equal(1f, thirdLandmark.Experience);
        }

        [Fact]
        public void Compute_ProducesSameMetricsRegardlessOfSnapshotInputOrder()
        {
            var asOf = new DateTime(2024, 2, 1);
            var firstOrder = new[]
            {
                new AgentMetricsCalculator.TicketSnapshot(3, asOf.AddDays(-3), asOf.AddDays(-1), 300),
                new AgentMetricsCalculator.TicketSnapshot(1, asOf.AddDays(-5), asOf.AddDays(-2), 100),
                new AgentMetricsCalculator.TicketSnapshot(2, asOf.AddDays(-4), asOf.AddDays(-1), 200)
            };
            var reversedOrder = firstOrder.Reverse();

            var first = AgentMetricsCalculator.Compute(firstOrder, asOf);
            var reversed = AgentMetricsCalculator.Compute(reversedOrder, asOf);

            Assert.Equal(first.Velocity, reversed.Velocity);
            Assert.Equal(first.OpenTickets, reversed.OpenTickets);
            Assert.Equal(first.AvgResolutionMin, reversed.AvgResolutionMin);
            Assert.Equal(first.Experience, reversed.Experience);
        }
    }
}
