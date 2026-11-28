using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.ML;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Hosting;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.Engine;
using SmartTickets.ML.Ranking.Models;
using SmartTickets.ML.Ranking.Services;
using SmartTickets.ML.Services;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Predictions;
using SmartTickets.ML.Utilities;
namespace SmartTickets.ML.DependencyInjection;

/// <summary>
/// Extensions d'enregistrement des services ML.NET dans IServiceCollection.
///
/// Modeles actifs : SlaRisk, Satisfaction.
/// Modeles retires : Resolution, Anomaly (supprimes du runtime Phase 2A/2B).
///
/// Utilisation dans Program.cs :
/// <code>
/// builder.Services.AddSmartTicketsML(builder.Configuration);
///
/// // Optionnel : entrainement automatique periodique
/// builder.Services.AddSmartTicketsMLAutoTraining();
///
/// // Requis si AddSmartTicketsMLAutoTraining() est utilise :
/// builder.Services.AddScoped&lt;ITrainingDataProvider, MyTrainingDataProvider&gt;();
/// </code>
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Enregistre tous les services de la couche ML.NET de SmartTickets.
    /// Inclut : MLContext, cache, fournisseur de modeles, services de prediction,
    /// pipelines d'entrainement et service d'entrainement.
    ///
    /// N'enregistre PAS le BackgroundService d'auto-training.
    /// Utilisez <see cref="AddSmartTicketsMLAutoTraining"/> pour cela.
    /// </summary>
    /// <param name="services">Collection de services.</param>
    /// <param name="configuration">Configuration de l'application (section "MachineLearning").</param>
    /// <returns>La collection de services pour le chaining.</returns>
    public static IServiceCollection AddSmartTicketsML(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // === Configuration ===
        services.Configure<MlOptions>(
            configuration.GetSection(MlOptions.SectionName));
        services.AddOptions<TopsisWeights>()
            .Bind(configuration.GetSection(TopsisWeights.SectionName))
            .Validate(weights => weights.IsValid,
                "Les poids TOPSIS doivent être finis, compris entre 0 et 1 et leur somme doit être égale à 1.0.")
            .ValidateOnStart();

        // === MLContext (Singleton) ===
        // Thread-safe pour la plupart des operations.
        // Le seed est fixe pour la reproductibilite des entrainements.
        services.AddSingleton<MLContext>(sp =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MlOptions>>().Value;
            var mlContext = new MLContext(seed: options.RandomSeed);
            // Register the ML assembly so that saved models with CustomMapping
            // transforms can be loaded correctly.
            mlContext.ComponentCatalog.RegisterAssembly(typeof(SlaRiskPipeline).Assembly);
            return mlContext;
        });

        // === Fournisseur de modeles (Singleton) ===
        // Le cache interne des modeles doit survivre aux requetes HTTP.
        services.AddSingleton<ModelProvider>();
        services.AddSingleton<IModelProvider>(sp => sp.GetRequiredService<ModelProvider>());
        services.AddSingleton<IModelGenerationRuntime>(sp => sp.GetRequiredService<ModelProvider>());
        services.AddHostedService<ModelGenerationInitializationHostedService>();

        // === Services de prediction (Scoped) ===
        // Modeles actifs uniquement : SlaRisk et Satisfaction.
        services.AddScoped<ISlaPredictionService, SlaPredictionService>();
        services.AddScoped<ISatisfactionPredictionService, SatisfactionPredictionService>();

        // === Moteur de classement TOPSIS (MCDM) ===
        // IRankingEngine est en Singleton car TopsisEngine est stateless
        // et thread-safe (pas de mutation d'etat interne).
        services.AddSingleton<IRankingEngine, TopsisEngine>();
        services.AddScoped<ITopsisRankingService, TopsisRankingService>();

        // === Services de qualite dataset (Scoped) ===
        services.AddScoped<IDatasetQualityService, DatasetQualityService>();

        // === Calibration monitor (Scoped) ===
        // Surveille la calibration (Brier Score) entre versions et produit des alertes en cas de degradation.
        services.AddScoped<ICalibrationMonitor, CalibrationMonitor>();

        // === Service d'entrainement (Scoped) ===
        // L'entrainement est une operation longue et rare.
        // Scoped evite les problemes de concurrence.
        services.AddScoped<ITrainerService, TrainerService>();

        // === Pipelines d'entrainement (Transient) ===
        // Stateles, crees a la demande. Seuls les modeles actifs sont enregistres.
        services.AddTransient<ITrainingPipeline, SlaRiskPipeline>();
        services.AddTransient<ITrainingPipeline, SatisfactionPipeline>();

        // === Feature builders (Scoped) ===
        // Centralise la creation des features pour inference et entrainement.
        services.AddScoped<SmartTickets.ML.Interfaces.IFeatureBuilder<SlaRiskData, SmartTickets.ML.Interfaces.SlaRiskFeatureContext>, SmartTickets.ML.Features.SlaRiskFeatureBuilder>();
        services.AddScoped<SmartTickets.ML.Interfaces.IFeatureBuilder<SatisfactionData, SmartTickets.ML.Interfaces.SatisfactionFeatureContext>, SmartTickets.ML.Features.SatisfactionFeatureBuilder>();

        // === Services partages de prediction (Scoped) ===
        services.AddScoped<IPredictionExplanationService<SlaRiskData>, SlaRiskExplanationService>();
        services.AddScoped<IPredictionExplanationService<SatisfactionData>, SatisfactionExplanationService>();
        // Uncertainty estimator for binary classification probabilities (conservative quick estimator)
        services.AddScoped<IPredictionUncertaintyCalculator, FastTreePredictionUncertaintyCalculator>();

        return services;
    }

    /// <summary>
    /// Enregistre le BackgroundService d'entrainement automatique periodique.
    ///
    /// <para>
    /// <strong>Prerequis :</strong> vous DEVEZ enregistrer un <see cref="ITrainingDataProvider"/>
    /// avant d'appeler cette methode, sinon l'application plantera lors du premier cycle
    /// d'auto-training (lorsque <see cref="ModelTrainingHostedService"/> demandera le service).
    /// </para>
    ///
    /// <code>
    /// builder.Services.AddScoped&lt;ITrainingDataProvider, MyTrainingDataProvider&gt;();
    /// builder.Services.AddSmartTicketsMLAutoTraining();
    /// </code>
    /// </summary>
    /// <param name="services">Collection de services.</param>
    /// <returns>La collection de services pour le chaining.</returns>
    public static IServiceCollection AddSmartTicketsMLAutoTraining(
        this IServiceCollection services)
    {
        services.AddHostedService<ModelTrainingHostedService>();
        return services;
    }
}
