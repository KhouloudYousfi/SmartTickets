using System;
using SmartTickets.Core.Entities;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Interfaces
{
    /// <summary>
    /// Generic feature builder that converts domain entities into ML input models.
    /// Implementations are responsible for producing a fully populated input object
    /// (e.g. TempsResolutionData) from a Ticket and optional auxiliary data such as AgentMetrics.
    /// </summary>
    /// <typeparam name="TInput">ML input data type.</typeparam>
    public interface IFeatureBuilder<TInput>
    {
        /// <summary>
        /// Build the ML input object from the provided ticket and optional agent metrics.
        /// </summary>
        TInput BuildFrom(Ticket ticket, AgentMetrics? agentMetrics = null);

        /// <summary>
        /// Build the ML input object using both agent-level and collaborator-level aggregated metrics.
        /// </summary>
        /// <remarks>
        /// The default implementation delegates to <see cref="BuildFrom(Ticket,AgentMetrics?)"/>,
        /// therefore if an implementation does not override this overload the provided
        /// <paramref name="collaboratorMetrics"/> will be silently ignored. To avoid
        /// surprising omissions, implementers that rely on collaborator-level features
        /// should override this overload and consume <paramref name="collaboratorMetrics"/>.
        ///
        /// Callers must not assume these metrics affect the result unless the concrete
        /// implementation overrides this overload.
        /// </remarks>
        TInput BuildFrom(Ticket ticket, AgentMetrics? agentMetrics, CollaboratorMetrics? collaboratorMetrics)
            => BuildFrom(ticket, agentMetrics);
    }

    /// <summary>
    /// Generic feature builder that converts domain entities into ML input models
    /// using a strongly typed context object.
    /// </summary>
    /// <typeparam name="TInput">ML input data type.</typeparam>
    /// <typeparam name="TContext">Auxiliary context required to build the input object.</typeparam>
    public interface IFeatureBuilder<TInput, in TContext>
    {
        /// <summary>
        /// Build the ML input object from the provided ticket and feature-building context.
        /// </summary>
        TInput BuildFrom(Ticket ticket, TContext context);
    }

    /// <summary>
    /// Context required by the SlaRisk feature builder.
    /// The AsOf timestamp must represent the point-in-time when the prediction is made.
    /// For ticket creation-time inference/training, AsOf = ticket.DateCreation.
    /// </summary>
    public sealed record SlaRiskFeatureContext(
        AgentMetrics AgentMetrics,
        CollaboratorMetrics CollaboratorMetrics,
        DateTime AsOf);

    /// <summary>
    /// Context required by the Satisfaction feature builder.
    /// AsOf must stay consistent with the production prediction time.
    /// HistoricalMetrics represent prior-only aggregates computed before the current ticket date.
    /// </summary>
    public sealed record SatisfactionFeatureContext(
        AgentMetrics AgentMetrics,
        DateTime? AsOf = null,
        SatisfactionHistoricalMetrics? HistoricalMetrics = null)
    {
        public SatisfactionFeatureContext(AgentMetrics agentMetrics)
            : this(agentMetrics, null, null)
        {
        }
    }

}
