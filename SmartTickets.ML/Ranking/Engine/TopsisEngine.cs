using Microsoft.Extensions.Logging;
using SmartTickets.ML.Ranking.Models;

namespace SmartTickets.ML.Ranking.Engine;

/// <summary>
/// Implémentation pure de l'algorithme TOPSIS (Technique for Order Preference
/// by Similarity to Ideal Solution).
///
/// Ce moteur est totalement indépendant du domaine métier. Il reçoit une
/// collection de <see cref="TopsisCriteriaVector"/> déjà construits par
/// l'orchestrateur, et applique uniquement les étapes mathématiques de TOPSIS :
/// normalisation, pondération, solutions idéales, distances, coefficient de
/// proximité et classement.
///
/// Référence : Hwang, C.L. &amp; Yoon, K. (1981). Multiple Attribute Decision Making.
/// </summary>
public sealed class TopsisEngine : IRankingEngine
{
    private readonly ILogger<TopsisEngine> _logger;

    /// <summary>
    /// Initialise une nouvelle instance du moteur TOPSIS.
    /// </summary>
    public TopsisEngine(ILogger<TopsisEngine> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public IReadOnlyList<TopsisResult> Rank(
        IReadOnlyList<TopsisCriteriaVector> criteriaVectors,
        TopsisWeights weights)
    {
        ArgumentNullException.ThrowIfNull(criteriaVectors);
        ArgumentNullException.ThrowIfNull(weights);

        if (criteriaVectors.Count == 0)
        {
            _logger.LogDebug("Aucun vecteur de critères fourni — classement vide.");
            return Array.Empty<TopsisResult>();
        }

        if (!weights.IsValid)
        {
            throw new ArgumentException(
                "Les poids TOPSIS doivent être finis, compris entre 0 et 1 et leur somme doit être égale à 1.0.",
                nameof(weights));
        }

        var weightArray = weights.ToArray();
        var criterionTypes = TopsisWeights.GetCriterionTypes();
        int n = criteriaVectors.Count;
        int m = weightArray.Length;

        // === Étape 1 : matrice de décision ===
        double[,] matrix = new double[n, m];
        for (int i = 0; i < n; i++)
        {
            var values = criteriaVectors[i].ToArray();
            ValidateCriteriaValues(criteriaVectors[i].TicketId, values);
            for (int j = 0; j < m; j++)
            {
                matrix[i, j] = values[j];
            }
        }

        // === Étape 2 : normalisation (racine de la somme des carrés) ===
        double[,] normalized = new double[n, m];
        for (int j = 0; j < m; j++)
        {
            double sumSquares = 0.0;
            for (int i = 0; i < n; i++)
            {
                sumSquares += matrix[i, j] * matrix[i, j];
            }

            double denominator = Math.Sqrt(sumSquares);

            if (denominator < double.Epsilon)
            {
                // Toutes les valeurs de ce critère sont identiques (ou nulles).
                // La normalisation produit 0 pour toutes les alternatives.
                for (int i = 0; i < n; i++)
                {
                    normalized[i, j] = 0.0;
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    normalized[i, j] = matrix[i, j] / denominator;
                }
            }
        }

        // === Étape 3 : pondération ===
        double[,] weighted = new double[n, m];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < m; j++)
            {
                weighted[i, j] = normalized[i, j] * weightArray[j];
            }
        }

        // === Étape 4 : solutions idéales positive (A+) et négative (A−) ===
        double[] idealPositive = new double[m];
        double[] idealNegative = new double[m];

        for (int j = 0; j < m; j++)
        {
            double max = double.MinValue;
            double min = double.MaxValue;

            for (int i = 0; i < n; i++)
            {
                if (weighted[i, j] > max) max = weighted[i, j];
                if (weighted[i, j] < min) min = weighted[i, j];
            }

            if (criterionTypes[j] == CriterionType.Benefit)
            {
                idealPositive[j] = max;
                idealNegative[j] = min;
            }
            else // Cost
            {
                idealPositive[j] = min;
                idealNegative[j] = max;
            }
        }

        // === Étape 5 : distances euclidiennes ===
        double[] distPositive = new double[n];
        double[] distNegative = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sumPos = 0.0;
            double sumNeg = 0.0;
            for (int j = 0; j < m; j++)
            {
                double diffPos = weighted[i, j] - idealPositive[j];
                double diffNeg = weighted[i, j] - idealNegative[j];
                sumPos += diffPos * diffPos;
                sumNeg += diffNeg * diffNeg;
            }

            distPositive[i] = Math.Sqrt(sumPos);
            distNegative[i] = Math.Sqrt(sumNeg);
        }

        // === Étape 6 : coefficient de proximité ===
        var results = new List<TopsisResult>(n);
        for (int i = 0; i < n; i++)
        {
            double denominator = distPositive[i] + distNegative[i];
            double closeness = denominator < double.Epsilon
                ? 0.5 // Cas dégénéré : ticket exactement à mi-chemin
                : distNegative[i] / denominator;

            var weightedValues = new double[m];
            for (int j = 0; j < m; j++)
            {
                weightedValues[j] = weighted[i, j];
            }

            results.Add(new TopsisResult
            {
                TicketId = criteriaVectors[i].TicketId,
                ClosenessCoefficient = closeness,
                NormalizedValues = Enumerable.Range(0, m).Select(j => normalized[i, j]).ToArray(),
                WeightedValues = weightedValues,
                IdealPositive = idealPositive.ToArray(),
                IdealNegative = idealNegative.ToArray(),
                DistancePositive = distPositive[i],
                DistanceNegative = distNegative[i],
                Rank = 0 // Attribué à l'étape 7
            });
        }

        // === Étape 7 : tri décroissant par coefficient et attribution des rangs ===
        var ordered = results
            .OrderByDescending(r => r.ClosenessCoefficient)
            .ThenBy(r => r.TicketId)
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
        {
            var current = ordered[i];
            ordered[i] = new TopsisResult
            {
                TicketId = current.TicketId,
                Rank = i + 1,
                ClosenessCoefficient = current.ClosenessCoefficient,
                NormalizedValues = current.NormalizedValues,
                WeightedValues = current.WeightedValues,
                IdealPositive = current.IdealPositive,
                IdealNegative = current.IdealNegative,
                DistancePositive = current.DistancePositive,
                DistanceNegative = current.DistanceNegative
            };
        }

        _logger.LogInformation(
            "TOPSIS exécuté sur {Count} tickets. Coefficient max={Max:F4}, min={Min:F4}",
            ordered.Count,
            ordered.Count > 0 ? ordered[0].ClosenessCoefficient : 0,
            ordered.Count > 0 ? ordered[^1].ClosenessCoefficient : 0);

        return ordered;
    }

    private static void ValidateCriteriaValues(int ticketId, IReadOnlyList<double> values)
    {
        if (values.Any(value => !double.IsFinite(value)))
            throw new ArgumentException($"Le ticket {ticketId} contient une valeur TOPSIS non finie.");

        if (values[0] < 0 || values[1] < 0 || values[4] < 0 || values[5] < 0)
            throw new ArgumentException($"Le ticket {ticketId} contient une valeur TOPSIS négative.");

        if (values[2] is < 0 or > 1)
            throw new ArgumentException($"Le risque SLA du ticket {ticketId} doit être compris entre 0 et 1.");

        if (values[3] is < 1 or > 5)
            throw new ArgumentException($"La satisfaction du ticket {ticketId} doit être comprise entre 1 et 5.");
    }
}
