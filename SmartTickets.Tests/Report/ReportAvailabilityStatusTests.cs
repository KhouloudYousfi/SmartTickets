using SmartTickets.Core.DTOs.Analytics;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class ReportAvailabilityStatusTests
{
    [Fact]
    public void Historical_sla_status_uses_eligible_population_and_known_exclusions()
    {
        var noEligibleTickets = new ReportResponseDto
        {
            Kpis = new ReportKpisDto { TotalTickets = 12 }
        };
        var noEligibleContext = BuildContext(noEligibleTickets);
        Assert.Equal("NOT_AVAILABLE", SectionStatus(noEligibleContext, "historical-sla"));
        Assert.DoesNotContain(
            noEligibleContext.Charts,
            chart => chart.ChartId == "historical-sla-trends");

        var noUsableHistoricalData = new ReportResponseDto
        {
            Resolution = new ReportResolutionDto { ClosedCount = 3 },
            Sla = new ReportSlaDto { MissingThresholdCount = 2 }
        };
        Assert.Equal("INSUFFICIENT_DATA", SectionStatus(noUsableHistoricalData, "historical-sla"));

        var eligibleWithoutResults = new ReportResponseDto
        {
            Sla = new ReportSlaDto
            {
                TotalEligibleTickets = 2,
                ComplianceRate = null
            }
        };
        Assert.Equal("INSUFFICIENT_DATA", SectionStatus(eligibleWithoutResults, "historical-sla"));

        var partialHistoricalData = new ReportResponseDto
        {
            Sla = new ReportSlaDto
            {
                TotalEligibleTickets = 2,
                CompliantCount = 1,
                BreachedCount = 1,
                ComplianceRate = 50d,
                InvalidThresholdCount = 1,
                HistoricalTrends =
                [
                    new()
                    {
                        Period = "2026-01",
                        EligibleCount = 2,
                        CompliantCount = 1,
                        BreachedCount = 1,
                        ComplianceRate = 50d
                    },
                    new() { Period = "2026-02", EligibleCount = 0 }
                ]
            }
        };
        var partialContext = BuildContext(partialHistoricalData);
        Assert.Equal("PARTIAL", SectionStatus(partialContext, "historical-sla"));
        var monthlyChart = Assert.Single(partialContext.Charts, chart => chart.ChartId == "historical-sla-trends");
        Assert.Equal("PARTIAL", monthlyChart.Status);
        Assert.Single(monthlyChart.DataPoints);

        var completeHistoricalData = new ReportResponseDto
        {
            Sla = new ReportSlaDto
            {
                TotalEligibleTickets = 2,
                CompliantCount = 1,
                BreachedCount = 1,
                ComplianceRate = 50d,
                HistoricalTrends =
                [
                    new()
                    {
                        Period = "2026-01",
                        EligibleCount = 2,
                        CompliantCount = 1,
                        BreachedCount = 1,
                        ComplianceRate = 50d
                    }
                ]
            }
        };
        Assert.Equal("AVAILABLE", SectionStatus(completeHistoricalData, "historical-sla"));
    }

    [Fact]
    public async Task Historical_sla_monthly_mapping_and_availability_use_exploitable_results()
    {
        var mixedCoverageReport = await BuildReport(new ReportDataContext
        {
            ReferenceTime = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
            RequestedFrom = new DateTime(2026, 1, 1),
            RequestedTo = new DateTime(2026, 3, 31),
            TotalTickets = 5,
            ActiveTickets = 0,
            ClosedTickets = 5,
            TicketsWithNotes = 0,
            ValidResolutionDurationCount = 0,
            CappedDurations = 0,
            AverageResolutionMinutes = null,
            AverageSatisfaction = null,
            ValidResolutionDurations = Array.Empty<double>(),
            Workload = Array.Empty<ReportWorkloadData>(),
            SlaCompliantCount = 4,
            SlaBreachedCount = 1,
            HistoricalSlaTrends =
            [
                new() { Year = 2026, Month = 1, EligibleCount = 1, CompliantCount = 1, BreachedCount = 0 },
                new() { Year = 2026, Month = 2, EligibleCount = 2, CompliantCount = 0, BreachedCount = 0 },
                new() { Year = 2026, Month = 3, EligibleCount = 2, CompliantCount = 1, BreachedCount = 0 }
            ]
        });

        var january = Assert.Single(
            mixedCoverageReport.Sla.HistoricalTrends,
            item => item.Period == "2026-01");
        var february = Assert.Single(
            mixedCoverageReport.Sla.HistoricalTrends,
            item => item.Period == "2026-02");
        var march = Assert.Single(
            mixedCoverageReport.Sla.HistoricalTrends,
            item => item.Period == "2026-03");
        var mixedContext = BuildContext(mixedCoverageReport);
        var mixedChart = Assert.Single(
            mixedContext.Charts,
            item => item.ChartId == "historical-sla-trends");

        Assert.Equal("AVAILABLE", january.Status);
        Assert.Equal("INSUFFICIENT_DATA", february.Status);
        Assert.Equal("PARTIAL", march.Status);
        Assert.Equal("PARTIAL", SectionStatus(mixedContext, "historical-sla"));
        Assert.Equal("PARTIAL", mixedChart.Status);
        Assert.Equal(new[] { "2026-01", "2026-03" }, mixedChart.DataPoints.Select(item => item.Label));

        var noMonthlyResultsReport = await BuildReport(new ReportDataContext
        {
            ReferenceTime = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
            RequestedFrom = new DateTime(2026, 1, 1),
            RequestedTo = new DateTime(2026, 3, 31),
            TotalTickets = 2,
            ActiveTickets = 0,
            ClosedTickets = 2,
            TicketsWithNotes = 0,
            ValidResolutionDurationCount = 0,
            CappedDurations = 0,
            AverageResolutionMinutes = null,
            AverageSatisfaction = null,
            ValidResolutionDurations = Array.Empty<double>(),
            Workload = Array.Empty<ReportWorkloadData>(),
            HistoricalSlaTrends =
            [
                new() { Year = 2026, Month = 1, EligibleCount = 2, CompliantCount = 0, BreachedCount = 0 }
            ]
        });

        var noResultsMonth = Assert.Single(noMonthlyResultsReport.Sla.HistoricalTrends);
        var noResultsContext = BuildContext(noMonthlyResultsReport);
        var noResultsChart = Assert.Single(
            noResultsContext.Charts,
            item => item.ChartId == "historical-sla-trends");
        Assert.Equal("INSUFFICIENT_DATA", noResultsMonth.Status);
        Assert.Equal("INSUFFICIENT_DATA", SectionStatus(noResultsContext, "historical-sla"));
        Assert.Equal("INSUFFICIENT_DATA", noResultsChart.Status);
        Assert.Empty(noResultsChart.DataPoints);

        var completeReport = await BuildReport(new ReportDataContext
        {
            ReferenceTime = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
            RequestedFrom = new DateTime(2026, 1, 1),
            RequestedTo = new DateTime(2026, 3, 31),
            TotalTickets = 3,
            ActiveTickets = 0,
            ClosedTickets = 3,
            TicketsWithNotes = 0,
            ValidResolutionDurationCount = 0,
            CappedDurations = 0,
            AverageResolutionMinutes = null,
            AverageSatisfaction = null,
            ValidResolutionDurations = Array.Empty<double>(),
            Workload = Array.Empty<ReportWorkloadData>(),
            SlaCompliantCount = 2,
            SlaBreachedCount = 1,
            HistoricalSlaTrends =
            [
                new() { Year = 2026, Month = 1, EligibleCount = 1, CompliantCount = 1, BreachedCount = 0 },
                new() { Year = 2026, Month = 2, EligibleCount = 2, CompliantCount = 1, BreachedCount = 1 }
            ]
        });

        var completeContext = BuildContext(completeReport);
        var completeChart = Assert.Single(
            completeContext.Charts,
            item => item.ChartId == "historical-sla-trends");
        Assert.All(completeReport.Sla.HistoricalTrends, item => Assert.Equal("AVAILABLE", item.Status));
        Assert.Equal("AVAILABLE", SectionStatus(completeContext, "historical-sla"));
        Assert.Equal("AVAILABLE", completeChart.Status);
        Assert.Equal(2, completeChart.DataPoints.Count);
    }

    [Fact]
    public void Historical_sla_month_without_rate_or_outcomes_is_not_exploitable()
    {
        var trend = new ReportHistoricalSlaTrendDto
        {
            Period = "2026-01",
            EligibleCount = 2,
            ComplianceRate = null,
            Status = ReportNarrativeContextService.GetHistoricalSlaResultStatus(2, 0, 0, null)
        };
        var report = new ReportResponseDto
        {
            Sla = new ReportSlaDto
            {
                TotalEligibleTickets = 2,
                HistoricalTrends = [trend]
            }
        };

        var context = BuildContext(report);
        var chart = Assert.Single(context.Charts, item => item.ChartId == "historical-sla-trends");

        Assert.Equal("INSUFFICIENT_DATA", trend.Status);
        Assert.Equal("INSUFFICIENT_DATA", SectionStatus(context, "historical-sla"));
        Assert.Equal("INSUFFICIENT_DATA", chart.Status);
        Assert.Empty(chart.DataPoints);
    }

    [Fact]
    public async Task Historical_sla_inconsistent_mapped_month_is_not_exposed()
    {
        var report = await BuildReport(new ReportDataContext
        {
            ReferenceTime = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
            RequestedFrom = new DateTime(2026, 1, 1),
            RequestedTo = new DateTime(2026, 3, 31),
            TotalTickets = 2,
            ActiveTickets = 0,
            ClosedTickets = 2,
            TicketsWithNotes = 0,
            ValidResolutionDurationCount = 0,
            CappedDurations = 0,
            AverageResolutionMinutes = null,
            AverageSatisfaction = null,
            ValidResolutionDurations = Array.Empty<double>(),
            Workload = Array.Empty<ReportWorkloadData>(),
            HistoricalSlaTrends =
            [
                new() { Year = 2026, Month = 1, EligibleCount = 2, CompliantCount = 1, BreachedCount = 2 }
            ]
        });

        var trend = Assert.Single(report.Sla.HistoricalTrends);
        var context = BuildContext(report);
        var chart = Assert.Single(context.Charts, item => item.ChartId == "historical-sla-trends");

        Assert.Equal(50d, trend.ComplianceRate);
        Assert.Equal("INSUFFICIENT_DATA", trend.Status);
        Assert.Equal("INSUFFICIENT_DATA", SectionStatus(context, "historical-sla"));
        Assert.Equal("INSUFFICIENT_DATA", chart.Status);
        Assert.Empty(chart.DataPoints);
    }

    [Fact]
    public void Historical_sla_inconsistent_rate_is_not_exposed_by_section_or_chart()
    {
        const int eligible = 2;
        const int compliant = 1;
        const int breached = 1;
        const double inconsistentRate = 100d;
        var trend = new ReportHistoricalSlaTrendDto
        {
            Period = "2026-01",
            EligibleCount = eligible,
            CompliantCount = compliant,
            BreachedCount = breached,
            ComplianceRate = inconsistentRate,
            Status = ReportNarrativeContextService.GetHistoricalSlaResultStatus(
                eligible,
                compliant,
                breached,
                inconsistentRate)
        };
        var report = new ReportResponseDto
        {
            Sla = new ReportSlaDto
            {
                TotalEligibleTickets = eligible,
                CompliantCount = compliant,
                BreachedCount = breached,
                ComplianceRate = inconsistentRate,
                HistoricalTrends = [trend]
            }
        };

        var context = BuildContext(report);
        var chart = Assert.Single(context.Charts, item => item.ChartId == "historical-sla-trends");

        Assert.Equal("INSUFFICIENT_DATA", trend.Status);
        Assert.Equal("INSUFFICIENT_DATA", SectionStatus(context, "historical-sla"));
        Assert.Equal("INSUFFICIENT_DATA", chart.Status);
        Assert.Empty(chart.DataPoints);
    }

    [Theory]
    [InlineData(0, 0, 0, null, "NOT_AVAILABLE")]
    [InlineData(2, 0, 0, null, "INSUFFICIENT_DATA")]
    [InlineData(2, 0, 0, 0d, "INSUFFICIENT_DATA")]
    [InlineData(2, 1, 0, 50d, "PARTIAL")]
    [InlineData(2, 1, 1, 50d, "AVAILABLE")]
    [InlineData(2, 1, 1, 100d, "INSUFFICIENT_DATA")]
    [InlineData(2, 1, 2, 50d, "INSUFFICIENT_DATA")]
    [InlineData(0, 1, 0, 100d, "INSUFFICIENT_DATA")]
    [InlineData(-1, 0, 0, null, "INSUFFICIENT_DATA")]
    [InlineData(2, -1, 3, 50d, "INSUFFICIENT_DATA")]
    [InlineData(3, 1, 1, 1d / 3d * 100d, "PARTIAL")]
    [InlineData(3, 1, 1, -1d, "INSUFFICIENT_DATA")]
    [InlineData(3, 1, 1, 101d, "INSUFFICIENT_DATA")]
    [InlineData(2, 1, -1, 50d, "INSUFFICIENT_DATA")]
    [InlineData(2, 1, 1, null, "INSUFFICIENT_DATA")]
    public void Historical_sla_month_status_requires_valid_results_and_coverage(
        int eligible,
        int compliant,
        int breached,
        double? complianceRate,
        string expectedStatus)
    {
        Assert.Equal(
            expectedStatus,
            ReportNarrativeContextService.GetHistoricalSlaResultStatus(
                eligible,
                compliant,
                breached,
                complianceRate));
    }

    [Fact]
    public void Historical_sla_month_status_rejects_non_finite_rates()
    {
        foreach (var rate in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Assert.Equal(
                "INSUFFICIENT_DATA",
                ReportNarrativeContextService.GetHistoricalSlaResultStatus(2, 1, 1, rate));
        }
    }

    [Theory]
    [InlineData(0, 0, 0, "NOT_AVAILABLE")]
    [InlineData(3, 0, 3, "FAILED")]
    [InlineData(3, 0, 2, "INSUFFICIENT_DATA")]
    [InlineData(4, 2, 2, "PARTIAL")]
    [InlineData(4, 2, 0, "PARTIAL")]
    [InlineData(4, 4, 0, "AVAILABLE")]
    public void Predictive_satisfaction_status_tracks_eligibility_and_outcomes(
        int eligible,
        int succeeded,
        int failed,
        string expectedStatus)
    {
        var report = new ReportResponseDto
        {
            PredictiveSatisfaction = new ReportPredictiveSatisfactionDto
            {
                PopulationTotal = eligible,
                PopulationEligible = eligible,
                PredictionsSucceeded = succeeded,
                PredictionsFailed = failed,
                Coverage = eligible == 0 ? null : (double)succeeded / eligible * 100d,
                AveragePredictedScore = succeeded == 0 ? null : 3.5d,
                Distribution = succeeded == 0
                    ? new Dictionary<string, int>()
                    : new Dictionary<string, int> { ["4"] = succeeded }
            }
        };

        var context = BuildContext(report);

        Assert.Equal(expectedStatus, SectionStatus(context, "satisfaction-predicted"));
        Assert.Equal(
            expectedStatus == "AVAILABLE" ? "PARTIAL" : expectedStatus,
            SectionStatus(context, "satisfaction"));
        Assert.Equal(expectedStatus, KpiStatus(context, "predicted-satisfaction-average"));

        var chart = context.Charts.FirstOrDefault(item => item.ChartId == "satisfaction-current-distribution");
        if (eligible == 0)
        {
            Assert.Null(chart);
        }
        else
        {
            Assert.NotNull(chart);
            Assert.Equal(expectedStatus, chart.Status);
        }
    }

    [Fact]
    public void Predictive_chart_without_points_is_not_available()
    {
        var report = new ReportResponseDto
        {
            PredictiveSatisfaction = new ReportPredictiveSatisfactionDto
            {
                PopulationTotal = 3,
                PopulationEligible = 3,
                PredictionsSucceeded = 3,
                Coverage = 100d,
                AveragePredictedScore = 4d
            }
        };

        var chart = Assert.Single(
            BuildContext(report).Charts,
            item => item.ChartId == "satisfaction-current-distribution");

        Assert.Empty(chart.DataPoints);
        Assert.Equal("INSUFFICIENT_DATA", chart.Status);
    }

    [Theory]
    [InlineData(0, 0, null, "NOT_AVAILABLE")]
    [InlineData(5, 0, null, "INSUFFICIENT_DATA")]
    [InlineData(5, 3, 60d, "PARTIAL")]
    [InlineData(3, 3, 100d, "AVAILABLE")]
    public void Real_satisfaction_status_uses_note_coverage(
        int population,
        int noteCount,
        double? coverage,
        string expectedStatus)
    {
        double? average = noteCount == 0 ? null : 3.5d;
        var report = new ReportResponseDto
        {
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = population,
                    NoteCount = noteCount,
                    Average = average,
                    Coverage = coverage,
                    Distribution = noteCount == 0
                        ? new List<ReportSatisfactionDistributionDto>()
                        : [new() { Note = 4, Count = noteCount, Share = 100d }]
                }
            },
            Kpis = new ReportKpisDto
            {
                Items =
                [
                    new() { Key = "RatedTickets", Value = noteCount, DataQualityStatus = noteCount == 0 ? "NO_RATINGS" : "VALID" },
                    new() { Key = "AverageRealCustomerSatisfaction", Value = average, DataQualityStatus = noteCount == 0 ? "NO_RATINGS" : "VALID" }
                ]
            }
        };

        var context = BuildContext(report);

        Assert.Equal(expectedStatus, SectionStatus(context, "satisfaction-real"));
        Assert.Equal(
            expectedStatus == "AVAILABLE" ? "PARTIAL" : expectedStatus,
            SectionStatus(context, "satisfaction"));
        Assert.Equal(expectedStatus, KpiStatus(context, "real-satisfaction-average"));
        Assert.Equal(expectedStatus, KpiStatus(context, "AverageRealCustomerSatisfaction"));
        var expectedNoteCountStatus = population <= 0
            ? noteCount > 0 ? "INSUFFICIENT_DATA" : "NOT_AVAILABLE"
            : noteCount <= 0 || noteCount > population
                ? "INSUFFICIENT_DATA"
                : "AVAILABLE";
        Assert.Equal(expectedNoteCountStatus, KpiStatus(context, "RatedTickets"));

        var chart = context.Charts.FirstOrDefault(item => item.ChartId == "satisfaction-real-distribution");
        if (population == 0)
        {
            Assert.Null(chart);
        }
        else
        {
            Assert.NotNull(chart);
            Assert.Equal(expectedStatus, chart.Status);
        }
    }

    [Theory]
    [InlineData(0, 0, "NOT_AVAILABLE")]
    [InlineData(4, 0, "INSUFFICIENT_DATA")]
    [InlineData(6, 4, "PARTIAL")]
    [InlineData(4, 4, "AVAILABLE")]
    public void Resolution_status_and_kpi_use_valid_duration_count(
        int closedCount,
        int validDurationCount,
        string expectedStatus)
    {
        var report = new ReportResponseDto
        {
            Resolution = new ReportResolutionDto
            {
                ClosedCount = closedCount,
                ValidDurationCount = validDurationCount
            },
            Performance = new ReportPerformanceDto
            {
                ResolutionTrends =
                [
                    new()
                    {
                        Period = "2026-01",
                        TicketCount = validDurationCount,
                        AverageResolutionMinutes = validDurationCount == 0 ? null : 30d,
                        MedianResolutionMinutes = validDurationCount == 0 ? null : 25d
                    }
                ]
            }
        };

        var context = BuildContext(report);
        var durationKpi = Assert.Single(context.Kpis, item => item.KpiId == "valid-resolution-count");

        Assert.Equal(expectedStatus, SectionStatus(context, "performance"));
        Assert.Equal((double?)validDurationCount, durationKpi.Value);
        Assert.Equal("Tickets clôturés avec une durée de résolution positive valide", durationKpi.Label);
        Assert.Equal(expectedStatus, durationKpi.Status);

        var chart = Assert.Single(context.Charts, item => item.ChartId == "resolution-trends");
        var expectedChartStatus = expectedStatus == "NOT_AVAILABLE" || validDurationCount > 0
            ? expectedStatus
            : "INSUFFICIENT_DATA";
        Assert.Equal(expectedChartStatus, chart.Status);
    }

    [Fact]
    public void Predictive_sla_zero_coverage_from_exclusions_does_not_count_exclusions_as_failures()
    {
        var context = BuildContext(new ReportResponseDto
        {
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationTotal = 5,
                PopulationEligible = 0,
                PredictionsSucceeded = 0,
                PredictionsFailed = 0,
                Coverage = null,
                MissingThresholdCount = 1,
                ZeroThresholdCount = 1,
                NegativeThresholdCount = 1,
                AlreadyOverdueCount = 1,
                OutOfDomainCount = 1
            }
        });

        var risk = Assert.Single(context.Charts, item => item.ChartId == "sla-risk-distribution");
        Assert.Contains(
            risk.KeyFindings,
            item => item.Contains("éligibles=0, succès=0, échecs=0, couverture=indisponible", StringComparison.Ordinal));
        Assert.Contains(
            risk.KeyFindings,
            item => item == "Exclusions SLA : population totale=5, tickets éligibles=0, exclus avant prédiction=5.");
        Assert.Contains(
            risk.KeyFindings,
            item => item.Contains("seuil SLA négatif=1", StringComparison.Ordinal));
        Assert.DoesNotContain(risk.KeyFindings, item => item.Contains("échecs=5", StringComparison.Ordinal));
    }

    [Fact]
    public void Predictive_sla_zero_exclusion_counters_do_not_invent_reasons()
    {
        var context = BuildContext(new ReportResponseDto
        {
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationTotal = 4,
                PopulationEligible = 4,
                PredictionsSucceeded = 4,
                PredictionsFailed = 0,
                Coverage = 100d
            }
        });

        var risk = Assert.Single(context.Charts, item => item.ChartId == "sla-risk-distribution");
        Assert.Contains(
            risk.KeyFindings,
            item => item == "Exclusions SLA : population totale=4, tickets éligibles=4, exclus avant prédiction=0.");
        Assert.DoesNotContain(
            risk.KeyFindings,
            item => item.Contains("motifs retenus", StringComparison.Ordinal) ||
                    item.Contains("seuil SLA", StringComparison.Ordinal) ||
                    item.Contains("échéance déjà dépassée", StringComparison.Ordinal) ||
                    item.Contains("hors domaine", StringComparison.Ordinal));
    }

    [Fact]
    public void Predictive_sla_exclusion_details_are_unavailable_when_reason_counters_do_not_identify_exclusions()
    {
        var context = BuildContext(new ReportResponseDto
        {
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationTotal = 5,
                PopulationEligible = 4,
                PredictionsSucceeded = 4,
                PredictionsFailed = 0,
                Coverage = 100d
            }
        });

        var risk = Assert.Single(context.Charts, item => item.ChartId == "sla-risk-distribution");
        Assert.Contains(
            risk.KeyFindings,
            item => item == "Exclusions SLA : population totale=5, tickets éligibles=4, exclus avant prédiction=1.");
        Assert.Contains(
            risk.KeyFindings,
            item => item == "Exclusions SLA : le détail des motifs n'est pas disponible dans les compteurs transmis.");
        Assert.DoesNotContain(
            risk.KeyFindings,
            item => item.Contains("seuil SLA absent=", StringComparison.Ordinal) ||
                    item.Contains("seuil SLA nul=", StringComparison.Ordinal) ||
                    item.Contains("seuil SLA négatif=", StringComparison.Ordinal) ||
                    item.Contains("échéance déjà dépassée", StringComparison.Ordinal) ||
                    item.Contains("hors domaine", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, 0, 0, "NOT_AVAILABLE")]
    [InlineData(10, 0, 10, "FAILED")]
    [InlineData(10, 0, 0, "INSUFFICIENT_DATA")]
    [InlineData(10, 5, 5, "PARTIAL")]
    [InlineData(10, 10, 0, "AVAILABLE")]
    public void Predictive_sla_risk_kpi_status_tracks_successful_prediction_availability(
        int eligible,
        int succeeded,
        int failed,
        string expectedStatus)
    {
        var context = BuildContext(new ReportResponseDto
        {
            Kpis = new ReportKpisDto { TotalTickets = 10 },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationEligible = eligible,
                PredictionsSucceeded = succeeded,
                PredictionsFailed = failed,
                RiskCount = 0,
                RiskRate = succeeded == 0 ? null : 0d,
                Coverage = eligible == 0 ? null : (double)succeeded / eligible * 100d
            }
        });

        Assert.Equal(expectedStatus, KpiStatus(context, "predictive-sla-high-critical"));
        Assert.Equal(expectedStatus, KpiStatus(context, "predictive-sla-risk-rate"));
    }

    [Fact]
    public void Executive_summary_does_not_describe_zero_risk_when_all_sla_predictions_fail()
    {
        var context = BuildContext(new ReportResponseDto
        {
            Kpis = new ReportKpisDto { TotalTickets = 10 },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationEligible = 10,
                PredictionsSucceeded = 0,
                PredictionsFailed = 10,
                RiskCount = 0,
                RiskRate = null,
                Coverage = 0d
            }
        });
        var summary = Assert.Single(new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks,
            block => block.SectionId == "executive-summary" && block.TemplateId == "SECTION_ANALYSIS");
        var interpretation = summary.Variables["text"];

        Assert.Equal("FAILED", KpiStatus(context, "predictive-sla-high-critical"));
        Assert.Contains("aucune prédiction SLA n'a abouti", interpretation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("0 verdicts binaires positifs", interpretation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("absence de risque", interpretation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Executive_summary_preserves_a_valid_zero_risk_result_with_complete_predictions()
    {
        var context = BuildContext(new ReportResponseDto
        {
            Kpis = new ReportKpisDto { TotalTickets = 10 },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationEligible = 10,
                PredictionsSucceeded = 10,
                PredictionsFailed = 0,
                RiskCount = 0,
                RiskRate = 0d,
                Coverage = 100d
            }
        });
        var summary = Assert.Single(new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks,
            block => block.SectionId == "executive-summary" && block.TemplateId == "SECTION_ANALYSIS");
        var interpretation = summary.Variables["text"];

        Assert.Equal("AVAILABLE", KpiStatus(context, "predictive-sla-high-critical"));
        Assert.Contains("0 verdicts binaires positifs (0 % des prédictions réussies)", interpretation);
    }

    [Theory]
    [InlineData("AVAILABLE", "AVAILABLE")]
    [InlineData("PARTIAL", "PARTIAL")]
    [InlineData("NOT_AVAILABLE", "NOT_AVAILABLE")]
    [InlineData("INSUFFICIENT_DATA", "INSUFFICIENT_DATA")]
    [InlineData("FAILED", "FAILED")]
    [InlineData("VALID", "AVAILABLE")]
    [InlineData("UNRECOGNIZED_STATUS", "INSUFFICIENT_DATA")]
    public void Kpi_status_normalization_preserves_contract_states_and_fails_closed(
        string sourceStatus,
        string expectedStatus)
    {
        var context = BuildContext(new ReportResponseDto
        {
            Kpis = new ReportKpisDto
            {
                Items = [new() { Key = "synthetic-kpi", DataQualityStatus = sourceStatus }]
            }
        });

        Assert.Equal(expectedStatus, KpiStatus(context, "synthetic-kpi"));
    }

    [Theory]
    [InlineData("PARTIAL")]
    [InlineData("FAILED")]
    public void Narrative_fallback_does_not_promote_partial_or_failed_sections(string status)
    {
        var context = new ReportNarrativeContextDto
        {
            Sections = [new() { SectionId = "custom-section", Status = status }]
        };

        var block = Assert.Single(
            new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks,
            item => item.SectionId == "custom-section");

        Assert.NotEqual("AVAILABLE", block.Status);
        if (status == "PARTIAL")
            Assert.Equal("PARTIAL", block.Status);
        Assert.Equal(status, block.SemanticState);
    }

    [Fact]
    public void Real_satisfaction_narrative_describes_missing_or_invalid_notes_without_guessing_cause()
    {
        var report = new ReportResponseDto
        {
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto { Population = 4, NoteCount = 2, Coverage = 50d }
            }
        };

        var chart = Assert.Single(
            BuildContext(report).Charts,
            item => item.ChartId == "satisfaction-real-distribution");

        Assert.Contains(
            chart.KeyFindings,
            finding => finding.Contains("sans note valide (absence ou note hors plage)=2", StringComparison.Ordinal));
        Assert.DoesNotContain(
            chart.KeyFindings,
            finding => finding.Contains("sans note=2", StringComparison.Ordinal));
    }

    private static ReportNarrativeContextDto BuildContext(ReportResponseDto report) =>
        new ReportNarrativeContextService().Build(report);

    private static string SectionStatus(ReportResponseDto report, string sectionId) =>
        SectionStatus(BuildContext(report), sectionId);

    private static string SectionStatus(ReportNarrativeContextDto context, string sectionId) =>
        Assert.Single(context.Sections, section => section.SectionId == sectionId).Status;

    private static string KpiStatus(ReportNarrativeContextDto context, string kpiId) =>
        Assert.Single(context.Kpis, kpi => kpi.KpiId == kpiId).Status;

    private static Task<ReportResponseDto> BuildReport(ReportDataContext snapshot) =>
        new ReportService(new FixedReportDataQueryService(snapshot)).GetReportAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 1),
                To = new DateTime(2026, 3, 31),
                TimeZone = "UTC"
            });

    private sealed class FixedReportDataQueryService : IReportDataQueryService
    {
        private readonly ReportDataContext _snapshot;

        public FixedReportDataQueryService(ReportDataContext snapshot)
        {
            _snapshot = snapshot;
        }

        public Task<ReportDataContext> GetSnapshotAsync(
            ReportRequestDto request,
            DateTime referenceTime,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_snapshot);

        public Task<AnalyticsReportSummaryDto> GetAnalyticsSummaryAsync(
            ReportRequestDto request,
            DateTime referenceTime,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AnalyticsReportSummaryDto());
    }

    private sealed class NoopValidator : IReportNarrativeContextValidator
    {
        public IReadOnlyList<string> Validate(ReportNarrativeContextDto context) => Array.Empty<string>();
    }
}
