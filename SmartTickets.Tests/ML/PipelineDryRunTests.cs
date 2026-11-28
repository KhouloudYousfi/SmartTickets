using System;
using System.Collections.Generic;
using Microsoft.ML;
using Microsoft.Extensions.Options;
using Xunit;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Data.Models;

namespace SmartTickets.Tests.ML
{
    public class PipelineDryRunTests
    {
        private static MlOptions DefaultOptions()
        {
            var opt = new MlOptions();
            // minimal hyperparams to avoid null dictionary issues
            opt.SlaRisk.Hyperparameters = new Dictionary<string, object>
            {
                ["numberOfLeaves"] = 20,
                ["numberOfTrees"] = 10,
                ["minimumExampleCountPerLeaf"] = 1
            };
            opt.Satisfaction.Hyperparameters = new Dictionary<string, object>
            {
                ["numberOfLeaves"] = 20,
                ["numberOfIterations"] = 10,
                ["minimumExampleCountPerLeaf"] = 1,
                ["learningRate"] = 0.1
            };
            return opt;
        }

        [Fact]
        public void SlaRisk_Pipeline_DryRun_FitTransform_Succeeds()
        {
            var mlContext = new MLContext(seed: 42);
            var options = Options.Create(DefaultOptions());
            var pipelineBuilder = new SlaRiskPipeline(options);
            var pipeline = pipelineBuilder.BuildPipeline(mlContext);

            var sample = new SlaRiskData
            {
                CategorieId = 1f,
                Priorite = 2f,
                CompanyId = 3f,
                InterventionId = 4f,
                JourSemaineSin = 0f,
                JourSemaineCos = 1f,
                MoisSin = 0f,
                MoisCos = 1f,
                HeureSin = 0f,
                HeureCos = 1f,
                AgentVelocity = 0f,
                AgentOpenTickets = 0f,
                AgentAvgResolutionMin = 10f,
                AgentExperience = 2f,
                AgentType = "regular",
                AgentRating = 4f,
                CollaborateursVelocity = 0f,
                CollaborateursAvgResolutionMin = 0f,
                CollaborateursOpenTickets = 0f,
                CollaborateursExperience = 0f,
                CollaborateursTempsPasseMoyen = 0f,
                CollaborateursCoutHoraireMoyen = 0f,
                CollaborateursRatingMoyen = 0f,
                CollaborateursSeniorRatio = 0f,
                NbCollaborateurs = 1f,
                DureeEstimeeMinutes = 30f,
                CoutHoraireAgent = 50f,
                PrixForfaitaire = 100f,
                SecteurEntreprise = "Retail",
                MaxHeuresTraitementTicket = 24f,
                SampleWeight = 1f,
                SlaDepasse = false,
                DateCreation = DateTime.UtcNow
            };

            var data = mlContext.Data.LoadFromEnumerable(new[] { sample });

            // Fit and transform should not throw
            var transformer = pipeline.Fit(data);
            var transformed = transformer.Transform(data);

            // Schema checks: Label and Features exist
            var labelCol = transformed.Schema.First(c => c.Name == "Label");
            var featCol = transformed.Schema.First(c => c.Name == "Features");

            var labelType = labelCol.Type;
            var featType = featCol.Type;

            // Label for SlaRisk should be boolean in the IDataView (or convertible)
            Assert.True(labelType.RawType == typeof(bool) || labelType.RawType == typeof(float));

            // Features should be a vector of Single
            if (featType is Microsoft.ML.Data.VectorDataViewType vdt)
            {
                Assert.Equal(typeof(float), vdt.ItemType.RawType);
            }
            else
            {
                Assert.Fail("Features column is not a vector type");
            }
        }

        [Fact]
        public void Satisfaction_Pipeline_DryRun_FitTransform_Succeeds()
        {
            var mlContext = new MLContext(seed: 42);
            var options = Options.Create(DefaultOptions());
            var pipelineBuilder = new SatisfactionPipeline(options);
            var pipeline = pipelineBuilder.BuildPipeline(mlContext);

            var sample = new SatisfactionData
            {
                CategorieId = 1f,
                Priorite = 2f,
                CompanyId = 3f,
                InterventionId = 4f,
                AgentVelocity = 0f,
                AgentOpenTickets = 0f,
                AgentAvgResolutionMin = 10f,
                AgentRating = 4f,
                AgentTypeEncoded = "regular",
                NbCollaborateurs = 1f,
                CoutEstime = 50f,
                CoutEstimeParMinute = 1f,
                DureeEstimeeMinutes = 30f,
                PrixForfaitaire = 100f,
                SecteurEntreprise = "Retail",
                Note = 4f,
                DateCreation = DateTime.UtcNow
            };

            var data = mlContext.Data.LoadFromEnumerable(new[] { sample });

            var transformer = pipeline.Fit(data);
            var transformed = transformer.Transform(data);

            var labelCol = transformed.Schema.First(c => c.Name == "Label");
            var featCol = transformed.Schema.First(c => c.Name == "Features");

            var labelType = labelCol.Type;
            var featType = featCol.Type;

            // Label is a Single for regression
            Assert.True(labelType.RawType == typeof(float) || labelType.RawType == typeof(double));

            if (featType is Microsoft.ML.Data.VectorDataViewType vdt)
            {
                Assert.Equal(typeof(float), vdt.ItemType.RawType);
            }
            else
            {
                Assert.Fail("Features column is not a vector type");
            }
        }
    }
}
