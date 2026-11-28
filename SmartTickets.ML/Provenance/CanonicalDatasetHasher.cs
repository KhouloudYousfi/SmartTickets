using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SmartTickets.Core.Enums;
using SmartTickets.ML.Data.Models;

namespace SmartTickets.ML.Provenance;

public sealed record RawTicketPopulationRow(
    int Id,
    string Titre,
    string Description,
    int CategorieId,
    TicketStatus Statut,
    TicketPriority Priorite,
    DateTime DateCreation,
    DateTime? DateFermeture,
    int ClientId,
    int? SousClientId,
    int? AgentPrincipalId,
    int? InterventionId,
    double? DureeReelleMinutes,
    decimal? CoutFinal,
    string? CodeUnidesk,
    int? Note,
    string? CommentaireAgent,
    string? CommentaireClient,
    string? ImagesUrls,
    double TempsAgentPrincipalMinutes);

/// <summary>
/// Unique canonical serializer for certification dataset and split hashes.
/// Property order is explicit and must not be inferred from reflection.
/// </summary>
public static class CanonicalDatasetHasher
{
    public const int CanonicalHasherVersion = 1;
    public const string Algorithm = "SHA-256";
    public const string EncodingName = "UTF-8";
    public const string Newline = "LF";
    public const string Bom = "none";
    public const string RowOrdering = "DateCreation ASC, TicketId ASC";
    public static IReadOnlyList<string> RawTicketPopulationFields { get; } =
    [
        nameof(RawTicketPopulationRow.Id), nameof(RawTicketPopulationRow.Titre),
        nameof(RawTicketPopulationRow.Description), nameof(RawTicketPopulationRow.CategorieId),
        nameof(RawTicketPopulationRow.Statut), nameof(RawTicketPopulationRow.Priorite),
        nameof(RawTicketPopulationRow.DateCreation), nameof(RawTicketPopulationRow.DateFermeture),
        nameof(RawTicketPopulationRow.ClientId), nameof(RawTicketPopulationRow.SousClientId),
        nameof(RawTicketPopulationRow.AgentPrincipalId), nameof(RawTicketPopulationRow.InterventionId),
        nameof(RawTicketPopulationRow.DureeReelleMinutes), nameof(RawTicketPopulationRow.CoutFinal),
        nameof(RawTicketPopulationRow.CodeUnidesk), nameof(RawTicketPopulationRow.Note),
        nameof(RawTicketPopulationRow.CommentaireAgent), nameof(RawTicketPopulationRow.CommentaireClient),
        nameof(RawTicketPopulationRow.ImagesUrls), nameof(RawTicketPopulationRow.TempsAgentPrincipalMinutes)
    ];
    private const string Header = "domain=training-dataset;encoding=utf-8;bom=none;newline=LF;version=1\n";

    public static string ComputeSatisfactionSha256(IEnumerable<SatisfactionData> rows)
        => ComputeSha256(rows.OrderBy(r => r.DateCreation).ThenBy(r => r.TicketId)
            .Select(SerializeSatisfaction));

    public static string ComputeSlaRiskSha256(IEnumerable<SlaRiskData> rows)
        => ComputeSha256(rows.OrderBy(r => r.DateCreation).ThenBy(r => r.TicketId)
            .Select(SerializeSlaRisk));

    public static string ComputeTicketIdsSha256(IEnumerable<int> ticketIds)
        => ComputeSha256(ticketIds.OrderBy(id => id).Select(id => $"TicketId={FormatInt(id)}"));

    public static string ComputeFeatureInputSha256(IEnumerable<SatisfactionData> rows)
        => ComputeSha256(rows.OrderBy(r => r.DateCreation).ThenBy(r => r.TicketId)
            .Select(SerializeSatisfactionFeatures));

    public static string ComputeFeatureInputSha256(IEnumerable<SlaRiskData> rows)
        => ComputeSha256(rows.OrderBy(r => r.DateCreation).ThenBy(r => r.TicketId)
            .Select(SerializeSlaRiskFeatures));

    public static string ComputeRawTicketPopulationSha256(IEnumerable<RawTicketPopulationRow> rows)
        => ComputeSha256(rows.OrderBy(r => r.DateCreation).ThenBy(r => r.Id)
            .Select(SerializeRawTicket));

    private static string ComputeSha256(IEnumerable<string> rows)
    {
        var payload = Header + string.Join("\n", rows) + "\n";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    private static string SerializeSatisfaction(SatisfactionData row)
    {
        var fields = new[]
        {
            Field("DateCreation", row.DateCreation),
            Field("TicketId", row.TicketId),
            Field(nameof(SatisfactionData.CategorieId), row.CategorieId),
            Field(nameof(SatisfactionData.Priorite), row.Priorite),
            Field(nameof(SatisfactionData.CompanyId), row.CompanyId),
            Field(nameof(SatisfactionData.InterventionId), row.InterventionId),
            Field(nameof(SatisfactionData.AgentVelocity), row.AgentVelocity),
            Field(nameof(SatisfactionData.AgentOpenTickets), row.AgentOpenTickets),
            Field(nameof(SatisfactionData.AgentAvgResolutionMin), row.AgentAvgResolutionMin),
            Field(nameof(SatisfactionData.AgentRating), row.AgentRating),
            Field(nameof(SatisfactionData.AgentTypeEncoded), row.AgentTypeEncoded),
            Field(nameof(SatisfactionData.NbCollaborateurs), row.NbCollaborateurs),
            Field(nameof(SatisfactionData.CoutEstime), row.CoutEstime),
            Field(nameof(SatisfactionData.CoutEstimeParMinute), row.CoutEstimeParMinute),
            Field(nameof(SatisfactionData.DureeEstimeeMinutes), row.DureeEstimeeMinutes),
            Field(nameof(SatisfactionData.PrixForfaitaire), row.PrixForfaitaire),
            Field(nameof(SatisfactionData.SecteurEntreprise), row.SecteurEntreprise),
            Field(nameof(SatisfactionData.ClientNombreTicketsPrecedents), row.ClientNombreTicketsPrecedents),
            Field(nameof(SatisfactionData.ClientHistoriqueNoteMoyenne), row.ClientHistoriqueNoteMoyenne),
            Field(nameof(SatisfactionData.ClientHistoriqueDisponible), row.ClientHistoriqueDisponible),
            Field(nameof(SatisfactionData.AgentNombreTicketsPrecedents), row.AgentNombreTicketsPrecedents),
            Field(nameof(SatisfactionData.AgentHistoriqueNoteMoyenne), row.AgentHistoriqueNoteMoyenne),
            Field(nameof(SatisfactionData.AgentHistoriqueDisponible), row.AgentHistoriqueDisponible),
            Field(nameof(SatisfactionData.CategorieNombreTicketsPrecedents), row.CategorieNombreTicketsPrecedents),
            Field(nameof(SatisfactionData.CategorieHistoriqueNoteMoyenne), row.CategorieHistoriqueNoteMoyenne),
            Field(nameof(SatisfactionData.CategorieHistoriqueDisponible), row.CategorieHistoriqueDisponible),
            Field(nameof(SatisfactionData.SampleWeight), row.SampleWeight),
            Field(nameof(SatisfactionData.Note), row.Note)
        };
        return string.Join("|", fields);
    }

    private static string SerializeSatisfactionFeatures(SatisfactionData row)
        => string.Join("|", new[]
        {
            Field(nameof(SatisfactionData.CategorieId), row.CategorieId),
            Field(nameof(SatisfactionData.Priorite), row.Priorite),
            Field(nameof(SatisfactionData.CompanyId), row.CompanyId),
            Field(nameof(SatisfactionData.InterventionId), row.InterventionId),
            Field(nameof(SatisfactionData.AgentVelocity), row.AgentVelocity),
            Field(nameof(SatisfactionData.AgentOpenTickets), row.AgentOpenTickets),
            Field(nameof(SatisfactionData.AgentAvgResolutionMin), row.AgentAvgResolutionMin),
            Field(nameof(SatisfactionData.AgentRating), row.AgentRating),
            Field(nameof(SatisfactionData.AgentTypeEncoded), row.AgentTypeEncoded),
            Field(nameof(SatisfactionData.NbCollaborateurs), row.NbCollaborateurs),
            Field(nameof(SatisfactionData.CoutEstime), row.CoutEstime),
            Field(nameof(SatisfactionData.CoutEstimeParMinute), row.CoutEstimeParMinute),
            Field(nameof(SatisfactionData.DureeEstimeeMinutes), row.DureeEstimeeMinutes),
            Field(nameof(SatisfactionData.PrixForfaitaire), row.PrixForfaitaire),
            Field(nameof(SatisfactionData.SecteurEntreprise), row.SecteurEntreprise),
            Field(nameof(SatisfactionData.ClientNombreTicketsPrecedents), row.ClientNombreTicketsPrecedents),
            Field(nameof(SatisfactionData.ClientHistoriqueNoteMoyenne), row.ClientHistoriqueNoteMoyenne),
            Field(nameof(SatisfactionData.ClientHistoriqueDisponible), row.ClientHistoriqueDisponible),
            Field(nameof(SatisfactionData.AgentNombreTicketsPrecedents), row.AgentNombreTicketsPrecedents),
            Field(nameof(SatisfactionData.AgentHistoriqueNoteMoyenne), row.AgentHistoriqueNoteMoyenne),
            Field(nameof(SatisfactionData.AgentHistoriqueDisponible), row.AgentHistoriqueDisponible),
            Field(nameof(SatisfactionData.CategorieNombreTicketsPrecedents), row.CategorieNombreTicketsPrecedents),
            Field(nameof(SatisfactionData.CategorieHistoriqueNoteMoyenne), row.CategorieHistoriqueNoteMoyenne),
            Field(nameof(SatisfactionData.CategorieHistoriqueDisponible), row.CategorieHistoriqueDisponible)
        });

    private static string SerializeSlaRisk(SlaRiskData row)
    {
        var fields = new[]
        {
            Field("DateCreation", row.DateCreation),
            Field("TicketId", row.TicketId),
            Field(nameof(SlaRiskData.CategorieId), row.CategorieId),
            Field(nameof(SlaRiskData.Priorite), row.Priorite),
            Field(nameof(SlaRiskData.CompanyId), row.CompanyId),
            Field(nameof(SlaRiskData.InterventionId), row.InterventionId),
            Field(nameof(SlaRiskData.JourSemaineSin), row.JourSemaineSin),
            Field(nameof(SlaRiskData.JourSemaineCos), row.JourSemaineCos),
            Field(nameof(SlaRiskData.MoisSin), row.MoisSin),
            Field(nameof(SlaRiskData.MoisCos), row.MoisCos),
            Field(nameof(SlaRiskData.HeureSin), row.HeureSin),
            Field(nameof(SlaRiskData.HeureCos), row.HeureCos),
            Field(nameof(SlaRiskData.AgentVelocity), row.AgentVelocity),
            Field(nameof(SlaRiskData.AgentOpenTickets), row.AgentOpenTickets),
            Field(nameof(SlaRiskData.AgentAvgResolutionMin), row.AgentAvgResolutionMin),
            Field(nameof(SlaRiskData.AgentExperience), row.AgentExperience),
            Field(nameof(SlaRiskData.AgentType), row.AgentType),
            Field(nameof(SlaRiskData.AgentRating), row.AgentRating),
            Field(nameof(SlaRiskData.CollaborateursVelocity), row.CollaborateursVelocity),
            Field(nameof(SlaRiskData.CollaborateursAvgResolutionMin), row.CollaborateursAvgResolutionMin),
            Field(nameof(SlaRiskData.CollaborateursOpenTickets), row.CollaborateursOpenTickets),
            Field(nameof(SlaRiskData.CollaborateursExperience), row.CollaborateursExperience),
            Field(nameof(SlaRiskData.CollaborateursTempsPasseMoyen), row.CollaborateursTempsPasseMoyen),
            Field(nameof(SlaRiskData.CollaborateursCoutHoraireMoyen), row.CollaborateursCoutHoraireMoyen),
            Field(nameof(SlaRiskData.CollaborateursRatingMoyen), row.CollaborateursRatingMoyen),
            Field(nameof(SlaRiskData.CollaborateursSeniorRatio), row.CollaborateursSeniorRatio),
            Field(nameof(SlaRiskData.NbCollaborateurs), row.NbCollaborateurs),
            Field(nameof(SlaRiskData.DureeEstimeeMinutes), row.DureeEstimeeMinutes),
            Field(nameof(SlaRiskData.CoutHoraireAgent), row.CoutHoraireAgent),
            Field(nameof(SlaRiskData.PrixForfaitaire), row.PrixForfaitaire),
            Field(nameof(SlaRiskData.SecteurEntreprise), row.SecteurEntreprise),
            Field(nameof(SlaRiskData.MaxHeuresTraitementTicket), row.MaxHeuresTraitementTicket),
            Field(nameof(SlaRiskData.SampleWeight), row.SampleWeight),
            Field(nameof(SlaRiskData.SlaDepasse), row.SlaDepasse)
        };
        return string.Join("|", fields);
    }

    private static string SerializeSlaRiskFeatures(SlaRiskData row)
        => string.Join("|", new[]
        {
            Field(nameof(SlaRiskData.CategorieId), row.CategorieId),
            Field(nameof(SlaRiskData.Priorite), row.Priorite),
            Field(nameof(SlaRiskData.CompanyId), row.CompanyId),
            Field(nameof(SlaRiskData.InterventionId), row.InterventionId),
            Field(nameof(SlaRiskData.JourSemaineSin), row.JourSemaineSin),
            Field(nameof(SlaRiskData.JourSemaineCos), row.JourSemaineCos),
            Field(nameof(SlaRiskData.MoisSin), row.MoisSin),
            Field(nameof(SlaRiskData.MoisCos), row.MoisCos),
            Field(nameof(SlaRiskData.HeureSin), row.HeureSin),
            Field(nameof(SlaRiskData.HeureCos), row.HeureCos),
            Field(nameof(SlaRiskData.AgentVelocity), row.AgentVelocity),
            Field(nameof(SlaRiskData.AgentOpenTickets), row.AgentOpenTickets),
            Field(nameof(SlaRiskData.AgentAvgResolutionMin), row.AgentAvgResolutionMin),
            Field(nameof(SlaRiskData.AgentExperience), row.AgentExperience),
            Field(nameof(SlaRiskData.AgentType), row.AgentType),
            Field(nameof(SlaRiskData.AgentRating), row.AgentRating),
            Field(nameof(SlaRiskData.CollaborateursVelocity), row.CollaborateursVelocity),
            Field(nameof(SlaRiskData.CollaborateursAvgResolutionMin), row.CollaborateursAvgResolutionMin),
            Field(nameof(SlaRiskData.CollaborateursOpenTickets), row.CollaborateursOpenTickets),
            Field(nameof(SlaRiskData.CollaborateursExperience), row.CollaborateursExperience),
            Field(nameof(SlaRiskData.CollaborateursTempsPasseMoyen), row.CollaborateursTempsPasseMoyen),
            Field(nameof(SlaRiskData.CollaborateursCoutHoraireMoyen), row.CollaborateursCoutHoraireMoyen),
            Field(nameof(SlaRiskData.CollaborateursRatingMoyen), row.CollaborateursRatingMoyen),
            Field(nameof(SlaRiskData.CollaborateursSeniorRatio), row.CollaborateursSeniorRatio),
            Field(nameof(SlaRiskData.NbCollaborateurs), row.NbCollaborateurs),
            Field(nameof(SlaRiskData.DureeEstimeeMinutes), row.DureeEstimeeMinutes),
            Field(nameof(SlaRiskData.CoutHoraireAgent), row.CoutHoraireAgent),
            Field(nameof(SlaRiskData.PrixForfaitaire), row.PrixForfaitaire),
            Field(nameof(SlaRiskData.SecteurEntreprise), row.SecteurEntreprise),
            Field(nameof(SlaRiskData.MaxHeuresTraitementTicket), row.MaxHeuresTraitementTicket)
        });

    private static string SerializeRawTicket(RawTicketPopulationRow row)
        => string.Join("|", new[]
        {
            Field(nameof(RawTicketPopulationRow.Id), row.Id),
            Field(nameof(RawTicketPopulationRow.Titre), row.Titre),
            Field(nameof(RawTicketPopulationRow.Description), row.Description),
            Field(nameof(RawTicketPopulationRow.CategorieId), row.CategorieId),
            Field(nameof(RawTicketPopulationRow.Statut), row.Statut.ToString()),
            Field(nameof(RawTicketPopulationRow.Priorite), row.Priorite.ToString()),
            Field(nameof(RawTicketPopulationRow.DateCreation), row.DateCreation),
            Field(nameof(RawTicketPopulationRow.DateFermeture), row.DateFermeture),
            Field(nameof(RawTicketPopulationRow.ClientId), row.ClientId),
            Field(nameof(RawTicketPopulationRow.SousClientId), row.SousClientId),
            Field(nameof(RawTicketPopulationRow.AgentPrincipalId), row.AgentPrincipalId),
            Field(nameof(RawTicketPopulationRow.InterventionId), row.InterventionId),
            Field(nameof(RawTicketPopulationRow.DureeReelleMinutes), row.DureeReelleMinutes),
            Field(nameof(RawTicketPopulationRow.CoutFinal), row.CoutFinal),
            Field(nameof(RawTicketPopulationRow.CodeUnidesk), row.CodeUnidesk),
            Field(nameof(RawTicketPopulationRow.Note), row.Note),
            Field(nameof(RawTicketPopulationRow.CommentaireAgent), row.CommentaireAgent),
            Field(nameof(RawTicketPopulationRow.CommentaireClient), row.CommentaireClient),
            Field(nameof(RawTicketPopulationRow.ImagesUrls), row.ImagesUrls),
            Field(nameof(RawTicketPopulationRow.TempsAgentPrincipalMinutes), row.TempsAgentPrincipalMinutes)
        });

    private static string Field(string name, DateTime value)
        => $"{name}=datetime:{value.ToString("O", CultureInfo.InvariantCulture)}";

    private static string Field(string name, DateTime? value)
        => $"{name}=datetime:{(value.HasValue ? value.Value.ToString("O", CultureInfo.InvariantCulture) : "null")}";

    private static string Field(string name, string? value)
        => $"{name}=string:{(value is null ? "null" : value)}";

    private static string Field(string name, float value)
        => $"{name}=float:{value.ToString("R", CultureInfo.InvariantCulture)}";

    private static string Field(string name, bool value)
        => $"{name}=bool:{(value ? "true" : "false")}";

    private static string Field(string name, int value)
        => $"{name}=int:{FormatInt(value)}";

    private static string Field(string name, int? value)
        => $"{name}=int:{(value.HasValue ? FormatInt(value.Value) : "null")}";

    private static string Field(string name, double value)
        => $"{name}=double:{value.ToString("R", CultureInfo.InvariantCulture)}";

    private static string Field(string name, double? value)
        => $"{name}=double:{(value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "null")}";

    private static string Field(string name, decimal? value)
        => $"{name}=decimal:{(value.HasValue ? value.Value.ToString("G29", CultureInfo.InvariantCulture) : "null")}";

    private static string FormatInt(int value)
        => value.ToString(CultureInfo.InvariantCulture);
}
