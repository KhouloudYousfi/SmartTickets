import { ReportFinding, ReportNarrativeBlock, ReportNarrativeChart, ReportResponse } from '../../types/report';
import { formatDateInTimeZone, formatDateTimeInTimeZone } from '../../utils/dateFormatting';
import { getReportChartNarrativeKind, getReportChartSection } from './chartSemantics';

type ChartNarrativeSnapshot = Pick<
  ReportResponse,
  'metadata' | 'performance' | 'resolution' | 'scopes' | 'sla' | 'satisfaction' | 'predictiveSla' | 'predictiveSatisfaction' | 'workload'
>;

const frenchNumberFormatter = new Intl.NumberFormat('fr-FR', {
  maximumFractionDigits: 1,
});
const frenchTopsisScoreFormatter = new Intl.NumberFormat('fr-FR', {
  minimumFractionDigits: 3,
  maximumFractionDigits: 3,
});
const frenchTopsisSatisfactionFormatter = new Intl.NumberFormat('fr-FR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
// Keep aligned with ReportInsightService.PredictiveMinimumPopulation.
const predictiveMinimumPopulation = 30;

export function formatFrenchNumber(value: number): string {
  return Number.isFinite(value) ? frenchNumberFormatter.format(value) : '—';
}

function frenchQuantity(value: number, singular: string, plural = `${singular}s`): string {
  return `${formatFrenchNumber(value)} ${value === 1 ? singular : plural}`;
}

export function formatFrenchTopsisScore(value: number): string {
  return Number.isFinite(value) ? frenchTopsisScoreFormatter.format(value) : '—';
}

export function formatFrenchTopsisSatisfaction(value: number): string {
  return Number.isFinite(value) ? frenchTopsisSatisfactionFormatter.format(value) : '—';
}

export function formatFrenchPercent(value: number): string {
  return `${formatFrenchNumber(value)} %`;
}

export function formatPredictedSatisfactionRate(score: number | null): string {
  if (score == null || !Number.isFinite(score) || score < 1 || score > 5) return '—';
  return `${((score / 5) * 100).toFixed(1)} %`;
}

export function buildPredictedSatisfactionMetricItems(
  satisfaction: ReportResponse['predictiveSatisfaction'],
): [string, string][] {
  const items: [string, string][] = [
    ['Éligibles prédictifs', satisfaction.populationEligible.toLocaleString()],
    ['Prédictions réussies', satisfaction.predictionsSucceeded.toLocaleString()],
    ['Échecs', satisfaction.predictionsFailed.toLocaleString()],
    ['Couverture', satisfaction.coverage == null ? '—' : `${satisfaction.coverage.toFixed(1)} %`],
    ['Score moyen prédit', satisfaction.averagePredictedScore == null ? '—' : satisfaction.averagePredictedScore.toFixed(2)],
  ];

  return items.filter(([, value]) => !['0', '0.0', '0 %', '0.0 %', '—'].includes(value));
}

export function formatReportDate(value: string | number | Date, timeZone: string): string {
  return formatDateInTimeZone(value, timeZone);
}

export function formatReportDateTime(value: string | number | Date, timeZone: string): string {
  return formatDateTimeInTimeZone(value, timeZone);
}

export function formatReportPeriod(from: string | null, toExclusive: string | null, timeZone: string): string {
  if (from === null && toExclusive === null) return 'Tout l’historique disponible';
  if (from === null && toExclusive !== null) {
    const exclusiveEnd = new Date(toExclusive);
    if (!Number.isFinite(exclusiveEnd.getTime())) return 'Jusqu’au —';
    return `Jusqu’au ${formatReportDate(exclusiveEnd.getTime() - 1, timeZone)}`;
  }

  if (from === null) return 'Tout l’historique disponible';
  const formattedFrom = formatReportDate(from, timeZone);
  if (!toExclusive) return `À partir du ${formattedFrom}, sans borne supérieure`;

  const exclusiveEnd = new Date(toExclusive);
  if (!Number.isFinite(exclusiveEnd.getTime())) return `${formattedFrom} au —`;
  return `${formattedFrom} au ${formatReportDate(exclusiveEnd.getTime() - 1, timeZone)}`;
}

export function formatClosureRateSummary(report: ReportResponse): string {
  const closure = report.kpis.items.find((item) => item.key === 'ClosureRate');
  if (closure?.value == null || closure.numerator == null || closure.populationCount <= 0) return '—';
  return `${formatFrenchNumber(closure.numerator)} / ${formatFrenchNumber(closure.populationCount)} (${formatFrenchPercent(closure.value)})`;
}

export function composeNarrativeParagraphs(blocks: ReportNarrativeBlock[]): string[] {
  return blocks
    .filter((block) => block.renderedText.trim().length > 0)
    .sort((left, right) => left.order - right.order)
    .map((block) => block.renderedText.trim());
}

export type NarrativeBlockMatch =
  | { status: 'MATCHED'; block: ReportNarrativeBlock }
  | { status: 'FALLBACK'; block: null }
  | { status: 'AMBIGUOUS'; block: null };

export function matchFindingNarrativeBlock(
  blocks: ReportNarrativeBlock[],
  finding: ReportFinding,
): NarrativeBlockMatch {
  const candidates = blocks.filter((block) =>
    block.sectionId === 'findings-recommendations' &&
    block.templateId === 'FINDING_DETAIL' &&
    ((finding.sourceFactId.length > 0 && block.sourceFactIds.includes(finding.sourceFactId)) ||
      block.evidenceReferences.some((evidenceId) => finding.evidenceIds.includes(evidenceId))));

  if (candidates.length === 0) return { status: 'FALLBACK', block: null };
  if (candidates.length > 1) return { status: 'AMBIGUOUS', block: null };
  return { status: 'MATCHED', block: candidates[0] };
}

export function chartNarrative(chart: ReportNarrativeChart, snapshot?: ChartNarrativeSnapshot) {
  const dataPoints = chart.dataPoints ?? [];
  const populationScope = chart.population || (
    chart.chartId.startsWith('sla-')
      ? 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS'
      : chart.chartId.startsWith('satisfaction-current')
        ? 'CURRENT_PREDICTED_SATISFACTION_POPULATION'
      : chart.chartId.startsWith('historical')
        ? 'HISTORICAL_SLA_ELIGIBLE_POPULATION'
        : chart.dataNature === 'PREDICTED'
          ? 'CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS'
          : 'FILTERED_CREATION_POPULATION');
  const values = dataPoints.map((point) => point.value).filter((value) => Number.isFinite(value));
  const pointPeriod = (point: typeof dataPoints[number]) => {
    const label = String(point.label ?? '');
    const separator = label.lastIndexOf(':');
    return separator >= 0 ? label.slice(0, separator).trim() : label;
  };
  const chronologicalPoints = [...dataPoints].sort((left, right) =>
    pointPeriod(left).localeCompare(pointPeriod(right), 'en'));
  const latest = chronologicalPoints.at(-1);
  const first = chronologicalPoints[0];
  const baseline = dataPoints[0] ?? { label: 'n/a', value: 0 };
  const highest = dataPoints.reduce((best, point) => point.value > best.value ? point : best, baseline);
  const chartKind = getReportChartNarrativeKind(chart.chartId);
  const isAgentChart = chart.chartId === 'sla-risk-by-agent' ||
    chart.chartId.includes('by-agent') ||
    chart.chartId.includes('workload');
  const isCategoryChart = chart.chartId === 'category-distribution' ||
    chart.chartId.includes('by-category');
  const partialMonthFindings = chart.keyFindings.filter((finding) =>
    finding.toLocaleLowerCase().includes('partiellement observée'));
  const partialMonths = [...new Set(partialMonthFindings.flatMap((finding) => finding.match(/\b\d{4}-\d{2}\b/g) ?? []))];
  if (partialMonthFindings.length > 0 && partialMonths.length === 0) {
    const latestPeriod = String(chronologicalPoints.at(-1)?.label ?? '').match(/^\d{4}-\d{2}/)?.[0];
    if (latestPeriod) partialMonths.push(latestPeriod);
  }
  const comparablePoints = partialMonths.length === 0
    ? dataPoints
    : dataPoints.filter((point) => !partialMonths.some((period) => String(point.label).startsWith(period)));
  const comparableOrderedPoints = [...comparablePoints].sort((left, right) =>
    pointPeriod(left).localeCompare(pointPeriod(right), 'en'));
  const comparableFirst = comparableOrderedPoints[0];
  const comparableLatest = comparableOrderedPoints.at(-1);
  const trend = comparableFirst && comparableLatest && comparableLatest.value > comparableFirst.value
    ? 'une progression entre le premier et le dernier point'
    : comparableFirst && comparableLatest && comparableLatest.value < comparableFirst.value
      ? 'un recul entre le premier et le dernier point'
      : 'une évolution globalement stable entre les points disponibles';
  const total = values.reduce((sum, value) => sum + value, 0);
  const dominantShare = total > 0 ? highest.value / total * 100 : 0;
  const groupedSeries = new Map<string, Array<{ point: typeof dataPoints[number]; period: string; index: number }>>();
  for (const [index, point] of comparablePoints.entries()) {
    const label = String(point.label ?? '');
    const separator = label.lastIndexOf(':');
    const series = separator >= 0 ? label.slice(separator + 1).trim() : 'value';
    const points = groupedSeries.get(series) ?? [];
    points.push({ point, period: pointPeriod(point), index });
    groupedSeries.set(series, points);
  }
  const seriesEndpoints = new Map<string, { first: typeof dataPoints[number]; latest: typeof dataPoints[number] }>();
  for (const [series, points] of [...groupedSeries.entries()].sort(([left], [right]) => left.localeCompare(right, 'en'))) {
    const ordered = points.sort((left, right) =>
      left.period.localeCompare(right.period, 'en') || left.index - right.index);
    if (ordered.length > 0) {
      seriesEndpoints.set(series, { first: ordered[0].point, latest: ordered.at(-1)!.point });
    }
  }
  const independentSeriesObservation = [...seriesEndpoints.entries()]
    .map(([series, endpoint]) => {
      const seriesLabel = humanizeChartLabel(series);
      return `${seriesLabel} de ${formatFrenchNumber(endpoint.first.value)} à ${formatFrenchNumber(endpoint.latest.value)} ${chart.unit}`;
    })
    .join(' · ');
  const partialMonthNote = partialMonthFindings.join(' ');
  const derivedObservation = values.length === 0
    ? 'Aucune donnée exploitable n’est disponible pour ce graphique.'
      : chart.chartId === 'activity-trends'
        ? `Les séries d’événements distincts sont présentées séparément${seriesEndpoints.size > 0 ? ` : ${independentSeriesObservation}` : ''}; leur écart ne mesure ni un stock ni une croissance de backlog.${partialMonthNote ? ` ${partialMonthNote}` : ''}`
      : chart.chartId === 'historical-sla-trends'
        ? `Les taux mensuels sont descriptifs de cohortes et d’expositions variables; ils ne démontrent pas à eux seuls une amélioration opérationnelle.${partialMonthNote ? ` ${partialMonthNote}` : ''}`
      : chartKind === 'time-series' && partialMonthFindings.length > 0
        ? comparablePoints.length === 0
          ? `Les points disponibles appartiennent à une période incomplète. ${partialMonthNote}`
          : seriesEndpoints.size > 1
              ? `Sur les seuls mois complets disponibles, les séries sont décrites ainsi : ${independentSeriesObservation}. ${partialMonthNote}`
              : `Sur les seuls mois complets disponibles, la série évolue de ${formatFrenchNumber(comparableFirst?.value ?? 0)} à ${formatFrenchNumber(comparableLatest?.value ?? 0)} ${chart.unit}. ${partialMonthNote}`
    : chartKind === 'time-series' && values.length === 1
      ? `Le point disponible est ${formatFrenchNumber(latest?.value ?? 0)} ${chart.unit}.`
      : chartKind === 'time-series'
        ? seriesEndpoints.size > 1
              ? `Les séries indépendantes évoluent ainsi : ${independentSeriesObservation}.`
              : `La série évolue de ${formatFrenchNumber(comparableFirst?.value ?? first?.value ?? 0)} à ${formatFrenchNumber(comparableLatest?.value ?? latest?.value ?? 0)} ${chart.unit}, avec ${trend}.`
        : chartKind === 'heatmap'
          ? `La cellule dominante associe ${humanizeHeatmapLabel(highest.label)} (${formatFrenchNumber(highest.value)} ${chart.unit}).`
        : chart.chartId === 'sla-risk-by-agent'
            ? 'Les taux sont descriptifs des prédictions réussies par agent; ils ne mesurent ni la performance individuelle, ni la responsabilité, ni la charge.'
        : chart.chartId === 'sla-risk-by-category'
            ? 'Les taux comparent les prédictions réussies au sein de chaque catégorie; les comptes absolus restent un contexte et ne décrivent pas une cause.'
        : chart.chartId === 'workload-by-agent'
            ? 'Les séries de tickets actifs et de tickets clôturés sont séparées; les clôtures ne représentent pas une charge active et aucun total combiné n’est interprété.'
        : isAgentChart
            ? `Les valeurs décrivent la population ${chart.dataNature === 'PREDICTED' ? 'prédictive courante' : 'observée'}; aucun classement de performance n’est déduit.`
              : isCategoryChart
                ? `La catégorie ${humanizeChartLabel(highest.label)} représente ${formatFrenchNumber(highest.value)} ${chart.unit}, soit ${formatFrenchPercent(dominantShare)} de la population représentée.`
                : chartKind === 'distribution' || chartKind === 'probability-buckets'
                  ? `${chart.chartId === 'sla-risk-distribution' ? 'Le niveau' : 'La modalité'} ${humanizeChartLabel(highest.label)} est ${chart.chartId === 'sla-risk-distribution' ? 'dominant' : 'dominante'} avec ${formatFrenchNumber(highest.value)} ${chart.unit}, soit ${formatFrenchPercent(dominantShare)} de la population représentée.`
                  : `La catégorie dominante est ${humanizeChartLabel(highest.label)} (${formatFrenchNumber(highest.value)} ${chart.unit}).`;
  const supportingFindings = chart.keyFindings.filter((finding) =>
    !partialMonthFindings.includes(finding));
  const observations = [
    ...supportingFindings,
    ...(values.length > 0 || supportingFindings.length === 0 ? [derivedObservation] : []),
  ].join(' ');
  const firstNumber = (pattern: RegExp) => {
    const match = supportingFindings.join(' ').match(pattern);
    return match ? Number(match[1].replace(',', '.')) : null;
  };
  let insight = '';
  let vigilance = '';
  let action = '';
  let limitation = chartKind === 'heatmap'
    ? 'Les cellules décrivent des parts de classes de risque prédites au sein de chaque priorité; elles ne constituent ni un résultat historique, ni une mesure de calibration, ni une explication causale.'
    : chart.dataNature === 'PREDICTED'
      ? 'Les valeurs décrivent un signal prédictif courant et non un historique observé.'
      : '';

  if (chart.status === 'INSUFFICIENT_DATA') {
    insight = 'La population ou le dénominateur disponible ne permet pas de tirer une conclusion positive ou négative.';
    vigilance = '';
    action = '';
  } else if (chart.chartId === 'activity-trends') {
    insight = values.length > 0
      ? 'La série distingue les créations des clôtures; l’écart observé est un flux événementiel.'
      : '';
    vigilance = partialMonthFindings.length > 0
      ? 'Le dernier mois est partiellement observé et ne doit pas être comparé directement aux mois complets.'
      : '';
    action = partialMonthFindings.length > 0
      ? 'Examiner la période sur des mois complets avant d’en déduire une tendance.'
      : '';
  } else if (chart.chartId === 'category-distribution') {
    insight = values.length > 0
      ? `${humanizeChartLabel(highest.label)} représente ${formatFrenchNumber(highest.value)} tickets, soit ${formatFrenchPercent(dominantShare)} de la population représentée.`
      : '';
    const populationCount = firstNumber(/N=(\d+)/);
    vigilance = populationCount != null && populationCount >= 30 && dominantShare >= 30
      ? `La catégorie dominante représente au moins 30 % du volume filtré (${formatFrenchPercent(dominantShare)}).`
      : '';
    action = populationCount != null && populationCount >= 30 && dominantShare >= 50
      ? 'Suivre l’évolution de cette catégorie sur des périodes comparables; ne pas inférer une cause.'
      : '';
  } else if (chart.chartId === 'resolution-trends') {
    insight = supportingFindings.find((finding) => finding.includes('P90 global')) ?? derivedObservation;
    vigilance = supportingFindings.some((finding) => /P90.*1\.[5-9]|1\.[5-9].*P90|ratio.*[≥>=]? *1\.5/i.test(finding))
      ? 'Une queue de résolution notable peut nécessiter une revue des tickets concernés.'
      : '';
    action = vigilance
      ? 'Vérifier les tickets situés dans le P90 avant toute mesure correctrice.'
      : '';
  } else if (chart.chartId === 'historical-sla-trends') {
    insight = comparableFirst && comparableLatest
      ? `Le taux mensuel passe de ${formatFrenchNumber(comparableFirst.value)} % à ${formatFrenchNumber(comparableLatest.value)} % sur les mois disponibles; les cohortes peuvent varier.`
      : derivedObservation;
    vigilance = partialMonthNote ? 'Le mois courant ou une autre période partielle limite la comparaison.' : '';
    action = vigilance ? 'Comparer uniquement des mois complets et conservant des cohortes suffisamment renseignées.' : '';
    limitation = 'Une variation mensuelle de conformité ne démontre pas à elle seule une amélioration ou une dégradation opérationnelle.';
  } else if (chart.chartId === 'sla-risk-distribution') {
    const successMatch = supportingFindings.join(' ').match(/succès=(\d+)/);
    const successes = successMatch ? Number(successMatch[1]) : null;
    const highCritical = dataPoints
      .filter((point) => ['Eleve', 'Elevé', 'Critique', 'High', 'Critical'].includes(String(point.label)))
      .reduce((sum, point) => sum + point.value, 0);
    const riskRate = successes != null && successes > 0 ? highCritical / successes * 100 : null;
    insight = riskRate != null
      ? `${formatFrenchNumber(highCritical)} prédictions sur ${formatFrenchNumber(successes ?? 0)} sont classées à risque élevé ou critique (${formatFrenchPercent(riskRate)}).`
      : derivedObservation;
    if (successes != null && successes >= 30 && riskRate != null && riskRate >= 20) {
      vigilance = 'Cette exposition prédictive justifie une revue des tickets, sans constituer un dépassement SLA confirmé.';
      action = 'Examiner les tickets High/Critical du portefeuille courant et vérifier leur statut de traitement.';
    }
  } else if (chart.chartId === 'sla-risk-probability-buckets') {
    insight = derivedObservation;
    limitation = 'Les valeurs décrivent un signal prédictif courant. La distribution des scores prédites ne mesure ni la calibration ni l’exactitude; aucun seuil de qualité approuvé n’est déduit.';
  } else if (chart.chartId === 'sla-risk-priority-heatmap') {
    insight = derivedObservation;
  } else if (chart.chartId === 'satisfaction-real-distribution') {
    const populationMatch = supportingFindings.join(' ').match(/tickets clôturés éligibles.*?N=(\d+)/i);
    const noteCountMatch = supportingFindings.join(' ').match(/Notes enregistrées[^;]*N=(\d+)/i);
    const population = populationMatch ? Number(populationMatch[1]) : null;
    const noteCount = noteCountMatch ? Number(noteCountMatch[1]) : null;
    const unfavorable = dataPoints
      .filter((point) => Number(point.label) <= 2)
      .reduce((sum, point) => sum + point.value, 0);
    const unfavorableRate = noteCount != null && noteCount > 0 ? unfavorable / noteCount * 100 : null;
    insight = population != null && noteCount != null
      ? `${formatFrenchNumber(noteCount)} notes enregistrées sur ${formatFrenchNumber(population)} tickets clôturés éligibles.`
      : derivedObservation;
    if (noteCount != null && noteCount >= 30 && unfavorableRate != null && unfavorableRate >= 20) {
      vigilance = `${formatFrenchPercent(unfavorableRate)} des notes enregistrées sont défavorables.`;
      action = 'Examiner les tickets associés aux notes faibles et confirmer les enregistrements avant toute action.';
    }
    limitation = 'Les valeurs proviennent de Ticket.Note; leur provenance comme avis client authentique n’est pas vérifiée et leur représentativité n’est pas établie.';
  } else if (chart.chartId === 'satisfaction-current-distribution') {
    insight = derivedObservation;
    vigilance = supportingFindings.some((finding) => /échecs=[1-9]/.test(finding))
      ? 'Certaines prédictions de satisfaction ont échoué; interpréter le graphique avec la couverture disponible.'
      : '';
    action = vigilance ? 'Vérifier les tickets sans prédiction avant toute conclusion opérationnelle.' : '';
  } else if (chart.chartId === 'sla-risk-by-category') {
    insight = derivedObservation;
    const materialGroup = supportingFindings.find((finding) =>
      /\(\d+(?:[,.]\d+)? ?%\)/.test(finding) && !finding.includes('N faible'));
    vigilance = materialGroup ? 'Certaines catégories peuvent présenter un signal plus élevé, mais les différences doivent être lues avec les dénominateurs.' : '';
  } else if (chart.chartId === 'sla-risk-by-agent') {
    insight = derivedObservation;
    vigilance = supportingFindings.some((finding) => !finding.includes('N faible') && /\(\d+(?:[,.]\d+)? ?%\)/.test(finding))
      ? 'Les écarts entre groupes sont descriptifs et peuvent refléter des populations ou des cas différents.'
      : '';
    limitation = 'Cette comparaison ne mesure ni la performance individuelle, ni la responsabilité, ni la capacité d’un agent.';
  } else if (chart.chartId === 'workload-by-agent') {
    insight = derivedObservation;
    limitation = 'Les volumes actifs et les clôtures appartiennent à des populations ou cohortes différentes.';
  }

  return {
    definition: chart.purpose || `Évolution de ${humanizeChartMetric(chart.metric)}.`,
    population: humanizeScope(populationScope),
    unit: chart.unit || 'unité non précisée',
    nature: chart.dataNature === 'PREDICTED'
      ? 'prédite'
      : chart.dataNature === 'DERIVED'
        ? 'dérivée'
        : 'observée',
    observation: observations,
    insight,
    vigilance,
    action,
    limitation,
    paragraph: buildChartNarrativeText(chart, snapshot),
  };
}

type PredictionCoverage = {
  eligible: number;
  succeeded: number;
  failed: number;
  coverage: string;
  consistent: boolean;
};

function predictionCoverageIsConsistent(eligible: number, succeeded: number, failed: number, coverage: number | null): boolean {
  if (![eligible, succeeded, failed].every(Number.isInteger) ||
      eligible < 0 ||
      succeeded < 0 ||
      failed < 0 ||
      eligible !== succeeded + failed) {
    return false;
  }
  if (eligible === 0) return succeeded === 0 && failed === 0 && (coverage == null || coverage === 0);
  return coverage != null &&
    Number.isFinite(coverage) &&
    Math.abs(coverage - succeeded / eligible * 100) <= 0.2;
}

function parsePredictionCoverage(chart: ReportNarrativeChart, kind: string): PredictionCoverage | null {
  const finding = chart.keyFindings.find((item) => item.startsWith(`Entonnoir ${kind} :`));
  const match = finding?.match(/éligibles=(\d+), succès=(\d+), échecs=(\d+), couverture=([^.]*)\./);
  if (!match) return null;
  const eligible = Number(match[1]);
  const succeeded = Number(match[2]);
  const failed = Number(match[3]);
  const coverage = match[4].trim();
  const coverageMatch = coverage.match(/([\d,.]+)\s*%?/);
  const coverageValue = coverageMatch ? Number(coverageMatch[1].replace(',', '.')) : null;
  return {
    eligible,
    succeeded,
    failed,
    coverage,
    consistent: predictionCoverageIsConsistent(eligible, succeeded, failed, coverageValue),
  };
}

function getPredictionCoverage(
  chart: ReportNarrativeChart,
  snapshot: ChartNarrativeSnapshot | undefined,
  kind: 'SLA' | 'Satisfaction',
): PredictionCoverage | null {
  const source = kind === 'SLA' ? snapshot?.predictiveSla : snapshot?.predictiveSatisfaction;
  if (source) {
    return {
      eligible: source.populationEligible,
      succeeded: source.predictionsSucceeded,
      failed: source.predictionsFailed,
      coverage: source.coverage == null ? 'indisponible' : formatFrenchPercent(source.coverage),
      consistent: predictionCoverageIsConsistent(
        source.populationEligible,
        source.predictionsSucceeded,
        source.predictionsFailed,
        source.coverage,
      ),
    };
  }
  return parsePredictionCoverage(chart, kind);
}

function parseRealSatisfactionCoverage(chart: ReportNarrativeChart) {
  const finding = chart.keyFindings.find((item) => item.startsWith('Notes enregistrées valides'));
  const match = finding?.match(/N=(\d+); tickets clôturés éligibles.*?N=(\d+); sans note=(\d+); couverture=([^.]*)\./);
  return match
    ? { notes: Number(match[1]), eligible: Number(match[2]), missing: Number(match[3]), coverage: match[4].trim() }
    : null;
}

function normalizeRiskLabel(value: string): string {
  return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase();
}

function trendWord(first: number, last: number): string {
  return last > first ? 'augmente' : last < first ? 'diminue' : 'reste stable';
}

function localDateTimeValue(value: string | null, timeZone: string): number | null {
  if (value === null) return null;
  const date = new Date(value);
  if (!Number.isFinite(date.getTime())) return null;
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(date);
  const fields = Object.fromEntries(parts.map((part) => [part.type, part.value]));
  return Date.UTC(
    Number(fields.year),
    Number(fields.month) - 1,
    Number(fields.day),
    Number(fields.hour),
    Number(fields.minute),
    Number(fields.second),
  );
}

function getPartiallyObservedPeriods(snapshot: ChartNarrativeSnapshot | undefined, periods: string[]): string[] {
  const metadata = snapshot?.metadata;
  if (!metadata) return [];
  const { from, to, referenceTime, timeZone } = metadata;
  const fromValue = localDateTimeValue(from, timeZone);
  const toValue = localDateTimeValue(to, timeZone);
  const referenceValue = localDateTimeValue(referenceTime, timeZone);
  if (referenceValue == null) return [];
  return [...new Set(periods)].filter((period) => {
    const match = period.match(/^(\d{4})-(\d{2})$/);
    if (!match) return false;
    const start = Date.UTC(Number(match[1]), Number(match[2]) - 1, 1);
    const end = Date.UTC(Number(match[1]), Number(match[2]), 1);
    return (fromValue != null && fromValue > start) ||
      (toValue != null && toValue < end) ||
      referenceValue < end;
  });
}

function buildIntegratedChartNarrative(chart: ReportNarrativeChart, snapshot?: ChartNarrativeSnapshot): string {
  const points = (chart.dataPoints ?? []).filter((point) => Number.isFinite(point.value));
  const findings = chart.keyFindings ?? [];
  const partialFindings = findings.filter((finding) => finding.toLocaleLowerCase().includes('partiellement observée'));
  const knownPeriods = points.map((point) => {
    const label = String(point.label ?? '');
    const separator = label.lastIndexOf(':');
    return separator >= 0 ? label.slice(0, separator).trim() : label;
  });
  const inferredPartialMonths = getPartiallyObservedPeriods(snapshot, knownPeriods);
  for (const month of inferredPartialMonths) {
    if (!partialFindings.some((finding) => finding.includes(month))) {
      partialFindings.push(`La période du mois ${month} est partiellement observée; ses valeurs ne sont pas directement comparables à celles des mois complets.`);
    }
  }
  const partialMonths = new Set(partialFindings.flatMap((finding) => finding.match(/\b\d{4}-\d{2}\b/g) ?? []));
  const periodOf = (point: typeof points[number]) => {
    const label = String(point.label ?? '');
    const separator = label.lastIndexOf(':');
    return separator >= 0 ? label.slice(0, separator).trim() : label;
  };
  if (partialFindings.length > 0 && partialMonths.size === 0) {
    const latestPeriod = [...points].sort((left, right) => periodOf(left).localeCompare(periodOf(right), 'en')).at(-1);
    const latestMonth = latestPeriod && periodOf(latestPeriod).match(/^\d{4}-\d{2}/)?.[0];
    if (latestMonth) partialMonths.add(latestMonth);
  }
  const sortByPeriod = <T extends { period: string }>(items: T[]) => [...items].sort((left, right) =>
    left.period.localeCompare(right.period, 'en'));
  const slaExclusionFindings = chart.chartId === 'sla-risk-distribution'
    ? chart.keyFindings.filter((finding) => finding.startsWith('Exclusions SLA :'))
    : [];
  const coverageText = (funnel: PredictionCoverage | null) => [
    funnel
      ? `${funnel.consistent ? 'La couverture est' : 'Les comptes de couverture sont incohérents; la couverture déclarée est'} de ${funnel.coverage} (${formatFrenchNumber(funnel.succeeded)} prédictions réussies et ${formatFrenchNumber(funnel.failed)} ${funnel.failed === 1 ? 'échec' : 'échecs'} sur ${formatFrenchNumber(funnel.eligible)} tickets éligibles).`
      : '',
    ...slaExclusionFindings,
  ].filter(Boolean).join(' ');
  const noData = (reason: string, extra = '') =>
    `${reason}${extra ? ` ${extra}` : ''} Les éléments disponibles ne permettent pas d’établir une distribution ou une tendance fiable.`;

  if (chart.chartId === 'activity-trends') {
    if (points.length === 0) return noData('Aucun événement mensuel de création ou de clôture n’est disponible.');
    const allSeries = new Map<string, Array<{ period: string; value: number }>>();
    for (const point of points) {
      const label = String(point.label ?? '');
      const separator = label.lastIndexOf(':');
      const series = separator >= 0 ? label.slice(separator + 1).trim().toLocaleLowerCase() : '';
      const period = periodOf(point);
      if (!series || !period) continue;
      const items = allSeries.get(series) ?? [];
      items.push({ period, value: point.value });
      allSeries.set(series, items);
    }
    const completeSeries = new Map([...allSeries.entries()].map(([series, items]) => [
      series,
      sortByPeriod(items.filter((item) => ![...partialMonths].some((month) => item.period.startsWith(month)))),
    ]));
    const describe = (series: string, label: string) => {
      const items = completeSeries.get(series) ?? [];
      if (items.length === 0) return '';
      const first = items[0];
      const last = items.at(-1)!;
      const direction = last.value > first.value
        ? 'progressent'
        : last.value < first.value
          ? 'reculent'
          : 'restent stables';
      return items.length === 1
        ? `${label} : ${formatFrenchNumber(first.value)} tickets en ${first.period}`
        : `${label} ${direction} de ${formatFrenchNumber(first.value)} en ${first.period} à ${formatFrenchNumber(last.value)} en ${last.period}`;
    };
    const created = describe('created', 'Les créations');
    const closed = describe('closed', 'les clôtures');
    const flows = [created, closed].filter(Boolean).join('; ');
    const latestCommonPeriod = [...(completeSeries.get('created') ?? [])]
      .reverse()
      .find((createdPoint) => (completeSeries.get('closed') ?? []).some((closedPoint) => closedPoint.period === createdPoint.period));
    const samePeriodClosed = latestCommonPeriod && completeSeries.get('closed')?.find((point) => point.period === latestCommonPeriod.period);
    const difference = latestCommonPeriod && samePeriodClosed && latestCommonPeriod.value !== samePeriodClosed.value
      ? `En ${latestCommonPeriod.period}, les décomptes de créations (${formatFrenchNumber(latestCommonPeriod.value)}) et de clôtures (${formatFrenchNumber(samePeriodClosed.value)}) diffèrent`
      : '';
    const partialNote = partialFindings.join(' ');
    if (!flows && partialNote) {
      const partialSeries = new Map([...allSeries.entries()].map(([series, items]) => [
        series,
        sortByPeriod(items.filter((item) => [...partialMonths].some((month) => item.period.startsWith(month)))),
      ]));
      const partialCreated = partialSeries.get('created')?.at(-1);
      const partialClosed = partialSeries.get('closed')?.at(-1);
      const partialResult = [
        partialCreated && `créations : ${formatFrenchNumber(partialCreated.value)}`,
        partialClosed && `clôtures : ${formatFrenchNumber(partialClosed.value)}`,
      ].filter(Boolean).join(' · ');
      return `${partialResult || 'Les seuls points disponibles concernent une période incomplète.'} ${partialNote} Ces flux sont des événements distincts et leur écart ne mesure ni un stock ni une croissance de backlog.`;
    }
    if (!flows) return noData('Les points disponibles ne permettent pas de distinguer les séries de création et de clôture.');
    return `${flows}.${difference ? ` ${difference}; cet écart d’événements ne mesure ni un stock ni une croissance de backlog.` : ' Les deux séries décrivent des événements distincts et ne permettent pas de déduire une évolution du stock ou du backlog.'}${partialNote ? ` ${partialNote}` : ''}`;
  }

  if (chart.chartId === 'category-distribution') {
    if (findings.some((finding) => finding.includes('Comptes descriptifs non réconciliés'))) {
      return noData('Les comptes des catégories ne se réconcilient pas avec la population filtrée; aucune part ni dominance n’est interprétée.');
    }
    const ordered = [...points].sort((left, right) => right.value - left.value);
    const total = points.reduce((sum, point) => sum + point.value, 0);
    if (ordered.length === 0 || total <= 0) return noData('Aucune catégorie n’est représentée dans la population filtrée.');
    const leading = ordered[0];
    const runnerUp = ordered[1];
    const leadingShare = leading.value / total * 100;
    const leadingText = `${humanizeChartLabel(String(leading.label))} regroupe ${formatFrenchNumber(leading.value)} tickets (${formatFrenchPercent(leadingShare)} des ${formatFrenchNumber(total)} tickets représentés)`;
    const comparison = runnerUp
      ? `, contre ${formatFrenchNumber(runnerUp.value)} (${formatFrenchPercent(runnerUp.value / total * 100)}) pour ${humanizeChartLabel(String(runnerUp.label))}, soit ${formatFrenchNumber(leadingShare - runnerUp.value / total * 100)} point de pourcentage d’écart`
      : '';
    return `${leadingText}${comparison}. Cette répartition décrit des volumes sur la même population; elle n’établit ni cause ni défaut de catégorie et, à elle seule, ne justifie pas une action corrective.`;
  }

  if (chart.chartId === 'resolution-trends') {
    if (points.length === 0) return noData('Aucune durée de résolution mensuelle valide n’est disponible.');
    const series = new Map<string, Array<{ period: string; value: number }>>();
    for (const point of points) {
      const label = String(point.label ?? '');
      const separator = label.lastIndexOf(':');
      if (separator < 0) continue;
      const metric = label.slice(separator + 1).trim().toLocaleLowerCase();
      const items = series.get(metric) ?? [];
      items.push({ period: periodOf(point), value: point.value });
      series.set(metric, items);
    }
    const complete = new Map([...series.entries()].map(([metric, items]) => [
      metric,
      sortByPeriod(items.filter((item) => ![...partialMonths].some((month) => item.period.startsWith(month)))),
    ]));
    const averages = complete.get('average') ?? [];
    const medians = complete.get('median') ?? [];
    const paired = [...averages].reverse().find((average) => medians.some((median) => median.period === average.period));
    const median = paired && medians.find((item) => item.period === paired.period);
    const snapshotTrends = snapshot?.performance.resolutionTrends ?? [];
    const sampleSizes = snapshotTrends.length > 0
      ? snapshotTrends
        .filter((trend) => !partialMonths.has(trend.period))
        .map((trend) => `${trend.period} : N=${formatFrenchNumber(trend.ticketCount)}`)
      : findings.flatMap((finding) => {
        const match = finding.match(/Pour (\d{4}-\d{2}), les séries moyenne et médiane reposent sur (\d+) tickets/);
        return match && !partialMonths.has(match[1]) ? [`${match[1]} : N=${formatFrenchNumber(Number(match[2]))}`] : [];
      });
    const sampleText = sampleSizes.length > 0 ? `Effectifs mensuels avec durée valide : ${sampleSizes.join(' · ')}.` : '';
    if (!paired || !median) {
      const available = [...averages, ...medians].length;
      return `${available === 0 ? 'Les points disponibles ne permettent pas de comparer moyenne et médiane sur une période complète.' : `La comparaison moyenne-médiane n’est disponible que partiellement (${formatFrenchNumber(available)} série(s) exploitable(s)).`} ${sampleText} ${partialFindings.join(' ')}`.trim();
    }
    const difference = paired.value - median.value;
    const divergence = difference > 0
      ? 'la moyenne est supérieure à la médiane, ce qui indique que des durées longues pèsent davantage sur la moyenne, sans que celle-ci représente chaque ticket.'
      : difference < 0
        ? 'la moyenne est inférieure à la médiane; les deux mesures résument donc différemment la distribution, sans décrire chacune la durée de chaque ticket.'
        : 'la moyenne et la médiane coïncident, sans résumer pour autant la durée de chaque ticket.';
    const describeSeries = (label: string, items: Array<{ period: string; value: number }>) => {
      if (items.length === 0) return '';
      const first = items[0];
      const last = items.at(-1)!;
      return items.length === 1
        ? `${label} : ${formatFrenchNumber(first.value)} minutes en ${first.period}`
        : `${label} : de ${formatFrenchNumber(first.value)} minutes en ${first.period} à ${formatFrenchNumber(last.value)} minutes en ${last.period}`;
    };
    const trendDirection = (items: Array<{ period: string; value: number }>) => {
      if (items.length < 2) return null;
      const difference = items.at(-1)!.value - items[0].value;
      return difference > 0 ? 'augmente' : difference < 0 ? 'diminue' : 'reste stable';
    };
    const averageDirection = trendDirection(averages);
    const medianDirection = trendDirection(medians);
    const trendSummary = averageDirection && medianDirection &&
      averageDirection !== medianDirection &&
      averageDirection !== 'reste stable' &&
      medianDirection !== 'reste stable'
      ? `Sur les mois complets comparables, les indicateurs évoluent en sens opposés : la moyenne ${averageDirection}, tandis que la médiane ${medianDirection}; aucune tendance univoque ne peut en être déduite.`
      : averageDirection && medianDirection
        ? `Sur les mois complets comparables, la moyenne ${averageDirection} et la médiane ${medianDirection}; cette évolution descriptive n’établit pas de cause.`
        : '';
    const seriesSummary = [describeSeries('Moyennes mensuelles', averages), describeSeries('médianes mensuelles', medians)]
      .filter(Boolean)
      .join(' · ');
    return `Sur le dernier mois complet comparable (${paired.period}), ${divergence} ${seriesSummary}. ${trendSummary} ${sampleText} ${partialFindings.join(' ')}`.trim();
  }

  if (chart.chartId === 'historical-sla-trends') {
    const eligibleByPeriod = new Map<string, { eligible: number; compliant: number; breached: number }>();
    const snapshotTrends = snapshot?.sla.historicalTrends ?? [];
    if (snapshotTrends.length > 0) {
      for (const trend of snapshotTrends) {
        eligibleByPeriod.set(trend.period, {
          eligible: trend.eligibleCount,
          compliant: trend.compliantCount,
          breached: trend.breachedCount,
        });
      }
    } else {
      for (const finding of findings) {
        const match = finding.match(/Pour (\d{4}-\d{2}), N éligible=(\d+), conformes=(\d+), dépassements=(\d+); conformité=/);
        if (match) eligibleByPeriod.set(match[1], { eligible: Number(match[2]), compliant: Number(match[3]), breached: Number(match[4]) });
      }
    }
    const ordered = sortByPeriod(points
      .filter((point) => ![...partialMonths].some((month) => periodOf(point).startsWith(month)))
      .map((point) => ({ ...point, period: periodOf(point) })));
    const entries = ordered.flatMap((point) => {
      const period = periodOf(point);
      const sample = eligibleByPeriod.get(period);
      return sample && sample.eligible > 0
        ? [{ period, rate: point.value, ...sample }]
        : [];
    });
    const partialText = partialFindings.length > 0
      ? ` ${partialFindings.join(' ')}`
      : '';
    if (entries.length === 0) {
      const zeroDenominator = [...eligibleByPeriod.entries()].some(([, sample]) => sample.eligible === 0);
      return noData(zeroDenominator
        ? 'Aucun taux de conformité ne peut être calculé pour les mois où la population SLA éligible est nulle.'
        : 'Aucun taux historique exploitable avec son dénominateur mensuel n’est disponible.', partialText.trim());
    }
    const first = entries[0];
    const last = entries.at(-1)!;
    const samples = entries.map((item) =>
      `${item.period} : ${formatFrenchNumber(item.eligible)} éligibles (${formatFrenchNumber(item.compliant)} conformes, ${formatFrenchNumber(item.breached)} dépassements)`).join(' · ');
    const breachCountConflict = entries.length > 1 &&
      Math.sign(last.rate - first.rate) !== 0 &&
      Math.sign(last.breached - first.breached) === Math.sign(last.rate - first.rate);
    const conflictText = breachCountConflict
      ? `Les indicateurs divergent : le taux de conformité ${trendWord(first.rate, last.rate)} (${formatFrenchPercent(first.rate)} à ${formatFrenchPercent(last.rate)}) tandis que le nombre brut de dépassements ${trendWord(first.breached, last.breached)} (${formatFrenchNumber(first.breached)} à ${formatFrenchNumber(last.breached)}); l’effectif éligible varie aussi (${formatFrenchNumber(first.eligible)} à ${formatFrenchNumber(last.eligible)}), et le compte brut dépend du volume, donc doit être lu avec son dénominateur.`
      : '';
    const comparison = entries.length > 1
      ? `Entre ${first.period} (${formatFrenchPercent(first.rate)}) et ${last.period} (${formatFrenchPercent(last.rate)}), le taux observé ${trendWord(first.rate, last.rate)}; les populations mensuelles ne sont pas nécessairement comparables`
      : `Pour ${first.period}, le taux observé est de ${formatFrenchPercent(first.rate)}`
    return `${comparison}. Effectifs observés : ${samples}. ${conflictText} Cette évolution décrit les cohortes SLA historiques éligibles et ne suffit pas à démontrer une amélioration ou une dégradation opérationnelle.${partialText}`;
  }

  if (chart.chartId === 'sla-risk-distribution' || chart.chartId === 'sla-risk-probability-buckets') {
    const kind = 'SLA';
    const funnel = getPredictionCoverage(chart, snapshot, kind);
    const label = chart.chartId === 'sla-risk-distribution' ? 'niveaux de risque prédits' : 'intervalles de probabilité prédite';
    if (funnel && !funnel.consistent) {
      return noData('Les effectifs de prédiction ne se réconcilient pas; aucune distribution n’est interprétée.', coverageText(funnel));
    }
    if (points.length === 0 || chart.status === 'INSUFFICIENT_DATA') {
      return chart.status === 'INSUFFICIENT_DATA' || funnel?.succeeded === 0
        ? noData(`Aucune distribution des ${label} n’est interprétable sans prédictions réussies.`, coverageText(funnel))
        : noData(`Aucune donnée exploitable pour les ${label}.`, coverageText(funnel));
    }
    const total = points.reduce((sum, point) => sum + point.value, 0);
    if (funnel && total !== funnel.succeeded) {
      return noData(`La distribution totalise ${formatFrenchNumber(total)} éléments, ce qui ne concorde pas avec les ${formatFrenchNumber(funnel.succeeded)} prédictions réussies; aucune part n’est calculée.`, coverageText(funnel));
    }
    const leading = [...points].sort((left, right) => right.value - left.value)[0];
    const share = total > 0 ? leading.value / total * 100 : null;
    if (chart.chartId === 'sla-risk-probability-buckets') {
      const bucket = String(leading.label).includes('%')
        ? humanizeChartLabel(String(leading.label))
        : `${humanizeChartLabel(String(leading.label))} %`;
      return `${formatFrenchNumber(leading.value)} des ${formatFrenchNumber(total)} scores réussis se concentrent dans la tranche de probabilité ${bucket}${share == null ? '' : ` (${formatFrenchPercent(share)})`}. ${coverageText(funnel)} Cette distribution descriptive des scores ne démontre ni calibration, ni exactitude, ni fréquence réelle de dépassement SLA.`;
    }
    const elevated = points
      .filter((point) => ['eleve', 'high', 'critique', 'critical'].includes(normalizeRiskLabel(String(point.label))))
      .reduce((sum, point) => sum + point.value, 0);
    const normalizedLeading = normalizeRiskLabel(String(leading.label));
    const leadingLabel = humanizeChartLabel(String(leading.label));
    const riskText = `Le niveau de risque le plus fréquent est ${leadingLabel} : ${formatFrenchNumber(leading.value)} prédictions réussies sur ${formatFrenchNumber(total)} (${formatFrenchPercent(leading.value / total * 100)})`;
    const review = elevated > 0
      ? 'Des niveaux Élevé ou Critique figurent dans cette distribution prédictive; ils justifient une vérification proportionnée, pas une escalade automatique ni la conclusion d’un dépassement historique.'
      : normalizedLeading === 'eleve' || normalizedLeading === 'critique'
        ? 'Aucun niveau Élevé ou Critique supplémentaire n’apparaît; ce résultat prédictif ne confirme pas un dépassement historique.'
        : 'Aucun niveau Élevé ou Critique n’apparaît dans cette distribution; elle ne remplace pas la mesure des dépassements historiques.';
    return `${riskText}. ${coverageText(funnel)} ${review}`;
  }

  if (chart.chartId === 'sla-risk-priority-heatmap') {
    const funnel = getPredictionCoverage(chart, snapshot, 'SLA');
    if (funnel && !funnel.consistent) {
      return noData('Les effectifs de prédiction ne se réconcilient pas; aucun taux conditionnel n’est interprété.', coverageText(funnel));
    }
    const snapshotCells = snapshot?.predictiveSla.priorityHeatmap ?? [];
    const prioritiesFromSnapshot = [...new Set(snapshotCells.map((cell) => cell.priority))].map((priority) => {
      const cells = snapshotCells.filter((cell) => cell.priority === priority);
      return {
        priority,
        sample: cells.reduce((sum, cell) => sum + cell.count, 0),
        cells: cells.map((cell) => ({ risk: cell.riskLevel, count: cell.count })),
        lowSample: cells.reduce((sum, cell) => sum + cell.count, 0) < predictiveMinimumPopulation ||
          findings.some((finding) => finding.includes(`Priorité ${priority}`) && finding.includes('Effectif prédictif faible')),
      };
    });
    const prioritiesFromFindings = findings.flatMap((finding) => {
      const withoutSmallSample = finding.replace(/ Effectif prédictif faible.*$/, '').replace(/\.$/, '');
      const match = withoutSmallSample.match(/^Priorité (.*?): N=(\d+) prédictions réussies; comptes\/taux par niveau de risque: (.*)$/);
      if (!match) return [];
      const cells = [...match[3].matchAll(/([^,=]+)=(\d+) \(([\d,.]+) %\)/g)].map((cell) => ({
        risk: cell[1].trim(),
        count: Number(cell[2]),
      }));
      return [{ priority: match[1], sample: Number(match[2]), cells, lowSample: finding.includes('Effectif prédictif faible') }];
    });
    const priorities = prioritiesFromSnapshot.length > 0 ? prioritiesFromSnapshot : prioritiesFromFindings;
    if (priorities.length === 0 || points.length === 0) {
      return noData('Aucun dénominateur positif de prédictions réussies par priorité n’est disponible; aucun taux conditionnel ne peut être calculé.', coverageText(funnel));
    }
    const elevated = priorities.flatMap((priority) => {
      if (priority.sample <= 0) return [];
      const riskCount = priority.cells
        .filter((cell) => ['eleve', 'high', 'critique', 'critical'].includes(normalizeRiskLabel(cell.risk)))
        .reduce((sum, cell) => sum + cell.count, 0);
      return [{ ...priority, riskCount, rate: riskCount / priority.sample * 100 }];
    }).sort((left, right) => right.rate - left.rate);
    if (elevated.length === 0) return noData('Les dénominateurs par priorité sont nuls; aucun taux conditionnel n’est défini.', coverageText(funnel));
    const top = elevated[0];
    const prioritySummaries = elevated
      .map((priority) => `${humanizeChartLabel(priority.priority)} : ${formatFrenchNumber(priority.riskCount)} sur ${formatFrenchNumber(priority.sample)} prédictions réussies (${formatFrenchPercent(priority.rate)})`)
      .join(' · ');
    const smallSampleText = priorities.some((priority) => priority.lowSample)
      ? ' Certaines priorités ont un effectif prédictif faible et appellent une lecture prudente.'
      : '';
    const riskText = top.riskCount > 0
      ? `La part Élevé/Critique la plus forte est observée pour la priorité ${humanizeChartLabel(top.priority)} : ${formatFrenchNumber(top.riskCount)} sur ${formatFrenchNumber(top.sample)} prédictions réussies (${formatFrenchPercent(top.rate)}).`
      : `Aucun niveau Élevé/Critique n’est présent dans les dénominateurs de prédictions réussies par priorité.`;
    return `${riskText} Effectifs par priorité : ${prioritySummaries}. ${coverageText(funnel)} Les pourcentages sont calculés au sein de chaque priorité; ils ne sont pas des nombres de tickets et ne sont comparables qu’avec leurs effectifs respectifs.${smallSampleText} Il s’agit de risques prédits, non de dépassements historiques.`;
  }

  if (chart.chartId === 'satisfaction-real-distribution') {
    const real = snapshot?.satisfaction.real;
    if (real) {
      const expectedCoverage = real.population > 0 ? real.noteCount / real.population * 100 : null;
      const distributionCount = real.distribution.reduce((sum, item) => sum + item.count, 0);
      const invalidCounts = !Number.isInteger(real.population) ||
        !Number.isInteger(real.noteCount) ||
        real.population < 0 ||
        real.noteCount < 0 ||
        real.noteCount > real.population ||
        distributionCount !== real.noteCount;
      const invalidCoverage = expectedCoverage == null
        ? real.coverage != null && real.coverage !== 0
        : real.coverage == null || !Number.isFinite(real.coverage) || Math.abs(real.coverage - expectedCoverage) > 0.2;
      if (invalidCounts || invalidCoverage) {
        return noData('Les comptes de tickets clôturés, de notes enregistrées, de notes manquantes et de couverture ne se réconcilient pas; aucune conclusion de distribution n’est fiable.');
      }
    }
    const coverage = real
      ? {
        notes: real.noteCount,
        eligible: real.population,
        missing: real.population - real.noteCount,
        coverage: real.coverage == null ? 'indisponible' : formatFrenchPercent(real.coverage),
      }
      : parseRealSatisfactionCoverage(chart);
    if (chart.status === 'INSUFFICIENT_DATA' || points.length === 0) {
      if (coverage) {
        return coverage.eligible === 0
          ? noData(`Aucun ticket clôturé éligible ni aucune note enregistrée ne fournit de dénominateur pour cette période (0 éligible, 0 noté; couverture indisponible).`)
          : noData(`${coverage.notes === 1 ? '1 note est enregistrée' : `${formatFrenchNumber(coverage.notes)} notes sont enregistrées`} parmi ${coverage.eligible === 1 ? '1 ticket clôturé éligible' : `${formatFrenchNumber(coverage.eligible)} tickets clôturés éligibles`} (${formatFrenchNumber(coverage.missing)} sans note; couverture ${coverage.coverage}), mais aucune distribution exploitable n’est disponible.`);
      }
      return noData('Aucune note réelle enregistrée n’est disponible pour décrire la population clôturée.');
    }
    const total = points.reduce((sum, point) => sum + point.value, 0);
    if (coverage && total !== coverage.notes) {
      return noData(`La distribution totalise ${formatFrenchNumber(total)} notes et ne concorde pas avec les ${formatFrenchNumber(coverage.notes)} enregistrements valides.`, `${formatFrenchNumber(coverage.eligible)} tickets clôturés sont éligibles; ${formatFrenchNumber(coverage.missing)} n’ont pas de note (couverture ${coverage.coverage}).`);
    }
    const leading = [...points].sort((left, right) => right.value - left.value)[0];
    const summary = coverage
      ? `Sur ${formatFrenchNumber(coverage.eligible)} tickets clôturés éligibles, ${formatFrenchNumber(coverage.notes)} ont une note et ${formatFrenchNumber(coverage.missing)} n’en ont pas (couverture ${coverage.coverage}).`
      : `La distribution porte sur ${formatFrenchNumber(total)} notes réellement enregistrées; le nombre total de tickets clôturés éligibles et la couverture ne sont pas disponibles.`;
    return `${summary} Parmi les notes enregistrées, la note ${humanizeChartLabel(String(leading.label))} est la plus fréquente (${formatFrenchNumber(leading.value)}; ${formatFrenchPercent(leading.value / total * 100)}). Ces valeurs proviennent de Ticket.Note; leur authenticité comme avis client n’est pas vérifiée et leur représentativité de l’ensemble des tickets clôturés n’est pas établie.`;
  }

  if (chart.chartId === 'satisfaction-current-distribution') {
    const funnel = getPredictionCoverage(chart, snapshot, 'Satisfaction');
    if (funnel && !funnel.consistent) {
      return noData('Les effectifs de prédiction ne se réconcilient pas; aucun score n’est interprété.', coverageText(funnel));
    }
    if (points.length === 0 || chart.status === 'INSUFFICIENT_DATA') {
      return noData(`Aucune distribution de scores prédits n’est disponible; ces scores ne sont pas des retours clients enregistrés.`, coverageText(funnel));
    }
    const total = points.reduce((sum, point) => sum + point.value, 0);
    if (funnel && total !== funnel.succeeded) {
      return noData(`La distribution totalise ${formatFrenchNumber(total)} scores et ne concorde pas avec les ${formatFrenchNumber(funnel.succeeded)} prédictions réussies.`, coverageText(funnel));
    }
    const leading = [...points].sort((left, right) => right.value - left.value)[0];
    return `${formatFrenchNumber(leading.value)} des ${formatFrenchNumber(total)} scores de satisfaction prédits se situent dans la modalité ${humanizeChartLabel(String(leading.label))} (${formatFrenchPercent(leading.value / total * 100)}). ${coverageText(funnel)} Ces résultats décrivent les sorties du modèle courant, jamais des notes ou avis réellement enregistrés par les clients.`;
  }

  if (chart.chartId === 'sla-risk-by-category' || chart.chartId === 'sla-risk-by-agent') {
    const isAgent = chart.chartId === 'sla-risk-by-agent';
    const funnel = getPredictionCoverage(chart, snapshot, 'SLA');
    if (funnel && !funnel.consistent) {
      return noData('Les effectifs de prédiction ne se réconcilient pas; aucun taux par groupe n’est interprété.', coverageText(funnel));
    }
    const snapshotGroups = isAgent
      ? snapshot?.predictiveSla.byAgent
      : snapshot?.predictiveSla.byCategory;
    const groupsFromSnapshot = (snapshotGroups ?? [])
      .filter((group) => group.predictedCount > 0 && group.riskRate != null)
      .map((group) => {
        const label = isAgent ? group.agentLabel : group.categoryLabel ?? 'unknown';
        const finding = findings.find((item) => item.includes(`${isAgent ? 'Agent' : 'Catégorie'} ${label}`));
        return {
          label,
          riskCount: group.riskCount,
          sample: group.predictedCount,
          rate: group.riskRate!,
          lowSample: group.predictedCount < predictiveMinimumPopulation || (finding?.includes('N faible') ?? false),
        };
      });
    const groupsFromFindings = findings.flatMap((finding) => {
      const match = finding.match(/^(?:Catégorie|Agent) (.+?): (\d+)\/(\d+) prédictions réussies \(([\d,.]+) %\); SLA éligibles=(\d+), succès=(\d+), échecs=(\d+), couverture=([^.]*)\.(.*)$/);
      if (!match || Number(match[3]) === 0) return [];
      const point = points.find((item) => String(item.label) === match[1]);
      return [{
        label: match[1].trim(),
        riskCount: Number(match[2]),
        sample: Number(match[3]),
        rate: point?.value ?? (Number(match[2]) / Number(match[3]) * 100),
        lowSample: match[9].includes('N faible'),
      }];
    }).sort((left, right) => right.rate - left.rate);
    const groups = groupsFromSnapshot.length > 0 ? groupsFromSnapshot.sort((left, right) => right.rate - left.rate) : groupsFromFindings;
    if (groups.length === 0) {
      const hasZeroDenominator = findings.some((finding) => finding.includes('N réussi=0'));
      return noData(
        hasZeroDenominator
          ? `Aucun groupe ne dispose de prédictions réussies pour calculer un taux conditionnel; le dénominateur nul n’est pas assimilé à un taux de risque nul.`
          : `Aucun taux de risque avec dénominateur valide n’est disponible par ${isAgent ? 'agent' : 'catégorie'}.`,
        [findings.find((finding) => finding.includes('Aucun groupe éligible')) ?? '', coverageText(funnel)].filter(Boolean).join(' '),
      );
    }
    if (groups[0].rate === 0) {
      return `Aucun risque SLA n’est prédit dans les groupes de ${isAgent ? 'agents' : 'catégories'} représentés avec prédictions réussies; aucun écart de risque ne ressort ici. ${coverageText(funnel)} Les taux décrivent uniquement des prédictions courantes et ne prouvent ni conformité historique ni performance ${isAgent ? 'individuelle' : 'de catégorie'}.`;
    }
    const top = groups[0];
    const lowSampleText = groups.some((group) => group.lowSample)
      ? ' Certains groupes ont un faible effectif et leurs taux sont particulièrement incertains.'
      : '';
    const limitation = isAgent
      ? 'Cette comparaison ne permet pas de déduire la performance, la responsabilité, la charge ou la capacité d’un agent.'
      : 'Cette comparaison descriptive ne permet pas d’attribuer une cause ni de conclure à un défaut de catégorie.';
    const groupDescription = isAgent ? 'l’agent' : 'la catégorie';
    return `Le taux prédit le plus élevé concerne ${groupDescription} ${humanizeChartLabel(top.label)} : ${frenchQuantity(top.riskCount, 'ticket')} à risque sur ${frenchQuantity(top.sample, 'prédiction réussie', 'prédictions réussies')} (${formatFrenchPercent(top.rate)}).${lowSampleText} ${coverageText(funnel)} Les taux sont conditionnels aux succès de prédiction et doivent être lus avec chaque dénominateur. ${limitation}`;
  }

  if (chart.chartId === 'workload-by-agent') {
    const workloadAgents = snapshot?.workload.agents;
    if (workloadAgents && workloadAgents.length > 0) {
      return `Les tickets actifs représentent le périmètre courant à la date de référence. Les tickets clôturés appartiennent à la cohorte créée pendant la période historique. Ces deux populations restent distinctes : les clôtures ne s’ajoutent pas aux actifs et leur volume seul ne mesure ni productivité, ni capacité, ni charge active.`;
    }
    if (points.length === 0) return noData('Aucun groupe ne possède de volume actif ou clôturé représenté.');
    return `Les tickets actifs représentent le périmètre courant à la date de référence. Les tickets clôturés appartiennent à la cohorte créée pendant la période historique. Ces deux populations restent distinctes : les clôtures ne s’ajoutent pas aux actifs et leur volume seul ne mesure ni productivité, ni capacité, ni charge active.`;
  }

  return noData('Aucune interprétation intégrée n’est disponible pour cette mesure.');
}

function buildChartNarrativeText(chart: ReportNarrativeChart, snapshot?: ChartNarrativeSnapshot): string {
  const paragraph = buildIntegratedChartNarrative(chart, snapshot);
  if (chart.dataNature !== 'PREDICTED' || !snapshot) return paragraph;

  const isSatisfaction = chart.chartId === 'satisfaction-current-distribution';
  const asOf = isSatisfaction
    ? snapshot.predictiveSatisfaction?.predictiveAsOf
    : snapshot.scopes?.predictiveAsOf ?? snapshot.predictiveSla?.predictiveAsOf;
  const reference = asOf
    ? formatReportDateTime(asOf, snapshot.metadata.timeZone)
    : 'non fournie';
  return `${paragraph} Référence prédictive : ${reference}.`;
}

export type ReportChartNarratives = ReadonlyMap<string, string>;

export function buildReportChartNarratives(report: ReportResponse): ReportChartNarratives {
  const narratives = new Map<string, string>();
  for (const chart of report.narrativeContext.charts) {
    if (narratives.has(chart.chartId)) {
      throw new Error(`Le rapport contient plusieurs graphiques avec l’identifiant ${chart.chartId}.`);
    }
    narratives.set(chart.chartId, buildChartNarrativeText(chart, report));
  }
  return narratives;
}

export function getReportChartNarrative(narratives: ReportChartNarratives, chartId: string): string {
  const narrative = narratives.get(chartId);
  if (narrative === undefined) {
    throw new Error(`Le récit du graphique ${chartId} est absent de l’instantané du rapport.`);
  }
  return narrative;
}

export function reportChartsForSection(report: ReportResponse, sectionId: string): ReportNarrativeChart[] {
  return report.narrativeContext.charts.filter((chart) => getReportChartSection(chart.chartId) === sectionId);
}

export function humanizeScope(scope: string): string {
  const scopes: Record<string, string> = {
    FILTERED_CREATION_POPULATION: 'les tickets créés dans la période sélectionnée',
    CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS: 'les tickets éligibles au signal SLA courant',
    CURRENT_PREDICTED_SATISFACTION_POPULATION: 'les tickets ouverts admissibles à la prédiction de satisfaction',
    VALID_RESOLUTION_POPULATION: 'les tickets clôturés disposant d’une durée valide',
    HISTORICAL_SLA_ELIGIBLE_POPULATION: 'les tickets éligibles au calcul SLA historique',
    FILTERED_CREATION_COHORT_EVENT_FLOWS: 'les événements de création et de clôture des tickets de la cohorte de création filtrée',
    WORKLOAD_ACTIVE_AND_CLOSED_COHORT_SEPARATE: 'les tickets actifs du périmètre filtré et les tickets clôturés de la cohorte, présentés séparément',
    REAL_SATISFACTION_POPULATION: 'les tickets possédant réellement une note de satisfaction',
    CURRENT_PREDICTIVE_REPORT_POPULATION: 'la population courante de prédiction du rapport',
    RECORDED_CLOSED_TICKET_NOTES: 'les tickets clôturés avec une note de satisfaction enregistrée',
    TOPSIS_ELIGIBLE_POPULATION: 'les tickets réellement éligibles au classement TOPSIS',
    REPORT_SNAPSHOT: 'un instantané du rapport',
  };

  return scopes[scope] ?? scope
    .toLowerCase()
    .replaceAll('_', ' ')
    .replace(/(^|\s)\S/g, (letter) => letter.toUpperCase());
}

export function humanizeChartMetric(metric: string): string {
  return ({
    RiskDistribution: 'Distribution du risque SLA',
    ProbabilityBucket: 'Probabilité de risque SLA',
    TicketCount: 'Nombre de tickets',
    RiskCount: 'Tickets à risque',
    RiskRate: 'Taux de risque prédit',
    WithinPriorityRiskRate: 'Part du niveau de risque dans la priorité',
    RecordedHistoricalRating: 'Note historique enregistrée',
    RecordedRating: 'Note enregistrée',
    PredictedRating: 'Satisfaction prédite',
    ComplianceRate: 'Taux de conformité SLA',
    Count: 'Nombre de tickets',
  } as Record<string, string>)[metric] ?? metric;
}

export function humanizeChartLabel(label: string): string {
  return ({
    active: 'Actifs',
    average: 'Moyenne',
    closed: 'Clôturés',
    'closed-cohort': 'Clôturés (cohorte)',
    created: 'Créés',
    median: 'Médiane',
    Low: 'Faible',
    Moderate: 'Modéré',
    Medium: 'Modéré',
    High: 'Élevé',
    Critical: 'Critique',
    Eleve: 'Élevé',
    Modere: 'Modéré',
    TresInsatisfait: 'Très insatisfait',
    TresSatisfait: 'Très satisfait',
  } as Record<string, string>)[label] ?? label;
}

export function humanizeHeatmapLabel(label: string): string {
  const [risk, priority] = label.split(':').map((part) => humanizeChartLabel(part.trim()));
  const priorityLabel = priority === 'Modéré' ? 'Modérée' : priority === 'Élevé' ? 'Élevée' : priority;
  return `le niveau de risque ${risk} à la priorité ${priorityLabel}`;
}

export function humanizeMetricLabel(metric: string): string {
  return ({
    resolution_time: 'Durée de résolution',
    sla_risk_rate: 'Taux de risque SLA courant',
    predictive_sla_high_critical_count: 'Nombre de tickets à risque SLA élevé ou critique',
    predictive_sla_risk_rate: 'Taux de risque SLA courant',
    critical_count: 'Nombre de tickets Critique',
    high_critical_share: 'Part des tickets High/Critical',
    critical_share: 'Part des tickets Critique',
    ActiveTickets: 'Nombre de tickets actifs',
    BacklogRate: 'Taux de backlog',
    TailRatio: 'Ratio de queue de résolution',
    TopCategoryShare: 'Part de la catégorie principale',
    TopCategoryCount: 'Nombre de tickets de la catégorie principale',
    'PredictiveSlaRiskRate + High/Critical count': 'Taux de risque SLA courant + nombre de tickets High/Critical',
    'Critical count + High/Critical share + Critical share': 'Nombre de tickets Critique + part High/Critical',
    'ActiveTickets + BacklogRate': 'Nombre de tickets actifs + taux de backlog',
    'P90 + Median + TailRatio': 'P90 + médiane + ratio de queue',
    'TopCategoryShare + TopCategoryCount': 'Part de la catégorie principale + nombre de tickets concernés',
    SLA_PREDICTED_VERDICT_TRUE: 'Verdict prédit : risque SLA',
  } as Record<string, string>)[metric] ?? metric;
}

export function buildMethodologyContent(report: ReportResponse) {
  const analytical = humanizeScope(report.scopes.analyticsScope);
  const predictive = humanizeScope(report.scopes.predictiveScope);
  const satisfactionPredictive = humanizeScope(report.scopes.satisfactionPredictiveScope || 'CURRENT_PREDICTED_SATISFACTION_POPULATION');
  const reportReference = formatReportDateTime(report.metadata.referenceTime, report.metadata.timeZone);
  const predictiveAsOf = report.scopes.predictiveAsOf
    ? formatReportDateTime(report.scopes.predictiveAsOf, report.metadata.timeZone)
    : null;
  const predictiveReference = predictiveAsOf && predictiveAsOf !== reportReference
    ? ` Les prédictions courantes ont été calculées au ${predictiveAsOf}.`
    : ' Les prédictions courantes partagent cet instant de référence.';
  const realSatisfaction = report.satisfaction.real;
  const satisfactionCoverageLimitation = realSatisfaction.population === 0
    ? 'Aucun ticket clôturé éligible n’est disponible pour mesurer la couverture des notes.'
    : `La population éligible au relevé de satisfaction comprend ${formatFrenchNumber(realSatisfaction.population)} tickets clôturés : ${formatFrenchNumber(realSatisfaction.noteCount)} ont une note valide de 1 à 5 et ${formatFrenchNumber(realSatisfaction.population - realSatisfaction.noteCount)} n’en ont pas.`;
  return {
    introduction: 'Cette section précise les populations couvertes et les limites à retenir pour interpréter le rapport.',
    scope: `Période de création historique : ${formatReportPeriod(report.metadata.from, report.metadata.to, report.metadata.timeZone)}. Cette période définit la population historique : ${analytical}. Les tableaux mensuels de durée de résolution et de SLA peuvent afficher les clôtures de cette cohorte après la fin de sa période de création, regroupées selon leur date de clôture réelle; leurs mois peuvent donc dépasser ceux de la période sélectionnée. Chaque indicateur historique conserve ses propres critères d’éligibilité : les durées portent sur les tickets clôturés avec une durée valide et chaque taux SLA utilise son dénominateur admissible. Les prédictions de risque SLA portent sur ${predictive}; la satisfaction prédite porte séparément sur ${satisfactionPredictive}. Ces populations ne sont ni identiques ni interchangeables. Référence de l’instantané du rapport : ${reportReference} (fuseau ${report.metadata.timeZone}).${predictiveReference}`,
    nature: 'Les données enregistrées concernent les créations, clôtures, notes et SLA historiques. Les notes proviennent du champ Ticket.Note; leur authenticité comme avis client n’est pas vérifiée. Les indicateurs calculés décrivent ces données à partir de taux, moyennes et distributions. Les résultats prédits sont distincts : ils proviennent des modèles courants et ne constituent ni des faits historiques ni des résultats futurs confirmés.',
    mechanisms: 'Les modèles servent à identifier des tickets à examiner. Ils ne confirment ni un dépassement futur, ni une satisfaction future. TOPSIS fournit uniquement un classement relatif d’aide à la revue.',
    limitations: [
      'Les prédictions ne permettent pas d’établir une tendance historique. Leur portée se limite à l’évaluation courante.',
      'La cohorte historique, les tickets admissibles au risque SLA courant et ceux admissibles à la satisfaction prédite peuvent différer. Conséquence : leurs volumes et leurs taux ne doivent pas être comparés comme s’ils décrivaient la même population.',
      satisfactionCoverageLimitation,
      'Les comparaisons portant sur de petits groupes sont moins stables. Conséquence : un taux élevé fondé sur peu de tickets ne constitue pas un classement fiable et doit rester qualifié par son effectif.',
      'La période la plus récente peut être incomplète. Conséquence : elle ne doit pas être assimilée à un mois complet ni utilisée pour conclure à une tendance sans comparaison de périodes complètes comparables.',
      'La distribution des probabilités prédites décrit les scores produits par le modèle, pas leur calibration ni leur exactitude. Conséquence : elle ne prouve ni la fréquence réelle des dépassements ni la qualité prédictive du modèle.',
      'Les écarts et associations présentés sont descriptifs. Conséquence : ils n’établissent pas une cause organisationnelle, la responsabilité d’un agent, sa charge de travail ou la capacité opérationnelle.',
    ],
  };
}
