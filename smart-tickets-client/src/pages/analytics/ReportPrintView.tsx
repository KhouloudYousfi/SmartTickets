import { ReportNarrativeChart, ReportResponse } from '../../types/report';
import { getReportChartKind, getReportChartSeriesColors } from './chartSemantics';
import { chartSeriesColors } from '../../components/analytics/chartOptions';
import { buildMethodologyContent, buildPredictedSatisfactionMetricItems, composeNarrativeParagraphs, formatClosureRateSummary, formatFrenchNumber, formatFrenchPercent, formatFrenchTopsisScore, formatReportDateTime, formatReportPeriod, getReportChartNarrative, humanizeChartLabel, humanizeChartMetric, reportChartsForSection } from './narrativePresentation';
import type { ReportChartNarratives } from './narrativePresentation';
import { getEmptyActionPlanMessage, getFindingEvidence } from './reportUtils';

const sections = [
  ['executive-summary', 'Résumé exécutif'], ['activity', 'Activité'], ['resolution-time', 'Temps de résolution'],
  ['historical-sla', 'SLA historique'], ['current-sla-intelligence', 'SLA courant et risques prédits'],
  ['real-satisfaction-notes', 'Notes historiques enregistrées'], ['predicted-satisfaction', 'Satisfaction prédite'],
  ['workload', 'Répartition des tickets clôturés par agent'], ['topsis', 'TOPSIS'], ['findings-recommendations', 'Constats et recommandations'],
  ['action-plan', 'Plan de revue'], ['methodology-limitations', 'Méthodologie et limites'],
] as const;

function isTechnicalNarrativeParagraph(value: string) {
  const normalized = value.toLocaleLowerCase();
  return normalized.includes('action(s) proviennent de recommandations canoniques')
    || normalized.includes('recommandation(s) sont reliées à des constats publiés')
    || normalized.includes('action(s) opérationnelle(s) autorisée(s) sont publiées')
    || normalized.includes('observation(s) analytique(s) sont présentées')
    || normalized.includes('aucune conclusion publiable pour cette population')
    || normalized.includes('evidence ids')
    || normalized.includes('activetickets=')
    || normalized.includes('closedticketsinfilteredcreationcohort')
    || normalized.includes('canonical');
}

function displayPrintChartTitle(chart: ReportNarrativeChart) {
  return chart.chartId === 'workload-by-agent'
    ? 'Répartition des tickets clôturés par agent'
    : chart.title;
}

function printChartAxisTitle(chart: ReportNarrativeChart) {
  if (chart.unit === '%') return '%';
  if (chart.unit === 'minutes') return 'Minutes';
  if (chart.unit === 'tickets') return 'Tickets';
  return chart.unit;
}

const allowedPrintReviewFindingTypes = new Set([
  'RESOLUTION_TAIL',
  'HISTORICAL_SLA_DEGRADATION',
  'CURRENT_SLA_RISK',
]);

function sanitizePrintReportText(value?: string): string | undefined {
  if (!value) return undefined;
  if (/Revue humaine suggérée|Cela ne constitue pas une action métier approuvée|action métier approuvée|non normative|BD-[0-9]+|Pour approfondir ce constat|Revue proposée/i.test(value)) {
    return undefined;
  }
  return value
    .replace(/\bdossiers\b/gi, 'tickets')
    .replace(/\bDossiers\b/g, 'Tickets')
    .replace(/\s{2,}/g, ' ')
    .trim();
}

function alertPopulationText(alert: ReportResponse['alerts'][number]) {
  const population = formatFrenchNumber(alert.affectedPopulation);
  return alert.id === 'ALERT_PREDICTION_FAILURES'
    ? `Échecs de prédiction constatés : ${population}.`
    : `Population concernée : ${population} ticket(s).`;
}

function splitSeriesLabel(rawLabel: string) {
  const text = rawLabel ?? '';
  const separatorIndex = text.lastIndexOf(':');
  if (separatorIndex === -1) {
    return { baseLabel: text, series: 'value' };
  }

  return {
    baseLabel: text.slice(0, separatorIndex).trim(),
    series: text.slice(separatorIndex + 1).trim().toLowerCase(),
  };
}

function escapeSvgText(value: string) {
  return value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
}

function PrintSvgChart({ chart, narrative }: { chart: ReportNarrativeChart; narrative: string }) {
  const seriesMap = new Map<string, { label: string; values: Array<{ label: string; value: number }> }>();
  const labels = new Set<string>();

  for (const point of chart.dataPoints) {
    const { baseLabel, series } = splitSeriesLabel(String(point.label ?? ''));
    const key = series && series !== 'value' ? series : chart.metric;
    labels.add(baseLabel || String(point.label ?? ''));
    const metricLabel = humanizeChartMetric(key);
    const existing = seriesMap.get(key) ?? { label: metricLabel === key ? humanizeChartLabel(key) : metricLabel, values: [] };
    existing.values.push({ label: humanizeChartLabel(baseLabel || String(point.label ?? '')), value: point.value });
    seriesMap.set(key, existing);
  }

  const orderedLabels = [...labels];

  const chartKind = getReportChartKind(chart.chartId);
  const isSlaRiskChart = chart.chartId === 'sla-risk-by-agent' || chart.chartId === 'sla-risk-by-category';
  const isAgentChart = chart.chartId.includes('by-agent');
  const shouldRotateLabels = isAgentChart || (isSlaRiskChart ? orderedLabels.length > 10 : orderedLabels.length > 12);

  if (chart.dataPoints.length === 0) {
    return <div className="report-chart print-chart mt-4 break-inside-avoid" data-chart-id={chart.chartId}>
      <div className="mb-2 text-[10pt] font-semibold text-[#332B24]">{displayPrintChartTitle(chart)}</div>
      <p className="text-[9pt]">Aucune valeur exploitable n’est disponible pour tracer ce graphique.</p>
      <p data-chart-narrative className="report-chart-narrative mt-2 text-[9pt] leading-5">{narrative}</p>
    </div>;
  }

  const width = 720;
  const height = isSlaRiskChart ? orderedLabels.length > 10 ? 560 : 400 : shouldRotateLabels ? 360 : 310;
  const left = 54;
  const right = 18;
  const top = 24;
  const bottom = isAgentChart && !isSlaRiskChart ? 110 : isSlaRiskChart ? orderedLabels.length > 10 ? 155 : 64 : shouldRotateLabels ? 76 : 58;
  const plotWidth = width - left - right;
  const plotHeight = height - top - bottom;
  const maxValue = Math.max(1, ...chart.dataPoints.map((point) => point.value));
  const colors = chartSeriesColors;
  const seriesColors = [...seriesMap.keys()].map((key, index) =>
    getReportChartSeriesColors(chart.chartId, key)?.borderColor ?? colors[index % colors.length]);
  const x = (index: number) => left + (orderedLabels.length <= 1 ? plotWidth / 2 : index * plotWidth / (orderedLabels.length - 1));
  const y = (value: number) => top + plotHeight - value / maxValue * plotHeight;
  const svgContent = chartKind === 'line'
    ? [...seriesMap.values()].map((series, seriesIndex) => {
      const points = orderedLabels.map((label, index) => {
        const value = series.values.find((entry) => entry.label === label)?.value;
        return value == null ? '' : `${x(index)},${y(value)}`;
      }).filter(Boolean).join(' ');
      return `<polyline fill="none" stroke="${seriesColors[seriesIndex]}" stroke-width="3" points="${points}"/>${points.split(' ').map((point) => { const [px, py] = point.split(','); return `<circle cx="${px}" cy="${py}" r="3" fill="${seriesColors[seriesIndex]}"/>`; }).join('')}`;
    }).join('')
    : isSlaRiskChart
      ? [...seriesMap.values()].flatMap((series, seriesIndex) => series.values.map((entry, entryIndex) => {
        const groupWidth = plotWidth / Math.max(1, orderedLabels.length);
        const barWidth = Math.max(8, groupWidth / Math.max(1, seriesMap.size) - 6);
        const barX = left + entryIndex * groupWidth + seriesIndex * (barWidth + 4) + 4;
        const barY = y(entry.value);
        const labelX = barX + barWidth / 2;
        const labelY = height - (orderedLabels.length > 10 ? 112 : 22);
        const label = escapeSvgText(humanizeChartLabel(orderedLabels[entryIndex] ?? entry.label));
        const labelSvg = shouldRotateLabels
          ? `<text x="${labelX}" y="${labelY}" text-anchor="end" transform="rotate(-45 ${labelX} ${labelY})" font-size="${orderedLabels.length > 10 ? 8 : 9}" fill="#5E544A">${label}</text>`
          : `<text x="${labelX}" y="${labelY}" text-anchor="middle" font-size="9" fill="#5E544A">${label}</text>`;
        return `<rect x="${barX}" y="${barY}" width="${barWidth}" height="${top + plotHeight - barY}" fill="${seriesColors[seriesIndex]}"/>${labelSvg}`;
        })).join('')
        : [...seriesMap.values()].flatMap((series, seriesIndex) => series.values.map((entry) => {
      const groupWidth = plotWidth / Math.max(1, orderedLabels.length);
      const barWidth = Math.max(8, groupWidth / Math.max(1, seriesMap.size) - 6);
      const labelIndex = Math.max(0, orderedLabels.findIndex((label) => humanizeChartLabel(label) === entry.label));
      const barX = left + labelIndex * groupWidth + seriesIndex * (barWidth + 4) + 4;
      const barY = y(entry.value);
      return `<rect x="${barX}" y="${barY}" width="${barWidth}" height="${top + plotHeight - barY}" fill="${seriesColors[seriesIndex]}"/>`;
      })).join('');
  const labelStep = isAgentChart ? 1 : Math.max(1, Math.ceil(orderedLabels.length / 12));
  const labelsSvg = isSlaRiskChart
    ? ''
    : orderedLabels.map((label, index) => {
    if (index % labelStep !== 0 && index !== orderedLabels.length - 1) return '';
    const labelX = x(index);
    const labelY = height - (shouldRotateLabels ? 22 : 10);
    const text = escapeSvgText(humanizeChartLabel(label));
    return shouldRotateLabels
      ? `<text x="${labelX}" y="${labelY}" text-anchor="end" transform="rotate(-45 ${labelX} ${labelY})" font-size="${isAgentChart && orderedLabels.length > 12 ? 7 : 9}" fill="#5E544A">${text}</text>`
      : `<text x="${labelX}" y="${labelY}" text-anchor="middle" font-size="9" fill="#5E544A">${text}</text>`;
    }).join('');
  const legendSvg = [...seriesMap.values()].map((series, index) => `<text x="${left + index * 130}" y="14" font-size="10" fill="${seriesColors[index]}">${escapeSvgText(series.label)}</text>`).join('');
  const axisSvg = [0, 0.25, 0.5, 0.75, 1].map((ratio) => {
    const yPosition = top + plotHeight - ratio * plotHeight;
    const value = maxValue * ratio;
    return `<line x1="${left}" y1="${yPosition}" x2="${width - right}" y2="${yPosition}" stroke="#c8b9a8" stroke-dasharray="3 4"/><text x="${left - 7}" y="${yPosition + 4}" text-anchor="end" font-size="10" fill="#5E544A">${escapeSvgText(formatFrenchNumber(value))}</text>`;
  }).join('');
  const axisTitle = printChartAxisTitle(chart);
  const axisTitleSvg = axisTitle
    ? `<text x="16" y="${top + plotHeight / 2}" transform="rotate(-90 16 ${top + plotHeight / 2})" text-anchor="middle" font-size="10" fill="#5E544A">${escapeSvgText(axisTitle)}</text>`
    : '';
  const svg = `<svg class="print-chart-svg" viewBox="0 0 ${width} ${height}" role="img" aria-label="${escapeSvgText(displayPrintChartTitle(chart))}">${axisTitleSvg}${axisSvg}<line x1="${left}" y1="${top}" x2="${left}" y2="${top + plotHeight}" stroke="#9E8874"/><line x1="${left}" y1="${top + plotHeight}" x2="${width - right}" y2="${top + plotHeight}" stroke="#9E8874"/>${svgContent}${labelsSvg}${legendSvg}</svg>`;
  return <div className={`report-chart print-chart mt-4 break-inside-avoid ${isSlaRiskChart ? 'report-sla-risk-chart' : ''} ${chart.chartId === 'sla-risk-by-agent' ? 'report-sla-risk-agent-chart' : ''}`} data-chart-id={chart.chartId}>
    <div className="mb-2 text-[10pt] font-semibold text-[#332B24]">{displayPrintChartTitle(chart)}</div>
    {chartKind === 'matrix' ? (
      <div className="overflow-hidden border border-[#c8b9a8] text-[9pt]">
        <table className="w-full border-collapse">
          <thead><tr><th className="border border-[#c8b9a8] p-1 text-left">Risque</th>{[...new Set(chart.dataPoints.map((point) => humanizeChartLabel(String(point.label).split(':')[1] || '')))].filter(Boolean).map((column) => <th key={column} className="border border-[#c8b9a8] p-1 text-center">{column}</th>)}</tr></thead>
          <tbody>{[...new Set(chart.dataPoints.map((point) => humanizeChartLabel(String(point.label).split(':')[0])))].map((row) => <tr key={row}>
            <td className="border border-[#c8b9a8] p-1 font-semibold">{row}</td>
            {[...new Set(chart.dataPoints.map((point) => humanizeChartLabel(String(point.label).split(':')[1] || '')))].filter(Boolean).map((column) => {
              const value = chart.dataPoints.find((point) => humanizeChartLabel(String(point.label).split(':')[0]) === row && humanizeChartLabel(String(point.label).split(':')[1] || '') === column)?.value;
              return <td key={`${row}-${column}`} className="border border-[#c8b9a8] p-1 text-center">{value == null ? '—' : formatFrenchPercent(value)}</td>;
            })}
          </tr>)}</tbody>
        </table>
      </div>
    ) : <div className="report-chart-svg"><div dangerouslySetInnerHTML={{ __html: svg }} /></div>}
    <p data-chart-narrative className="report-chart-narrative mt-2 text-[9pt] leading-5">{narrative}</p>
  </div>;
}

function PrintTable({ report, id }: { report: ReportResponse; id: string }) {
  if (id === 'activity') return report.activity.trends.length === 0 ? <p className="report-callout">Aucune série de tendance d’activité n’est fournie par l’API pour cette période.</p> : <table className="mt-4 w-full text-left text-xs"><thead><tr><th>Période</th><th>Créations du mois</th><th>Clôtures du mois</th></tr></thead><tbody>{report.activity.trends.map((item) => <tr key={item.period}><td>{item.period}</td><td>{formatFrenchNumber(item.createdCount)}</td><td>{formatFrenchNumber(item.closedCount)}</td></tr>)}</tbody></table>;
  if (id === 'workload') return report.workload.agents.length === 0 ? null : <table className="mt-4 w-full text-left text-xs"><thead><tr><th>Agent / groupe</th><th>Actifs (périmètre)</th><th>Clôturés (cohorte)</th></tr></thead><tbody>{report.workload.agents.map((item) => <tr key={`${item.agentId}-${item.label}`}><td>{item.label}</td><td>{formatFrenchNumber(item.activeTickets)}</td><td>{formatFrenchNumber(item.closedTickets)}</td></tr>)}</tbody></table>;
  if (id === 'historical-sla') return report.sla.historicalTrends.length === 0 ? <p className="report-callout">Aucune série de tendance SLA historique n’est fournie par l’API.</p> : <table className="mt-4 w-full text-left text-xs"><thead><tr><th>Période</th><th>Éligibles</th><th>Conformes</th><th>Dépassements</th><th>Conformité</th></tr></thead><tbody>{report.sla.historicalTrends.map((item) => <tr key={item.period}><td>{item.period}</td><td>{formatFrenchNumber(item.eligibleCount)}</td><td>{formatFrenchNumber(item.compliantCount)}</td><td>{formatFrenchNumber(item.breachedCount)}</td><td>{item.complianceRate == null ? '—' : formatFrenchPercent(item.complianceRate)}</td></tr>)}</tbody></table>;
  if (id === 'current-sla-intelligence') return report.predictiveSla.riskTickets.length === 0 ? <p className="report-callout">Aucun ticket n’est renvoyé dans la liste de risques SLA courants.</p> : <table className="mt-4 w-full text-left text-xs"><thead><tr><th>Ticket</th><th>Agent</th><th>Priorité</th><th>Probabilité</th><th>Risque</th></tr></thead><tbody>{report.predictiveSla.riskTickets.map((item) => <tr key={item.ticketId}><td>#{item.ticketId} · {item.title}</td><td>{item.agent}</td><td>{item.priority}</td><td>{formatFrenchPercent(item.probability * 100)}</td><td>{item.riskLevel}</td></tr>)}</tbody></table>;
  if (id === 'topsis') return <>
    <PrintMetricGrid items={[
      ['Population évaluée', formatFrenchNumber(report.topsis.totalPopulation)],
      ['Éligibles TOPSIS', formatFrenchNumber(report.topsis.eligibleForRanking)],
      ['Exclus', formatFrenchNumber(report.topsis.excludedCount)],
      ...(report.topsis.exclusions.estimatedDurationUnavailable > 0
        ? [['Durée estimée indisponible', formatFrenchNumber(report.topsis.exclusions.estimatedDurationUnavailable)] as [string, string]]
        : []),
    ]} />
    {report.topsis.rankings.length === 0
      ? <p className="report-callout">Aucun ticket n’est classé dans la population éligible.</p>
      : <table className="mt-4 w-full text-left text-xs"><thead><tr><th>Rang</th><th>Ticket</th><th>Priorité</th><th>Score</th></tr></thead><tbody>{report.topsis.rankings.map((item) => <tr key={item.ticketId}><td>{item.rank}</td><td>#{item.ticketId} · {item.title}</td><td>{item.priority}</td><td>{formatFrenchTopsisScore(item.proximityCoefficient)}</td></tr>)}</tbody></table>}
    {report.topsis.unrankedTickets.length > 0 && <div className="report-callout mt-4">
      <strong>Tickets non classés</strong>
      <p>La durée estimée étant indisponible, aucun rang ni score TOPSIS n’est attribué à ces tickets.</p>
      <table className="mt-2 w-full text-left text-xs"><thead><tr><th>Ticket</th><th>Client</th><th>Priorité</th><th>Motif</th></tr></thead><tbody>{report.topsis.unrankedTickets.map((item) => <tr key={item.ticketId}><td>#{item.ticketId} · {item.title}</td><td>{item.client}</td><td>{item.priority}</td><td>{item.reason}</td></tr>)}</tbody></table>
    </div>}
  </>;
  return null;
}

function PrintMetricGrid({ items }: { items: [string, string][] }) {
  if (items.length === 0) return null;
  return <dl className="report-metric-grid mt-4 grid grid-cols-2 gap-3 break-inside-avoid md:grid-cols-4">
    {items.map(([label, value]) => <div key={label} data-report-metric={label} className="report-metric-card min-w-0 border border-gray-300 p-2">
      <dt className="text-[8pt] font-semibold uppercase tracking-wide text-slate-500">{label}</dt>
      <dd className="report-metric-value mt-1 text-[13pt] font-semibold">{value}</dd>
    </div>)}
  </dl>;
}

function sectionAvailabilityMessage(status?: string) {
  if (status === 'PARTIAL') return 'Données partiellement disponibles pour cette section.';
  if (status === 'INSUFFICIENT_DATA') return 'Données insuffisantes pour produire une analyse fiable dans cette section.';
  if (status === 'NOT_AVAILABLE') return 'Les données nécessaires à cette section ne sont pas disponibles dans le périmètre courant.';
  return null;
}

function ReportDataSummary({ id, report, hasCharts }: { id: string; report: ReportResponse; hasCharts: boolean }) {
  const unavailable = hasCharts
    ? null
    : <p className="report-callout"><strong>Données non disponibles</strong><span> Aucune valeur n’est calculée ou substituée pour cette section.</span></p>;
  if (id === 'executive-summary') {
    if (report.kpis.totalTickets === 0) return unavailable;
    const closure = report.kpis.items.find((item) => item.key === 'ClosureRate');
    const closedBeforeEnd = closure?.numerator ?? null;
    const lateClosures = closedBeforeEnd == null ? null : report.kpis.closedTickets - closedBeforeEnd;
    const creationPeriod = formatReportPeriod(report.metadata.from, report.metadata.to, report.metadata.timeZone);
    return <div className="report-callout"><strong>Indicateurs observés</strong><p>{formatFrenchNumber(report.kpis.totalTickets)} tickets créés dans la période · {formatFrenchNumber(report.kpis.closedTickets)} clôturés à date{report.kpis.activeTickets > 0 ? ` · ${formatFrenchNumber(report.kpis.activeTickets)} actifs à date` : ''} · clôture avant fin de période : {formatClosureRateSummary(report)}.</p>{lateClosures != null && lateClosures > 0 && <p>{formatFrenchNumber(lateClosures)} tickets supplémentaires ont été clôturés après la fin de la période de création historique; ils appartiennent à la cohorte créée sur la période du {creationPeriod}.</p>}</div>;
  }
  if (id === 'activity') return report.kpis.totalTickets === 0 ? unavailable : <div className="report-callout"><strong>OBSERVÉ · Activité HelpDesk</strong><p>{formatFrenchNumber(report.kpis.totalTickets)} tickets créés dans la période · {formatFrenchNumber(report.kpis.closedTickets)} clôturés à date{report.kpis.activeTickets > 0 ? ` · ${formatFrenchNumber(report.kpis.activeTickets)} actifs à date` : ''}. Le taux de clôture avant la fin de période est calculé séparément : {formatClosureRateSummary(report)}.</p></div>;
  if (id === 'resolution-time') return report.resolution.closedCount === 0 ? unavailable : <div className="report-callout"><strong>OBSERVÉ · Résolution</strong><p>Durées valides : {formatFrenchNumber(report.resolution.validDurationCount)} · moyenne : {report.resolution.averageMinutes == null ? '—' : `${formatFrenchNumber(report.resolution.averageMinutes)} min`} · médiane : {report.resolution.medianMinutes == null ? '—' : `${formatFrenchNumber(report.resolution.medianMinutes)} min`} · P90 : {report.resolution.p90Minutes == null ? '—' : `${formatFrenchNumber(report.resolution.p90Minutes)} min`}.</p></div>;
  if (id === 'historical-sla') return report.sla.totalEligibleTickets === 0 ? unavailable : <div className="report-callout"><strong>OBSERVÉ · SLA historique</strong><p>{formatFrenchNumber(report.sla.totalEligibleTickets)} tickets éligibles · {formatFrenchNumber(report.sla.compliantCount)} conformes · {formatFrenchNumber(report.sla.breachedCount)} dépassements · conformité {report.sla.complianceRate == null ? '—' : formatFrenchPercent(report.sla.complianceRate)}. Ces valeurs sont historiques.</p></div>;
  if (id === 'current-sla-intelligence') return <div className="report-callout"><strong>PRÉDICTION · Risque SLA actuel</strong><p>{formatFrenchNumber(report.predictiveSla.populationTotal)} tickets dans le périmètre de prédiction · {formatFrenchNumber(report.predictiveSla.populationEligible)} éligibles · {formatFrenchNumber(report.predictiveSla.predictionsSucceeded)} prédictions réussies · {formatFrenchNumber(report.predictiveSla.riskCount)} verdicts positifs · {report.predictiveSla.riskRate == null ? 'taux indisponible' : formatFrenchPercent(report.predictiveSla.riskRate)} · évaluation au {report.predictiveSla.predictiveAsOf ? formatReportDateTime(report.predictiveSla.predictiveAsOf, report.metadata.timeZone) : 'date de référence non disponible'}.</p></div>;
  if (id === 'real-satisfaction-notes') {
    const missing = Math.max(0, report.satisfaction.real.population - report.satisfaction.real.noteCount);
    return <div className="report-callout"><strong>OBSERVÉ · Notes enregistrées</strong><p>{formatFrenchNumber(report.satisfaction.real.noteCount)} notes valides sur {formatFrenchNumber(report.satisfaction.real.population)} tickets clôturés éligibles · {formatFrenchNumber(missing)} sans note · couverture {report.satisfaction.real.coverage == null ? '—' : formatFrenchPercent(report.satisfaction.real.coverage)}. Source : Ticket.Note (notes valides de 1 à 5).</p>{report.satisfaction.real.distribution.length > 0 && <p>{report.satisfaction.real.distribution.map((item) => `${item.note}/5 : ${formatFrenchNumber(item.count)}`).join(' · ')}</p>}<p>La provenance de ces valeurs comme avis clients authentiques n’est pas vérifiée; leur représentativité de l’ensemble des tickets clôturés n’est pas établie.</p></div>;
  }
  if (id === 'predicted-satisfaction') return <div className="report-callout"><strong>PRÉDICTION · Satisfaction actuelle</strong>{report.predictiveSatisfaction.predictionsSucceeded === 0 && <p>{formatFrenchNumber(report.predictiveSatisfaction.predictionsSucceeded)} prédiction réussie sur {formatFrenchNumber(report.predictiveSatisfaction.populationEligible)} tickets éligibles · {formatFrenchNumber(report.predictiveSatisfaction.predictionsFailed)} échecs · couverture {report.predictiveSatisfaction.coverage == null ? '—' : formatFrenchPercent(report.predictiveSatisfaction.coverage)}.</p>}<p>Référence prédictive : {report.predictiveSatisfaction.predictiveAsOf ? formatReportDateTime(report.predictiveSatisfaction.predictiveAsOf, report.metadata.timeZone) : 'non fournie'}. Les scores prédits ne sont pas des notes enregistrées par les clients; l’éligibilité est indépendante de celle du SLA.</p></div>;
  if (id === 'workload') {
    const agents = report.workload.agents.length;
    const active = report.workload.agents.reduce((sum, item) => sum + item.activeTickets, 0);
    const closed = report.workload.agents.reduce((sum, item) => sum + item.closedTickets, 0);
    return <div className="report-callout"><strong>OBSERVÉ · Volumes par agent</strong><p>{formatFrenchNumber(agents)} {agents === 1 ? 'agent en scope' : 'agents en scope'} · {formatFrenchNumber(active)} tickets actifs du périmètre filtré; {formatFrenchNumber(closed)} tickets clôturés dans la cohorte de création filtrée. Ces populations sont affichées séparément, sans total ni part combinés.</p></div>;
  }
  if (id === 'topsis') return report.topsis.rankings.length === 0 ? <div className="report-callout"><strong>Classement TOPSIS</strong><p>Aucun classement n’est présenté.</p></div> : <div className="report-callout"><strong>Classement TOPSIS</strong><p>Tickets classés présentés : {formatFrenchNumber(report.topsis.rankings.length)}.</p><p>Le classement aide à identifier les tickets à examiner, sans établir une cause.</p></div>;
  return null;
}

export function ReportPrintView({ report, chartNarratives }: { report: ReportResponse; chartNarratives: ReportChartNarratives }) {
  const blocks = report.narrativeContext.narrativeBlocks;
  const sectionIds: Record<string, string[]> = {
    'executive-summary': ['executive-summary'],
    activity: ['activity'],
    'resolution-time': ['resolution-time', 'performance'],
    'historical-sla': ['historical-sla'],
    'current-sla-intelligence': ['current-sla-intelligence', 'sla-intelligence'],
    'real-satisfaction-notes': ['real-satisfaction-notes', 'satisfaction-real'],
    'predicted-satisfaction': ['predicted-satisfaction', 'satisfaction-predicted'],
    workload: ['workload'],
    topsis: ['topsis'],
    'findings-recommendations': ['findings-recommendations', 'recommendations'],
    'action-plan': ['action-plan'],
    'methodology-limitations': ['methodology-limitations', 'methodology', 'limitations'],
  };
  return <article className="report-print-document hidden bg-white text-[#332B24] print:block print:text-[10.5pt]">
    <div className="report-print-page-background" aria-hidden="true" />
    <img className="report-print-background" src="/report-interior-reference.png" alt="" aria-hidden="true" />
    <section className="report-cover">
      <div className="report-brand-row"><img src="/Logo_ITANIS.png" alt="ITANIS" /></div>
      <div className="report-cover-content">
        <p className="report-eyebrow">ITANIS</p>
        <p className="report-cover-company">I T A n y S o l u t i o n .</p>
        <h1><img className="report-cover-wordmark" src="/smart-tickets-logo-fond-sombre.png" alt="SMART TICKETS" /></h1>
        <h2>Rapport Décisionnel Intelligent</h2>
        <p className="report-cover-subtitle">Performance HelpDesk, analyse prédictive et aide à la décision</p>
        <div className="report-cover-rule" />
        <dl className="report-cover-meta"><div><dt>Date</dt><dd>{formatReportDateTime(report.metadata.generatedAt, report.metadata.timeZone)}</dd></div></dl>
      </div>
    </section>
    <section className="report-toc">
      <p className="report-eyebrow"><img className="report-toc-wordmark" src="/smart-tickets-logo-fond-clair.png" alt="SMART TICKETS" /></p><h1>Sommaire</h1>
      <ol>{sections.map(([id, title], index) => <li key={id}><a href={`#report-section-${id}`}><span>{String(index + 1).padStart(2, '0')}</span><strong>{title}</strong></a></li>)}</ol>
    </section>
    <div className="report-interior">
      {sections.map(([id, title], index) => {
        const acceptedIds = sectionIds[id];
        const sectionBlocks = blocks.filter((block) => acceptedIds.includes(block.sectionId));
        const sectionCharts = reportChartsForSection(report, id);
        const primaryBlocks = sectionBlocks.filter((block) => block.templateId === 'SECTION_ANALYSIS');
        const narrativeBlocks = id === 'methodology-limitations'
          ? []
          : id === 'findings-recommendations'
          ? sectionBlocks.filter((block) => block.templateId !== 'FINDING_DETAIL')
          : primaryBlocks.length > 0 ? primaryBlocks : sectionBlocks;
        const paragraphs = composeNarrativeParagraphs(narrativeBlocks).filter((paragraph) => !isTechnicalNarrativeParagraph(paragraph));
        const sectionStatus = (report.narrativeContext.sections ?? []).find((section) => acceptedIds.includes(section.sectionId))?.status;
        return <section id={`report-section-${id}`} key={id} className={`report-section report-section-${id}`}>
          <h2><span>{String(index + 1).padStart(2, '0')}</span>{title}</h2>
          <div className="report-narrative">{paragraphs.map((paragraph, paragraphIndex) => <p key={`${id}-${paragraphIndex}`}>{paragraph}</p>)}</div>
          {sectionAvailabilityMessage(sectionStatus) && <p role="status" className="report-callout"><strong>Disponibilité des données :</strong> {sectionAvailabilityMessage(sectionStatus)}</p>}
          <ReportDataSummary id={id} report={report} hasCharts={sectionCharts.length > 0} />
          {id === 'predicted-satisfaction' && sectionCharts.length > 0 && report.predictiveSatisfaction.predictionsSucceeded === 0 && <p role="status" className="report-callout">Aucune prédiction de satisfaction réussie n’est disponible pour cette population.</p>}
          {id === 'predicted-satisfaction' && report.predictiveSatisfaction.predictionsSucceeded > 0 && <PrintMetricGrid items={buildPredictedSatisfactionMetricItems(report.predictiveSatisfaction)} />}
          {id === 'executive-summary' && <div className="report-alert-panel">
            <h3>Alertes importantes</h3>
            {report.alerts.length === 0
              ? <p>Aucune alerte n’est disponible pour cette population.</p>
              : report.alerts.slice(0, 3).map((alert) => {
                const reason = sanitizePrintReportText(alert.reason);
                const action = alert.id === 'ALERT_PREDICTIVE_SLA_RISK'
                  ? undefined
                  : sanitizePrintReportText(alert.recommendedAction);
                return <article className="report-item" key={alert.id}>
                  <h4>{alert.title} · {alert.dataNature === 'OBSERVED' ? 'OBSERVÉ' : 'PRÉDICTION'}</h4>
                  <p>{sanitizePrintReportText(alert.message)}</p>
                  {reason && <p>{reason}</p>}
                  <p>{alertPopulationText(alert)}</p>
                  {action && <p><strong>À examiner :</strong> {action}</p>}
                </article>;
              })}
          </div>}
          {id === 'findings-recommendations' && <div className="report-findings-list">
            <p className="report-intro">Constats observés. Seuls les éléments identifiés comme utile à une revue sont proposés ci-dessous.</p>
            {report.findings.map((finding) => {
              const blockedRecommendations = (report.policyBlockedRecommendations ?? []).filter((item) => item.findingId === finding.id);
              return <article className="report-item" key={finding.id}>
                <h3>{finding.title || 'Constat analytique'}</h3>
                <p>{sanitizePrintReportText(finding.statement)}</p>
                <p>{sanitizePrintReportText(getFindingEvidence(finding, report))}</p>
                {finding.interpretation && <p>{sanitizePrintReportText(finding.interpretation)}</p>}
                {blockedRecommendations.map((blocked) => <p key={blocked.id} className="report-recommendation">
                  Le constat descriptif reste disponible.
                </p>)}
              </article>;
            })}
            <div className="report-recommendations-list">
              <h3>Recommandations de revue</h3>
              {report.canonicalRecommendations
                .filter((item) => {
                  const finding = report.findings.find((candidate) => candidate.id === item.findingId);
                  return finding && allowedPrintReviewFindingTypes.has(finding.findingType);
                })
                .map((item) => {
                  const action = sanitizePrintReportText(item.action);
                  if (!action) return null;
                  return <article className="report-item" key={item.id}>
                    <p><strong>Éléments à examiner :</strong> {action}</p>
                    {item.evidence && <p><strong>Mesures à l’appui :</strong> {item.evidence}</p>}
                  </article>;
                })}
            </div>
          </div>}
          {id === 'action-plan' && <>
            {(() => {
              const actionPlan = report.canonicalActionPlan.filter((item) => {
                const finding = report.findings.find((candidate) => candidate.id === item.findingId);
                return finding && allowedPrintReviewFindingTypes.has(finding.findingType);
              }).filter((item) => sanitizePrintReportText(item.recommendedAction) && sanitizePrintReportText(item.objective));
              return actionPlan.length > 0
              ? <div className="report-review-plan">{actionPlan.map((item, index) => {
                return <article className="report-review-card" key={item.id}>
                  <p className="report-review-number">Étape {index + 1}</p>
                  <dl>
                    {!item.recommendationId && <div><dt>Étape de revue</dt><dd>{sanitizePrintReportText(item.recommendedAction)}</dd></div>}
                    <div><dt>Objectif d’analyse</dt><dd>{sanitizePrintReportText(item.objective)}</dd></div>
                  </dl>
                </article>;
              })}</div>
              : <p role="status">{getEmptyActionPlanMessage(report)}</p>;
            })()}
          </>}
          {id === 'methodology-limitations' && <div className="report-methodology">{(() => { const content = buildMethodologyContent(report); return <><p>{content.introduction}</p><h3>12.1 Périmètre des données</h3><p>{content.scope}</p><h3>12.2 Nature des informations</h3><p>{content.nature}</p><h3>12.3 Modèles et mécanismes d’aide à la décision</h3><p>{content.mechanisms}</p><h3>12.4 Limitations et conséquences d’interprétation</h3>{content.limitations.map((item) => <p key={item}>{item}</p>)}</>; })()}</div>}
          {sectionCharts.map((chart) => <PrintSvgChart key={chart.chartId} chart={chart} narrative={getReportChartNarrative(chartNarratives, chart.chartId)} />)}
          <PrintTable report={report} id={id} />
        </section>;
      })}
    </div>
  </article>;
}
