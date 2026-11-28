using System;
using System.Linq;
using System.Collections.Generic;
using Xunit;
using Microsoft.ML;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartTickets.ML.Configuration;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.ML;
using System.Threading.Tasks;
using Xunit.Abstractions;

namespace SmartTickets.Tests.ML
{
    public class AsOfExtractionTests
    {
        private readonly ITestOutputHelper _output;

        public AsOfExtractionTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [TrainingDataProviderLoadTests.LocalhostReadOnlySqlFact]
        public async Task AsOf_PerFeature_Extraction_FromDb_ReadOnly_Sample200()
        {
            var factory = new SlaRiskTrainingDbContextFactory(SlaRiskTrainingTarget.Localhost);
            await using var db = await factory.CreateVerifiedContextAsync();
            await WriteAndAssertSqlIdentityAsync(db, _output);

            var mlLogger = new NullLogger<TrainingDataProvider>();
            var modelProvider = new TestModelProvider();
            var collaboratorProvider = new TestCollaboratorMetricsProvider();

            var provider = new TrainingDataProvider(
                db,
                mlLogger,
                modelProvider,
                new SmartTickets.ML.Features.SlaRiskFeatureBuilder(),
                new SmartTickets.ML.Features.SatisfactionFeatureBuilder(),
                collaboratorProvider,
                Options.Create(new MlOptions()),
                factory);

            var mlContext = new MLContext(seed: 42);
            var slaPipeline = new SmartTickets.ML.Training.Pipelines.SlaRiskPipeline(Options.Create(new MlOptions()));

            var dataView = await provider.LoadTrainingDataAsync(slaPipeline, mlContext, System.Threading.CancellationToken.None).ConfigureAwait(false);
            var sample = mlContext.Data.TakeRows(dataView, 200);
            var rows = mlContext.Data.CreateEnumerable<SmartTickets.ML.Data.Models.SlaRiskData>(sample, reuseRowObject: false).ToList();

            Assert.NotEmpty(rows);

            var forbidden = new[] { "TempsResolutionPredite", "RatioSlaPredite", "RatioTempsPrediteEstimee", "SlaRespecte", "DureeReelleMinutes", "CoutFinal", "DateFermeture" };
            foreach (var f in forbidden)
            {
                Assert.DoesNotContain(dataView.Schema, c => string.Equals(c.Name, f, StringComparison.OrdinalIgnoreCase));
            }

            float sum = 0f; int cnt = 0; float max = float.MinValue;
            foreach (var r in rows)
            {
                sum += r.AgentAvgResolutionMin;
                max = Math.Max(max, r.AgentAvgResolutionMin);
                cnt++;
            }

            var mean = sum / Math.Max(1, cnt);
            Assert.True(mean >= 0f);

            // Satisfaction
            var satPipeline = new SmartTickets.ML.Training.Pipelines.SatisfactionPipeline(Options.Create(new MlOptions()));
            var satView = await provider.LoadTrainingDataAsync(satPipeline, mlContext, System.Threading.CancellationToken.None).ConfigureAwait(false);
            var satSample = mlContext.Data.TakeRows(satView, 200);
            var satRows = mlContext.Data.CreateEnumerable<SmartTickets.ML.Data.Models.SatisfactionData>(satSample, reuseRowObject: false).ToList();

            Assert.NotEmpty(satRows);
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
    }

    internal class TestModelProvider : SmartTickets.ML.Interfaces.IModelProvider
    {
        public Task<Microsoft.ML.ITransformer> GetModelAsync(string modelName) => Task.FromResult<Microsoft.ML.ITransformer>(null!);
        public Task ReloadModelAsync(string modelName) => Task.CompletedTask;
        public bool IsModelAvailable(string modelName) => false;
        public SmartTickets.ML.Configuration.ModelMetadata? GetMetadata(string modelName) => null;
        public void RecordInference(string modelName, bool fromCache, double durationMs) { }
    }

    internal class TestCollaboratorMetricsProvider : SmartTickets.ML.Interfaces.ICollaboratorMetricsProvider
    {
        public Task<SmartTickets.ML.Interfaces.CollaboratorMetrics> GetMetricsAsync(IEnumerable<int> agentIds, DateTime asOf)
        {
            return Task.FromResult(SmartTickets.ML.Interfaces.CollaboratorMetrics.Default);
        }
    }
}
