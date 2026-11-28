namespace SmartTickets.Infrastructure.Services;

public interface INarrativeClauseComposer
{
    string Compose(NarrativeTemplate template, IReadOnlyDictionary<string, string> variables);
    string Compose(NarrativeTemplate template, IReadOnlyDictionary<string, string> variables, string variationKey);
}

public sealed class NarrativeClauseComposer : INarrativeClauseComposer
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<Func<IReadOnlyDictionary<string, string>, string>>> Clauses =
        new Dictionary<string, IReadOnlyList<Func<IReadOnlyDictionary<string, string>, string>>>(StringComparer.Ordinal)
        {
            ["CONTEXT_PERIOD"] = [values => $"Sur la période analysée, l'activité HelpDesk couvre la période du {values["from"]} au {values["to"]}.", values => $"L'analyse porte sur la période du {values["from"]} au {values["to"]} pour l'activité HelpDesk."],
            ["OBSERVED_VOLUME"] = [values => $"La population analysée comprend {values["value"]} tickets."],
            ["CLOSURE_RATE"] = [values => $"{values["cohortClosed"]} tickets sur {values["cohortEligible"]} étaient clôturés à la fin de la période, soit {values["rate"]} %."],
            ["OBSERVED_SLA"] = [values => $"Selon la règle SLA historique appliquée aux tickets éligibles, {values["compliant"]} tickets sont conformes et {values["breached"]} présentent un dépassement observé, soit un taux de conformité dérivé de {values["rate"]} %."],
            ["PREDICTIVE_SIGNAL"] = [values => $"La prédiction courante porte sur {values["population"]} tickets ouverts éligibles à la date {values["asOf"]}. Ce signal est prédictif et ne constitue pas une mesure historique.", values => $"À la date {values["asOf"]}, le modèle couvre {values["population"]} tickets ouverts éligibles. Le résultat décrit une prédiction courante, et non un historique de dépassement.", values => $"Le modèle fournit un signal courant pour {values["population"]} tickets ouverts éligibles au {values["asOf"]}; cette information relève de la prédiction et non de l'historique observé."],
            ["CURRENT_SLA_DETAIL"] = [values =>
            {
                var summary = $"Parmi les {values["succeeded"]} prédictions SLA réussies sur {values["eligible"]} tickets éligibles, {values["risk"]} verdicts binaires sont positifs ({values["rate"]} % des prédictions réussies). Les bandes de probabilité comprennent {values["critical"]} prédictions classées Critique et {values["high"]} classées Élevé. La couverture est de {values["coverage"]} % avec {values["failures"]} échec(s).";
                if (!int.TryParse(values["succeeded"], out var succeeded)
                    || !int.TryParse(values["eligible"], out var eligible)
                    || !int.TryParse(values["failures"], out var failures))
                {
                    return summary;
                }
                if (succeeded < eligible || failures > 0)
                    summary += " La couverture est partielle; les résultats ne sont pas extrapolés aux tickets sans prédiction.";
                return summary;
            }],
            ["PREDICTION_CAVEAT"] = [_ => "Ce signal est prédictif, ne constitue pas un historique de dépassements observés et ne permet pas d’inférer une cause.", _ => "Cette information est une prédiction courante : elle ne retrace pas les dépassements observés et ne permet pas d’en déterminer la cause.", _ => "Le résultat décrit une exposition prédictive actuelle, distincte de l’historique observé et insuffisante pour établir une cause."],
            ["PREDICTED_SATISFACTION_CAVEAT"] = [_ => "Ces scores sont prédictifs et ne constituent pas des notes de satisfaction enregistrées.", _ => "Les résultats proviennent du modèle courant et ne remplacent pas les notes réellement enregistrées.", _ => "Cette estimation décrit un signal prédictif, distinct des retours de satisfaction observés."],
            ["EXECUTIVE_SUMMARY_VOLUME"] = [values =>
            {
                var closure = values["rate"] == "—"
                    ? "le taux de clôture à la fin de période n’est pas calculable"
                    : $"{values["cohortClosed"]} sur {values["cohortEligible"]} tickets étaient clôturés à la fin de la période ({values["rate"]} %)";
                return $"{values["tickets"]} tickets ont été créés dans la période; {closure}. À la date du rapport, {values["closed"]} sont clôturés et {values["active"]} restent actifs.";
            }],
            ["ACTIVITY_CURRENT_STATUS"] = [values => $"Dans la population sélectionnée, {values["tickets"]} tickets ont été créés; à la date du rapport, {values["closed"]} sont clôturés et {values["active"]} actifs."],
            ["RESOLUTION_METRIC"] = [values => $"La durée moyenne dérivée est de {values["average"]} minutes, pour une médiane de {values["median"]} minutes et un P90 de {values["p90"]} minutes sur {values["population"]} tickets clôturés valides. L'écart entre la médiane et le P90 décrit une dispersion vers les durées élevées, sans permettre d'en identifier la cause."],
            ["SATISFACTION_OBSERVED"] = [values => $"Les notes réellement enregistrées concernent {values["population"]} tickets, avec une moyenne dérivée de {values["average"]}."],
            ["SATISFACTION_PREDICTED"] = [values => $"À la date {values["asOf"]}, le modèle a produit {values["population"]} prédictions de satisfaction. Ce score ne constitue pas une note enregistrée."],
            ["DESCRIPTIVE_SCOPE"] = [values => string.Equals(values["scope"], "population sélectionnée", StringComparison.OrdinalIgnoreCase)
                ? "La performance de la population sélectionnée est décrite à partir des niveaux et écarts observés, sans permettre d'inférer une cause."
                : $"La performance de {values["scope"]} est décrite à partir des niveaux et écarts observés, sans permettre d'inférer une cause."],
            ["WORKLOAD_SCOPE"] = [values => $"{values["population"]} agents ou groupes sont représentés dans cette vue. Les premiers volumes observés sont : {values["topAgents"]}. Cette répartition ne mesure ni la charge active ni la performance individuelle."],
            ["TOPSIS_SCOPE"] = [values => $"Le classement TOPSIS présente {values["eligible"]} tickets éligibles à la priorisation courante. Il constitue un support de décision, non une prédiction ni une preuve causale."],
            ["GATED_FINDING"] = [values => values["count"] == "0"
                ? "Aucun constat exploitable n'est disponible pour cette période."
                : "Les constats disponibles sont présentés ci-dessous."],
            ["FINDING_STATEMENT"] = [values => $"Constat démontré : {values["statement"]}"],
            ["FINDING_DETAIL"] = [values =>
            {
                var parts = new List<string>();
                if (values.TryGetValue("statement", out var statement) && !string.IsNullOrWhiteSpace(statement))
                    parts.Add(statement.Trim());
                if (values.TryGetValue("comparison", out var comparison) && !string.IsNullOrWhiteSpace(comparison))
                    parts.Add(comparison.Trim());
                if (values.TryGetValue("interpretation", out var interpretation) && !string.IsNullOrWhiteSpace(interpretation))
                    parts.Add(interpretation.Trim());
                if (values.TryGetValue("limitation", out var limitation) && !string.IsNullOrWhiteSpace(limitation))
                    parts.Add(limitation.Trim());
                if (values.TryGetValue("recommendation", out var recommendation) && !string.IsNullOrWhiteSpace(recommendation))
                    parts.Add(recommendation.Trim());
                return string.Join(" ", parts.Select(EnsureSentence));
            }],
            ["GATED_ACTION_PLAN"] = [values => values["count"] == "0"
                ? "Aucune étape de revue complémentaire n'est justifiée."
                : "Les étapes utiles à examiner sont présentées ci-dessous."],
            ["METHODOLOGY_SCOPE"] = [values => $"Périmètre des données : la période de création historique s'étend du {values["from"]} au {values["to"]}, dans le fuseau {values["timezone"]}. Les tableaux mensuels de résolution et de SLA peuvent présenter des clôtures survenues après la fin de cette période de création. Les prédictions SLA portent sur {values["predictiveScope"]}; les prédictions de satisfaction portent indépendamment sur {values["satisfactionPredictiveScope"]}, à la date de référence {values["predictiveAsOf"]}. Les données enregistrées, les indicateurs calculés et les prédictions sont présentés séparément. Limites à retenir : {values["limitations"]}."],
            ["SECTION_ANALYSIS"] = [values => values["text"]]
            ,["PRIMARY_FACT"] = [values => $"{values["subject"]} représente {values["value"]}.", values => $"Pour {values["subject"]}, le niveau mesuré s'établit à {values["value"]}.", values => $"{values["subject"]} atteint {values["value"]}."]
            ,["COMPARISON"] = [values => $"Comparativement au repère disponible, {values["subject"]} atteint {values["value"]}.", values => $"Le rapprochement avec le repère montre {values["subject"]} à {values["value"]}.", values => $"La comparaison disponible situe {values["subject"]} à {values["value"]}."]
            ,["INTERPRETATION"] = [values => values["text"], values => $"Le constat s'interprète ainsi : {values["text"]}", values => $"La lecture retenue est : {values["text"]}"]
            ,["QUALIFICATION"] = [values => values["text"], values => $"À considérer avec cette précision : {values["text"]}", values => $"Cette lecture doit être assortie de la précision suivante : {values["text"]}"]
            ,["LIMITATION"] = [values => values["text"], values => $"La limite à retenir est la suivante : {values["text"]}", values => $"Le périmètre reste encadré par cette limite : {values["text"]}"]
            ,["EVIDENCE_SUMMARY"] = [values => values["text"], values => $"Les éléments probants indiquent que {values["text"]}.", values => $"Les preuves disponibles se résument ainsi : {values["text"]}."]
            ,["RECOMMENDATION"] = [values => values["text"], values => $"À examiner : {values["text"]}", values => $"La revue peut porter sur : {values["text"]}"]
            ,["ACTION_RATIONALE"] = [values => values["text"], values => $"Le motif de cette étape est le suivant : {values["text"]}", values => $"Cette étape vise à soutenir {values["text"]}"]
        };

    public string Compose(NarrativeTemplate template, IReadOnlyDictionary<string, string> variables)
        => Compose(template, variables, string.Empty);

    public string Compose(NarrativeTemplate template, IReadOnlyDictionary<string, string> variables, string variationKey)
    {
        foreach (var variable in template.RequiredVariables)
            if (!variables.ContainsKey(variable))
                throw new InvalidOperationException($"Template '{template.TemplateId}' is missing variable '{variable}'.");

        if (!Clauses.TryGetValue(template.TemplateId, out var variants))
            throw new InvalidOperationException($"No clause is registered for template '{template.TemplateId}'.");

        var index = StableIndex(variationKey, variants.Count);
        return variants[index](variables);
    }

    private static int StableIndex(string variationKey, int count)
    {
        if (count <= 1 || string.IsNullOrEmpty(variationKey))
            return 0;

        unchecked
        {
            var hash = 2166136261u;
            foreach (var character in variationKey)
            {
                hash ^= character;
                hash *= 16777619u;
            }

            return (int)(hash % (uint)count);
        }

    }

    private static string EnsureSentence(string value)
    {
        var text = value.Trim();
        return text.Length > 0 && ".!?".Contains(text[^1]) ? text : $"{text}.";
    }
}
