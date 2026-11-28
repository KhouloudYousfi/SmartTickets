using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SmartTickets.Core.Enums;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Entite pivot du module Helpdesk ITANIS.
/// Represente un ticket de support soumis par un contact au sein d'une entreprise cliente,
/// puis traite par un agent de support.
/// Relations : Categorie (FK), Client (Company FK),
///             SousClient (Contact FK), AgentPrincipal (Agent FK),
///             Intervention (Intervention FK).
/// Table : Tickets.
/// </summary>
public class Ticket
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    [Required]
    [MaxLength(200)]
    public string Titre { get; set; } = string.Empty;

    [Required]
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Categorie du ticket (enum C# TicketCategory stocke en int en base de donnees).
    /// Valeurs : 1=HelpDeskSupport, 2=Developpement, 3=Infrastructure.
    /// </summary>
    [Required]
    public int CategorieId { get; set; }

    /// <summary>
    /// Statut du ticket. Enum C# stocke en int en base de donnees (colonne physique : StatutId).
    /// Valeurs : 1=Nouveau, 2=EnAttente, 3=Rejete, 4=Ouvert, 5=EnPause, 6=Clos, 7=Reserve.
    /// </summary>
    [Required]
    public TicketStatus Statut { get; set; } = TicketStatus.Nouveau;

    /// <summary>
    /// Priorite du ticket. Enum C# mappe sur int en BD.
    /// Mapping ITANIS : Priorite (int).
    /// Valeurs : 0=Low/Basse, 1=Medium/Moyenne, 2=High/Haute, 3=Critical/Critique.
    /// </summary>
    [Required]
    public TicketPriority Priorite { get; set; } = TicketPriority.Medium;

    [Required]
    public DateTime DateCreation { get; set; } = DateTime.UtcNow;

    public DateTime? DateFermeture { get; set; }

    /// <summary>
    /// FK vers la table Companies (company cliente).
    /// Le client principal auquel le ticket est rattache.
    /// </summary>
    [Required]
    public int ClientId { get; set; }

    [ForeignKey("ClientId")]
    public Companies? Client { get; set; }

    /// <summary>
    /// FK vers la table Contacts (contact declarant / sous-client).
    /// Le contact specifique au sein de la company qui a soumis le ticket.
    /// Nullable si le ticket est cree sans contact identifie.
    /// Mapping ITANIS : SousClientId (int?) -> Contact.Id.
    /// </summary>
    public int? SousClientId { get; set; }

    [ForeignKey("SousClientId")]
    public Contact? SousClient { get; set; }

    /// <summary>
    /// FK vers la table Agents (agent principal assigne au ticket).
    /// Nullable si aucun agent n'est encore assigne.
    /// </summary>
    public int? AgentPrincipalId { get; set; }

    [ForeignKey("AgentPrincipalId")]
    public Agent? AgentPrincipal { get; set; }

    /// <summary>
    /// FK vers la table Interventions (intervention typee du catalogue).
    /// Nullable si le ticket n'a pas encore d'intervention typee associee.
    /// </summary>
    public int? InterventionId { get; set; }

    [ForeignKey("InterventionId")]
    public Intervention? Intervention { get; set; }

    /// <summary>
    /// Duree reelle de resolution en minutes.
    /// Null pour les tickets non clos.
    /// </summary>
    public double? DureeReelleMinutes { get; set; }

    /// <summary>
    /// Cout final facture.
    /// Null pour les tickets non clos.
    /// </summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? CoutFinal { get; set; }

    [MaxLength(100)]
    public string? CodeUnidesk { get; set; }

    public int? Note { get; set; }

    public string? CommentaireAgent { get; set; }

    public string? CommentaireClient { get; set; }

    /// <summary>
    /// URLs des images associees au ticket, stockees au format JSON.
    /// Exemple : ["url1", "url2"]
    /// </summary>
    public string? ImagesUrls { get; set; }

    public double TempsAgentPrincipalMinutes { get; set; }

    // Navigation properties
    public ICollection<TicketCollaborateur> Collaborateurs { get; set; } = new List<TicketCollaborateur>();
}