using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Linq;
using Microsoft.ML;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Utilities;
using Xunit;

namespace SmartTickets.Tests.ML
{
    public class ModelProviderFailClosedTests
    {
        [Fact]
        public void GetMetadata_InvalidRecordedCanonical_ThrowsMlTrainingException()
        {
            var temporaryRoot = Path.Combine(Path.GetTempPath(), "modelprov_failclosed_test" + Guid.NewGuid().ToString("N"));
            var modelsBasePath = Path.Combine(temporaryRoot, "Models");
            var modelDirectory = Path.Combine(modelsBasePath, "Satisfaction");
            Directory.CreateDirectory(modelDirectory);

            try
            {
                var mlContext = new MLContext(seed: 1);
                mlContext.ComponentCatalog.RegisterAssembly(typeof(SatisfactionPipeline).Assembly);
                var rows = Enumerable.Range(0, 30).Select(index => new SatisfactionData
                {
                    TicketId = index + 1,
                    Priorite = index % 3,
                    SecteurEntreprise = "test",
                    DureeEstimeeMinutes = index * 5 + 10,
                    Note = index % 5 + 1
                }).ToArray();
                var data = mlContext.Data.LoadFromEnumerable(rows);
                var pipeline = new SatisfactionPipeline(Options.Create(new MlOptions()));
                var model = pipeline.BuildPipeline(mlContext).Fit(data);
                var modelPath = Path.Combine(modelDirectory, "model.zip");
                using (var stream = File.Create(modelPath))
                    mlContext.Model.Save(model, data.Schema, stream);

                var artifactHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(modelPath)));
                var metadataPath = Path.Combine(modelDirectory, "metadata.json");
                File.WriteAllText(metadataPath, JsonSerializer.Serialize(new ModelMetadata
                {
                    Name = "Satisfaction",
                    MetadataSHA256 = "DEADBEEF",
                    FileHashSha256 = artifactHash,
                    FeatureNames = SatisfactionPipeline.FinalFeatureNames,
                    FeatureCount = SatisfactionPipeline.FinalFeatureNames.Length,
                    FeatureSchemaVersion = FeatureSchemaVersioning.GetVersion(typeof(SatisfactionData)),
                    ModelInputContractHash = FeatureSchemaVersioning.GetHash(typeof(SatisfactionData))
                }));

                using var provider = new ModelProvider(
                    mlContext,
                    Options.Create(new MlOptions { ModelsBasePath = modelsBasePath }),
                    NullLogger<ModelProvider>.Instance);

                Assert.Throws<MlTrainingException>(() => provider.GetMetadata("Satisfaction"));
            }
            finally
            {
                if (Directory.Exists(temporaryRoot))
                    Directory.Delete(temporaryRoot, recursive: true);
            }
        }
    }
}
