using System.Globalization;
using SmartTickets.ML.Training;

namespace SmartTickets.ML.Training.Trainers;

public sealed record ChronologicalSplitResult<T>(List<T> Train, List<T> Validation, List<T> FinalTest);

public static class TrainingSplitHelper
{
    public static readonly DateTime CandidateBTrainStart = new(2024, 4, 1);
    public static readonly DateTime CandidateBValidationStart = new(2025, 7, 1);
    public static readonly DateTime CandidateBFinalTestStart = new(2026, 1, 1);

    public static IReadOnlyDictionary<int, SlaRiskDatasetSplit> AssignCandidateBSplits<T>(
        IEnumerable<T> uniqueTickets)
    {
        ArgumentNullException.ThrowIfNull(uniqueTickets);

        var tickets = uniqueTickets.ToList();
        var assignments = new Dictionary<int, SlaRiskDatasetSplit>(tickets.Count);
        foreach (var ticket in tickets)
        {
            var ticketId = GetTicketIdValue(ticket);
            if (!assignments.TryAdd(ticketId, GetCandidateBSplit(GetDateValue(ticket))))
            {
                throw new InvalidOperationException(
                    $"Candidate B split assignment requires unique TicketIds before landmark expansion. Duplicate TicketId {ticketId} found.");
            }
        }

        return assignments;
    }

    public static ChronologicalSplitResult<T> SplitCandidateBAssignedRows<T>(IEnumerable<T> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var source = rows.ToList();
        if (source.Any(row => row is null))
        {
            throw new InvalidOperationException("Candidate B split requires non-null observation rows.");
        }

        var groups = source
            .GroupBy(GetTicketIdValue)
            .ToList();
        var train = new List<T>();
        var validation = new List<T>();
        var finalTest = new List<T>();

        foreach (var group in groups)
        {
            var assignedSplits = group.Select(GetAssignedSplitValue).Distinct().ToArray();
            if (assignedSplits.Length != 1)
            {
                throw new InvalidOperationException(
                    $"TicketId {group.Key} has observations assigned to more than one split.");
            }

            var creationDates = group.Select(GetDateValue).Distinct().ToArray();
            if (creationDates.Length != 1)
            {
                throw new InvalidOperationException(
                    $"TicketId {group.Key} has inconsistent DateCreation values.");
            }

            var expectedSplit = GetCandidateBSplit(creationDates[0]);
            if (assignedSplits[0] != expectedSplit)
            {
                throw new InvalidOperationException(
                    $"TicketId {group.Key} has split {assignedSplits[0]} but Candidate B requires {expectedSplit}.");
            }

            var target = assignedSplits[0] switch
            {
                SlaRiskDatasetSplit.Train => train,
                SlaRiskDatasetSplit.Validation => validation,
                SlaRiskDatasetSplit.FinalTest => finalTest,
                _ => throw new InvalidOperationException($"Unknown Candidate B split value for TicketId {group.Key}.")
            };
            target.AddRange(group);
        }

        if (train.Count + validation.Count + finalTest.Count != source.Count)
        {
            throw new InvalidOperationException("Candidate B split did not preserve the observation population.");
        }

        return new ChronologicalSplitResult<T>(train, validation, finalTest);
    }

    public static SlaRiskDatasetSplit GetCandidateBSplit(DateTime dateCreation)
    {
        if (dateCreation < CandidateBTrainStart)
        {
            throw new InvalidOperationException(
                $"Ticket creation date {dateCreation:O} is outside the approved Candidate B split ranges.");
        }

        if (dateCreation < CandidateBValidationStart)
        {
            return SlaRiskDatasetSplit.Train;
        }

        if (dateCreation < CandidateBFinalTestStart)
        {
            return SlaRiskDatasetSplit.Validation;
        }

        return SlaRiskDatasetSplit.FinalTest;
    }

    public static float ComputePerTicketSampleWeight(int eligibleLandmarkCount)
    {
        if (eligibleLandmarkCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(eligibleLandmarkCount),
                "A ticket must have at least one eligible landmark before its sample weight is calculated.");
        }

        return 1f / eligibleLandmarkCount;
    }

    public static ChronologicalSplitResult<T> ComputeChronologicalThreeWaySplit<T>(
        IEnumerable<T> rows,
        double validationFraction = 0.10,
        double finalTestFraction = 0.10)
    {
        ArgumentNullException.ThrowIfNull(rows);

        if (validationFraction < 0d || finalTestFraction < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(validationFraction), "Fractions de split doivent être non négatives.");
        }

        if (validationFraction + finalTestFraction > 1.0d + 1e-12)
        {
            throw new ArgumentOutOfRangeException(nameof(validationFraction), "Les fractions Validation + FinalTest doivent rester <= 1.0 pour préserver le reste de la population dans Train.");
        }

        var source = rows.ToList();
        if (source.Any(r => r is null))
        {
            throw new InvalidOperationException("Chronological split cannot continue because a source row is null. Null rows are not allowed and must fail explicitly.");
        }

        var sourceTicketIds = source
            .Select(GetTicketIdValue)
            .ToList();

        if (sourceTicketIds.Count != sourceTicketIds.Distinct().Count())
        {
            throw new InvalidOperationException("Chronological split requires unique TicketId values across the supervised source population. Duplicate TicketId values are not allowed.");
        }

        if (source.Count == 0)
        {
            return new ChronologicalSplitResult<T>(new List<T>(), new List<T>(), new List<T>());
        }

        var ordered = source
            .OrderBy(GetDateValue)
            .ThenBy(GetTicketIdValue)
            .ToList();

        var validationCount = ComputePartitionCount(ordered.Count, validationFraction);
        var finalTestCount = ComputePartitionCount(ordered.Count, finalTestFraction);

        var finalTestStart = ordered.Count - finalTestCount;
        var validationStart = Math.Max(0, finalTestStart - validationCount);

        var trainCount = validationStart;
        var actualValidationCount = Math.Min(validationCount, Math.Max(0, finalTestStart - validationStart));
        var actualFinalTestCount = Math.Min(finalTestCount, Math.Max(0, ordered.Count - finalTestStart));

        var train = ordered.Take(trainCount).ToList();
        var validation = ordered.Skip(trainCount).Take(actualValidationCount).ToList();
        var finalTest = ordered.Skip(finalTestStart).Take(actualFinalTestCount).ToList();

        var trainTicketIds = train.Select(GetTicketIdValue).ToHashSet();
        var validationTicketIds = validation.Select(GetTicketIdValue).ToHashSet();
        var finalTestTicketIds = finalTest.Select(GetTicketIdValue).ToHashSet();
        var orderedTicketIds = ordered.Select(GetTicketIdValue).ToHashSet();

        if (train.Count + validation.Count + finalTest.Count != ordered.Count)
        {
            throw new InvalidOperationException("Le split chronologique 3 voies n'a pas couvert exactement la population source.");
        }

        if (train.Count + validation.Count + finalTest.Count != source.Count)
        {
            throw new InvalidOperationException("Le split chronologique 3 voies ne respecte pas le nombre total de lignes source.");
        }

        if (trainTicketIds.Overlaps(validationTicketIds)
            || trainTicketIds.Overlaps(finalTestTicketIds)
            || validationTicketIds.Overlaps(finalTestTicketIds))
        {
            throw new InvalidOperationException("Le split chronologique 3 voies contient un chevauchement interdit entre Train, Validation et FinalTest.");
        }

        var union = new HashSet<int>(trainTicketIds);
        union.UnionWith(validationTicketIds);
        union.UnionWith(finalTestTicketIds);

        if (union.Count != orderedTicketIds.Count)
        {
            throw new InvalidOperationException("Le split chronologique 3 voies n'a pas la même couverture que la population source.");
        }

        if (sourceTicketIds.Count != union.Count)
        {
            throw new InvalidOperationException("Le split chronologique 3 voies ne couvre pas exactement la population source de TicketId distincts.");
        }

        return new ChronologicalSplitResult<T>(train, validation, finalTest);
    }

    public static (List<T> Train, List<T> Test) ComputeChronologicalSplit<T>(IEnumerable<T> rows, double testFraction)
    {
        ArgumentNullException.ThrowIfNull(rows);

        if (testFraction <= 0d || testFraction >= 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(testFraction), "The two-way chronological split requires a test fraction between 0 and 1.");
        }

        var source = rows.ToList();
        if (source.Any(r => r is null))
        {
            throw new InvalidOperationException("Chronological split cannot continue because a source row is null.");
        }

        if (source.Count == 0)
        {
            return (new List<T>(), new List<T>());
        }

        var ordered = source
            .OrderBy(GetDateValue)
            .ThenBy(GetTicketIdValue)
            .ToList();

        var testCount = Math.Max(1, (int)Math.Floor(ordered.Count * testFraction));
        testCount = Math.Min(testCount, ordered.Count - 1);
        var trainCount = ordered.Count - testCount;

        return (
            ordered.Take(trainCount).ToList(),
            ordered.Skip(trainCount).ToList());
    }

    private static int ComputePartitionCount(int totalCount, double fraction)
    {
        if (totalCount <= 0 || fraction <= 0d)
        {
            return 0;
        }

        var count = (int)Math.Floor(totalCount * fraction);
        if (count < 0)
        {
            return 0;
        }

        var remainder = totalCount - count;
        if (fraction > 0d && count == 0 && totalCount >= 10)
        {
            return 1;
        }

        return Math.Min(count, totalCount);
    }

    private static DateTime GetDateValue<T>(T row)
    {
        if (row is null)
        {
            throw new InvalidOperationException("Chronological split requires non-null rows with a valid DateCreation value.");
        }

        var runtimeType = row.GetType();
        var property = runtimeType.GetProperty("DateCreation");
        if (property is null)
        {
            throw new InvalidOperationException($"Chronological split requires a valid DateCreation property on type '{runtimeType.FullName}'.");
        }

        var value = property.GetValue(row);
        if (value is DateTime dt)
        {
            return dt;
        }

        if (value is DateTimeOffset dto)
        {
            return dto.UtcDateTime;
        }

        throw new InvalidOperationException($"Chronological split requires a valid DateCreation value on type '{runtimeType.FullName}'. A missing or invalid DateCreation must fail explicitly.");
    }

    private static int GetTicketIdValue<T>(T row)
    {
        if (row is null)
        {
            throw new InvalidOperationException("Chronological split requires non-null rows with a valid TicketId tie-breaker.");
        }

        var runtimeType = row.GetType();
        var property = runtimeType.GetProperty("TicketId");
        if (property is null)
        {
            throw new InvalidOperationException($"Chronological split requires a valid TicketId tie-breaker on type '{runtimeType.FullName}'.");
        }

        var value = property.GetValue(row);
        var ticketId = value switch
        {
            int id => id,
            long l when l >= int.MinValue && l <= int.MaxValue => checked((int)l),
            short s => s,
            uint u when u <= int.MaxValue => checked((int)u),
            string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => throw new InvalidOperationException($"Chronological split requires a valid TicketId tie-breaker on type '{runtimeType.FullName}'. A missing or invalid TicketId must fail explicitly.")
        };

        if (ticketId <= 0)
        {
            throw new InvalidOperationException($"Chronological split requires a valid positive TicketId. TicketId '{ticketId}' is invalid for the supervised project contract.");
        }

        return ticketId;
    }

    private static SlaRiskDatasetSplit GetAssignedSplitValue<T>(T row)
    {
        var property = row?.GetType().GetProperty("DatasetSplit");
        if (property is null)
        {
            throw new InvalidOperationException(
                $"Candidate B split requires a DatasetSplit property on type '{row?.GetType().FullName}'.");
        }

        var value = property.GetValue(row);
        if (value is null || !Enum.IsDefined(typeof(SlaRiskDatasetSplit), Convert.ToInt32(value, CultureInfo.InvariantCulture)))
        {
            throw new InvalidOperationException("Candidate B split contains a missing or invalid DatasetSplit value.");
        }

        return (SlaRiskDatasetSplit)Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }
}
