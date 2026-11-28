using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;

namespace SmartTickets.Infrastructure.Data;

/// <summary>
/// AppDbContext gère la persistance de l'application via Entity Framework Core.
/// L'API utilise ce contexte via injection de dépendance, gardant ainsi le 'Core'
/// totalement agnostique des technologies de BDD.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var affectsDashboards = HasDashboardRelevantChanges();
        var savedCount = base.SaveChanges(acceptAllChangesOnSuccess);
        if (savedCount > 0 && affectsDashboards)
            DashboardCacheVersion.Invalidate(this);
        return savedCount;
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        var affectsDashboards = HasDashboardRelevantChanges();
        var savedCount = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
            .ConfigureAwait(false);
        if (savedCount > 0 && affectsDashboards)
            DashboardCacheVersion.Invalidate(this);
        return savedCount;
    }

    private bool HasDashboardRelevantChanges() =>
        ChangeTracker.Entries().Any(entry =>
            (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) &&
            (entry.Entity is global::SmartTickets.Core.Entities.Ticket ||
             entry.Entity is global::SmartTickets.Core.Entities.TicketCollaborateur ||
             entry.Entity is global::SmartTickets.Core.Entities.Agent ||
             entry.Entity is global::SmartTickets.Core.Entities.Companies ||
             entry.Entity is global::SmartTickets.Core.Entities.Intervention));

    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<Companies> Companies => Set<Companies>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Intervention> Interventions => Set<Intervention>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketCollaborateur> TicketCollaborateurs => Set<TicketCollaborateur>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        ConfigureAppUser(modelBuilder);
        ConfigureRefreshToken(modelBuilder);
        ConfigureAgent(modelBuilder);
        ConfigureContact(modelBuilder);
        ConfigureCompanies(modelBuilder);
        ConfigureIntervention(modelBuilder);
        ConfigureTicket(modelBuilder);
        ConfigureTicketCollaborateur(modelBuilder);
    }

    #region AppUser Configuration

    private static void ConfigureAppUser(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(builder =>
        {
            builder.ToTable("AppUsers");
            builder.HasKey(u => u.Id);

            // Informations personnelles
            builder.Property(u => u.Nom)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(u => u.Prenom)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(u => u.Email)
                .IsRequired()
                .HasMaxLength(200);

            builder.HasIndex(u => u.Email)
                .IsUnique()
                .HasDatabaseName("IX_AppUsers_Email");

            // Authentification hybride
            builder.Property(u => u.MotDePasseHash)
                .HasMaxLength(255)
                .IsRequired(false);

            builder.Property(u => u.AuthProvider)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(u => u.MicrosoftId)
                .HasMaxLength(100);

            builder.HasIndex(u => u.MicrosoftId)
                .IsUnique()
                .HasFilter("[MicrosoftId] IS NOT NULL")
                .HasDatabaseName("IX_AppUsers_MicrosoftId");

            builder.Property(u => u.MicrosoftTenantId)
                .HasMaxLength(100);

            builder.Property(u => u.IsEmailVerified)
                .IsRequired()
                .HasDefaultValue(false);

            // Audit
            builder.Property(u => u.IsActive)
                .IsRequired()
                .HasDefaultValue(true);

            builder.Property(u => u.CreatedAt)
                .IsRequired();

            builder.Property(u => u.UpdatedAt)
                .IsRequired(false);

            builder.Property(u => u.LastLoginAt)
                .IsRequired(false);

            // Navigation : AppUser (1) -> (N) RefreshTokens
            builder.HasMany(u => u.RefreshTokens)
                .WithOne(rt => rt.User)
                .HasForeignKey(rt => rt.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    #endregion

    #region RefreshToken Configuration

    private static void ConfigureRefreshToken(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RefreshToken>(builder =>
        {
            builder.ToTable("RefreshTokens");
            builder.HasKey(rt => rt.Id);

            builder.Property(rt => rt.UserId)
                .IsRequired();

            builder.Property(rt => rt.TokenHash)
                .IsRequired()
                .HasMaxLength(64);

            builder.HasIndex(rt => rt.TokenHash)
                .IsUnique()
                .HasDatabaseName("IX_RefreshTokens_TokenHash");

            builder.Property(rt => rt.ExpiresAt)
                .IsRequired();

            builder.Property(rt => rt.CreatedAt)
                .IsRequired()
                .HasDefaultValueSql("GETUTCDATE()");

            builder.Property(rt => rt.RevokedAt)
                .IsRequired(false)
                .IsConcurrencyToken();

            builder.Property(rt => rt.ReplacedByTokenHash)
                .HasMaxLength(64);

            builder.Property(rt => rt.IpAddress)
                .HasMaxLength(45);

            builder.Property(rt => rt.UserAgent)
                .HasMaxLength(500);
        });
    }

    #endregion

    #region Agent Configuration

    private static void ConfigureAgent(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Agent>(builder =>
        {
            builder.ToTable("Agents");
            builder.HasKey(a => a.Id);

            builder.Property(a => a.Nom)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(a => a.Prenom)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(a => a.Email)
                .IsRequired()
                .HasMaxLength(200);

            builder.HasIndex(a => a.Email)
                .IsUnique()
                .HasDatabaseName("IX_Agents_Email");

            builder.Property(a => a.Telephone)
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(a => a.Role)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(a => a.Poste)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(a => a.Departement)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(a => a.IsActive)
                .IsRequired()
                .HasDefaultValue(true);

            builder.Property(a => a.AgentType)
                .HasMaxLength(100);

            builder.Property(a => a.CoutHoraire)
                .HasPrecision(18, 2)
                .IsRequired();

            builder.Property(a => a.Rating)
                .HasPrecision(3, 2);

            builder.Property(a => a.SyncedAt)
                .IsRequired(false);
        });
    }

    #endregion



    #region Contact Configuration

    private static void ConfigureContact(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Contact>(builder =>
        {
            builder.ToTable("Contacts");
            builder.HasKey(c => c.Id);

            builder.Property(c => c.CompanyId)
                .IsRequired();

            builder.Property(c => c.Nom)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(c => c.Prenom)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(c => c.Poste)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(c => c.Email)
                .IsRequired()
                .HasMaxLength(200);

            builder.HasIndex(c => c.Email)
                .HasDatabaseName("IX_Contacts_Email");

            builder.Property(c => c.Telephone)
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(c => c.TelephoneCountry)
                .HasMaxLength(10);

            builder.Property(c => c.IsActive)
                .IsRequired()
                .HasDefaultValue(true);

            builder.Property(c => c.SyncedAt)
                .IsRequired(false);

            // Relation : Contact (N) -> (1) Companies
            builder.HasOne(c => c.Company)
                .WithMany()
                .HasForeignKey(c => c.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    #endregion

    #region Companies Configuration

    private static void ConfigureCompanies(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Companies>(builder =>
        {
            builder.ToTable("Companies");
            builder.HasKey(c => c.Id);

            builder.Property(c => c.RaisonSociale)
                .IsRequired()
                .HasMaxLength(500);

            builder.Property(c => c.Secteur)
                .HasMaxLength(200);

            builder.Property(c => c.EmailPrincipal)
                .HasMaxLength(200);

            builder.Property(c => c.TelephonePrincipal)
                .HasMaxLength(50);

            builder.Property(c => c.Adresse)
                .HasMaxLength(500);

            builder.Property(c => c.CodePostal)
                .HasMaxLength(20);

            builder.Property(c => c.Ville)
                .HasMaxLength(100);

            builder.Property(c => c.Pays)
                .HasMaxLength(100);

            builder.Property(c => c.MatriculeFiscal)
                .HasMaxLength(50);

            builder.Property(c => c.Statut)
                .HasMaxLength(50);

            builder.Property(c => c.MaxHeuresTraitementTicket)
                .HasPrecision(18, 2);

            builder.Property(c => c.SyncedAt)
                .IsRequired(false);

            // Relation : Companies (N) -> (1) Agent (responsable)
            builder.HasOne(c => c.AgentResponsable)
                .WithMany()
                .HasForeignKey(c => c.AgentResponsableId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

    #endregion

    #region Intervention Configuration

    private static void ConfigureIntervention(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Intervention>(builder =>
        {
            builder.ToTable("Interventions");
            builder.HasKey(i => i.Id);

            builder.Property(i => i.Nom)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(i => i.Description);

            builder.Property(i => i.CategorieId)
                .IsRequired();

            builder.Property(i => i.PrixForfaitaire)
                .HasPrecision(18, 2)
                .IsRequired();

            builder.Property(i => i.DureeEstimeeMinutes)
                .IsRequired();


        });
    }

    #endregion

    #region Ticket Configuration

    private static void ConfigureTicket(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Ticket>(builder =>
        {
            builder.ToTable("Tickets");
            builder.HasKey(t => t.Id);

            builder.Property(t => t.Titre)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(t => t.Description)
                .IsRequired();

            builder.Property(t => t.CategorieId)
                .IsRequired();

            // Statut : enum stocke en int, colonne physique conservee "StatutId"
            builder.Property(t => t.Statut)
                .HasConversion<int>()
                .HasColumnName("StatutId")
                .IsRequired();

            builder.HasIndex(t => t.Statut)
                .HasDatabaseName("IX_Tickets_StatutId");

            builder.Property(t => t.Priorite)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(t => t.DateCreation)
                .IsRequired();

            builder.Property(t => t.DateFermeture)
                .IsRequired(false);

            builder.Property(t => t.ClientId)
                .IsRequired();

            // Nullable pour les tickets non clos
            builder.Property(t => t.DureeReelleMinutes)
                .IsRequired(false);

            // Nullable pour les tickets non clos
            builder.Property(t => t.CoutFinal)
                .HasPrecision(18, 2)
                .IsRequired(false);

            builder.Property(t => t.CodeUnidesk)
                .HasMaxLength(100);

            builder.Property(t => t.Note);

            builder.Property(t => t.CommentaireAgent);

            builder.Property(t => t.CommentaireClient);

            builder.Property(t => t.ImagesUrls);

            builder.Property(t => t.TempsAgentPrincipalMinutes)
                .IsRequired()
                .HasDefaultValue(0.0);

            // Relations


            builder.HasOne(t => t.Client)
                .WithMany()
                .HasForeignKey(t => t.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(t => t.SousClient)
                .WithMany()
                .HasForeignKey(t => t.SousClientId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.HasOne(t => t.AgentPrincipal)
                .WithMany()
                .HasForeignKey(t => t.AgentPrincipalId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.HasOne(t => t.Intervention)
                .WithMany(i => i.Tickets)
                .HasForeignKey(t => t.InterventionId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

    #endregion

    #region TicketCollaborateur Configuration

    private static void ConfigureTicketCollaborateur(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TicketCollaborateur>(builder =>
        {
            builder.ToTable("TicketCollaborateurs");
            builder.HasKey(tc => tc.Id);

            builder.Property(tc => tc.TicketId)
                .IsRequired();

            builder.Property(tc => tc.AgentId)
                .IsRequired();

            builder.Property(tc => tc.TempsPasseMinutes)
                .IsRequired()
                .HasDefaultValue(0.0);

            // Relations
            builder.HasOne(tc => tc.Ticket)
                .WithMany(t => t.Collaborateurs)
                .HasForeignKey(tc => tc.TicketId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(tc => tc.Agent)
                .WithMany()
                .HasForeignKey(tc => tc.AgentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    #endregion

}