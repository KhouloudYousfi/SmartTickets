using System;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.Features;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Utilities;
using SmartTickets.ML.Interfaces;
using Xunit;

namespace SmartTickets.Tests.ML
{
    public class TrainingInferenceParityTests
    {
        private static Ticket CreateSampleTicket()
        {
            return new Ticket
            {
                CategorieId = 5,
                Priorite = TicketPriority.Medium,
                ClientId = 42,
                InterventionId = 7,
                DateCreation = new DateTime(2023, 6, 1, 9, 30, 0),
                DateFermeture = new DateTime(2023, 6, 1, 12, 30, 0),
                Client = new Companies { Secteur = "Retail", MaxHeuresTraitementTicket = 4m },
                AgentPrincipal = new Agent { AgentType = "Senior", Rating = 4.5m, CoutHoraire = 60m },
                Intervention = new Intervention { DureeEstimeeMinutes = 120, PrixForfaitaire = 200m },
                Collaborateurs = new System.Collections.Generic.List<TicketCollaborateur>
                {
                    new TicketCollaborateur{ AgentId = 101 }
                }
            };
        }

        [Fact]
        public void SlaRiskFeatureBuilder_IsDeterministic()
        {
            var ticket = CreateSampleTicket();
            var builder = new SlaRiskFeatureBuilder();

            var am = new AgentMetrics { Velocity = 1.2f, OpenTickets = 3, AvgResolutionMin = 60f, Experience = 2.0f };
            var cm = CollaboratorMetrics.Default;
            var context = new SlaRiskFeatureContext(am, cm, ticket.DateCreation);

            var a = builder.BuildFrom(ticket, context);
            var b = builder.BuildFrom(ticket, context);

            // Simple structural checks
            Assert.Equal(a.CategorieId, b.CategorieId);
            Assert.Equal(a.Priorite, b.Priorite);
            Assert.Equal(a.AgentVelocity, b.AgentVelocity);
            Assert.Equal(a.CollaborateursVelocity, b.CollaborateursVelocity);
            Assert.Equal(a.DateCreation, b.DateCreation);
        }

        [Fact]
        public void SlaRiskFeatureBuilder_RejectsMissingHistoricalSlaConfiguration()
        {
            var ticket = CreateSampleTicket();
            ticket.Client = null;

            var builder = new SlaRiskFeatureBuilder();
            var context = new SlaRiskFeatureContext(
                new AgentMetrics { Velocity = 1.2f },
                CollaboratorMetrics.Default,
                ticket.DateCreation);

            Assert.Throws<InvalidOperationException>(() => builder.BuildFrom(ticket, context));
        }

        [Fact]
        public void Satisfaction_FeatureBuilder_IsDeterministic()
        {
            var ticket = CreateSampleTicket();
            var satBuilder = new SatisfactionFeatureBuilder();

            var am = new AgentMetrics { Velocity = 1.2f, OpenTickets = 3, AvgResolutionMin = 60f, Experience = 2.0f };
            var context = new SatisfactionFeatureContext(am);
            var a = satBuilder.BuildFrom(ticket, context);
            var b = satBuilder.BuildFrom(ticket, context);

            Assert.Equal(a.CategorieId, b.CategorieId);
            Assert.Equal(a.Priorite, b.Priorite);
            Assert.Equal(a.AgentVelocity, b.AgentVelocity);
            Assert.Equal(a.CoutEstime, b.CoutEstime);
            Assert.Equal(a.DateCreation, b.DateCreation);
        }
    }
}
