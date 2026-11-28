using Microsoft.ML;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Utilities;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Predictions;
using System.Security.Cryptography;
using System.Text.Json;

namespace SmartTickets.ML.Caching;

/// <summary>
/// Fournisseur de modeles ML chargeant les fichiers .zip depuis le disque.
/// Lit les metadonnees depuis le fichier metadata.json adjacent genere par les trainers.
/// Met en cache les modeles en memoire pour eviter les rechargements repetitifs.
/// </summary>
public class ModelProvider : IModelProvider, IModelGenerationRuntime, IDisposable
{
    private const int MaxRetainedPredictionEnginesPerGeneration = 8;
    private readonly MLContext _mlContext;
    private readonly ILogger<ModelProvider> _logger;
    private readonly MlOptions _options;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IPredictionGeneration> _activeGenerations = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ModelInferenceCounter> _inferenceCounters = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _updateSemaphores = new();
    private readonly object _activationLock = new();
    private int _disposed;
    private sealed class ModelInferenceCounter
    {
        public long Total;
        public long Hits;
        public long Misses;
        public double TotalMs;
        public DateTime? LastAt;
    }

    /// <summary>
    /// Initialise une nouvelle instance du fournisseur de modeles.
    /// </summary>
    public ModelProvider(
        MLContext mlContext,
        IOptions<MlOptions> options,
        ILogger<ModelProvider> logger)
    {
        _mlContext = mlContext ?? throw new ArgumentNullException(nameof(mlContext));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        foreach (var modelName in new[] { "SlaRisk", "Satisfaction" })
        {
            using var updateLock = await AcquireModelUpdateLockAsync(modelName, cancellationToken).ConfigureAwait(false);
            if (_activeGenerations.ContainsKey(modelName))
                continue;

            using var candidate = await PrepareCandidateAsync(
                    modelName,
                    GetConfiguredModelPath(modelName),
                    cancellationToken)
                .ConfigureAwait(false);
            ActivateCandidate(candidate);
        }
    }

    public async Task<IDisposable> AcquireModelUpdateLockAsync(
        string modelName,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateModelName(modelName);
        var semaphore = _updateSemaphores.GetOrAdd(modelName, _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new SemaphoreLease(semaphore);
    }

    public async Task<IPreparedModelGeneration> PrepareCandidateAsync(
        string modelName,
        string modelPath,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateModelName(modelName);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(modelPath))
            throw new FileNotFoundException(
                $"Canonical model artifact '{modelPath}' does not exist for '{modelName}'.",
                modelPath);

        var modelBytes = await File.ReadAllBytesAsync(modelPath, cancellationToken).ConfigureAwait(false);
        var artifactHash = Convert.ToHexString(SHA256.HashData(modelBytes));
        var result = await Task.Run(() =>
        {
            using var stream = new MemoryStream(modelBytes, writable: false);
            var model = _mlContext.Model.Load(stream, out var schema);
            return (Model: model, Schema: schema);
        }, cancellationToken).ConfigureAwait(false);

        var metadata = await LoadValidatedMetadataAsync(
                modelName,
                modelPath,
                artifactHash,
                modelBytes.LongLength,
                cancellationToken)
            .ConfigureAwait(false);
        var generation = CreateGeneration(modelName, result.Model, metadata);
        try
        {
            generation.ValidateCanPredict();
        }
        catch
        {
            generation.Retire();
            throw;
        }

        _logger.LogInformation(
            "Candidat {ModelName} charge, valide et teste depuis {ModelPath}; schema {SchemaColumns} colonnes.",
            modelName,
            modelPath,
            result.Schema.Count);

        return new PreparedGeneration(this, generation);
    }

    public void ActivateCandidate(IPreparedModelGeneration candidate)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate is not PreparedGeneration prepared || !ReferenceEquals(prepared.Owner, this))
            throw new ArgumentException("The candidate was not created by this model runtime.", nameof(candidate));

        var canonicalArtifactPath = GetConfiguredModelPath(prepared.ModelName);
        var generation = prepared.Transfer();
        try
        {
            ValidatePublishedGeneration(generation, canonicalArtifactPath);
            generation.SetRuntimeArtifactPath(canonicalArtifactPath);
        }
        catch
        {
            generation.Retire();
            throw;
        }

        IPredictionGeneration? previous;
        lock (_activationLock)
        {
            _activeGenerations.TryGetValue(generation.ModelName, out previous);
            _activeGenerations[generation.ModelName] = generation;
            previous?.Retire();
        }

        _logger.LogInformation(
            "Generation {ModelName} version {Version} ({ArtifactHash}) activee.",
            generation.ModelName,
            generation.Metadata.Version,
            generation.Metadata.FileHashSha256);
    }

    private static void ValidatePublishedGeneration(
        IPredictionGeneration generation,
        string canonicalArtifactPath)
    {
        if (!File.Exists(canonicalArtifactPath))
        {
            throw new FileNotFoundException(
                $"Published model artifact '{canonicalArtifactPath}' does not exist.",
                canonicalArtifactPath);
        }

        using var artifactStream = File.OpenRead(canonicalArtifactPath);
        var artifactHash = Convert.ToHexString(SHA256.HashData(artifactStream));
        if (!string.Equals(
                artifactHash,
                generation.Metadata.FileHashSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Published artifact hash for '{generation.ModelName}' does not match the prepared generation.");
        }

        var metadataPath = Path.Combine(
            Path.GetDirectoryName(canonicalArtifactPath) ?? string.Empty,
            "metadata.json");
        if (!File.Exists(metadataPath))
        {
            throw new FileNotFoundException(
                $"Published model metadata '{metadataPath}' does not exist.",
                metadataPath);
        }

        var metadataJson = File.ReadAllText(metadataPath);
        var metadataHash = MetadataGenerator.ComputeCanonicalMetadataHashFromJson(metadataJson);
        if (!string.Equals(
                metadataHash,
                generation.Metadata.MetadataSHA256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Published metadata hash for '{generation.ModelName}' does not match the prepared generation.");
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _disposed, 1);
        lock (_activationLock)
        {
            var generations = _activeGenerations.Values.Distinct().ToArray();
            _activeGenerations.Clear();
            foreach (var generation in generations)
                generation.Retire();
        }
    }

    internal int GetRetainedPredictionEngineCount(string modelName)
        => _activeGenerations.TryGetValue(modelName, out var generation)
            ? generation.RetainedEngineCount
            : 0;

    public ModelPredictionResult<TPrediction> Predict<TInput, TPrediction>(string modelName, TInput input)
        where TInput : class
        where TPrediction : class, new()
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(input);
        var generation = AcquireGeneration(modelName);
        try
        {
            return new ModelPredictionResult<TPrediction>(
                (TPrediction)generation.Predict(input),
                generation.Metadata,
                generation.GenerationId);
        }
        finally
        {
            generation.Release();
        }
    }

    /// <inheritdoc />
    public async Task<ITransformer> GetModelAsync(string modelName)
    {
        ThrowIfDisposed();
        if (!_activeGenerations.TryGetValue(modelName, out var generation))
        {
            using var updateLock = await AcquireModelUpdateLockAsync(modelName).ConfigureAwait(false);
            if (!_activeGenerations.TryGetValue(modelName, out generation))
            {
                using var candidate = await PrepareCandidateAsync(modelName, GetConfiguredModelPath(modelName))
                    .ConfigureAwait(false);
                ActivateCandidate(candidate);
                _activeGenerations.TryGetValue(modelName, out generation);
            }
        }

        return generation!.Transformer;
    }

    /// <inheritdoc />
    public async Task ReloadModelAsync(string modelName)
    {
        ThrowIfDisposed();
        using var updateLock = await AcquireModelUpdateLockAsync(modelName).ConfigureAwait(false);
        using var candidate = await PrepareCandidateAsync(modelName, GetConfiguredModelPath(modelName))
            .ConfigureAwait(false);
        ActivateCandidate(candidate);
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(ModelProvider));
    }

    /// <inheritdoc />
    public bool IsModelAvailable(string modelName)
    {
        if (_activeGenerations.ContainsKey(modelName))
            return true;

        try
        {
            return GetMetadata(modelName) is not null;
        }
        catch (MlTrainingException)
        {
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public ModelMetadata? GetMetadata(string modelName)
    {
        if (!_activeGenerations.TryGetValue(modelName, out var generation))
        {
            try
            {
                GetModelAsync(modelName).GetAwaiter().GetResult();
                _activeGenerations.TryGetValue(modelName, out generation);
            }
            catch (MlTrainingException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Echec du chargement des metadonnees actives pour {ModelName}", modelName);
                return null;
            }
        }

        return generation is null ? null : AddInferenceStats(modelName, generation.Metadata);
    }

    private IPredictionGeneration AcquireGeneration(string modelName)
    {
        if (!_activeGenerations.TryGetValue(modelName, out var generation))
        {
            GetModelAsync(modelName).GetAwaiter().GetResult();
        }

        lock (_activationLock)
        {
            if (!_activeGenerations.TryGetValue(modelName, out generation))
                throw new MlModelNotFoundException(modelName, GetConfiguredModelPath(modelName));
            generation.Acquire();
            return generation;
        }
    }

    private ModelMetadata AddInferenceStats(string modelName, ModelMetadata metadata)
    {
        if (!_inferenceCounters.TryGetValue(modelName, out var counter))
            return metadata;

        long total;
        long hits;
        long misses;
        double totalMs;
        DateTime? lastAt;
        lock (counter)
        {
            total = counter.Total;
            hits = counter.Hits;
            misses = counter.Misses;
            totalMs = counter.TotalMs;
            lastAt = counter.LastAt;
        }

        return metadata with
        {
            InferenceStats = new InferenceStats
            {
                TotalPredictions = total,
                CacheHits = hits,
                CacheMisses = misses,
                AverageInferenceMs = total > 0 ? totalMs / total : 0,
                LastPredictionAt = lastAt
            }
        };
    }

    /// <inheritdoc />
    public void RecordInference(string modelName, bool fromCache, double durationMs)
    {
        var counter = _inferenceCounters.GetOrAdd(modelName, _ => new ModelInferenceCounter());
        Interlocked.Increment(ref counter.Total);
        if (fromCache)
            Interlocked.Increment(ref counter.Hits);
        else
            Interlocked.Increment(ref counter.Misses);

        lock (counter)
        {
            counter.TotalMs += durationMs;
            counter.LastAt = DateTime.UtcNow;
        }
    }

    private string GetConfiguredModelPath(string modelName)
    {
        ValidateModelName(modelName);
        var root = CurrentModelArtifactLocator.ResolveModelsBasePath(_options.ModelsBasePath);
        return CurrentModelArtifactLocator.ResolveConfiguredArtifactPath(root, modelName);
    }

    private static int GetExpectedFeatureSchemaVersion(string modelName)
    {
        return modelName switch
        {
            "SlaRisk" => FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData)),
            "Satisfaction" => FeatureSchemaVersioning.GetVersion(typeof(SatisfactionData)),
            _ => 0
        };
    }

    private static string? GetExpectedModelInputContractHash(string modelName)
    {
        return modelName switch
        {
            "SlaRisk" => FeatureSchemaVersioning.GetHash(typeof(SlaRiskData)),
            "Satisfaction" => FeatureSchemaVersioning.GetHash(typeof(SatisfactionData)),
            _ => null
        };
    }

    private static void ValidateFeatureSchemaVersion(
        string modelName,
        ModelMetadata metadata,
        string modelPath,
        string verifiedArtifactSha256)
    {
        var expectedSchemaVersion = GetExpectedFeatureSchemaVersion(modelName);
        if (expectedSchemaVersion == 0)
        {
            return;
        }

        var expectedContractHash = GetExpectedModelInputContractHash(modelName);
        var expectedFeatureNames = modelName switch
        {
            "SlaRisk" => SlaRiskPipeline.FinalFeatureNames,
            "Satisfaction" => SatisfactionPipeline.FinalFeatureNames,
            _ => Array.Empty<string>()
        };
        var contractMatches = expectedContractHash is not null
            && string.Equals(metadata.ModelInputContractHash, expectedContractHash, StringComparison.OrdinalIgnoreCase)
            && metadata.FeatureCount == expectedFeatureNames.Length
            && metadata.FeatureNames is not null
            && metadata.FeatureNames.SequenceEqual(expectedFeatureNames, StringComparer.Ordinal);
        if (metadata.FeatureSchemaVersion == expectedSchemaVersion && contractMatches)
        {
            return;
        }

        throw new MlFeatureSchemaMismatchException(
            modelName,
            metadata.FeatureSchemaVersion,
            expectedSchemaVersion,
            modelPath,
            metadata.ModelInputContractHash,
            expectedContractHash);
    }

    private void ValidateFeatureSchema(
        string modelName,
        ModelMetadata metadata,
        string modelPath,
        string verifiedArtifactSha256)
        => ValidateFeatureSchemaVersion(modelName, metadata, modelPath, verifiedArtifactSha256);

    private async Task<ModelMetadata> LoadValidatedMetadataAsync(
        string modelName,
        string modelPath,
        string artifactHash,
        long artifactSize,
        CancellationToken cancellationToken)
    {
        try
        {
            var metadataPath = Path.Combine(Path.GetDirectoryName(modelPath) ?? string.Empty, "metadata.json");
            if (!File.Exists(metadataPath))
            {
                throw new MlTrainingException(
                    modelName,
                    $"Certified metadata is missing for model artifact '{modelPath}'. Canonical metadata contract is '{metadataPath}'.");
            }

            var json = await File.ReadAllTextAsync(metadataPath, cancellationToken).ConfigureAwait(false);
            var metadata = JsonSerializer.Deserialize<ModelMetadata>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (metadata is null)
            {
                throw new MlTrainingException(modelName, $"Certified metadata at '{metadataPath}' is invalid JSON.");
            }

            if (!string.Equals(metadata.Name, modelName, StringComparison.OrdinalIgnoreCase))
            {
                throw new MlTrainingException(modelName, $"Metadata model name '{metadata.Name}' does not match requested model '{modelName}'.");
            }

            if (metadata.FeatureNames is null || metadata.FeatureNames.Count == 0)
            {
                throw new MlTrainingException(modelName, "Certified metadata has no feature contract.");
            }

            if (string.IsNullOrWhiteSpace(metadata.MetadataSHA256))
            {
                throw new MlTrainingException(modelName, "Certified metadata has no canonical MetadataSHA256.");
            }

            var recomputedMetadataHash = MetadataGenerator.ComputeCanonicalMetadataHashFromJson(json);
            if (!string.Equals(recomputedMetadataHash, metadata.MetadataSHA256, StringComparison.OrdinalIgnoreCase))
            {
                throw new MlTrainingException(modelName, $"Metadata provenance verification failed: recorded MetadataSHA256 ({metadata.MetadataSHA256}) does not match recomputed canonical ({recomputedMetadataHash}).");
            }

            if (string.IsNullOrWhiteSpace(metadata.FileHashSha256)
                || !string.Equals(metadata.FileHashSha256, artifactHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new MlTrainingException(modelName, $"Artifact provenance verification failed: metadata hash '{metadata.FileHashSha256}' does not match artifact hash '{artifactHash}'.");
            }

            ValidateFeatureSchema(modelName, metadata, modelPath, artifactHash);
            if (string.Equals(modelName, "SlaRisk", StringComparison.OrdinalIgnoreCase)
                && (!metadata.DecisionThreshold.HasValue
                    || !double.IsFinite(metadata.DecisionThreshold.Value)
                    || metadata.DecisionThreshold.Value <= 0d
                    || metadata.DecisionThreshold.Value >= 1d))
            {
                throw new MlTrainingException(
                    modelName,
                    $"SlaRisk metadata DecisionThreshold '{metadata.DecisionThreshold}' is absent or outside the open unit interval.");
            }

            return metadata with
            {
                Name = modelName,
                IsLoaded = true,
                LoadedAt = DateTime.UtcNow,
                ModelPath = modelPath,
                RuntimeCanonicalArtifact = modelPath,
                FileSizeBytes = artifactSize,
                FileHashSha256 = artifactHash
            };
        }
        catch (MlTrainingException)
        {
            // Propagate MlTrainingException to ensure callers observe fail-closed behavior.
            throw;
        }
        catch (MlFeatureSchemaMismatchException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new MlTrainingException(
                modelName,
                $"Metadata validation failed for model artifact '{modelPath}': {ex.Message}",
                inner: ex);
        }
    }

    private static void ValidateModelName(string modelName)
    {
        if (modelName is not ("SlaRisk" or "Satisfaction"))
            throw new ArgumentOutOfRangeException(nameof(modelName), modelName, "Only the active SLA and Satisfaction models are supported.");
    }

    private IPredictionGeneration CreateGeneration(
        string modelName,
        ITransformer transformer,
        ModelMetadata metadata)
    {
        return modelName switch
        {
            "SlaRisk" => new PredictionGeneration<SlaRiskData, SlaRiskPrediction>(
                modelName,
                transformer,
                metadata,
                _mlContext,
                CreateSlaRiskProbe,
                prediction => float.IsFinite(prediction.ProbabiliteDepassement)),
            "Satisfaction" => new PredictionGeneration<SatisfactionData, SatisfactionPrediction>(
                modelName,
                transformer,
                metadata,
                _mlContext,
                CreateSatisfactionProbe,
                prediction => float.IsFinite(prediction.NotePredite)),
            _ => throw new ArgumentOutOfRangeException(nameof(modelName), modelName, "Unsupported model.")
        };
    }

    private static SlaRiskData CreateSlaRiskProbe() => new()
    {
        CategorieId = 1,
        Priorite = 1f,
        CompanyId = 1,
        InterventionId = 1,
        JourSemaineSin = 0.5f,
        JourSemaineCos = 0.5f,
        MoisSin = 0.5f,
        MoisCos = 0.5f,
        HeureSin = 0.5f,
        HeureCos = 0.5f,
        AgentVelocity = 1f,
        AgentOpenTickets = 1f,
        AgentAvgResolutionMin = 10f,
        AgentExperience = 1f,
        AgentType = "runtime-probe",
        AgentRating = 4f,
        CollaborateursVelocity = 1f,
        CollaborateursAvgResolutionMin = 10f,
        CollaborateursOpenTickets = 1f,
        CollaborateursExperience = 1f,
        CollaborateursTempsPasseMoyen = 10f,
        CollaborateursCoutHoraireMoyen = 1f,
        CollaborateursRatingMoyen = 4f,
        CollaborateursSeniorRatio = 0.5f,
        NbCollaborateurs = 1f,
        DureeEstimeeMinutes = 30f,
        CoutHoraireAgent = 1f,
        PrixForfaitaire = 5f,
        SecteurEntreprise = "runtime-probe",
        MaxHeuresTraitementTicket = 24f,
        AgeMinutes = 60f,
        ElapsedSlaRatio = 0.5f,
        RemainingSlaMinutes = 660f,
        SampleWeight = 1f,
        DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        TicketId = 1,
        AsOf = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
        LandmarkPct = 0.5f,
        ObservationType = "RUNTIME_PROBE"
    };

    private static SatisfactionData CreateSatisfactionProbe() => new()
    {
        CategorieId = 1,
        Priorite = 1,
        CompanyId = 1,
        InterventionId = 1,
        AgentVelocity = 1f,
        AgentOpenTickets = 1f,
        AgentAvgResolutionMin = 10f,
        AgentRating = 4f,
        AgentTypeEncoded = "runtime-probe",
        NbCollaborateurs = 1f,
        CoutEstime = 5f,
        CoutEstimeParMinute = 1f,
        DureeEstimeeMinutes = 30f,
        PrixForfaitaire = 5f,
        SecteurEntreprise = "runtime-probe",
        ClientNombreTicketsPrecedents = 1f,
        ClientHistoriqueNoteMoyenne = 3f,
        ClientHistoriqueDisponible = 1f,
        AgentNombreTicketsPrecedents = 1f,
        AgentHistoriqueNoteMoyenne = 3f,
        AgentHistoriqueDisponible = 1f,
        CategorieNombreTicketsPrecedents = 1f,
        CategorieHistoriqueNoteMoyenne = 3f,
        CategorieHistoriqueDisponible = 1f,
        SampleWeight = 1f,
        Note = 3f,
        DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        TicketId = 1
    };

    private interface IPredictionGeneration
    {
        string ModelName { get; }
        string GenerationId { get; }
        int RetainedEngineCount { get; }
        ITransformer Transformer { get; }
        ModelMetadata Metadata { get; }
        void SetRuntimeArtifactPath(string artifactPath);
        void ValidateCanPredict();
        void Acquire();
        object Predict(object input);
        void Release();
        void Retire();
    }

    private sealed class PredictionGeneration<TInput, TPrediction> : IPredictionGeneration
        where TInput : class
        where TPrediction : class, new()
    {
        private readonly MLContext _mlContext;
        private readonly Func<TInput> _probeFactory;
        private readonly Func<TPrediction, bool> _isValidPrediction;
        private readonly object _sync = new();
        private readonly System.Collections.Concurrent.ConcurrentBag<PredictionEngine<TInput, TPrediction>> _engines = new();
        private int _retainedEngineCount;
        private int _activeRequests;
        private bool _retired;

        public PredictionGeneration(
            string modelName,
            ITransformer transformer,
            ModelMetadata metadata,
            MLContext mlContext,
            Func<TInput> probeFactory,
            Func<TPrediction, bool> isValidPrediction)
        {
            ModelName = modelName;
            Transformer = transformer;
            Metadata = metadata;
            _mlContext = mlContext;
            _probeFactory = probeFactory;
            _isValidPrediction = isValidPrediction;
        }

        public string ModelName { get; }
        public string GenerationId =>
            $"{Metadata.Version}:{Metadata.FileHashSha256}:{Metadata.MetadataSHA256}";
        public ITransformer Transformer { get; }
        public ModelMetadata Metadata { get; private set; }
        public int RetainedEngineCount
        {
            get
            {
                lock (_sync)
                    return _retainedEngineCount;
            }
        }

        public void ValidateCanPredict()
        {
            var engine = CreateEngine();
            try
            {
                if (!_isValidPrediction(engine.Predict(_probeFactory())))
                    throw new MlTrainingException(ModelName, "The candidate model returned a non-finite warm-up prediction.");
            }
            finally
            {
                ReturnEngine(engine);
            }
        }

        public void SetRuntimeArtifactPath(string artifactPath)
        {
            Metadata = Metadata with
            {
                ModelPath = artifactPath,
                RuntimeCanonicalArtifact = artifactPath
            };
        }

        public void Acquire()
        {
            lock (_sync)
            {
                if (_retired)
                    throw new InvalidOperationException($"Model generation '{ModelName}' is already retired.");
                _activeRequests++;
            }
        }

        public object Predict(object input)
        {
            var engine = RentEngine();
            try
            {
                var prediction = engine.Predict((TInput)input);
                if (!_isValidPrediction(prediction))
                    throw new InvalidOperationException($"Model generation '{ModelName}' returned a non-finite prediction.");
                return prediction;
            }
            finally
            {
                ReturnEngine(engine);
            }
        }

        public void Release()
        {
            lock (_sync)
            {
                _activeRequests--;
                if (_retired && _activeRequests == 0)
                    DisposeIdleEngines();
            }
        }

        public void Retire()
        {
            lock (_sync)
            {
                _retired = true;
                if (_activeRequests == 0)
                    DisposeIdleEngines();
            }
        }

        private PredictionEngine<TInput, TPrediction> RentEngine()
        {
            lock (_sync)
            {
                if (_engines.TryTake(out var engine))
                {
                    _retainedEngineCount--;
                    return engine;
                }
            }

            return CreateEngine();
        }

        private void ReturnEngine(PredictionEngine<TInput, TPrediction> engine)
        {
            lock (_sync)
            {
                if (_retired)
                {
                    DisposeEngine(engine);
                }
                else if (_retainedEngineCount < MaxRetainedPredictionEnginesPerGeneration)
                {
                    _engines.Add(engine);
                    _retainedEngineCount++;
                }
                else
                {
                    DisposeEngine(engine);
                }
            }
        }

        private PredictionEngine<TInput, TPrediction> CreateEngine()
            => _mlContext.Model.CreatePredictionEngine<TInput, TPrediction>(Transformer);

        private void DisposeIdleEngines()
        {
            while (_engines.TryTake(out var engine))
            {
                _retainedEngineCount--;
                DisposeEngine(engine);
            }
        }

        private static void DisposeEngine(PredictionEngine<TInput, TPrediction> engine)
        {
            if (engine is IDisposable disposable)
                disposable.Dispose();
        }
    }

    private sealed class PreparedGeneration : IPreparedModelGeneration
    {
        private IPredictionGeneration? _generation;

        public PreparedGeneration(ModelProvider owner, IPredictionGeneration generation)
        {
            Owner = owner;
            _generation = generation;
        }

        public ModelProvider Owner { get; }
        public string ModelName => _generation?.ModelName ?? throw new ObjectDisposedException(nameof(PreparedGeneration));

        public IPredictionGeneration Transfer()
            => Interlocked.Exchange(ref _generation, null)
                ?? throw new ObjectDisposedException(nameof(PreparedGeneration));

        public void Dispose()
            => Interlocked.Exchange(ref _generation, null)?.Retire();
    }

    private sealed class SemaphoreLease : IDisposable
    {
        private SemaphoreSlim? _semaphore;

        public SemaphoreLease(SemaphoreSlim semaphore) => _semaphore = semaphore;

        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
