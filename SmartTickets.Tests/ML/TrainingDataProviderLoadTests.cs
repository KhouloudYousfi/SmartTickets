using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Xunit;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.ML;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Training;
using SmartTickets.ML.Training.Pipelines;
using Xunit.Abstractions;

namespace SmartTickets.Tests.ML;

public class TrainingDataProviderLoadTests
{
    private readonly ITestOutputHelper _output;

    public TrainingDataProviderLoadTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [LocalhostReadOnlySqlFact]
    public async Task CanonicalCurrentStateSqlServerPath_ReproducesValidatedDatasetInvariants()
    {
        await using var appContext = await CreateContextAsync();
        var factory = new SlaRiskTrainingDbContextFactory(SlaRiskTrainingTarget.Localhost);
        var provider = new TrainingDataProvider(
            appContext,
            NullLogger<TrainingDataProvider>.Instance,
            new DummyModelProvider(),
            new SmartTickets.ML.Features.SlaRiskFeatureBuilder(),
            new DummySatisfactionFeatureBuilder(),
            new DummyCollaboratorMetricsProvider(),
            Options.Create(new MlOptions()),
            factory);
        var mlContext = new MLContext(seed: 0);

        var dataView = await provider.LoadTrainingDataAsync(
            new SlaRiskPipeline(Options.Create(new MlOptions())),
            mlContext,
            CancellationToken.None);
        var rows = mlContext.Data.CreateEnumerable<SlaRiskData>(dataView, reuseRowObject: false).ToList();
        var byTicket = rows.GroupBy(row => row.TicketId).ToArray();

        await using var validationContext = await factory.CreateVerifiedContextAsync();
        await WriteAndAssertSqlIdentityAsync(validationContext, _output);
        var dbConnection = validationContext.Database.GetDbConnection();
        var totalTickets = await validationContext.Tickets.CountAsync();
        var currentOpenTickets = await validationContext.Tickets.CountAsync(
            ticket => ticket.Statut == TicketStatus.Ouvert);
        var eligibleClosedTickets = await validationContext.Tickets.CountAsync(ticket =>
            ticket.Statut == TicketStatus.Clos
            && ticket.DateFermeture != null
            && ticket.DureeReelleMinutes != null
            && ticket.DureeReelleMinutes > 0
            && ticket.Client != null
            && ticket.Client.MaxHeuresTraitementTicket != null
            && ticket.Client.MaxHeuresTraitementTicket > 0);
        var eligibleClosedTicketIds = await validationContext.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos
                && ticket.DateFermeture != null
                && ticket.DureeReelleMinutes != null
                && ticket.DureeReelleMinutes > 0
                && ticket.Client != null
                && ticket.Client.MaxHeuresTraitementTicket != null
                && ticket.Client.MaxHeuresTraitementTicket > 0)
            .Select(ticket => ticket.Id)
                .ToListAsync();
        var eligibleClosedIds = eligibleClosedTicketIds.ToHashSet();
        var currentOpenTicketIds = await validationContext.Tickets
                .AsNoTracking()
                .Where(ticket => ticket.Statut == TicketStatus.Ouvert)
                .Select(ticket => ticket.Id)
                .ToListAsync();
        var currentOpenIds = currentOpenTicketIds.ToHashSet();

        Assert.Equal(SlaRiskTrainingDbContextFactory.RequiredLocalhostDataSource, dbConnection.DataSource);
        Assert.Equal(SlaRiskTrainingDbContextFactory.RequiredDatabase, dbConnection.Database);
        Assert.True(totalTickets > 0);
        Assert.InRange(currentOpenTickets, 0, totalTickets);
        Assert.InRange(eligibleClosedTickets, 1, totalTickets);
        Assert.True(rows.Count > 0);
        Assert.InRange(byTicket.Length, 1, eligibleClosedTickets);
        Assert.Equal(23, SlaRiskPipeline.FinalFeatureNames.Length);
        SlaRiskDatasetContract.EnsureAllowedFeatureNames(SlaRiskPipeline.FinalFeatureNames);
        Assert.All(byTicket, group => Assert.InRange(Math.Abs(group.Sum(row => row.SampleWeight) - 1f), 0f, 1e-5f));
        Assert.All(byTicket, group => Assert.Single(group.Select(row => row.DatasetSplit).Distinct()));
        Assert.All(rows, row => Assert.Contains(row.TicketId, eligibleClosedIds));
        Assert.DoesNotContain(rows, row => currentOpenIds.Contains(row.TicketId));
        Assert.All(rows, row =>
        {
            Assert.Equal(SlaRiskDatasetContract.ObservationType, row.ObservationType);
            Assert.True(row.DateCreation < row.AsOf);
            Assert.True(row.AsOf < row.DateCreation.AddMinutes(row.MaxHeuresTraitementTicket * 60d));
            Assert.True(row.RemainingSlaMinutes > 0f);
        });
        Assert.DoesNotContain(rows, row => row.TicketId <= 0);
        Assert.Contains(rows, row => row.SlaDepasse);
        Assert.Contains(rows, row => !row.SlaDepasse);
    }

    public sealed class LocalhostReadOnlySqlFactAttribute : FactAttribute
    {
        public const string EnableVariable = "SMARTTICKETS_RUN_LOCALHOST_READONLY_SQL_INTEGRATION";

        public LocalhostReadOnlySqlFactAttribute()
        {
            if (!string.Equals(
                    Environment.GetEnvironmentVariable(EnableVariable),
                    "1",
                    StringComparison.Ordinal))
            {
                Skip = $"Set {EnableVariable}=1 only after owner approval and confirmation of a SELECT-only SQL identity; ApplicationIntent.ReadOnly does not enforce read-only permissions.";
            }
        }
    }

    private static async Task WriteAndAssertSqlIdentityAsync(
        AppDbContext context,
        ITestOutputHelper output)
    {
        await context.Database.OpenConnectionAsync();
        var connection = context.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT
                CONVERT(nvarchar(128), @@SERVERNAME),
                CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')),
                CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName')),
                DB_NAME(),
                APP_NAME();
            """;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        var serverName = reader.GetString(0);
        var machineName = reader.GetString(1);
        var instanceName = reader.IsDBNull(2) ? null : reader.GetString(2);
        var database = reader.GetString(3);
        var applicationName = reader.GetString(4);
        SlaRiskTrainingDbContextFactory.ValidateSource(
            SlaRiskTrainingTarget.Localhost,
            connection.DataSource,
            database,
            serverName,
            machineName,
            instanceName,
            Environment.MachineName);

        output.WriteLine(
            $"SQL identity verified: DataSource={connection.DataSource}; "
            + $"@@SERVERNAME={serverName}; MachineName={machineName}; "
            + $"InstanceName={(instanceName ?? "<NULL>")}; DB_NAME={database}; APP_NAME={applicationName}");
    }

    [Fact]
    public async Task LoadSatisfactionDataAsync_UsesValidClosedTicketNotesOnly()
    {
        await using var context = await CreateContextAsync();
        var company = await context.Companies.SingleAsync();
        var agent = await context.Agents.OrderBy(item => item.Id).FirstAsync();
        var intervention = await context.Interventions.SingleAsync();
        context.Tickets.AddRange(
            SatisfactionTicket(company, agent, intervention, TicketStatus.Clos, 0),
            SatisfactionTicket(company, agent, intervention, TicketStatus.Clos, 6),
            SatisfactionTicket(company, agent, intervention, TicketStatus.Ouvert, 5));
        await context.SaveChangesAsync();

        var mlContext = new MLContext(seed: 0);
        var provider = new TrainingDataProvider(
            context,
            NullLogger<TrainingDataProvider>.Instance,
            new DummyModelProvider(),
            new DummySlaRiskFeatureBuilder(),
            new DummySatisfactionFeatureBuilder(),
            new DummyCollaboratorMetricsProvider(),
            Options.Create(new MlOptions()));

        var method = typeof(TrainingDataProvider).GetMethod("LoadSatisfactionDataAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var invocation = (Task<IDataView>)method.Invoke(
            provider,
            new object[] { mlContext, CancellationToken.None })!;
        var dataView = await invocation;
        var rows = mlContext.Data.CreateEnumerable<SatisfactionData>(dataView, reuseRowObject: false).ToList();

        var row = Assert.Single(rows);
        Assert.Equal(4f, row.Note);
        Assert.True(row.TicketId > 0);
    }

    private static Ticket SatisfactionTicket(
        Companies company,
        Agent agent,
        Intervention intervention,
        TicketStatus status,
        int note)
    {
        var creation = new DateTime(2024, 1, 1);
        return new Ticket
        {
            Titre = $"Satisfaction target {note}",
            Description = "Target eligibility fixture",
            CategorieId = intervention.CategorieId,
            Statut = status,
            Priorite = TicketPriority.Medium,
            DateCreation = creation,
            DateFermeture = status == TicketStatus.Clos ? creation.AddHours(1) : null,
            ClientId = company.Id,
            Client = company,
            AgentPrincipalId = agent.Id,
            AgentPrincipal = agent,
            InterventionId = intervention.Id,
            Intervention = intervention,
            DureeReelleMinutes = status == TicketStatus.Clos ? 60 : null,
            Note = note
        };
    }

    [Fact]
    public async Task LoadSlaRiskDataAsync_RequiresDedicatedGuardedTrainingFactory()
    {
        await using var context = await CreateContextAsync();
        var mlContext = new MLContext(seed: 0);

        var provider = new TrainingDataProvider(
            context,
            NullLogger<TrainingDataProvider>.Instance,
            new DummyModelProvider(),
            new DummySlaRiskFeatureBuilder(),
            new DummySatisfactionFeatureBuilder(),
            new DummyCollaboratorMetricsProvider(),
            Options.Create(new MlOptions()));

        var method = typeof(TrainingDataProvider).GetMethod("LoadSlaRiskDataAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var invocation = (Task<(IDataView Data, int ExcludedObservationsAtOrAfterFinalTestStart)>)method.Invoke(
            provider,
            new object[] { mlContext, CancellationToken.None, false })!;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await invocation);

        Assert.Contains("dedicated guarded SQL training context factory", exception.Message);
    }

    [Fact]
    public void SatisfactionTrainOnlyWeights_DoNotDependOnTestLabels()
    {
        var train = new List<SatisfactionData>
        {
            new() { Note = 1f },
            new() { Note = 1f },
            new() { Note = 5f },
            new() { Note = 5f }
        };

        var test = new List<SatisfactionData>
        {
            new() { Note = 1f },
            new() { Note = 5f }
        };

        var method = typeof(TrainerService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Single(m => m.Name == "ApplyTrainOnlySampleWeights" &&
                m.GetParameters().Length == 1 &&
                m.GetParameters()[0].ParameterType == typeof(IList<SatisfactionData>));

        method.Invoke(null, new object[] { train });
        var firstWeights = train.Select(r => r.SampleWeight).ToArray();

        test[0].Note = 5f;
        test[1].Note = 1f;
        method.Invoke(null, new object[] { train });

        Assert.Equal(firstWeights, train.Select(r => r.SampleWeight).ToArray());
    }

    [Fact]
    public void SlaRiskTraining_PreservesPerTicketWeightsRegardlessOfLabels()
    {
        var train = new List<SlaRiskData>
        {
            new() { TicketId = 1, SlaDepasse = true, SampleWeight = 0.5f },
            new() { TicketId = 1, SlaDepasse = false, SampleWeight = 0.5f },
            new() { TicketId = 2, SlaDepasse = false, SampleWeight = 1f }
        };

        ValidateSlaRiskTrainingWeights(train);
        var firstWeights = train.Select(r => r.SampleWeight).ToArray();

        train[0].SlaDepasse = false;
        train[1].SlaDepasse = true;
        ValidateSlaRiskTrainingWeights(train);

        Assert.Equal(firstWeights, train.Select(r => r.SampleWeight).ToArray());
    }

    private static void ValidateSlaRiskTrainingWeights(IList<SlaRiskData> rows)
    {
        var method = typeof(TrainerService).GetMethod(
            "ValidateSlaRiskTrainingWeights",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        method.Invoke(null, new object[] { rows });
    }

    private static async Task<AppDbContext> CreateContextAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"TrainingDataProviderLoadTests_{Guid.NewGuid()}")
            .Options;

        var context = new AppDbContext(options);

        var company = new Companies
        {
            RaisonSociale = "Acme",
            Secteur = "IT",
            // Keep the fixture consistent with the official SLA rule:
            // 90 elapsed minutes must exceed the 60-minute target.
            MaxHeuresTraitementTicket = 1m
        };

        var agent = new Agent
        {
            Nom = "Doe",
            Prenom = "Jane",
            Email = "testuser004@fixture-domain05.example.invalid",
            Telephone = "0102030405",
            Role = "Support",
            Poste = "Level 2",
            Departement = "IT",
            AgentType = "Senior",
            CoutHoraire = 120m,
            Rating = 4.5m
        };

        var collaborator = new Agent
        {
            Nom = "Smith",
            Prenom = "John",
            Email = "testuser005@fixture-domain06.example.invalid",
            Telephone = "0607080910",
            Role = "Support",
            Poste = "Level 1",
            Departement = "IT",
            AgentType = "Junior",
            CoutHoraire = 90m,
            Rating = 3.8m
        };

        var intervention = new Intervention
        {
            Nom = "Incident",
            CategorieId = 1,
            PrixForfaitaire = 150m,
            DureeEstimeeMinutes = 45
        };

        context.Companies.Add(company);
        context.Agents.AddRange(agent, collaborator);
        context.Interventions.Add(intervention);
        await context.SaveChangesAsync();

        context.Tickets.Add(new Ticket
        {
            Titre = "Closed ticket",
            Description = "Should be included in SLA and Satisfaction training",
            CategorieId = 1,
            Statut = TicketStatus.Clos,
            Priorite = TicketPriority.High,
            DateCreation = DateTime.UtcNow.AddDays(-30),
            DateFermeture = DateTime.UtcNow.AddDays(-5),
            ClientId = company.Id,
            AgentPrincipalId = agent.Id,
            InterventionId = intervention.Id,
            DureeReelleMinutes = 90,
            CoutFinal = 150m,
            TempsAgentPrincipalMinutes = 80,
            Note = 4, // Important for satisfaction tests
            Collaborateurs =
            [
                new TicketCollaborateur
                {
                    AgentId = collaborator.Id,
                    TempsPasseMinutes = 30
                }
            ]
        });

        context.Tickets.Add(new Ticket
        {
            Titre = "Open ticket",
            Description = "Should be excluded from closed-ticket datasets",
            CategorieId = 1,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.Medium,
            DateCreation = DateTime.UtcNow.AddDays(-2),
            ClientId = company.Id,
            AgentPrincipalId = agent.Id,
            InterventionId = intervention.Id,
            DureeReelleMinutes = 0,
            TempsAgentPrincipalMinutes = 0,
            Note = null, // No note, excluded from satisfaction
            Collaborateurs =
            [
                new TicketCollaborateur
                {
                    AgentId = collaborator.Id,
                    TempsPasseMinutes = 10
                }
            ]
        });

        await context.SaveChangesAsync();
        return context;
    }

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
                SlaDepasse = ticket.DureeReelleMinutes > 60 // dummy logic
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
                Note = ticket.Note ?? 0f
            };
        }
    }

    private sealed class DummyCollaboratorMetricsProvider : ICollaboratorMetricsProvider
    {
        public Task<CollaboratorMetrics> GetMetricsAsync(IEnumerable<int> agentIds, DateTime asOf)
            => Task.FromResult(CollaboratorMetrics.Default);
    }
}
