using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Rules;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.ML;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Features;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Utilities;
using Xunit;

namespace SmartTickets.Tests.ML;

public class SlaLabelContractTests
{
    private sealed class DummyModelProvider : IModelProvider
    {
        public Task<ITransformer> GetModelAsync(string modelName) => Task.FromResult<ITransformer>(null!);
        public Task ReloadModelAsync(string modelName) => Task.CompletedTask;
        public bool IsModelAvailable(string modelName) => false;
        public ModelMetadata? GetMetadata(string modelName) => null;
        public void RecordInference(string modelName, bool fromCache, double durationMs) { }
    }

    private sealed class DummySlaRiskFeatureBuilder : IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext>
    {
        public SlaRiskData BuildFrom(Ticket ticket, SlaRiskFeatureContext context)
        {
            return new SlaRiskData
            {
                CategorieId = ticket.CategorieId,
                Priorite = (float)ticket.Priorite,
                CompanyId = ticket.ClientId,
                InterventionId = ticket.InterventionId ?? 0,
                DateCreation = ticket.DateCreation,
                MaxHeuresTraitementTicket = (float)(ticket.Client?.MaxHeuresTraitementTicket ?? 0m),
                AgentType = ticket.AgentPrincipal?.AgentType ?? string.Empty,
                AgentRating = (float)(ticket.AgentPrincipal?.Rating ?? 0m),
                DureeEstimeeMinutes = ticket.Intervention?.DureeEstimeeMinutes ?? 0,
                PrixForfaitaire = (float)(ticket.Intervention?.PrixForfaitaire ?? 0m),
                SecteurEntreprise = ticket.Client?.Secteur ?? string.Empty,
                TicketId = ticket.Id
            };
        }
    }

    private sealed class DummySatisfactionFeatureBuilder : IFeatureBuilder<SatisfactionData, SatisfactionFeatureContext>
    {
        public SatisfactionData BuildFrom(Ticket ticket, SatisfactionFeatureContext context)
        {
            return new SatisfactionData
            {
                CategorieId = ticket.CategorieId,
                Priorite = (float)ticket.Priorite,
                CompanyId = ticket.ClientId,
                InterventionId = ticket.InterventionId ?? 0,
                DateCreation = ticket.DateCreation,
                TicketId = ticket.Id
            };
        }
    }

    private sealed class DummyCollaboratorMetricsProvider : ICollaboratorMetricsProvider
    {
        public Task<CollaboratorMetrics> GetMetricsAsync(IEnumerable<int> agentIds, DateTime asOf)
            => Task.FromResult(CollaboratorMetrics.Default);
    }

    [Theory]
    [InlineData(6.0, 7.0, false)]
    [InlineData(7.0, 7.0, false)]
    [InlineData(7.4, 7.0, true)]
    [InlineData(0.0, 7.0, false)]
    [InlineData(0.6, 0.5, true)]
    [InlineData(0.4, 0.5, false)]
    public void IsSlaBreached_UsesOfficialElapsedHoursRule(double elapsedHours, double thresholdHours, bool expected)
    {
        var creation = new DateTime(2024, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var closure = creation.AddHours(elapsedHours);

        var actual = FeatureCalculator.IsSlaBreached(creation, closure, (decimal)thresholdHours);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(599d, false)]
    [InlineData(600d, false)]
    [InlineData(601d, true)]
    public void IsBreached_UsesStrictDurationInMinutes(double actualMinutes, bool expected)
    {
        Assert.Equal(expected, SlaRules.IsBreached(actualMinutes, 10m));
    }

    [Fact]
    public void SupervisedDatasetContract_ExcludesRightCensoredAndIncompleteTickets()
    {
        var closure = new DateTime(2025, 3, 1, 18, 0, 0, DateTimeKind.Utc);

        Assert.False(SmartTickets.ML.Training.SlaRiskDatasetContract.IsEligibleClosedTicket(
            TicketStatus.Ouvert,
            null,
            null,
            true,
            10m));
        Assert.False(SmartTickets.ML.Training.SlaRiskDatasetContract.IsEligibleClosedTicket(
            TicketStatus.Clos,
            null,
            600d,
            true,
            10m));
        Assert.False(SmartTickets.ML.Training.SlaRiskDatasetContract.IsEligibleClosedTicket(
            TicketStatus.Clos,
            closure,
            null,
            true,
            10m));
        Assert.False(SmartTickets.ML.Training.SlaRiskDatasetContract.IsEligibleClosedTicket(
            TicketStatus.Clos,
            closure,
            600d,
            false,
            10m));
        Assert.True(SmartTickets.ML.Training.SlaRiskDatasetContract.IsEligibleClosedTicket(
            TicketStatus.Clos,
            closure,
            600d,
            true,
            10m));
    }

    [Theory]
    [InlineData(599d, true, false)]
    [InlineData(601d, true, true)]
    [InlineData(601d, false, false)]
    public void FutureBreachTarget_UsesEventualOutcomeOnlyBeforeDeadline(
        double actualMinutes,
        bool beforeDeadline,
        bool expected)
    {
        var creation = new DateTime(2025, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var deadline = creation.AddHours(10);
        var asOf = beforeDeadline ? deadline.AddMinutes(-1) : deadline;

        Assert.Equal(
            expected,
            FeatureCalculator.IsFutureSlaBreached(actualMinutes, 10m, asOf, deadline));
    }

    [Fact]
    public void AlreadyOverdueContract_RequiresStrictSlaBreach()
    {
        var deadline = new DateTime(2025, 3, 1, 18, 0, 0, DateTimeKind.Utc);

        Assert.False(FeatureCalculator.IsAlreadyOverdue(deadline.AddTicks(-1), deadline));
        Assert.False(FeatureCalculator.IsAlreadyOverdue(deadline, deadline));
        Assert.True(FeatureCalculator.IsAlreadyOverdue(deadline.AddTicks(1), deadline));
    }

    [Theory]
    [InlineData(null, 10d)]
    [InlineData(601d, null)]
    [InlineData(601d, 0d)]
    [InlineData(601d, -1d)]
    [InlineData(0d, 10d)]
    [InlineData(-1d, 10d)]
    public void IsBreached_ExcludesMissingOrInvalidValues(double? actualMinutes, double? maxHours)
    {
        Assert.False(SlaRules.IsBreached(actualMinutes, maxHours.HasValue ? (decimal?)maxHours.Value : null));
    }

    [Fact]
    public void TrainingSourceGuard_RejectsNonLocalhostOrWrongDatabase()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SlaRiskTrainingDbContextFactory.ValidateSource(
                SlaRiskTrainingTarget.Localhost,
                @"(localdb)\MSSQLLocalDB",
                "db_helpdesk",
                @"LAPTOP\LOCALDB#INSTANCE",
                "LAPTOP",
                instanceName: null,
                expectedMachineName: "LAPTOP"));
        Assert.Throws<InvalidOperationException>(() =>
            SlaRiskTrainingDbContextFactory.ValidateSource(
                SlaRiskTrainingTarget.Localhost,
                "localhost",
                "master",
                "LAPTOP",
                "LAPTOP",
                instanceName: null,
                expectedMachineName: "LAPTOP"));
    }

    [Fact]
    public void LocalhostTrainingSourceGuard_RequiresLocalDefaultInstanceAndExactDatabase()
    {
        SlaRiskTrainingDbContextFactory.ValidateSource(
            SlaRiskTrainingTarget.Localhost,
            "localhost",
            "db_helpdesk",
            "LAPTOP",
            "LAPTOP",
            instanceName: null,
            expectedMachineName: "LAPTOP");

        Assert.Throws<InvalidOperationException>(() =>
            SlaRiskTrainingDbContextFactory.ValidateSource(
                SlaRiskTrainingTarget.Localhost,
                @"(localdb)\MSSQLLocalDB",
                "db_helpdesk",
                @"LAPTOP\LOCALDB#INSTANCE",
                "LAPTOP",
                instanceName: null,
                expectedMachineName: "LAPTOP"));
        Assert.Throws<InvalidOperationException>(() =>
            SlaRiskTrainingDbContextFactory.ValidateSource(
                SlaRiskTrainingTarget.Localhost,
                "localhost",
                "master",
                "LAPTOP",
                "LAPTOP",
                instanceName: null,
                expectedMachineName: "LAPTOP"));
        Assert.Throws<InvalidOperationException>(() =>
            SlaRiskTrainingDbContextFactory.ValidateSource(
                SlaRiskTrainingTarget.Localhost,
                "localhost",
                "db_helpdesk",
                "LAPTOP",
                "LAPTOP",
                instanceName: "SQLEXPRESS",
                expectedMachineName: "LAPTOP"));
        Assert.Throws<InvalidOperationException>(() =>
            SlaRiskTrainingDbContextFactory.ValidateSource(
                SlaRiskTrainingTarget.Localhost,
                "localhost",
                "db_helpdesk",
                "OTHER-MACHINE",
                "OTHER-MACHINE",
                instanceName: null,
                expectedMachineName: "LAPTOP"));
    }

    [Fact]
    public void DefaultTrainingConnectionString_UsesValidatedLocalhostWithoutConnecting()
    {
        var connection = new SqlConnectionStringBuilder(
            SlaRiskTrainingDbContextFactory.CreateConnectionString());

        Assert.Equal(SlaRiskTrainingDbContextFactory.RequiredLocalhostDataSource, connection.DataSource);
        Assert.Equal(SlaRiskTrainingDbContextFactory.RequiredDatabase, connection.InitialCatalog);
        Assert.True(connection.IntegratedSecurity);
        Assert.Equal(ApplicationIntent.ReadOnly, connection.ApplicationIntent);
    }

    [Fact]
    public void TrainingConnectionString_UsesExplicitLocalhostTargetWithoutConnecting()
    {
        var connection = new SqlConnectionStringBuilder(
            SlaRiskTrainingDbContextFactory.CreateConnectionString(SlaRiskTrainingTarget.Localhost));

        Assert.Equal(SlaRiskTrainingDbContextFactory.RequiredLocalhostDataSource, connection.DataSource);
        Assert.Equal(SlaRiskTrainingDbContextFactory.RequiredDatabase, connection.InitialCatalog);
        Assert.True(connection.IntegratedSecurity);
        Assert.DoesNotContain("Password=", connection.ConnectionString, StringComparison.OrdinalIgnoreCase);
    }
}
