import { useLayoutEffect, useMemo, useRef, useState } from 'react';
import type { PointerEvent as ReactPointerEvent } from 'react';
import type { ChartData, ChartOptions } from 'chart.js';
import { Line } from 'react-chartjs-2';
import { chartSeriesColors } from './chartOptions';

type PeriodUnit = 'week' | 'month' | 'quarter' | 'year';

interface TimelineChartProps {
  data: ChartData<'line'>;
  options: ChartOptions<'line'>;
  label: string;
  periodUnit?: PeriodUnit;
}

interface TimelinePreset {
  label: string;
  count: number;
}

function maximumWindowSize(unit: PeriodUnit): number {
  if (unit === 'week') return 52;
  if (unit === 'quarter') return 4;
  if (unit === 'year') return 1;
  return 12;
}

function formatTimelineLabel(value: string): string {
  const monthMatch = /^(\d{4})-(0[1-9]|1[0-2])$/.exec(value);
  if (monthMatch) {
    const [, year, month] = monthMatch;
    return new Intl.DateTimeFormat('fr-FR', {
      month: 'short',
      year: 'numeric',
      timeZone: 'UTC',
    }).format(new Date(Date.UTC(Number(year), Number(month) - 1, 1)));
  }

  const weekMatch = /^(\d{4})-W(\d{2})$/.exec(value);
  if (weekMatch) return `Sem. ${Number(weekMatch[2])} · ${weekMatch[1]}`;

  const quarterMatch = /^(\d{4})-Q([1-4])$/.exec(value);
  if (quarterMatch) return `T${quarterMatch[2]} · ${quarterMatch[1]}`;

  return value;
}

function pointValue(value: unknown): number | null {
  if (typeof value === 'number' && Number.isFinite(value)) return value;
  if (typeof value === 'object' && value !== null && 'y' in value) {
    const y = value.y;
    return typeof y === 'number' && Number.isFinite(y) ? y : null;
  }
  return null;
}

function timelinePresets(unit: PeriodUnit): TimelinePreset[] {
  if (unit === 'week') {
    return [
      { label: '1 sem.', count: 1 },
      { label: '1 mois', count: 4 },
      { label: '3 mois', count: 13 },
      { label: '6 mois', count: 26 },
      { label: '1 an', count: 52 },
    ];
  }
  if (unit === 'year') {
    return [
      { label: '1 an', count: 1 },
    ];
  }
  if (unit === 'quarter') {
    return [
      { label: '1 trim.', count: 1 },
      { label: '1 an', count: 4 },
    ];
  }
  return [
    { label: '1 mois', count: 1 },
    { label: '3 mois', count: 3 },
    { label: '6 mois', count: 6 },
    { label: '1 an', count: 12 },
  ];
}

export default function TimelineChart({
  data,
  options,
  label,
  periodUnit = 'month',
}: TimelineChartProps) {
  const labels = useMemo(
    () => (data.labels ?? []).map((value) => formatTimelineLabel(String(value))),
    [data.labels],
  );
  const labelCount = labels.length;
  const labelsKey = labels.join('\u0000');
  const maxWindowSize = maximumWindowSize(periodUnit);
  const initialEnd = Math.max(0, labelCount - 1);
  const [range, setRange] = useState({
    start: Math.max(0, initialEnd - maxWindowSize + 1),
    end: initialEnd,
  });
  const dragState = useRef<{ pointerId: number; clientX: number; start: number; end: number } | null>(null);
  const presets = timelinePresets(periodUnit);
  const lastIndex = Math.max(0, labelCount - 1);
  const start = Math.max(0, Math.min(range.start, lastIndex));
  const end = Math.max(start, Math.min(range.end, lastIndex));
  const visibleData = useMemo<ChartData<'line'>>(() => ({
    ...data,
    labels,
  }), [data, labels]);
  const visibleOptions = useMemo<ChartOptions<'line'>>(() => ({
    ...options,
    scales: {
      ...options.scales,
      x: {
        ...options.scales?.x,
        min: start,
        max: end,
      },
    },
  }), [end, options, start]);
  const navigator = useMemo(() => {
    const valuesBySeries = data.datasets.slice(0, 5).map((dataset) => dataset.data.map(pointValue));
    const allValues = valuesBySeries.flatMap((values) => values.filter((value): value is number => value !== null));
    const minimum = allValues.length ? Math.min(...allValues) : 0;
    const maximum = allValues.length ? Math.max(...allValues) : 1;
    const spread = maximum - minimum || 1;

    return valuesBySeries.map((values, seriesIndex) => {
      let drawing = false;
      const path = values.map((value, index) => {
        if (value === null) {
          drawing = false;
          return '';
        }
        const x = labelCount <= 1 ? 0 : (index / lastIndex) * 100;
        const y = 28 - ((value - minimum) / spread) * 22;
        const command = drawing ? 'L' : 'M';
        drawing = true;
        return `${command}${x.toFixed(2)},${y.toFixed(2)}`;
      }).filter(Boolean).join(' ');
      const borderColor = data.datasets[seriesIndex]?.borderColor;
      return {
        path,
        color: typeof borderColor === 'string'
          ? borderColor
          : chartSeriesColors[seriesIndex % chartSeriesColors.length],
      };
    });
  }, [data.datasets, labelCount, lastIndex]);
  const startPercent = lastIndex === 0 ? 0 : (start / lastIndex) * 100;
  const endPercent = lastIndex === 0 ? 100 : (end / lastIndex) * 100;
  const activePreset = [...presets].reverse().find(({ count }) => {
    const presetStart = count == null ? 0 : Math.max(0, labelCount - count);
    return start === presetStart && end === lastIndex;
  })?.label;

  useLayoutEffect(() => {
    const nextEnd = Math.max(0, labelCount - 1);
    setRange({
      start: Math.max(0, nextEnd - maxWindowSize + 1),
      end: nextEnd,
    });
  }, [labelCount, labelsKey, maxWindowSize]);

  const selectPreset = (pointCount: number) => {
    setRange({
      start: Math.max(0, labelCount - Math.min(pointCount, maxWindowSize)),
      end: lastIndex,
    });
  };

  const beginRangeDrag = (event: ReactPointerEvent<HTMLDivElement>) => {
    event.preventDefault();
    event.currentTarget.setPointerCapture?.(event.pointerId);
    dragState.current = {
      pointerId: event.pointerId,
      clientX: event.clientX,
      start,
      end,
    };
  };
  const moveRange = (event: ReactPointerEvent<HTMLDivElement>) => {
    const drag = dragState.current;
    if (!drag || drag.pointerId !== event.pointerId) return;
    const width = event.currentTarget.parentElement?.getBoundingClientRect().width ?? 0;
    if (width <= 0 || lastIndex <= 0) return;
    const delta = Math.round(((event.clientX - drag.clientX) / width) * lastIndex);
    const windowSize = drag.end - drag.start;
    const nextStart = Math.max(0, Math.min(lastIndex - windowSize, drag.start + delta));
    setRange({ start: nextStart, end: nextStart + windowSize });
  };
  const endRangeDrag = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (dragState.current?.pointerId === event.pointerId) dragState.current = null;
  };

  return (
    <div className="flex h-full min-h-0 flex-col gap-2" data-testid="timeline-range-chart" data-start-index={start} data-end-index={end}>
      <div className="min-h-0 flex-1">
        <Line data={visibleData} options={visibleOptions} updateMode="none" />
      </div>
      {labelCount > 1 && (
        <div className="timeline-navigator shrink-0" aria-label={`Période du graphique ${label}`}>
          <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
            <span className="min-w-0 truncate text-[11px] text-gray-400">
              {label} · {labels[start]} — {labels[end]}
            </span>
            <div className="flex flex-wrap gap-1" role="group" aria-label={`Plage ${label}`}>
              {presets.map(({ label: presetLabel, count }) => {
                const active = presetLabel === activePreset;
                return (
                  <button
                    type="button"
                    key={presetLabel}
                    onClick={() => selectPreset(count)}
                    aria-pressed={active}
                    className={`rounded-md border px-2 py-1 text-[10px] font-medium transition-colors ${
                      active
                        ? 'border-[#f05a28] bg-[#2b160f] text-white'
                        : 'border-white/10 bg-white/[0.03] text-gray-400 hover:border-[#f05a28] hover:text-primary'
                    }`}
                  >
                    {presetLabel}
                  </button>
                );
              })}
            </div>
          </div>
          <div className="timeline-navigator-track">
            <svg className="timeline-navigator-overview" viewBox="0 0 100 32" preserveAspectRatio="none" aria-hidden="true">
              <rect x="0" y="0" width="100" height="32" fill="var(--theme-elevated)" />
              {navigator.map(({ path, color }, index) => (
                <path key={`${color}-${index}`} d={path} fill="none" stroke={color} strokeWidth="1.25" vectorEffect="non-scaling-stroke" />
              ))}
              <rect x="0" y="0" width={`${startPercent}%`} height="32" fill="var(--theme-chart-mask)" />
              <rect x={`${endPercent}%`} y="0" width={`${100 - endPercent}%`} height="32" fill="var(--theme-chart-mask)" />
              <rect
                x={`${startPercent}%`}
                y="1"
                width={`${Math.max(0, endPercent - startPercent)}%`}
                height="30"
                fill="none"
                stroke="#f05a28"
                strokeWidth=".5"
              />
            </svg>
            <div
              aria-hidden="true"
              className="timeline-navigator-selection"
              style={{ left: `${startPercent}%`, width: `${Math.max(0, endPercent - startPercent)}%` }}
              onPointerDown={beginRangeDrag}
              onPointerMove={moveRange}
              onPointerUp={endRangeDrag}
              onPointerCancel={endRangeDrag}
            />
            <input
              type="range"
              aria-label={`Début de période ${label}`}
              aria-valuetext={labels[start]}
              min={Math.max(0, end - maxWindowSize + 1)}
              max={lastIndex}
              value={start}
              onChange={(event) => setRange((current) => ({
                start: Math.max(Math.max(0, current.end - maxWindowSize + 1), Math.min(Number(event.target.value), current.end - 1)),
                end: current.end,
              }))}
              className="timeline-navigator-range timeline-navigator-range-start"
            />
            <input
              type="range"
              aria-label={`Fin de période ${label}`}
              aria-valuetext={labels[end]}
              min={0}
              max={Math.min(lastIndex, start + maxWindowSize - 1)}
              value={end}
              onChange={(event) => setRange((current) => ({
                start: current.start,
                end: Math.max(Number(event.target.value), current.start + 1),
              }))}
              className="timeline-navigator-range timeline-navigator-range-end"
            />
          </div>
        </div>
      )}
    </div>
  );
}
