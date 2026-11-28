using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Infrastructure.ML;

/// <summary>
/// Calcule les agrégats des notes historiques disponibles à la date de référence.
/// </summary>
public sealed class SatisfactionHistoricalMetricsProvider : ISatisfactionHistoricalMetricsProvider
{
    private readonly AppDbContext _dbContext;
    private readonly object _snapshotLock = new();
    private Task<IReadOnlyList<HistoricalNote>>? _historicalNotesTask;

    private sealed record HistoricalNote(
        int Id,
        int ClientId,
        int? AgentPrincipalId,
        int CategorieId,
        DateTime DateCreation,
        DateTime DateFermeture,
        int Note);

    public SatisfactionHistoricalMetricsProvider(AppDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<SatisfactionHistoricalMetrics> GetMetricsAsync(
        int clientId,
        int? agentId,
        int categorieId,
        DateTime asOf,
        int? excludeTicketId = null)
    {
        return await GetMetricsAsync(
            clientId,
            agentId,
            categorieId,
            asOf,
            excludeTicketId,
            CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<SatisfactionHistoricalMetrics> GetMetricsAsync(
        int clientId,
        int? agentId,
        int categorieId,
        DateTime asOf,
        int? excludeTicketId,
        CancellationToken cancellationToken)
    {
        var historicalNotes = await GetHistoricalNotesAsync(cancellationToken)
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        var eligibleNotes = historicalNotes.Where(ticket =>
            ticket.DateCreation < asOf &&
            ticket.DateFermeture <= asOf &&
            (!excludeTicketId.HasValue || ticket.Id != excludeTicketId.Value) &&
            (ticket.ClientId == clientId ||
             (agentId.HasValue && ticket.AgentPrincipalId == agentId.Value) ||
             ticket.CategorieId == categorieId));

        var clientNotes = eligibleNotes
            .Where(ticket => ticket.ClientId == clientId)
            .Select(ticket => ticket.Note)
            .ToArray();
        var agentNotes = agentId.HasValue
            ? eligibleNotes
                .Where(ticket => ticket.AgentPrincipalId == agentId.Value)
                .Select(ticket => ticket.Note)
                .ToArray()
            : [];
        var categoryNotes = eligibleNotes
            .Where(ticket => ticket.CategorieId == categorieId)
            .Select(ticket => ticket.Note)
            .ToArray();

        return new SatisfactionHistoricalMetrics
        {
            ClientNombreTicketsPrecedents = clientNotes.Length,
            ClientNoteMoyenne = Average(clientNotes),
            ClientHistoriqueDisponible = clientNotes.Length > 0 ? 1f : 0f,
            AgentNombreTicketsPrecedents = agentNotes.Length,
            AgentNoteMoyenne = Average(agentNotes),
            AgentHistoriqueDisponible = agentNotes.Length > 0 ? 1f : 0f,
            CategorieNombreTicketsPrecedents = categoryNotes.Length,
            CategorieNoteMoyenne = Average(categoryNotes),
            CategorieHistoriqueDisponible = categoryNotes.Length > 0 ? 1f : 0f
        };
    }

    private Task<IReadOnlyList<HistoricalNote>> GetHistoricalNotesAsync(
        CancellationToken cancellationToken)
    {
        lock (_snapshotLock)
        {
            if (_historicalNotesTask is { IsCompleted: true, IsCompletedSuccessfully: false })
            {
                _historicalNotesTask = null;
            }

            return _historicalNotesTask ??= LoadHistoricalNotesAsync(cancellationToken);
        }
    }

    private async Task<IReadOnlyList<HistoricalNote>> LoadHistoricalNotesAsync(
        CancellationToken cancellationToken)
    {
        var historicalNotes = await _dbContext.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.Note.HasValue &&
                ticket.Note.Value >= 1 &&
                ticket.Note.Value <= 5 &&
                ticket.DateFermeture.HasValue)
            .Select(ticket => new HistoricalNote(
                ticket.Id,
                ticket.ClientId,
                ticket.AgentPrincipalId,
                ticket.CategorieId,
                ticket.DateCreation,
                ticket.DateFermeture!.Value,
                ticket.Note!.Value))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return historicalNotes;
    }

    private static float Average(IReadOnlyCollection<int> notes) =>
        notes.Count == 0 ? 0f : (float)notes.Average();
}
