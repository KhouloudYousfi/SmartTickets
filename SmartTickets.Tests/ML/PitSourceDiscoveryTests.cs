using System.Reflection;
using SmartTickets.Core.Entities;
using Xunit;

namespace SmartTickets.Tests.ML;

public class PitSourceDiscoveryTests
{
    [Fact]
    public void Ticket_And_Mutable_PIT_Sources_DoNotExpose_Historical_Versioning_Columns()
    {
        var ticketProps = typeof(Ticket).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var entityProps = new[]
        {
            typeof(Companies).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name),
            typeof(Agent).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name),
            typeof(TicketCollaborateur).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
        }
        .SelectMany(x => x)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var forbidden = new[]
        {
            "EffectiveFrom",
            "EffectiveTo",
            "ValidFrom",
            "ValidTo",
            "Version",
            "Revision",
            "UpdatedAt",
            "CreatedAt",
            "History",
            "AuditLogId"
        };

        foreach (var name in forbidden)
        {
            Assert.DoesNotContain(name, ticketProps);
            Assert.DoesNotContain(name, entityProps);
        }
    }

    [Fact]
    public void Satisfaction_History_Uses_Current_Ticket_Note_And_DateCreation_Filter_Without_Immutable_Audit_Source()
    {
        var repoRoot = FindRepoRoot();
        var providerPath = Path.Combine(repoRoot, "SmartTickets.Infrastructure", "ML", "SatisfactionHistoricalMetricsProvider.cs");
        var source = File.ReadAllText(providerPath);

        Assert.Contains("DateCreation < asOf", source, StringComparison.Ordinal);
        Assert.Contains("t.Note", source, StringComparison.Ordinal);
        Assert.DoesNotContain("EffectiveFrom", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ValidFrom", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SlaRisk_Threshold_And_Collaborator_Metrics_Are_Current_State_Only_Without_Historical_Threshold_Snapshot()
    {
        var repoRoot = FindRepoRoot();
        var companyPath = Path.Combine(repoRoot, "SmartTickets.Core", "Entities", "Companies.cs");
        var collaboratorPath = Path.Combine(repoRoot, "SmartTickets.Core", "Entities", "TicketCollaborateur.cs");
        var featureBuilderPath = Path.Combine(repoRoot, "SmartTickets.ML", "Features", "SlaRiskFeatureBuilder.cs");
        var collaboratorMetricsProviderPath = Path.Combine(repoRoot, "SmartTickets.Infrastructure", "ML", "CollaboratorMetricsProvider.cs");

        var companySource = File.ReadAllText(companyPath);
        var collaboratorSource = File.ReadAllText(collaboratorPath);
        var builderSource = File.ReadAllText(featureBuilderPath);
        var collaboratorMetricsProviderSource = File.ReadAllText(collaboratorMetricsProviderPath);

        Assert.Contains("MaxHeuresTraitementTicket", companySource, StringComparison.Ordinal);
        Assert.Contains("TempsPasseMinutes", collaboratorSource, StringComparison.Ordinal);
        Assert.Contains("GetRequiredSlaThreshold", builderSource, StringComparison.Ordinal);
        Assert.DoesNotContain("MaxHeuresTraitementTicketHistory", companySource, StringComparison.Ordinal);
        Assert.DoesNotContain("EffectiveFrom", collaboratorSource, StringComparison.Ordinal);
        Assert.DoesNotContain("TempsPasseMinutes", collaboratorMetricsProviderSource, StringComparison.Ordinal);
        Assert.DoesNotContain("CollaborationWorkloadRow", collaboratorMetricsProviderSource, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var configuredRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
        if (!string.IsNullOrWhiteSpace(configuredRoot)
            && File.Exists(Path.Combine(configuredRoot, "SmartTickets.sln")))
        {
            return Path.GetFullPath(configuredRoot);
        }

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SmartTickets.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
