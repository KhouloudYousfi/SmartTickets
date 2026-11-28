using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Microsoft.ML.Data;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Training;
using SmartTickets.ML.Hosting;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Training.Trainers;

/// <summary>
/// Service d'entrainement de modeles ML.NET.
/// Orchestr le cycle complet : entrainement, evaluation, sauvegarde, invalidation cache.
///
/// Le service est completement generique : il accepte n'importe quel ITrainingPipeline
/// sans aucun switch sur le nom, le type ou le fichier du modele.
/// Toutes les informations necessaires sont fournies par le pipeline.
///
/// Hyperparametres du split supervise :
/// - Fraction validation : MlOptions.ValidationFraction (configurable, defaut 0.10)
/// - Fraction final test : MlOptions.FinalTestFraction (configurable, defaut 0.10)
/// - Ordre chronologique obligatoire : DateCreation ASC puis TicketId ASC
/// - Taille minimale : MlOptions.MinTrainingSamples (defaut 100)
///
/// Sauvegarde canonique :
/// - Modele : {ModelsBasePath}/{modelName}/model.zip
/// - Metadonnees : {ModelsBasePath}/{modelName}/metadata.json
/// </summary>
public class TrainerService : ITrainerService
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> MetricsHistoryLocks =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly MLContext _mlContext;
    private readonly IModelProvider _modelProvider;
    private readonly IOptions<MlOptions> _options;
    private readonly ILogger<TrainerService> _logger;
    private readonly ICalibrationMonitor _calibrationMonitor;
    private readonly IDatasetQualityService? _datasetQualityService;
    private readonly IModelGenerationRuntime _modelGenerationRuntime;
    private readonly SmartTickets.ML.Provenance.IMetadataGenerator _metadataGenerator;
    private readonly ModelDirectoryPublisher _modelPublisher;

    private static ModelMetadata WithTrainingSourceProvenance(
        ModelMetadata metadata,
        TrainingRunContext runContext)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(runContext);
        return metadata with
        {
            TrainingSourceGitHead = runContext.TrainingSourceGitHead,
            TrainingSourceGitBranch = runContext.TrainingSourceGitBranch,
            TrainingSourceDirty = runContext.TrainingSourceDirty,
            TrainingSourceFilesSha256 = runContext.TrainingSourceFilesSha256,
            TrainingSourceFileParityStatus = runContext.TrainingSourceFileParityStatus,
            TrainingSourceExpectedFileCount = runContext.TrainingSourceExpectedFileCount,
            TrainingSourceVerifiedFileCount = runContext.TrainingSourceVerifiedFileCount,
            TrainingSourceSnapshotPath = runContext.TrainingSourceSnapshotPath,
            TrainingSourceSnapshotSha256 = runContext.TrainingSourceSnapshotSha256,
            TrainingSourceSnapshotTimestampUtc = runContext.TrainingSourceSnapshotTimestampUtc,
            TrainingSourceSnapshotStatus = runContext.TrainingSourceSnapshotStatus,
            TrainingSourceSnapshotGitHead = runContext.TrainingSourceSnapshotGitHead,
            TrainingSourceSnapshotGitBranch = runContext.TrainingSourceSnapshotGitBranch,
            TrainingSourceSnapshotDirty = runContext.TrainingSourceSnapshotDirty
        };
    }

    /// <summary>
    /// Initialise une nouvelle instance du service d'entrainement.
    /// </summary>
    public TrainerService(
        MLContext mlContext,
        IModelProvider modelProvider,
        IOptions<MlOptions> options,
        ILogger<TrainerService> logger,
        ICalibrationMonitor calibrationMonitor,
    IModelGenerationRuntime modelGenerationRuntime,
    IDatasetQualityService? datasetQualityService = null,
    SmartTickets.ML.Provenance.IMetadataGenerator? metadataGenerator = null,
    IModelFileSystem? fileSystem = null)
    {
    _mlContext = mlContext ?? throw new ArgumentNullException(nameof(mlContext));
    _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
    _options = options ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _calibrationMonitor = calibrationMonitor ?? throw new ArgumentNullException(nameof(calibrationMonitor));
    _datasetQualityService = datasetQualityService; // optional: may be null in tests or older callers
    _modelGenerationRuntime = modelGenerationRuntime ?? throw new ArgumentNullException(nameof(modelGenerationRuntime));
    _metadataGenerator = metadataGenerator ?? new SmartTickets.ML.Provenance.MetadataGeneratorAdapter();
    _modelPublisher = new ModelDirectoryPublisher(
        fileSystem ?? new PhysicalModelFileSystem(),
        _logger);
    }

    /// <inheritdoc />
    public Task<ModelEvaluationResult> TrainAsync(
        ITrainingPipeline pipeline,
        IDataView trainData,
        IDataView testData,
        CancellationToken cancellationToken = default)
        => TrainAsync(
            pipeline,
            trainData,
            testData,
            cancellationToken,
            new TrainingRunContext { ModelName = pipeline.ModelName });

    public Task<ModelEvaluationResult> TrainAsync(
        ITrainingPipeline pipeline,
        TrainingDataset dataset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return TrainAsync(
            pipeline,
            dataset.Data,
            cancellationToken,
            new TrainingRunContext
            {
                ModelName = pipeline.ModelName,
                Dataset = dataset.Provenance
            });
    }

    public Task<ModelEvaluationResult> TrainAsync(
            ITrainingPipeline pipeline,
            IDataView dataView,
            CancellationToken cancellationToken = default)
            => TrainAsync(pipeline, dataView, cancellationToken, null);

    internal Task<ModelEvaluationResult> TrainDevelopmentAsync(
        ITrainingPipeline pipeline,
        IDataView dataView,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(dataView);
        cancellationToken.ThrowIfCancellationRequested();

        var rows = MaterializeRows(dataView, pipeline.InputType);
        var split = pipeline.ModelName == "SlaRisk"
            ? SplitCandidateBForDevelopment(rows)
            : TrainingSplitHelper.ComputeChronologicalSplit(rows, testFraction: 0.20d);
        if (split.Train.Count == 0 || split.Test.Count == 0)
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                $"Development split is invalid (train={split.Train.Count}, validation={split.Test.Count}).");
        }

        var trainData = LoadRowsAsDataView(pipeline.InputType, split.Train);
        var validationData = LoadRowsAsDataView(pipeline.InputType, split.Test);
        trainData = RecomputeTrainOnlySampleWeights(pipeline, trainData);

        var stopwatch = Stopwatch.StartNew();
        var model = pipeline.BuildPipeline(_mlContext).Fit(trainData);
        stopwatch.Stop();

        cancellationToken.ThrowIfCancellationRequested();
        var evaluation = EvaluateModel(pipeline, model, validationData);
        return Task.FromResult(evaluation with
        {
            EvaluationSet = "Validation",
            TrainingDurationMs = stopwatch.ElapsedMilliseconds
        });
    }

    /// <inheritdoc />
    public async Task<ModelEvaluationResult> TrainAsync(
        ITrainingPipeline pipeline,
        IDataView dataView,
        CancellationToken cancellationToken,
        TrainingRunContext? runContext)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(dataView);
        EnsureCanonicalPublicationContract(pipeline);

        _logger.LogInformation(
            "Demarrage de l'entrainement du modele {ModelName}",
            pipeline.ModelName);

        // Validation : taille minimale du dataset
        var rowCount = CountRows(dataView);
        if (rowCount < _options.Value.MinTrainingSamples)
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                $"Dataset insuffisant. Lignes : {rowCount}, minimum requis : {_options.Value.MinTrainingSamples}.");
        }

        // Split chronologique 80/10/10 : train, validation, final test (holdout protégé).
        IDataView trainSet;
        IDataView validationSet;
        IDataView finalTestSet;

        if (!string.IsNullOrEmpty(pipeline.ChronologicalSortColumnName))
        {
            (trainSet, validationSet, finalTestSet) = ChronologicalTrainValidationFinalTestSplit(
                dataView,
                pipeline,
                _options.Value.ValidationFraction,
                _options.Value.FinalTestFraction);
            _logger.LogDebug(
                "Split chronologique effectue : {TrainFraction:P0} train / {ValidationFraction:P0} validation / {FinalTestFraction:P0} final test (colonne : {SortColumn})",
                1.0 - _options.Value.ValidationFraction - _options.Value.FinalTestFraction,
                _options.Value.ValidationFraction,
                _options.Value.FinalTestFraction,
                pipeline.ChronologicalSortColumnName);
        }
        else
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                "Le protocole supervise exige un ordre chronologique explicite (DateCreation ASC, TicketId ASC). " +
                "Aucun fallback aleatoire ni split legacy 80/20 n'est autorise pour Validation/FinalTest.");
        }

        trainSet = RecomputeTrainOnlySampleWeights(pipeline, trainSet);

        runContext ??= new TrainingRunContext
        {
            ModelName = pipeline.ModelName,
            Dataset = TrainingDatasetProvenance.FromDataView(
                dataView,
                pipeline.ModelName,
                "FeatureSchema:" + pipeline.InputType.FullName,
                "ProviderLabels")
        };
        var splitCounts = TrainingSplitCounts.Create(
            rowCount,
            _options.Value.ValidationFraction,
            _options.Value.FinalTestFraction);
        runContext = runContext with
        {
            TrainSamples = splitCounts.TrainSamples,
            ValidationSamples = splitCounts.ValidationSamples,
            FinalTestSamples = splitCounts.FinalTestSamples
        };
        return await TrainAsync(pipeline, trainSet, validationSet, cancellationToken, runContext)
            .ConfigureAwait(false);
    }

    private IDataView RecomputeTrainOnlySampleWeights(ITrainingPipeline pipeline, IDataView trainData)
    {
        if (pipeline.ModelName == "Satisfaction")
        {
            var satisfactionRows = _mlContext.Data.CreateEnumerable<SatisfactionData>(trainData, reuseRowObject: false).ToList();
            ApplyTrainOnlySampleWeights(satisfactionRows);
            return _mlContext.Data.LoadFromEnumerable(satisfactionRows);
        }

        if (pipeline.ModelName == "SlaRisk")
        {
            var slaRows = _mlContext.Data.CreateEnumerable<SlaRiskData>(trainData, reuseRowObject: false).ToList();
            ValidateSlaRiskTrainingWeights(slaRows);
            return trainData;
        }

        return trainData;
    }

    /// <summary>
    /// Split chronologique conforme au protocole de développement : 80% train, 10% validation, 10% final test.
    /// Le final test est détaché et n'est pas consommé dans le cycle de validation itérative.
    /// </summary>
    private (IDataView Train, IDataView Validation, IDataView FinalTest) ChronologicalTrainValidationFinalTestSplit(
        IDataView dataView,
        ITrainingPipeline pipeline,
        double validationFraction,
        double finalTestFraction)
    {
        var rowCount = CountRows(dataView);
        if (rowCount <= 1)
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                $"Dataset trop petit pour un split chronologique ({rowCount} lignes).");
        }

        var rows = MaterializeRows(dataView, pipeline.InputType);
        var split = pipeline.ModelName == "SlaRisk"
            ? TrainingSplitHelper.SplitCandidateBAssignedRows(rows)
            : TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, validationFraction, finalTestFraction);
        var trainRows = split.Train;
        var validationRows = split.Validation;
        var finalTestRows = split.FinalTest;

        if (trainRows.Count <= 0)
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                $"Split chronologique invalide pour {rowCount} lignes (train={trainRows.Count}, validation={validationRows.Count}, finalTest={finalTestRows.Count}).");
        }

        var loadMethods = typeof(DataOperationsCatalog)
            .GetMethods()
            .Where(m => m.Name == "LoadFromEnumerable" && m.IsGenericMethod)
            .ToList();

        MethodInfo? selectedLoad = null;
        foreach (var m in loadMethods)
        {
            var parameters = m.GetParameters();
            if (parameters.Length >= 1 && parameters[0].ParameterType.IsGenericType &&
                parameters[0].ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                selectedLoad = m;
                break;
            }
        }

        if (selectedLoad == null)
            throw new InvalidOperationException("Aucune surcharge appropriée de LoadFromEnumerable n'a été trouvée.");

        var selectedParams = selectedLoad.GetParameters();
        var genericLoad = selectedLoad.MakeGenericMethod(pipeline.InputType);

        var listType = typeof(List<>).MakeGenericType(pipeline.InputType);
        var trainTypedList = (System.Collections.IList)Activator.CreateInstance(listType)!;
        var validationTypedList = (System.Collections.IList)Activator.CreateInstance(listType)!;
        var finalTypedList = (System.Collections.IList)Activator.CreateInstance(listType)!;

        foreach (var o in trainRows)
            trainTypedList.Add(o);
        foreach (var o in validationRows)
            validationTypedList.Add(o);
        foreach (var o in finalTestRows)
            finalTypedList.Add(o);

        object?[] BuildArgs(System.Collections.IList typedList)
        {
            var args = new object?[selectedParams.Length];
            for (int i = 0; i < selectedParams.Length; i++)
            {
                var pType = selectedParams[i].ParameterType;
                if (pType.IsGenericType && pType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                {
                    args[i] = typedList;
                }
                else if (pType == typeof(bool))
                {
                    args[i] = false;
                }
                else
                {
                    args[i] = (object?)null;
                }
            }
            return args;
        }

        var trainArgs = BuildArgs(trainTypedList);
        var validationArgs = BuildArgs(validationTypedList);
        var finalTestArgs = BuildArgs(finalTypedList);

        var trainInvokeArgs = new object[trainArgs.Length];
        for (int i = 0; i < trainArgs.Length; i++) trainInvokeArgs[i] = trainArgs[i]!;
        var validationInvokeArgs = new object[validationArgs.Length];
        for (int i = 0; i < validationArgs.Length; i++) validationInvokeArgs[i] = validationArgs[i]!;
        var finalTestInvokeArgs = new object[finalTestArgs.Length];
        for (int i = 0; i < finalTestArgs.Length; i++) finalTestInvokeArgs[i] = finalTestArgs[i]!;

        var trainData = (IDataView)genericLoad.Invoke(_mlContext.Data, trainInvokeArgs)!;
        var validationData = (IDataView)genericLoad.Invoke(_mlContext.Data, validationInvokeArgs)!;
        var finalTestData = (IDataView)genericLoad.Invoke(_mlContext.Data, finalTestInvokeArgs)!;

        return (trainData, validationData, finalTestData);
    }

    internal static void ApplyTrainOnlySampleWeights(IList<SatisfactionData> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var labelCounts = rows
            .GroupBy(r => (int)Math.Round(r.Note, MidpointRounding.AwayFromZero))
            .ToDictionary(g => g.Key, g => g.Count());

        var totalCount = rows.Count;
        var classCount = labelCounts.Count;
        foreach (var row in rows)
        {
            var label = (int)Math.Round(row.Note, MidpointRounding.AwayFromZero);
            var weight = labelCounts.TryGetValue(label, out var count)
                ? (float)totalCount / (classCount * count)
                : 1f;
            row.SampleWeight = Math.Clamp(weight, 0.5f, 2f);
        }

        var meanWeight = rows.Average(r => r.SampleWeight);
        if (meanWeight > 0f)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].SampleWeight /= meanWeight;
            }
        }
    }

    internal static void EnsureCanonicalPublicationContract(ITrainingPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (string.Equals(pipeline.ModelName, "SlaRisk", StringComparison.Ordinal)
            && (pipeline is not SlaRiskPipeline slaRiskPipeline
                || !slaRiskPipeline.SelectedFeatureNames.SequenceEqual(
                    SlaRiskPipeline.FinalFeatureNames,
                    StringComparer.Ordinal)))
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                "SlaRisk training is accepted only through the canonical pipeline and its grouped OOF Platt workflow.");
        }
    }

    private SlaRiskCalibratedTraining FitSlaRiskWithGroupedOof(
        SlaRiskPipeline pipeline,
        IDataView trainData,
        CancellationToken cancellationToken)
    {
        var rows = _mlContext.Data.CreateEnumerable<SlaRiskData>(trainData, reuseRowObject: false).ToArray();
        const int foldCount = 5;
        var hyperparameters = _options.Value.SlaRisk.Hyperparameters;
        var seed = hyperparameters.TryGetValue("seed", out var configuredSeed)
            ? configuredSeed is JsonElement seedElement && seedElement.ValueKind == JsonValueKind.Number
                ? seedElement.GetInt32()
                : Convert.ToInt32(configuredSeed)
            : 42;
        var foldAssignments = AssignSlaRiskOofFolds(rows, foldCount, seed);
        var oofRows = new List<SlaRiskOofPrediction>(rows.Length);

        for (var fold = 0; fold < foldCount; fold++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var heldOutTicketIds = foldAssignments
                .Where(assignment => assignment.Value == fold)
                .Select(assignment => assignment.Key)
                .ToHashSet();
            var foldTrainingRows = rows
                .Where(row => !heldOutTicketIds.Contains(row.TicketId))
                .ToArray();
            var heldOutRows = rows
                .Where(row => heldOutTicketIds.Contains(row.TicketId))
                .ToArray();
            if (heldOutTicketIds.Count == 0 || foldTrainingRows.Length == 0 || heldOutRows.Length == 0
                || foldTrainingRows.Any(row => heldOutTicketIds.Contains(row.TicketId)))
            {
                throw new MlTrainingException(pipeline.ModelName, $"Grouped OOF fold {fold} is empty or leaks TicketId groups.");
            }

            var foldModel = pipeline.BuildPipeline(_mlContext)
                .Fit(_mlContext.Data.LoadFromEnumerable(foldTrainingRows));
            var scored = foldModel.Transform(_mlContext.Data.LoadFromEnumerable(heldOutRows));
            var foldPredictions = _mlContext.Data.CreateEnumerable<SlaRiskRawOofScore>(
                    scored,
                    reuseRowObject: false)
                .ToArray();
            if (foldPredictions.Length != heldOutRows.Length
                || foldPredictions.Any(prediction =>
                    !heldOutTicketIds.Contains(prediction.TicketId)
                    || !float.IsFinite(prediction.Score)
                    || !float.IsFinite(prediction.SampleWeight)
                    || prediction.SampleWeight <= 0f))
            {
                throw new MlTrainingException(
                    pipeline.ModelName,
                    $"Grouped OOF fold {fold} failed row-count, score, weight, or held-out TicketId validation.");
            }

            oofRows.AddRange(foldPredictions.Select(prediction => new SlaRiskOofPrediction(
                prediction.TicketId,
                prediction.Label,
                prediction.Score,
                prediction.PredictedLabel,
                prediction.SampleWeight,
                fold,
                null)));
        }

        ValidateSlaRiskOofRows(rows, oofRows, foldAssignments, foldCount);
        if (oofRows.All(row => !row.Label) || oofRows.All(row => row.Label))
        {
            throw new MlTrainingException(pipeline.ModelName, "Grouped OOF calibration requires both label classes.");
        }

        var calibrationData = _mlContext.Data.LoadFromEnumerable(oofRows.Select(row => new SlaRiskCalibrationInput
        {
            Label = row.Label,
            Score = row.Score,
            SampleWeight = row.SampleWeight
        }));
        var plattCalibrator = _mlContext.BinaryClassification.Calibrators.Platt(
                labelColumnName: nameof(SlaRiskCalibrationInput.Label),
                scoreColumnName: nameof(SlaRiskCalibrationInput.Score),
                exampleWeightColumnName: nameof(SlaRiskCalibrationInput.SampleWeight))
            .Fit(calibrationData);

        var calibratedOofRows = _mlContext.Data.CreateEnumerable<SlaRiskCalibratedProbability>(
                plattCalibrator.Transform(calibrationData),
                reuseRowObject: false)
            .ToArray();
        if (calibratedOofRows.Length != oofRows.Count
            || calibratedOofRows.Where((row, index) =>
                !float.IsFinite(row.Probability)
                || row.Probability is < 0f or > 1f
                || row.Score != oofRows[index].Score)
                .Any())
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                "TicketId-grouped OOF Platt calibration did not preserve every finite score and probability.");
        }

        for (var index = 0; index < oofRows.Count; index++)
        {
            oofRows[index] = oofRows[index] with { Probability = calibratedOofRows[index].Probability };
        }

        var finalForest = pipeline.BuildPipeline(_mlContext).Fit(trainData);
        var calibratedModel = new TransformerChain<ITransformer>(
            new ITransformer[] { finalForest, plattCalibrator });
        var evidence = new SlaRiskOofCalibrationEvidence(
            foldCount,
            foldAssignments,
            oofRows,
            plattCalibrator,
            seed);
        return new SlaRiskCalibratedTraining(calibratedModel, evidence);
    }

    internal static IReadOnlyDictionary<int, int> AssignSlaRiskOofFolds(
        IEnumerable<SlaRiskData> rows,
        int foldCount,
        int seed)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (foldCount < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(foldCount));
        }

        var random = new Random(seed);
        var groups = rows
            .GroupBy(row => row.TicketId)
            .OrderBy(group => group.Key)
            .Select(group => new
            {
                TicketId = group.Key,
                PositiveCount = group.Count(row => row.SlaDepasse),
                RowCount = group.Count(),
                TieBreaker = random.Next()
            })
            .OrderByDescending(group => group.PositiveCount)
            .ThenBy(group => group.TieBreaker)
            .ToArray();
        if (groups.Length < foldCount)
        {
            throw new ArgumentException("There must be at least one distinct TicketId per OOF fold.", nameof(rows));
        }

        var foldPositiveCounts = new int[foldCount];
        var foldRowCounts = new int[foldCount];
        var assignments = new Dictionary<int, int>(groups.Length);
        foreach (var group in groups)
        {
            var fold = Enumerable.Range(0, foldCount)
                .OrderBy(index => foldPositiveCounts[index])
                .ThenBy(index => foldRowCounts[index])
                .ThenBy(index => index)
                .First();
            assignments.Add(group.TicketId, fold);
            foldPositiveCounts[fold] += group.PositiveCount;
            foldRowCounts[fold] += group.RowCount;
        }

        return assignments;
    }

    private static void ValidateSlaRiskOofRows(
        IReadOnlyCollection<SlaRiskData> trainingRows,
        IReadOnlyCollection<SlaRiskOofPrediction> oofRows,
        IReadOnlyDictionary<int, int> foldAssignments,
        int foldCount)
    {
        var expectedTicketIds = trainingRows.Select(row => row.TicketId).ToHashSet();
        var expectedGroups = trainingRows
            .GroupBy(row => (row.TicketId, row.SlaDepasse, row.SampleWeight))
            .ToDictionary(group => group.Key, group => group.Count());
        var actualGroups = oofRows
            .GroupBy(row => (row.TicketId, row.Label, row.SampleWeight))
            .ToDictionary(group => group.Key, group => group.Count());
        if (oofRows.Count != trainingRows.Count
            || !foldAssignments.Keys.ToHashSet().SetEquals(expectedTicketIds)
            || expectedGroups.Count != actualGroups.Count
            || expectedGroups.Any(group => !actualGroups.TryGetValue(group.Key, out var count) || count != group.Value)
            || oofRows.Any(row => !foldAssignments.TryGetValue(row.TicketId, out var fold)
                || row.Fold != fold))
        {
            throw new MlTrainingException(
                "SlaRisk",
                "Grouped OOF predictions must contain exactly one held-out score per training observation with TicketId-disjoint folds.");
        }

        for (var fold = 0; fold < foldCount; fold++)
        {
            if (!foldAssignments.Values.Contains(fold))
            {
                throw new MlTrainingException("SlaRisk", $"Grouped OOF fold {fold} has no held-out TicketId.");
            }
        }
    }

    private static void EnsureCanonicalPublicationContract(
        ITrainingPipeline pipeline,
        ITransformer model,
        SlaRiskOofCalibrationEvidence evidence)
    {
        EnsureCanonicalPublicationContract(pipeline);
        if (pipeline.ModelName != "SlaRisk")
        {
            return;
        }

        if (model is not TransformerChain<ITransformer>
            || !ContainsSameTransformer(model, evidence.Calibrator)
            || evidence.FoldCount != 5
            || evidence.OofRows.Count == 0
            || evidence.FoldAssignments.Count == 0)
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                "SlaRisk publication requires the fitted Platt transformer in the model and persisted TicketId-grouped OOF evidence.");
        }

        ValidateSlaRiskOofEvidence(evidence);
    }

    private static bool ContainsSameTransformer(ITransformer root, ITransformer expected)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (ReferenceEquals(current, expected))
            {
                return true;
            }

            if (!visited.Add(current) || current.GetType().IsPrimitive || current is string)
            {
                continue;
            }

            if (current is System.Collections.IEnumerable items)
            {
                foreach (var item in items)
                {
                    if (item is not null)
                    {
                        pending.Push(item);
                    }
                }
            }

            for (var type = current.GetType(); type is not null; type = type.BaseType)
            {
                foreach (var field in type.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.GetValue(current) is { } value && !value.GetType().IsPrimitive && value is not string)
                    {
                        pending.Push(value);
                    }
                }
            }
        }

        return false;
    }

    private static void ValidateSlaRiskOofEvidence(SlaRiskOofCalibrationEvidence evidence)
    {
        if (!string.Equals(
                evidence.Calibrator.GetType().FullName,
                "Microsoft.ML.Calibrators.PlattCalibratorTransformer",
                StringComparison.Ordinal))
        {
            throw new MlTrainingException("SlaRisk", "The SlaRisk OOF calibrator must be a fitted PlattCalibratorTransformer.");
        }

        if (evidence.OofRows.Any(row => !evidence.FoldAssignments.TryGetValue(row.TicketId, out var fold)
            || row.Fold != fold
            || !float.IsFinite(row.Score)
            || !row.Probability.HasValue
            || !float.IsFinite(row.Probability.Value)
            || row.Probability.Value is < 0f or > 1f
            || !float.IsFinite(row.SampleWeight)
            || row.SampleWeight <= 0f))
        {
            throw new MlTrainingException("SlaRisk", "The persisted OOF rows do not satisfy the grouped calibration contract.");
        }
    }

    private sealed record SlaRiskCalibratedTraining(
        ITransformer Model,
        SlaRiskOofCalibrationEvidence Evidence);

    private sealed record SlaRiskOofCalibrationEvidence(
        int FoldCount,
        IReadOnlyDictionary<int, int> FoldAssignments,
        List<SlaRiskOofPrediction> OofRows,
        ITransformer Calibrator,
        int Seed);

    private sealed record SlaRiskOofPrediction(
        int TicketId,
        bool Label,
        float Score,
        bool PredictedLabel,
        float SampleWeight,
        int Fold,
        float? Probability);

    private sealed class SlaRiskRawOofScore
    {
        [ColumnName("Label")]
        public bool Label { get; set; }

        public float Score { get; set; }
        public bool PredictedLabel { get; set; }
        public float SampleWeight { get; set; }
        public int TicketId { get; set; }
    }

    private sealed class SlaRiskCalibrationInput
    {
        [ColumnName("Label")]
        public bool Label { get; set; }

        public float Score { get; set; }
        public float SampleWeight { get; set; }
    }

    private sealed class SlaRiskCalibratedProbability
    {
        public float Score { get; set; }
        public float Probability { get; set; }
    }

    internal static void ValidateSlaRiskTrainingWeights(IReadOnlyCollection<SlaRiskData> rows)
    {
        foreach (var row in rows)
        {
            if (!float.IsFinite(row.SampleWeight) || row.SampleWeight <= 0f)
            {
                throw new InvalidOperationException(
                    $"SlaRisk Current-State row for TicketId {row.TicketId} has an invalid explicit SampleWeight.");
            }
        }

        var invalidTicket = rows
            .GroupBy(row => row.TicketId)
            .FirstOrDefault(group => Math.Abs(group.Sum(row => row.SampleWeight) - 1f) > 1e-5f);
        if (invalidTicket is not null)
        {
            throw new InvalidOperationException(
                $"SlaRisk Current-State weights for TicketId {invalidTicket.Key} do not sum to one.");
        }
    }

    private static (List<object> Train, List<object> Test) SplitCandidateBForDevelopment(
        IEnumerable<object> rows)
    {
        var split = TrainingSplitHelper.SplitCandidateBAssignedRows(rows);
        return (split.Train, split.Validation);
    }

    private List<object> MaterializeRows(IDataView dataView, Type inputType)
    {
        var method = typeof(TrainerService)
            .GetMethod(nameof(MaterializeRowsGeneric), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(inputType);
        return (List<object>)method.Invoke(null, new object?[] { _mlContext, dataView })!;
    }

    private IDataView LoadRowsAsDataView(Type inputType, IEnumerable<object> rows)
    {
        var loadMethod = typeof(DataOperationsCatalog)
            .GetMethods()
            .Where(m => m.Name == "LoadFromEnumerable" && m.IsGenericMethod)
            .Select(m => new { Method = m, Parameters = m.GetParameters() })
            .FirstOrDefault(x =>
                x.Parameters.Length >= 1
                && x.Parameters[0].ParameterType.IsGenericType
                && x.Parameters[0].ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>));

        if (loadMethod is null)
        {
            throw new InvalidOperationException("Aucune surcharge appropriée de LoadFromEnumerable n'a été trouvée.");
        }

        var typedList = (System.Collections.IList)Activator.CreateInstance(
            typeof(List<>).MakeGenericType(inputType))!;
        foreach (var row in rows)
        {
            typedList.Add(row);
        }

        var genericLoad = loadMethod.Method.MakeGenericMethod(inputType);
        var args = new object?[loadMethod.Parameters.Length];
        for (var i = 0; i < loadMethod.Parameters.Length; i++)
        {
            var parameterType = loadMethod.Parameters[i].ParameterType;
            args[i] = parameterType.IsGenericType
                && parameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? typedList
                : parameterType == typeof(bool)
                    ? false
                    : null;
        }

        return (IDataView)genericLoad.Invoke(_mlContext.Data, args)!;
    }


    private static List<object> MaterializeRowsGeneric<T>(MLContext mlContext, IDataView dataView) where T : class, new()
    {
        // Some ML.NET overloads require a reference type with a parameterless constructor.
        return mlContext.Data.CreateEnumerable<T>(dataView, reuseRowObject: false)
            .Cast<object>()
            .ToList();
    }

    /// <inheritdoc />
    public async Task<ModelEvaluationResult> TrainAsync(
        ITrainingPipeline pipeline,
        IDataView trainData,
        IDataView testData,
        CancellationToken cancellationToken = default,
        TrainingRunContext? runContext = null)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(trainData);
        ArgumentNullException.ThrowIfNull(testData);
        runContext ??= new TrainingRunContext { ModelName = pipeline.ModelName };

        await AppendHistoryEventAsync(runContext, "attempt_started", null, cancellationToken)
            .ConfigureAwait(false);

        var stopwatch = Stopwatch.StartNew();
        ITransformer? model = null;

        try
        {
            // === 1. Construction du pipeline ===
            _logger.LogInformation(
                "Construction du pipeline {ModelName} (TaskType: {TaskType}, Algorithm: {Algorithm})",
                pipeline.ModelName,
                pipeline.TaskType,
                pipeline.AlgorithmName);

            var estimator = pipeline.BuildPipeline(_mlContext);

            // === Pre-training dataset quality check: abort early if dataset blocked ===
            try
            {
                if (_datasetQualityService != null)
                {
                    var dq = await _datasetQualityService.AnalyzeAsync(trainData, pipeline.ModelName, pipeline.InputType, pipeline.LabelColumnName, cancellationToken).ConfigureAwait(false);
                    if (dq is null)
                    {
                        _logger.LogError("DatasetQualityService returned no report for {ModelName}. Training blocked.", pipeline.ModelName);
                        throw new MlTrainingException(
                            pipeline.ModelName,
                            "Dataset quality validation returned an invalid empty report.");
                    }

                    if (dq.Status == DatasetQualityStatus.Blocked)
                    {
                        var issues = string.Join("; ", dq.BlockingIssues);
                        _logger.LogError("DatasetQualityService blocks training for {ModelName}: {Issues}", pipeline.ModelName, issues);
                        throw new MlTrainingException(pipeline.ModelName, $"Dataset quality blocks training: {issues}");
                    }
                }
            }
            catch (MlTrainingException)
            {
                throw; // propagate a deliberate training abort
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DatasetQualityService pre-check failed for {ModelName}. Training blocked.", pipeline.ModelName);
                throw new MlTrainingException(
                    pipeline.ModelName,
                    $"Dataset quality validation failed before training: {ex.Message}");
            }

            // === 2. Entrainement ===
            _logger.LogInformation(
                "Entrainement du modele {ModelName} sur le dataset d'entrainement...",
                pipeline.ModelName);

            SlaRiskOofCalibrationEvidence? slaRiskOofEvidence = null;
            if (string.Equals(pipeline.ModelName, "SlaRisk", StringComparison.Ordinal))
            {
                var calibratedTraining = FitSlaRiskWithGroupedOof(
                    (SlaRiskPipeline)pipeline,
                    trainData,
                    cancellationToken);
                model = calibratedTraining.Model;
                slaRiskOofEvidence = calibratedTraining.Evidence;
            }
            else
            {
                model = estimator.Fit(trainData);
            }

            stopwatch.Stop();
            var trainingDuration = stopwatch.ElapsedMilliseconds;

            _logger.LogInformation(
                "Entrainement du modele {ModelName} termine en {DurationMs} ms",
                pipeline.ModelName,
                trainingDuration);

            // === 3. Evaluation ===
            cancellationToken.ThrowIfCancellationRequested();

            var evaluationResult = EvaluateModel(pipeline, model, testData);
            evaluationResult = new ModelEvaluationResult
            {
                TrainingRunId = runContext.TrainingRunId,
                EvaluationSet = "Validation",
                ModelName = pipeline.ModelName,
                TaskType = pipeline.TaskType,
                TrainingDurationMs = trainingDuration,
                TestSetSize = evaluationResult.TestSetSize,
                Rms = evaluationResult.Rms,
                Mae = evaluationResult.Mae,
                Rsquared = evaluationResult.Rsquared,
                LossFunction = evaluationResult.LossFunction,
                Auc = evaluationResult.Auc,
                AuPrc = evaluationResult.AuPrc,
                F1Score = evaluationResult.F1Score,
                Accuracy = evaluationResult.Accuracy,
                PositivePrecision = evaluationResult.PositivePrecision,
                PositiveRecall = evaluationResult.PositiveRecall,
                BrierScore = evaluationResult.BrierScore,
                MeanReconstructionError = evaluationResult.MeanReconstructionError,
                StdReconstructionError = evaluationResult.StdReconstructionError,
                SuggestedThreshold = evaluationResult.SuggestedThreshold,
                EvaluatedAt = evaluationResult.EvaluatedAt
            };

            LogEvaluationMetrics(evaluationResult);

            // === 3b. Feature Importance (PFI) — Regression et BinaryClassification uniquement ===
            // La PFI n'est pas applicable au RandomizedPCA (non-supervise) de ML.NET.
            var topFeatures = ComputeFeatureImportance(pipeline, model, testData);
            var statisticalEvaluation = EvaluateRepeatedSeeds(
                pipeline,
                trainData,
                testData,
                evaluationResult,
                cancellationToken);
            if (statisticalEvaluation is { IsStable: false })
            {
                throw new MlTrainingException(
                    pipeline.ModelName,
                    $"Evaluation statistique instable : dispersion relative maximale " +
                    $"{statisticalEvaluation.MaximumRelativeStandardDeviation:P1}.");
            }

            using var modelUpdateLock = await _modelGenerationRuntime
                .AcquireModelUpdateLockAsync(pipeline.ModelName, cancellationToken)
                .ConfigureAwait(false);

            // Never persist an invalid first model: the absolute gate must apply
            // independently of whether a champion already exists.
            if (!PassesAbsoluteQualityGate(evaluationResult))
            {
                _logger.LogWarning(
                    "Challenger {ModelName} rejeté : métriques invalides ou sous le plancher de qualité.",
                    evaluationResult.ModelName);
                var rejection = new TrainingDecision
                {
                    Accepted = false,
                    Reason = "ABSOLUTE_QUALITY_GATE_FAILED",
                    AcceptanceScope = TrainingRunStatuses.ModelQualityAcceptanceScope
                };
                var rejectedTrainingRows = CountRows(trainData);
                var rejectedReport = BuildTrainingReport(
                    evaluationResult,
                    rejectedTrainingRows,
                    topFeatures) with
                {
                    StatisticalEvaluation = statisticalEvaluation,
                    TrainingRunId = runContext.TrainingRunId,
                    Decision = rejection,
                    Lifecycle = TrainingLifecycle.Trained().Evaluate().Reject(),
                    ModelQualityGateStatus = "FAILED"
                };
                await WriteTrainingReportFileAsync(
                        rejectedReport,
                        pipeline.ModelName,
                        runContext,
                        cancellationToken)
                    .ConfigureAwait(false);
                await AppendHistoryEventAsync(
                        runContext,
                        "rejected",
                        new { reason = rejection.Reason, decision = rejection, metrics = evaluationResult },
                        CancellationToken.None)
                    .ConfigureAwait(false);
                return evaluationResult;
            }

            // === 4. Champion vs Challenger (MLOps) ===
            var existingMetadata = _modelProvider.GetMetadata(pipeline.ModelName);
            TrainingDecision promotionDecision;
            if (existingMetadata?.Report != null)
            {
                var decision = EvaluateModelDecision(evaluationResult, existingMetadata.Report);
                promotionDecision = decision;
                if (!decision.Accepted)
                {
                    _logger.LogInformation(
                        "Le modele challenger {ModelName} n'est pas meilleur que le champion actuel. Sauvegarde annulee.",
                        pipeline.ModelName);

                    // Despite not being accepted as champion, persist a TrainingReport to the ReportsPath
                    // for experimental reproducibility and auditing. This ensures automation can collect
                    // metrics even when the challenger is rejected.
                    var trainRowCountForReport = CountRows(trainData);
                    var report = BuildTrainingReport(evaluationResult, trainRowCountForReport, topFeatures) with
                    {
                        StatisticalEvaluation = statisticalEvaluation,
                        TrainingRunId = runContext.TrainingRunId,
                        Decision = decision,
                        Lifecycle = TrainingLifecycle.Trained().Evaluate().Reject(),
                        ModelQualityGateStatus = "PASSED"
                    };

                    await WriteTrainingReportFileAsync(
                            report,
                            pipeline.ModelName,
                            runContext,
                            cancellationToken)
                        .ConfigureAwait(false);
                    _logger.LogInformation("Training report for rejected challenger saved for {ModelName}", pipeline.ModelName);

                    await AppendHistoryEventAsync(
                            runContext,
                            "rejected",
                            new { reason = decision.Reason, decision, metrics = evaluationResult },
                            CancellationToken.None)
                        .ConfigureAwait(false);
                    return evaluationResult; // Skip saving model
                }

                _logger.LogInformation(
                    "Le modele challenger {ModelName} a battu le champion! Sauvegarde en cours...",
                    pipeline.ModelName);
            }
            else
            {
                promotionDecision = new TrainingDecision
                {
                    Accepted = true,
                    Reason = "INITIAL_CHAMPION_PASSED_ABSOLUTE_QUALITY_GATE",
                    AcceptanceScope = TrainingRunStatuses.ModelQualityAcceptanceScope
                };
                _logger.LogInformation(
                    "Aucun modele champion existant pour {ModelName}. Sauvegarde initiale en cours...",
                    pipeline.ModelName);
            }

            // === 5. Sauvegarde du modele + metadonnees ===
            cancellationToken.ThrowIfCancellationRequested();

            var trainRowCount = CountRows(trainData);
            await SaveModelAsync(pipeline, model, trainData, trainRowCount, evaluationResult, topFeatures, statisticalEvaluation, runContext, cancellationToken, slaRiskOofEvidence, promotionDecision)
                .ConfigureAwait(false);

            _logger.LogInformation(
                "Modele {ModelName} publie et generation activee avec succes",
                pipeline.ModelName);

            return evaluationResult;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Entrainement du modele {ModelName} annule", pipeline.ModelName);
            await AppendHistoryEventAsync(
                    runContext,
                    "failed",
                    new { reason = "CANCELLED" },
                    CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Echec de l'entrainement du modele {ModelName}",
                pipeline.ModelName);
            await AppendHistoryEventAsync(
                    runContext,
                    "failed",
                    new { reason = ex.GetType().Name, message = ex.Message },
                    CancellationToken.None)
                .ConfigureAwait(false);
            throw new MlTrainingException(
                pipeline.ModelName,
                $"Entrainement echoue : {ex.Message}",
                inner: ex);
        }
    }

    /// <summary>
    /// Compare les performances du nouveau modele (challenger) avec l'ancien (champion).
    /// Retourne true si le challenger est meilleur.
    /// </summary>
    private TrainingDecision EvaluateModelDecision(ModelEvaluationResult challenger, TrainingReport champion)
    {
        // 1. Plancher absolu : un modele qui ne depasse pas ce seuil n'est JAMAIS
        //    sauvegardé, meme s'il n'existe pas de champion.
        if (!PassesAbsoluteQualityGate(challenger))
        {
            _logger.LogWarning(
                "Challenger {ModelName} rejeté : ne franchit pas le plancher de qualité minimal.",
                challenger.ModelName);
            return new TrainingDecision
            {
                Accepted = false,
                Reason = "ABSOLUTE_QUALITY_GATE_FAILED"
            };
        }

        var minImprovement = _options.Value.MinimumImprovementThreshold;
        // FIX (audit 2026-08-21): these two options are documented as minimum IMPROVEMENT
        // thresholds but were used as fixed absolute floors (e.g. 0.01), completely
        // disconnected from the champion's actual metrics. This allowed a challenger whose
        // F1 collapsed from 0.82 to 0.25 to still be promoted as long as AUPRC ticked up,
        // because 0.25 >= 0.01 always passed. They are now used as the maximum tolerated
        // regression margin versus the current champion, matching their documentation.
        var minF1Improvement = _options.Value.MinimumClassificationF1Threshold;
        var minRecallImprovement = _options.Value.MinimumClassificationRecallThreshold;

        var criteria = new List<TrainingDecisionCriterion>();
        bool accepted;
        string reason;

        if (challenger.TaskType == MlTaskType.Regression)
        {
            if (champion.RegressionMetrics == null)
                return new TrainingDecision { Accepted = true, Reason = "NO_REFERENCE_MODEL" };

            var rmseDelta = champion.RegressionMetrics.RootMeanSquaredError - challenger.Rms;
            var requiredRmse = champion.RegressionMetrics.RootMeanSquaredError * minImprovement;
            var r2Delta = (challenger.Rsquared ?? double.NegativeInfinity) - champion.RegressionMetrics.RSquared;
            var r2Passed = (challenger.Rsquared ?? double.NegativeInfinity)
                >= champion.RegressionMetrics.RSquared - Math.Abs(champion.RegressionMetrics.RSquared * minImprovement);
            criteria.Add(new("RMSE", challenger.Rms, champion.RegressionMetrics.RootMeanSquaredError, requiredRmse, rmseDelta, rmseDelta >= requiredRmse, "RMSE improvement"));
            criteria.Add(new("R2", challenger.Rsquared, champion.RegressionMetrics.RSquared, -Math.Abs(champion.RegressionMetrics.RSquared * minImprovement), r2Delta, r2Passed, "R2 regression margin"));
            accepted = rmseDelta >= requiredRmse && r2Passed;
            reason = accepted ? "REGRESSION_IMPROVEMENT" : "REGRESSION_CRITERIA_FAILED";
        }
        else if (challenger.TaskType == MlTaskType.BinaryClassification)
        {
            if (champion.BinaryMetrics == null)
                return new TrainingDecision { Accepted = true, Reason = "NO_REFERENCE_MODEL" };

            var auDelta = GetEffectiveAuMetric(challenger) - GetEffectiveAuMetric(champion);
            var f1Delta = (challenger.F1Score ?? 0) - champion.BinaryMetrics.F1Score;
            var recallDelta = (challenger.PositiveRecall ?? 0) - champion.BinaryMetrics.PositiveRecall;
            criteria.Add(new("AU", GetEffectiveAuMetric(challenger), GetEffectiveAuMetric(champion), minImprovement, auDelta, auDelta >= minImprovement, "AU improvement"));
            criteria.Add(new("F1", challenger.F1Score, champion.BinaryMetrics.F1Score, -minF1Improvement, f1Delta, f1Delta >= -minF1Improvement, "F1 regression margin"));
            criteria.Add(new("Recall", challenger.PositiveRecall, champion.BinaryMetrics.PositiveRecall, -minRecallImprovement, recallDelta, recallDelta >= -minRecallImprovement, "Recall regression margin"));
            accepted = auDelta >= minImprovement
                && f1Delta >= -minF1Improvement
                && recallDelta >= -minRecallImprovement;
            reason = accepted ? "CLASSIFICATION_IMPROVEMENT" : "CLASSIFICATION_CRITERIA_FAILED";
        }
        else
        {
            accepted = true;
            reason = "NO_COMPARISON_POLICY";
        }

        return new TrainingDecision { Accepted = accepted, Reason = reason, Criteria = criteria };
    }

    private bool IsModelBetter(ModelEvaluationResult challenger, TrainingReport champion)
        => EvaluateModelDecision(challenger, champion).Accepted;

    private bool PassesAbsoluteQualityGate(ModelEvaluationResult result) => result.TaskType switch
    {
        MlTaskType.Regression =>
            IsFiniteNonNegative(result.Rms) &&
            IsFiniteNonNegative(result.Mae) &&
            IsFinite(result.Rsquared) &&
            result.Rsquared >= _options.Value.MinimumAcceptableRSquared,
        MlTaskType.BinaryClassification =>
            IsFinite(GetEffectiveAuMetric(result)) &&
            IsFinite(result.F1Score) &&
            IsFinite(result.PositiveRecall) &&
            (!_options.Value.RequireClassificationCalibration || IsFinite(result.BrierScore)) &&
            result.F1Score > 0 &&
            result.PositiveRecall > 0,
        _ => true
    };

    private static bool IsFinite(double? value)
        => value.HasValue && double.IsFinite(value.Value);

    private static bool IsFiniteNonNegative(double? value)
        => IsFinite(value) && value >= 0;

    // Retourne la meilleure metrique AU (AUPRC preferé) disponible pour une evaluation/rapport
    private static double GetEffectiveAuMetric(ModelEvaluationResult? me)
        => me == null ? 0.0 : (me.AuPrc ?? me.Auc ?? 0.0);

    private static double GetEffectiveAuMetric(TrainingReport? tr)
        => tr == null ? 0.0 : (tr.BinaryMetrics?.AreaUnderPrecisionRecallCurve ?? tr.BinaryMetrics?.AreaUnderRocCurve ?? 0.0);

    /// <summary>
    /// Compte le nombre de lignes dans un IDataView de maniere efficace.
    /// Utilise Cursor pour eviter la materialisation complete en memoire.
    /// </summary>
    private static long CountRows(IDataView dataView)
    {
        long count = 0;
        using var cursor = dataView.GetRowCursor(dataView.Schema);
        while (cursor.MoveNext())
        {
            count++;
        }
        return count;
    }

    // Helper type used to materialize label/score pairs for custom metric calculations
    private class LabelScoreRow
    {
        public float Label { get; set; }
        public float Score { get; set; }
    }

    private sealed class BinaryLabelScoreRow
    {
        [Microsoft.ML.Data.ColumnName("Label")]
        public bool Label { get; set; }
        [Microsoft.ML.Data.ColumnName("Score")]
        public float Score { get; set; }
    }

    /// <summary>
    /// Evalue le modele entraine selon le type de tache ML (enum).
    /// Aucun switch sur une chaine — le type est un enum fortement type.
    /// </summary>
    private ModelEvaluationResult EvaluateModel(
        ITrainingPipeline pipeline,
        ITransformer model,
        IDataView testData)
    {
        var testSetSize = CountRows(testData);

        return pipeline.TaskType switch
        {
            MlTaskType.Regression => EvaluateRegression(pipeline, model, testData, testSetSize),
            MlTaskType.BinaryClassification => EvaluateBinaryClassification(pipeline, model, testData, testSetSize),
            _ => throw new MlTrainingException(
                pipeline.ModelName,
                $"Type de tache non supporte pour l'evaluation : {pipeline.TaskType}")
        };
    }

    /// <summary>
    /// Evalue un modele de regression.
    /// </summary>
    private ModelEvaluationResult EvaluateRegression(
        ITrainingPipeline pipeline,
        ITransformer model,
        IDataView testData,
        long testSetSize)
    {
        var predictions = model.Transform(testData);
        var metrics = _mlContext.Regression.Evaluate(
            predictions,
            labelColumnName: pipeline.LabelColumnName,
            scoreColumnName: "Score");

        var result = new ModelEvaluationResult
        {
            TestSetSize = testSetSize,
            Rms = metrics.RootMeanSquaredError,
            Mae = metrics.MeanAbsoluteError,
            Rsquared = metrics.RSquared,
            LossFunction = metrics.LossFunction
        };

        // If the model was trained on a transformed target (log1p for Resolution),
        // compute and log back-transformed metrics for human interpretation.
        try
        {
            if (string.Equals(pipeline.ModelName, "Resolution", StringComparison.OrdinalIgnoreCase))
            {
                var rows = _mlContext.Data.CreateEnumerable<LabelScoreRow>(predictions, reuseRowObject: false).ToList();
                if (rows.Count > 0)
                {
                    var actuals = rows.Select(r => Math.Exp(r.Label) - 1.0).ToArray();
                    var preds = rows.Select(r => Math.Exp(r.Score) - 1.0).ToArray();
                    var errors = preds.Select((prediction, index) => prediction - actuals[index]).ToArray();
                    var absoluteErrors = errors.Select(Math.Abs).OrderBy(value => value).ToArray();

                    double maeOrig = 0.0;
                    double mseOrig = 0.0;
                    double meanActual = actuals.Average();
                    for (int i = 0; i < actuals.Length; i++)
                    {
                        var err = preds[i] - actuals[i];
                        maeOrig += Math.Abs(err);
                        mseOrig += err * err;
                    }
                    maeOrig /= actuals.Length;
                    mseOrig /= actuals.Length;
                    var rmseOrig = Math.Sqrt(mseOrig);

                    // R2 on original scale: 1 - SSR/SST
                    var ssr = mseOrig * actuals.Length; // sum squared residuals
                    var sst = actuals.Sum(a => (a - meanActual) * (a - meanActual));
                    var r2Orig = sst > 0 ? 1.0 - (ssr / sst) : 0.0;

                    _logger.LogInformation("Regression (original scale) — RMSE: {RmseOrig:F4}, MAE: {MaeOrig:F4}, R2: {R2Orig:F4}", rmseOrig, maeOrig, r2Orig);

                    // Return a result expressed on the original minutes scale so that downstream
                    // reporting and champion/challenger comparisons are meaningful to the business.
                    return new ModelEvaluationResult
                    {
                        TestSetSize = testSetSize,
                        Rms = rmseOrig,
                        Mae = maeOrig,
                        Rsquared = r2Orig,
                        LossFunction = metrics.LossFunction,
                        MedianAbsoluteError = Percentile(absoluteErrors, 0.50),
                        P90AbsoluteError = Percentile(absoluteErrors, 0.90),
                        P95AbsoluteError = Percentile(absoluteErrors, 0.95),
                        MeanBias = errors.Average()
                    };
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to compute original-scale regression metrics for {ModelName}", pipeline.ModelName);
        }

        try
        {
            var rows = _mlContext.Data.CreateEnumerable<LabelScoreRow>(predictions, reuseRowObject: false).ToList();
            if (rows.Count > 0)
            {
                var errors = rows.Select(row => (double)row.Score - row.Label).ToArray();
                var absoluteErrors = errors.Select(Math.Abs).OrderBy(value => value).ToArray();
                return result with
                {
                    MedianAbsoluteError = Percentile(absoluteErrors, 0.50),
                    P90AbsoluteError = Percentile(absoluteErrors, 0.90),
                    P95AbsoluteError = Percentile(absoluteErrors, 0.95),
                    MeanBias = errors.Average()
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Impossible de calculer les percentiles de régression pour {ModelName}", pipeline.ModelName);
        }

        return result;
    }

    private static double Percentile(IReadOnlyList<double> sortedValues, double percentile)
    {
        if (sortedValues.Count == 0) return 0;
        var position = (sortedValues.Count - 1) * percentile;
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper) return sortedValues[lower];
        var weight = position - lower;
        return sortedValues[lower] + ((sortedValues[upper] - sortedValues[lower]) * weight);
    }

    /// <summary>
    /// Evalue un modele de classification binaire.
    /// </summary>
    private ModelEvaluationResult EvaluateBinaryClassification(
        ITrainingPipeline pipeline,
        ITransformer model,
        IDataView testData,
        long testSetSize)
    {
        var predictions = model.Transform(testData);
        var metrics = _mlContext.BinaryClassification.Evaluate(
            predictions,
            labelColumnName: pipeline.LabelColumnName,
            scoreColumnName: "Score");
        var precisionAtK = CalculatePrecisionAtK(predictions);
        var calibrationRows = _mlContext.Data.CreateEnumerable<BinaryLabelProbabilityRow>(
                predictions,
                reuseRowObject: false)
            .Select(row => new ThresholdCalibrationSample(row.Label, row.Probability))
            .ToList();
        var thresholdCalibration = SlaRiskThresholdCalibration.CalibrateValidationOnly(calibrationRows);

        // Calcul du Brier Score si la colonne "Probability" est presente dans la prediction.
        double? brier = null;
        try
        {
            int probIndex = -1;
            int labelIndex = -1;
            for (int i = 0; i < predictions.Schema.Count; i++)
            {
                var col = predictions.Schema[i];
                if (col.Name == "Probability") probIndex = i;
                if (col.Name == pipeline.LabelColumnName) labelIndex = i;
            }

            if (probIndex >= 0 && labelIndex >= 0)
            {
                var probColumn = predictions.Schema[probIndex];
                var labelColumn = predictions.Schema[labelIndex];

                // We'll be robust to different label types: bool, float, double, key types.
                float prob = 0f;
                double sumSq = 0.0;
                long count = 0;

                using var cursor = predictions.GetRowCursor(predictions.Schema);
                var probGetter = cursor.GetGetter<float>(probColumn);

                // Prepare delegates for label extraction based on actual column type
                bool labelIsBool = labelColumn.Type is Microsoft.ML.Data.BooleanDataViewType;
                var labelType = (labelColumn.Type as Microsoft.ML.Data.PrimitiveDataViewType)?.RawType;

                // Generic getters
                if (labelIsBool)
                {
                    var labelBool = false;
                    var labelGetterBool = cursor.GetGetter<bool>(labelColumn);
                    while (cursor.MoveNext())
                    {
                        probGetter(ref prob);
                        labelGetterBool(ref labelBool);
                        var labelFloat = labelBool ? 1f : 0f;
                        var diff = prob - labelFloat;
                        sumSq += diff * diff;
                        count++;
                    }
                }
                else if (labelType == typeof(float))
                {
                    var labelFloat = 0f;
                    var labelGetterFloat = cursor.GetGetter<float>(labelColumn);
                    while (cursor.MoveNext())
                    {
                        probGetter(ref prob);
                        labelGetterFloat(ref labelFloat);
                        var diff = prob - labelFloat;
                        sumSq += diff * diff;
                        count++;
                    }
                }
                else if (labelType == typeof(double))
                {
                    var labelDouble = 0.0;
                    var labelGetterDouble = cursor.GetGetter<double>(labelColumn);
                    while (cursor.MoveNext())
                    {
                        probGetter(ref prob);
                        labelGetterDouble(ref labelDouble);
                        var diff = prob - (float)labelDouble;
                        sumSq += diff * diff;
                        count++;
                    }
                }
                else if (labelType == typeof(uint))
                {
                    var labelUInt = 0U;
                    var labelGetterUInt = cursor.GetGetter<uint>(labelColumn);
                    while (cursor.MoveNext())
                    {
                        probGetter(ref prob);
                        labelGetterUInt(ref labelUInt);
                        var labelFloat = labelUInt > 0 ? 1f : 0f;
                        var diff = prob - labelFloat;
                        sumSq += diff * diff;
                        count++;
                    }
                }
                else if (labelType == typeof(ulong))
                {
                    var labelULong = 0UL;
                    var labelGetterUlong = cursor.GetGetter<ulong>(labelColumn);
                    while (cursor.MoveNext())
                    {
                        probGetter(ref prob);
                        labelGetterUlong(ref labelULong);
                        var labelFloat = labelULong > 0 ? 1f : 0f;
                        var diff = prob - labelFloat;
                        sumSq += diff * diff;
                        count++;
                    }
                }
                else if (labelType == typeof(int))
                {
                    var labelInt = 0;
                    var labelGetterInt = cursor.GetGetter<int>(labelColumn);
                    while (cursor.MoveNext())
                    {
                        probGetter(ref prob);
                        labelGetterInt(ref labelInt);
                        var labelFloat = labelInt > 0 ? 1f : 0f;
                        var diff = prob - labelFloat;
                        sumSq += diff * diff;
                        count++;
                    }
                }
                else if (labelType == typeof(long))
                {
                    var labelLong = 0L;
                    var labelGetterLong = cursor.GetGetter<long>(labelColumn);
                    while (cursor.MoveNext())
                    {
                        probGetter(ref prob);
                        labelGetterLong(ref labelLong);
                        var labelFloat = labelLong > 0 ? 1f : 0f;
                        var diff = prob - labelFloat;
                        sumSq += diff * diff;
                        count++;
                    }
                }
                else
                {
                    // Fallback: try float getter in a safe try/catch loop (best-effort)
                    try
                    {
                        var labelFloat = 0f;
                        var labelGetterFloat = cursor.GetGetter<float>(labelColumn);
                        while (cursor.MoveNext())
                        {
                            probGetter(ref prob);
                            labelGetterFloat(ref labelFloat);
                            var diff = prob - labelFloat;
                            sumSq += diff * diff;
                            count++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "EvaluateBinaryClassification: type de label inattendu {Type} pour {ModelName} — Brier non calcule.", labelColumn.Type, pipeline.ModelName);
                        count = 0; // ensure we don't compute
                    }
                }

                if (count > 0)
                {
                    brier = sumSq / count;
                }
            }
            else
            {
                _logger.LogDebug("EvaluateBinaryClassification: colonne 'Probability' ou label introuvable — Brier non calcule pour {ModelName}.", pipeline.ModelName);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erreur lors du calcul du Brier Score pour {ModelName}. Brier restera null.", pipeline.ModelName);
            brier = null;
        }

        return new ModelEvaluationResult
        {
            TestSetSize = testSetSize,
            Auc = metrics.AreaUnderRocCurve,
            AuPrc = metrics.AreaUnderPrecisionRecallCurve,
            F1Score = metrics.F1Score,
            Accuracy = metrics.Accuracy,
            PositivePrecision = metrics.PositivePrecision,
            PositiveRecall = metrics.PositiveRecall,
            BrierScore = brier,
            PrecisionAtK = precisionAtK,
            SuggestedThreshold = thresholdCalibration.Threshold
        };
    }

    private sealed class BinaryLabelProbabilityRow
    {
        public bool Label { get; set; }
        public float Probability { get; set; }
    }

    private Dictionary<string, double>? CalculatePrecisionAtK(IDataView predictions)
    {
        var predictionRows = _mlContext.Data.CreateEnumerable<BinaryLabelScoreRow>(predictions, false).ToList();
        if (predictionRows.Count == 0)
        {
            _logger.LogWarning("Precision@K non calculée : aucune ligne de prédiction matérialisée.");
            return null;
        }
        var rows = predictionRows.Select(row => (Score: row.Score, Label: row.Label))
            .OrderByDescending(row => row.Score)
            .ToList();
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var fraction in new[] { 0.01, 0.05, 0.10 })
        {
            var count = Math.Max(1, (int)Math.Ceiling(rows.Count * fraction));
            var positives = rows.Take(count).Count(row => row.Label);
            result[$"top{(int)(fraction * 100)}"] = (double)positives / count;
        }

        return result;
    }

    /// <summary>
    /// Evalue un modele de detection d'anomalies.
    /// ML.NET ne fournit pas de metriques standard pour PCA.
    /// On calcule des statistiques sur les scores de reconstruction.
    /// Si moins de 2 scores, l'ecart-type est 0 et le seuil egal a la moyenne.
    /// </summary>
    private ModelEvaluationResult EvaluateAnomalyDetection(
        ITrainingPipeline pipeline,
        ITransformer model,
        IDataView testData,
        long testSetSize)
    {
        var predictions = model.Transform(testData);
        var scores = _mlContext.Data
            .CreateEnumerable<AnomalyScoreRow>(predictions, reuseRowObject: false)
            .Select(r => r.Score)
            .ToList();

        if (scores.Count == 0)
        {
            return new ModelEvaluationResult
            {
                TestSetSize = testSetSize,
                MeanReconstructionError = 0.0,
                StdReconstructionError = 0.0,
                SuggestedThreshold = 0.0
            };
        }

        var mean = scores.Average();

        if (scores.Count < 2)
        {
            return new ModelEvaluationResult
            {
                TestSetSize = testSetSize,
                MeanReconstructionError = mean,
                StdReconstructionError = 0.0,
                SuggestedThreshold = mean
            };
        }

        var std = Math.Sqrt(scores.Average(s => Math.Pow(s - mean, 2)));
        var orderedScores = scores.OrderBy(s => s).Select(s => (double)s).ToList();
        var threshold = Percentile(orderedScores, 0.95);
        var alertCount = orderedScores.Count(s => s >= threshold);

        return new ModelEvaluationResult
        {
            TestSetSize = testSetSize,
            MeanReconstructionError = mean,
            StdReconstructionError = std,
            SuggestedThreshold = threshold
        };
    }

    /// <summary>
    /// Calcule la feature importance par PermutationFeatureImportance (PFI) apres l'entrainement.
    /// <para>
    /// Applicable uniquement a Regression et BinaryClassification.
    /// La PFI n'est PAS applicable au RandomizedPCA non-supervise (AnomalyDetection) :
    /// ML.NET ne dispose pas d'une implementation PFI pour ce type de tache.
    /// Dans ce cas, la methode retourne une liste vide.
    /// </para>
    /// <para>
    /// ML.NET 3.0.1 : PermutationFeatureImportance retourne un dictionnaire dont les cles
    /// sont directement les noms lisibles des features (derives du schema apres Concatenate).
    /// Aucune extraction manuelle de SlotNames n'est necessaire.
    /// </para>
    /// </summary>
    private IReadOnlyList<FeatureImportanceEntry> ComputeFeatureImportance(
        ITrainingPipeline pipeline,
        ITransformer model,
        IDataView testData)
    {
        try
        {
            var labelColumnName = pipeline.LabelColumnName;
            List<FeatureImportanceEntry> entries;

            if (pipeline.TaskType == MlTaskType.Regression)
            {
                // Build an input for PFI by transforming the test data through the trained model
                // and ensuring there is a vector column named 'Feature' (some scorers expect that name).
                IDataView pfiInput = model.Transform(testData);

                // Obtain output schema from the transformer to detect available columns
                DataViewSchema outputSchema;
                try
                {
                    outputSchema = model.GetOutputSchema(testData.Schema);
                }
                catch
                {
                    outputSchema = pfiInput.Schema;
                }

                // Log the schema (column names and whether vector) for debugging PFI failures
                try
                {
                    var colInfos = outputSchema.Select(c => new { c.Name, IsVector = c.Type is Microsoft.ML.Data.VectorDataViewType }).ToList();
                    _logger.LogDebug("Model output schema for {ModelName}: {Cols}", pipeline.ModelName, string.Join(", ", colInfos.Select(ci => ci.IsVector ? ci.Name + "(vec)" : ci.Name)));
                }
                catch
                {
                    // ignore logging failures
                }

                // Find candidate vector columns that could be features
                var vectorCols = outputSchema.Where(c => c.Type is Microsoft.ML.Data.VectorDataViewType).Select(c => c.Name).ToList();

                string? candidateFeatureCol = null;
                // Prefer pipeline.FeatureColumnName if it exists in output schema
                if (!string.IsNullOrEmpty(pipeline.FeatureColumnName) && outputSchema.Any(c => string.Equals(c.Name, pipeline.FeatureColumnName, StringComparison.Ordinal)))
                    candidateFeatureCol = pipeline.FeatureColumnName;

                // Fallback: prefer any vector column named 'Features' or 'Feature' or first vector column
                if (candidateFeatureCol == null)
                {
                    if (vectorCols.Any(c => string.Equals(c, "Features", StringComparison.OrdinalIgnoreCase)))
                        candidateFeatureCol = vectorCols.First(c => string.Equals(c, "Features", StringComparison.OrdinalIgnoreCase));
                    else if (vectorCols.Any(c => string.Equals(c, "Feature", StringComparison.OrdinalIgnoreCase)))
                        candidateFeatureCol = vectorCols.First(c => string.Equals(c, "Feature", StringComparison.OrdinalIgnoreCase));
                    else if (vectorCols.Any())
                        candidateFeatureCol = vectorCols.First();
                }

                if (!string.IsNullOrEmpty(candidateFeatureCol))
                {
                    // If the candidate is not named 'Feature', copy it to 'Feature' for PFI
                    if (!string.Equals(candidateFeatureCol, "Feature", StringComparison.Ordinal))
                    {
                        try
                        {
                            var copyEstimator = _mlContext.Transforms.CopyColumns(outputColumnName: "Feature", inputColumnName: candidateFeatureCol);
                            var copyTransformer = copyEstimator.Fit(pfiInput);
                            pfiInput = copyTransformer.Transform(pfiInput);
                            _logger.LogDebug("Copied feature column '{Src}' to 'Feature' for PFI calculation on {ModelName} (candidate: {Candidate}).", candidateFeatureCol, pipeline.ModelName, candidateFeatureCol);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to copy candidate feature column '{Candidate}' to 'Feature' for PFI; proceeding without copy.", candidateFeatureCol);
                        }
                    }
                }
                else
                {
                    _logger.LogWarning("No candidate vector column found in model output schema for {ModelName}; PFI may fail.", pipeline.ModelName);
                }

                // Signature ML.NET 3.0.1 : (model, data, labelColumnName, permutationCount)
                // Retourne ImmutableDictionary<string, RegressionMetricsStatistics>
                var pfi = _mlContext.Regression.PermutationFeatureImportance(
                                    model, pfiInput,
                                    labelColumnName: labelColumnName,
                                    permutationCount: 3);

                entries = pfi
                    .Select(kvp => new FeatureImportanceEntry
                    {
                        FeatureName = kvp.Key,
                        ImportanceScore = Math.Abs(kvp.Value.RSquared.Mean)
                    })
                    .OrderByDescending(e => e.ImportanceScore)
                    .Take(10)
                    .ToList();
            }
            else if (pipeline.TaskType == MlTaskType.BinaryClassification)
            {
                // Signature ML.NET 3.0.1 : (model, data, labelColumnName, permutationCount)
                // Pour BinaryClassificationCatalog, la methode est PermutationFeatureImportanceNonCalibrated
                // (ou PermutationFeatureImportance pour les modeles calibres).
                // Transform the test data through the trained model first to align schema
                                IDataView pfiInput = model.Transform(testData);
                                var hasFeatureColumn = pfiInput.Schema.Any(c => string.Equals(c.Name, "Feature", StringComparison.OrdinalIgnoreCase));
                if (!hasFeatureColumn && !string.IsNullOrEmpty(pipeline.FeatureColumnName))
                {
                                    var exists = pfiInput.Schema.Any(c => string.Equals(c.Name, pipeline.FeatureColumnName, StringComparison.Ordinal));
                    if (exists)
                    {
                        try
                        {
                            var copyEstimator = _mlContext.Transforms.CopyColumns(outputColumnName: "Feature", inputColumnName: pipeline.FeatureColumnName);
                                            var copyTransformer = copyEstimator.Fit(pfiInput);
                                            pfiInput = copyTransformer.Transform(pfiInput);
                            _logger.LogDebug("Copied feature column '{Src}' to 'Feature' for PFI calculation on {ModelName}.", pipeline.FeatureColumnName, pipeline.ModelName);
                        }
                        catch (Exception ex)
                        {
                                            _logger.LogWarning(ex, "Failed to copy feature column for PFI; continuing with model-transformed data.");
                        }
                    }
                }

                var pfi = _mlContext.BinaryClassification.PermutationFeatureImportanceNonCalibrated(
                                    model, pfiInput,
                                    labelColumnName: labelColumnName,
                                    permutationCount: 3);

                entries = pfi
                    .Select(kvp => new FeatureImportanceEntry
                    {
                        FeatureName = kvp.Key,
                        ImportanceScore = Math.Abs(kvp.Value.AreaUnderRocCurve.Mean)
                    })
                    .OrderByDescending(e => e.ImportanceScore)
                    .Take(10)
                    .ToList();
            }
            else
            {
                // AnomalyDetection (RandomizedPCA) : PFI non supportee par ML.NET.
                _logger.LogDebug(
                    "PFI non applicable pour le modele {ModelName} (tache : {TaskType}). TopFeatures laisse vide.",
                    pipeline.ModelName,
                    pipeline.TaskType);
                return Array.Empty<FeatureImportanceEntry>();
            }

            _logger.LogInformation(
                "PFI calculee pour {ModelName} : {Count} features pertinentes identifiees.",
                pipeline.ModelName,
                entries.Count);

            return entries;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Calcul PFI echoue pour {ModelName}. Tentative de fallback par correlation.",
                pipeline.ModelName);

            var fallback = ComputeFallbackFeatureImportance(pipeline, testData);
            if (fallback != null && fallback.Count > 0)
            {
                _logger.LogInformation("Fallback FeatureImportance calculee pour {ModelName} : {Count} features.", pipeline.ModelName, fallback.Count);
                return fallback;
            }

            _logger.LogWarning("Fallback aussi a echoue ou a retourne aucun resultat pour {ModelName}. TopFeatures laisse vide.", pipeline.ModelName);
            return Array.Empty<FeatureImportanceEntry>();
        }
    }

    /// <summary>
    /// Fallback simple pour feature importance : calcule la correlation de Pearson entre chaque propriete
    /// du type d'entree (pipeline.InputType) et la colonne label (si presente).     Utilise CreateEnumerable&lt;T&gt;
    /// pour extraire les valeurs depuis testData. Retourne les top N features par importance absolue.
    /// </summary>
    private IReadOnlyList<FeatureImportanceEntry> ComputeFallbackFeatureImportance(ITrainingPipeline pipeline, IDataView testData)
    {
        try
        {
            if (string.IsNullOrEmpty(pipeline.LabelColumnName)) return Array.Empty<FeatureImportanceEntry>();
            var labelName = pipeline.LabelColumnName;

            // CreateEnumerable<T> via reflection parce que pipeline.InputType est un Type non-genérique ici.
            var dataOpsType = _mlContext.Data.GetType();
            var createEnumMethod = dataOpsType.GetMethods().FirstOrDefault(m => m.Name == "CreateEnumerable" && m.IsGenericMethod && m.GetParameters().Length == 2);
            if (createEnumMethod == null)
            {
                _logger.LogDebug("Impossible de trouver CreateEnumerable<T> pour le fallback PFI.");
                return Array.Empty<FeatureImportanceEntry>();
            }

            var enumerableObj = createEnumMethod.MakeGenericMethod(pipeline.InputType).Invoke(_mlContext.Data, new object[] { testData, false });
            if (enumerableObj == null) return Array.Empty<FeatureImportanceEntry>();
            var enumerable = (System.Collections.IEnumerable)enumerableObj;

            var props = pipeline.InputType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            var featureNames = props.Select(p => p.Name).ToList();

            var labelValues = new List<double>();
            var featureColumns = featureNames.ToDictionary(n => n, n => new List<double>());

            foreach (var row in enumerable)
            {
                // label
                var labelProp = pipeline.InputType.GetProperty(labelName);
                if (labelProp == null)
                {
                    // Label property not found on input type
                    return Array.Empty<FeatureImportanceEntry>();
                }

                var labelObj = labelProp.GetValue(row);
                if (labelObj == null) continue;
                double labelDouble;
                if (labelObj is bool b) labelDouble = b ? 1.0 : 0.0;
                else
                {
                    if (!double.TryParse(Convert.ToString(labelObj), out labelDouble)) continue;
                }

                labelValues.Add(labelDouble);

                foreach (var p in props)
                {
                    var val = p.GetValue(row);
                    if (val == null)
                    {
                        featureColumns[p.Name].Add(double.NaN);
                        continue;
                    }

                    if (double.TryParse(Convert.ToString(val), out var d))
                    {
                        featureColumns[p.Name].Add(d);
                    }
                    else
                    {
                        featureColumns[p.Name].Add(double.NaN);
                    }
                }
            }

            var entries = new List<FeatureImportanceEntry>();
            foreach (var kv in featureColumns)
            {
                var xs = kv.Value;
                if (xs.Count != labelValues.Count) continue;
                var paired = xs.Zip(labelValues, (x, y) => new { x, y }).Where(p => !double.IsNaN(p.x) && !double.IsNaN(p.y)).ToList();
                if (paired.Count < 10) continue;
                var xvals = paired.Select(p => p.x).ToList();
                var yvals = paired.Select(p => p.y).ToList();
                var meanx = xvals.Average();
                var meany = yvals.Average();
                var num = xvals.Zip(yvals, (x, y) => (x - meanx) * (y - meany)).Sum();
                var denx = Math.Sqrt(xvals.Sum(x => Math.Pow(x - meanx, 2)));
                var deny = Math.Sqrt(yvals.Sum(y => Math.Pow(y - meany, 2)));
                if (denx == 0 || deny == 0) continue;
                var corr = num / (denx * deny);
                entries.Add(new FeatureImportanceEntry { FeatureName = kv.Key, ImportanceScore = Math.Abs(corr) });
            }

            return entries.OrderByDescending(e => e.ImportanceScore).Take(10).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Fallback feature importance a echoue pour {ModelName}", pipeline.ModelName);
            return Array.Empty<FeatureImportanceEntry>();
        }
    }

    /// <summary>
    /// Sauvegarde le modele entraine sur le disque et genere les metadonnees
    /// avec les metriques d'evaluation integrees.
    ///
    /// Aucun switch sur le nom, le type ou le fichier du modele —
    /// le pipeline fournit toutes les informations necessaires.
    /// </summary>
    private StatisticalEvaluationReport? EvaluateRepeatedSeeds(
        ITrainingPipeline pipeline,
        IDataView trainData,
        IDataView testData,
        ModelEvaluationResult primaryEvaluation,
        CancellationToken cancellationToken)
    {
        var repetitions = _options.Value.StatisticalEvaluationRepetitions;
        if (repetitions <= 1)
        {
            return null;
        }

        var evaluations = new List<ModelEvaluationResult>(repetitions) { primaryEvaluation };
        var seeds = new List<int>(repetitions) { _options.Value.RandomSeed };
        for (var index = 1; index < repetitions; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var seed = unchecked(_options.Value.RandomSeed + (index * 9973));
            var context = new MLContext(seed);
            var repeatedModel = pipeline.BuildPipeline(context).Fit(trainData);
            evaluations.Add(EvaluateModel(pipeline, repeatedModel, testData));
            seeds.Add(seed);
        }

        return StatisticalEvaluation.Aggregate(
            evaluations,
            seeds,
            _options.Value.MaximumEvaluationRelativeStandardDeviation);
    }

    private async Task SaveModelAsync(
        ITrainingPipeline pipeline,
        ITransformer model,
        IDataView trainData,
        long trainRowCount,
        ModelEvaluationResult evaluationResult,
        IReadOnlyList<FeatureImportanceEntry> topFeatures,
        StatisticalEvaluationReport? statisticalEvaluation,
        TrainingRunContext runContext,
        CancellationToken cancellationToken,
        SlaRiskOofCalibrationEvidence? slaRiskOofEvidence,
        TrainingDecision promotionDecision)
    {
        var modelsBasePath = CurrentModelArtifactLocator.ResolveModelsBasePath(_options.Value.ModelsBasePath);
        var publishedModelPath = CurrentModelArtifactLocator.ResolveConfiguredArtifactPath(modelsBasePath, pipeline.ModelName);
        var modelDirectory = Path.GetDirectoryName(publishedModelPath)
            ?? throw new InvalidOperationException("The canonical model path has no directory.");
        var modelDirName = Path.GetFileName(modelDirectory);
        var safeRunId = GetSafeRunId(runContext.TrainingRunId);
        var stagingDirectory = Path.Combine(modelsBasePath, "..", "training", ".staging", safeRunId, modelDirName);
        Directory.CreateDirectory(stagingDirectory);

        var stagedModelPath = Path.Combine(stagingDirectory, "model.zip");
        var stagedMetadataPath = Path.Combine(stagingDirectory, "metadata.json");
        var publishedMetadataPath = Path.Combine(modelDirectory, "metadata.json");
        var reportsPath = Path.Combine(stagingDirectory, "reports");
        Directory.CreateDirectory(reportsPath);
        var attemptReportsPath = string.IsNullOrWhiteSpace(_options.Value.ReportsPath)
            ? null
            : Path.Combine(
                _options.Value.ReportsPath,
                "attempts",
                pipeline.ModelName,
                safeRunId);
        string? oofPredictionsFileName = null;
        string? oofPredictionsSha256 = null;
        if (slaRiskOofEvidence is not null)
        {
            oofPredictionsFileName = $"SlaRisk_OOF_Predictions_{safeRunId}.json";
            var stagedOofPredictionsPath = Path.Combine(reportsPath, oofPredictionsFileName);
            await File.WriteAllTextAsync(
                    stagedOofPredictionsPath,
                    JsonSerializer.Serialize(slaRiskOofEvidence.OofRows),
                    cancellationToken)
                .ConfigureAwait(false);
            oofPredictionsSha256 = await ComputeFileHashAsync(stagedOofPredictionsPath, cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(oofPredictionsSha256))
            {
                throw new MlTrainingException(pipeline.ModelName, "Persisted OOF predictions have no verifiable SHA256.");
            }
            EnsureCanonicalPublicationContract(pipeline, model, slaRiskOofEvidence);
        }
        else if (pipeline.ModelName == "SlaRisk")
        {
            throw new MlTrainingException(
                pipeline.ModelName,
                "SlaRisk publication is blocked because the grouped OOF Platt evidence was not persisted.");
        }

        // Construction du TrainingReport avec les metriques d'evaluation et la feature importance
        var trainingReport = BuildTrainingReport(evaluationResult, trainRowCount, topFeatures) with
        {
            TrainSamples = runContext.TrainSamples ?? (int)trainRowCount,
            ValidationSamples = runContext.ValidationSamples ?? (int)evaluationResult.TestSetSize,
            FinalTestSamples = runContext.FinalTestSamples ?? 0,
            TrainingExecutionStatus = "COMPLETED",
            EvaluationStatus = "COMPLETED",
            ModelQualityGateStatus = "PASSED",
            ProductionPromotionStatus = "NOT_REQUESTED",
            FinalTestStatus = TrainingRunStatuses.FinalTestLockedNotEvaluated,
            StatisticalEvaluation = statisticalEvaluation,
            TrainingRunId = runContext.TrainingRunId,
            TrainingBatchId = runContext.TrainingBatchId,
            DatasetProvenance = runContext.Dataset,
            Lifecycle = TrainingLifecycle.Trained().Evaluate().Accept(),
            Decision = promotionDecision
        };

        // Si disponible, calculer le rapport de qualité du dataset et récupérer les statistiques de features.
        DatasetQualityReport? datasetQuality = null;
        try
        {
            if (_datasetQualityService != null)
            {
                datasetQuality = await _datasetQualityService.AnalyzeAsync(trainData, pipeline.ModelName, pipeline.InputType, pipeline.LabelColumnName, cancellationToken).ConfigureAwait(false);

                if (datasetQuality is not null)
                {
                    // If dataset quality indicates a hard block, abort saving the model to avoid persisting a model trained on poor data.
                    if (datasetQuality.Status == DatasetQualityStatus.Blocked)
                    {
                        var issues = string.Join("; ", datasetQuality.BlockingIssues);
                        _logger.LogError("DatasetQualityService reports blocking issues for {ModelName}: {Issues}. Aborting model save.", pipeline.ModelName, issues);
                        throw new MlTrainingException(pipeline.ModelName, $"Dataset quality blocked training: {issues}");
                    }

                    // Attach the dataset quality report to the training report for the saved metadata
                    trainingReport = trainingReport with { DatasetQuality = datasetQuality };
                }
            }
        }
        catch (MlTrainingException)
        {
            // Rethrow MlTrainingException (we want to abort the training flow in this case)
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DatasetQualityService a leve une exception pour {ModelName}. Publication bloquee.", pipeline.ModelName);
            throw new MlTrainingException(
                pipeline.ModelName,
                $"Dataset quality validation failed before publication: {ex.Message}",
                inner: ex);
        }

        // Sauvegarde du modele .zip (effectuee seulement si aucune regle bloqueuse detectee)
        await Task.Run(() =>
        {
            using var stream = File.Create(stagedModelPath);
            _mlContext.Model.Save(model, trainData.Schema, stream);
        }, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Modele {ModelName} sauvegarde : {ModelPath}",
            pipeline.ModelName,
            stagedModelPath);

        // Recuperer la version precedente
        var existingMetadata = _modelProvider.GetMetadata(pipeline.ModelName);
        var newVersion = (existingMetadata?.Version ?? 0) + 1;

        // Generation des metadonnees avec metriques integrees
        var metadata = new ModelMetadata
        {
            TrainingRunId = runContext.TrainingRunId,
            TrainingBatchId = runContext.TrainingBatchId,
            TrainingExecutionStatus = "COMPLETED",
            EvaluationStatus = "COMPLETED",
            ModelQualityGateStatus = "PASSED",
            Lifecycle = TrainingLifecycle.Trained().Evaluate().Accept(),
            Decision = new TrainingDecision
            {
                Accepted = true,
                Reason = "TRAINING_EXECUTION_COMPLETED",
                AcceptanceScope = TrainingRunStatuses.TrainingExecutionAcceptanceScope
            },
            Name = pipeline.ModelName,
            Algorithm = pipeline.AlgorithmName,
            IsLoaded = false,
            LoadedAt = null,
            TrainedOn = DateTime.UtcNow,
            TrainingSamples = runContext.TrainSamples ?? (int)trainRowCount,
            ValidationSamples = runContext.ValidationSamples ?? (int)evaluationResult.TestSetSize,
            FinalTestSamples = runContext.FinalTestSamples ?? 0,
            Report = trainingReport,
            ModelPath = publishedModelPath,
            RuntimeCanonicalArtifact = publishedModelPath,
            ArtifactSource = "TrainerService canonical publication",
            ChampionStatus = "CHAMPION",
            ProductionPromotionStatus = "NOT_REQUESTED",
            CertificationStatus = "VALIDATION_ONLY",
            DecisionThreshold = evaluationResult.SuggestedThreshold,
            ThresholdCalibrationDataset = evaluationResult.SuggestedThreshold.HasValue ? "Validation" : "NOT_AVAILABLE",
            ThresholdCalibrationProtocol = evaluationResult.SuggestedThreshold.HasValue
                ? "Grid 0.01-0.50; F2 primary; Recall secondary; lower threshold tie-break"
                : "NOT_AVAILABLE",
            FileSizeBytes = new FileInfo(stagedModelPath).Length,
            FileHashSha256 = await ComputeFileHashAsync(stagedModelPath, cancellationToken)
                .ConfigureAwait(false),
            Version = newVersion,
            FeatureSchemaVersion = FeatureSchemaVersioning.GetVersion(pipeline.InputType),
            ModelInputContractHash = FeatureSchemaVersioning.GetHash(pipeline.InputType),
            FeatureNames = pipeline.ModelName switch
            {
                "Satisfaction" => SatisfactionPipeline.GetFeatureNames().ToArray(),
                "SlaRisk" => SlaRiskPipeline.GetFeatureNames().ToArray(),
                _ => Array.Empty<string>()
            },
            FeatureCount = pipeline.ModelName switch
            {
                "Satisfaction" => SatisfactionPipeline.FinalFeatureNames.Length,
                "SlaRisk" => SlaRiskPipeline.FinalFeatureNames.Length,
                _ => 0
            },
            TrainingConfiguration = slaRiskOofEvidence is null
                ? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["modelFamily"] = "FASTFOREST",
                    ["calibration"] = "PlattCalibrator",
                    ["oofFoldCount"] = slaRiskOofEvidence.FoldCount,
                    ["oofGrouping"] = "TicketId",
                    ["oofRowCount"] = slaRiskOofEvidence.OofRows.Count,
                    ["oofPredictionsFileName"] = oofPredictionsFileName!,
                    ["oofPredictionsPath"] = attemptReportsPath is null
                        ? string.Empty
                        : Path.Combine(attemptReportsPath, oofPredictionsFileName!),
                    ["oofPredictionsSha256"] = oofPredictionsSha256!,
                    ["trainingSeed"] = slaRiskOofEvidence.Seed
                }
        };
        metadata = WithTrainingSourceProvenance(metadata, runContext);

        // Evaluation de la calibration entre la version precedente et la nouvelle (Phase 9)
        try
        {
            _calibrationMonitor?.EvaluateCalibration(existingMetadata, metadata);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CalibrationMonitor a leve une exception pour {ModelName}", pipeline.ModelName);
        }

        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };

        // Use the canonical production metadata generator with round-trip verification.
        try
        {
            var (rawSha, canonicalSha, recordedSha) = await _metadataGenerator.GenerateAndPersistMetadataAsync(metadata, stagedMetadataPath).ConfigureAwait(false);

            // Update in-memory metadata instance so subsequent in-flow consumers see the recorded canonical hash
            metadata = metadata with { MetadataSHA256 = recordedSha };

            _logger.LogInformation(
                "Metadonnees du modele {ModelName} sauvegardees et verifiees : {MetadataPath} (Version {Version})",
                pipeline.ModelName,
                stagedMetadataPath,
                newVersion);

            _logger.LogDebug("Metadata provenance: RawMetadataFileSHA256={RawSha} CanonicalMetadataSHA256={Canonical} RecordedMetadataSHA256={Recorded}", rawSha, canonicalSha, recordedSha);
        }
        catch (Exception ex)
        {
            // Fail-closed: metadata provenance verification failed. Do not continue with invalid artifact.
            _logger.LogError(ex, "Echec de generation/verif metadonnees pour {ModelName}. Abandon de la sauvegarde de l'artefact.", pipeline.ModelName);
            // Never delete the previous artifact here: the configured path may still
            // be the active champion. A failed candidate is rejected by runtime
            // provenance validation and must be handled by an explicit promotion flow.
            throw;
        }

        var reportFileName = $"{pipeline.ModelName}_{safeRunId}_report.json";
        var reportFilePath = Path.Combine(reportsPath, reportFileName);
        var reportJson = JsonSerializer.Serialize(trainingReport, jsonOptions);
        await File.WriteAllTextAsync(reportFilePath, reportJson, cancellationToken).ConfigureAwait(false);

        var manifestPath = Path.Combine(stagingDirectory, "manifest.json");
        var manifest = new
        {
            trainingRunId = runContext.TrainingRunId,
            trainingBatchId = runContext.TrainingBatchId,
            modelName = pipeline.ModelName,
            datasetIdentity = $"rows:{trainRowCount}",
            artifactHash = metadata.FileHashSha256,
            metadataHash = metadata.MetadataSHA256,
            lifecycle = metadata.Lifecycle,
            decision = metadata.Decision
        };
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, jsonOptions), cancellationToken)
            .ConfigureAwait(false);

        // Publication happens only after every staged component has been generated.
        var publicationRoot = Path.Combine(
            modelsBasePath,
            $".publish-{safeRunId}-{Guid.NewGuid():N}");
        var publicationDirectory = Path.Combine(publicationRoot, modelDirName.Trim());
        try
        {
            Directory.CreateDirectory(publicationDirectory);
            File.Copy(stagedModelPath, Path.Combine(publicationDirectory, "model.zip"));
            File.Copy(stagedMetadataPath, Path.Combine(publicationDirectory, "metadata.json"));
            File.Copy(manifestPath, Path.Combine(publicationDirectory, "manifest.json"));

            if (attemptReportsPath is not null)
            {
                if (Directory.Exists(attemptReportsPath))
                    throw new IOException($"Training attempt report directory already exists: '{attemptReportsPath}'.");

                Directory.CreateDirectory(attemptReportsPath);
                foreach (var stagedReport in Directory.EnumerateFiles(reportsPath))
                    File.Copy(stagedReport, Path.Combine(attemptReportsPath, Path.GetFileName(stagedReport)));

                await File.WriteAllTextAsync(
                        Path.Combine(attemptReportsPath, "attempt.json"),
                        JsonSerializer.Serialize(new
                        {
                            runId = runContext.TrainingRunId,
                            modelName = pipeline.ModelName,
                            status = "CANDIDATE_STAGED",
                            version = metadata.Version,
                            artifactHash = metadata.FileHashSha256,
                            metadataHash = metadata.MetadataSHA256
                        }, jsonOptions),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // Validate and warm the exact staged model/metadata pair before publication.
            using var candidate = await _modelGenerationRuntime
                .PrepareCandidateAsync(
                    pipeline.ModelName,
                    Path.Combine(publicationDirectory, "model.zip"),
                    cancellationToken)
                .ConfigureAwait(false);

            await AppendHistoryEventAsync(
                    runContext,
                    "candidate_prepared",
                    new
                    {
                        version = metadata.Version,
                        artifactHash = metadata.FileHashSha256,
                        metadataHash = metadata.MetadataSHA256,
                        decision = promotionDecision
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            _modelPublisher.Publish(
                publicationDirectory,
                modelDirectory,
                () => _modelGenerationRuntime.ActivateCandidate(candidate));

            try
            {
                await AppendHistoryEventAsync(
                        runContext,
                        "published",
                        new { version = metadata.Version, artifactHash = metadata.FileHashSha256 },
                        CancellationToken.None)
                    .ConfigureAwait(false);
                await AppendHistoryEventAsync(
                        runContext,
                        "activated",
                        new
                        {
                            version = metadata.Version,
                            artifactHash = metadata.FileHashSha256,
                            metadataHash = metadata.MetadataSHA256
                        },
                        CancellationToken.None)
                    .ConfigureAwait(false);

                if (attemptReportsPath is not null)
                {
                    await File.WriteAllTextAsync(
                            Path.Combine(attemptReportsPath, "attempt.json"),
                            JsonSerializer.Serialize(new
                            {
                                runId = runContext.TrainingRunId,
                                modelName = pipeline.ModelName,
                                status = "PUBLISHED_AND_ACTIVATED",
                                version = metadata.Version,
                                artifactHash = metadata.FileHashSha256,
                                metadataHash = metadata.MetadataSHA256
                            }, jsonOptions),
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception historyException)
            {
                _logger.LogError(
                    historyException,
                    "Generation {ModelName} version {Version} is active, but its post-activation history could not be fully persisted.",
                    pipeline.ModelName,
                    metadata.Version);
            }
        }
        finally
        {
            if (Directory.Exists(publicationRoot))
            {
                try
                {
                    Directory.Delete(publicationRoot, recursive: true);
                }
                catch (Exception cleanupException)
                {
                    _logger.LogError(
                        cleanupException,
                        "Le repertoire temporaire de publication {PublicationRoot} n'a pas pu etre nettoye.",
                        publicationRoot);
                }
            }
        }
    }

    /// <summary>
    /// Construit un TrainingReport a partir des metriques d'evaluation et de la feature importance.
    /// Les metriques sont persistantes dans les metadata du modele.
    /// </summary>
    private static TrainingReport BuildTrainingReport(
        ModelEvaluationResult result,
        long trainRowCount,
        IReadOnlyList<FeatureImportanceEntry>? topFeatures = null)
    {
#pragma warning disable CS0618
        var report = new TrainingReport
        {
            GeneratedAt = result.EvaluatedAt,
            TrainingDuration = TimeSpan.FromMilliseconds(result.TrainingDurationMs),
            TrainSamples = (int)trainRowCount,
            ValidationSamples = (int)result.TestSetSize,
            FinalTestSamples = 0,
            TestSamples = (int)result.TestSetSize,
            TopFeatures = topFeatures?.ToList() ?? new List<FeatureImportanceEntry>()
        };
#pragma warning restore CS0618

        if (result.Rms.HasValue)
        {
            report = report with
            {
                RegressionMetrics = new RegressionMetricsReport
                {
                    RootMeanSquaredError = result.Rms.Value,
                    MeanAbsoluteError = result.Mae ?? 0.0,
                    RSquared = result.Rsquared ?? 0.0,
                    MedianAbsoluteError = result.MedianAbsoluteError,
                    P90AbsoluteError = result.P90AbsoluteError,
                    P95AbsoluteError = result.P95AbsoluteError,
                    MeanBias = result.MeanBias
                }
            };
        }

        if (result.Auc.HasValue || result.AuPrc.HasValue)
        {
            report = report with
            {
                BinaryMetrics = new BinaryMetricsReport
                {
                    AreaUnderRocCurve = result.Auc ?? 0.0,
                    AreaUnderPrecisionRecallCurve = result.AuPrc,
                    Accuracy = result.Accuracy ?? 0.0,
                    F1Score = result.F1Score ?? 0.0,
                    PositivePrecision = result.PositivePrecision ?? 0.0,
                    PositiveRecall = result.PositiveRecall ?? 0.0,
                    BrierScore = result.BrierScore,
                    PrecisionAtK = result.PrecisionAtK,
                    SuggestedThreshold = result.SuggestedThreshold,
                    ThresholdCalibrationDataset = result.SuggestedThreshold.HasValue ? "Validation" : "NOT_AVAILABLE",
                    ThresholdCalibrationProtocol = result.SuggestedThreshold.HasValue
                        ? "Grid 0.01-0.50; F2 primary; Recall secondary; lower threshold tie-break"
                        : "NOT_AVAILABLE"
                }
            };
        }


        return report;
    }

    private async Task WriteTrainingReportFileAsync(
        TrainingReport trainingReport,
        string modelName,
        TrainingRunContext runContext,
        CancellationToken cancellationToken)
    {
        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };

        var reportsPath = _options.Value.ReportsPath;
        if (string.IsNullOrWhiteSpace(reportsPath))
        {
            _logger.LogWarning("ReportsPath non configuré — impossible d'enregistrer le TrainingReport pour {ModelName}", modelName);
            return;
        }

        var attemptPath = Path.Combine(
            reportsPath,
            "attempts",
            modelName,
            GetSafeRunId(runContext.TrainingRunId));
        Directory.CreateDirectory(attemptPath);
        var reportFilePath = Path.Combine(attemptPath, "report.json");
        await File.WriteAllTextAsync(
                reportFilePath,
                JsonSerializer.Serialize(trainingReport, jsonOptions),
                cancellationToken)
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(attemptPath, "attempt.json"),
                JsonSerializer.Serialize(new
                {
                    runId = runContext.TrainingRunId,
                    modelName,
                    status = "REJECTED",
                    decision = trainingReport.Decision
                }, jsonOptions),
                cancellationToken)
            .ConfigureAwait(false);
        _logger.LogInformation("Training report written for rejected attempt: {ReportFilePath}", reportFilePath);
    }

    private async Task AppendHistoryEventAsync(
        TrainingRunContext runContext,
        string eventName,
        object? details,
        CancellationToken cancellationToken)
    {
        var reportsPath = _options.Value.ReportsPath;
        if (string.IsNullOrWhiteSpace(reportsPath))
        {
            _logger.LogWarning(
                "ReportsPath non configuré — l'evenement {EventName} du run {TrainingRunId} ne sera pas persiste.",
                eventName,
                runContext.TrainingRunId);
            return;
        }

        Directory.CreateDirectory(reportsPath);
        var historyPath = Path.GetFullPath(Path.Combine(reportsPath, "history.jsonl"));
        var historyLock = MetricsHistoryLocks.GetOrAdd(
            historyPath,
            _ => new SemaphoreSlim(1, 1));
        await historyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = new
            {
                runId = runContext.TrainingRunId,
                batchId = runContext.TrainingBatchId,
                modelName = runContext.ModelName,
                eventName,
                occurredAtUtc = DateTimeOffset.UtcNow,
                details
            };
            var jsonOptions = new JsonSerializerOptions
            {
                NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
            };
            var line = JsonSerializer.Serialize(entry, jsonOptions) + Environment.NewLine;
            await File.AppendAllTextAsync(historyPath, line, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            historyLock.Release();
        }
    }

    private static string GetSafeRunId(string runId)
    {
        if (!string.IsNullOrWhiteSpace(runId)
            && runId != "."
            && runId != ".."
            && runId.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
        {
            return runId;
        }

        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(runId ?? string.Empty));
        return Convert.ToHexString(bytes)[..32];
    }

    /// <summary>
    /// Calcule le hash SHA256 d'un fichier de maniere asynchrone.
    /// </summary>
    private static async Task<string> ComputeFileHashAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await System.Security.Cryptography.SHA256.HashDataAsync(stream, cancellationToken)
            .ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Log les metriques d'evaluation selon le type de tache.
    /// </summary>
    private void LogEvaluationMetrics(ModelEvaluationResult result)
    {
        _logger.LogInformation(
            "Evaluation du modele {ModelName} (TaskType: {TaskType}, TestSetSize: {TestSetSize})",
            result.ModelName,
            result.TaskType,
            result.TestSetSize);

        if (result.Rms.HasValue)
        {
            _logger.LogInformation(
                "  Regression — RMSE: {Rms:F4}, MAE: {Mae:F4}, R2: {Rsquared:F4}",
                result.Rms,
                result.Mae,
                result.Rsquared);
        }

        if (result.Auc.HasValue || result.AuPrc.HasValue)
        {
            _logger.LogInformation(
                "  BinaryClassification — AUC: {Auc:F4}, AUPRC: {AuPrc:F4}, F1: {F1Score:F4}, Accuracy: {Accuracy:P2}, Precision: {Precision:F4}, Recall: {Recall:F4}",
                result.Auc ?? double.NaN,
                result.AuPrc ?? double.NaN,
                result.F1Score ?? double.NaN,
                result.Accuracy ?? double.NaN,
                result.PositivePrecision ?? double.NaN,
                result.PositiveRecall ?? double.NaN);
        }

        if (result.MeanReconstructionError.HasValue)
        {
            _logger.LogInformation(
                "  AnomalyDetection — MeanScore: {Mean:F4}, Std: {Std:F4}, Threshold: {Threshold:F4}",
                result.MeanReconstructionError,
                result.StdReconstructionError,
                result.SuggestedThreshold);
        }
    }

    /// <summary>
    /// Row temporaire pour extraire les scores de reconstruction en Anomaly Detection.
    /// </summary>
    private sealed class AnomalyScoreRow
    {
        /// <summary>
        /// Score de reconstruction (plus eleve = plus anormal).
        /// </summary>
        public float Score { get; set; }
    }
}
