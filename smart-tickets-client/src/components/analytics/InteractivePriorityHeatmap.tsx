import { useMemo, useState } from 'react';
import { useTheme } from '../../contexts/ThemeContext';

export interface HeatmapRow {
  key: string;
  label: string;
}

export interface HeatmapCell {
  rowKey: string;
  columnKey: string;
  count: number;
  share?: number;
}

interface InteractivePriorityHeatmapProps {
  rows: HeatmapRow[];
  columns: HeatmapRow[];
  cells: HeatmapCell[];
  rowLabel: string;
  emptyMessage?: string;
}

export default function InteractivePriorityHeatmap({
  rows,
  columns,
  cells,
  rowLabel,
  emptyMessage = 'Aucune donnée disponible.',
}: InteractivePriorityHeatmapProps) {
  const { theme } = useTheme();
  const [selected, setSelected] = useState<{ row: HeatmapRow; column: HeatmapRow } | null>(null);
  const counts = useMemo(() => {
    const map = new Map<string, number>();
    cells.forEach((cell) => map.set(`${cell.rowKey}|${cell.columnKey}`, Number.isFinite(cell.count) ? cell.count : 0));
    return map;
  }, [cells]);
  const max = Math.max(1, ...Array.from(counts.values()));
  const selectedDetails = selected
    ? cells.find((cell) => cell.rowKey === selected.row.key && cell.columnKey === selected.column.key)
    : undefined;
  const selectedCount = selected
    ? counts.get(`${selected.row.key}|${selected.column.key}`) ?? 0
    : 0;
  const selectedShare = selectedDetails?.share;

  if (rows.length === 0 || columns.length === 0) {
    return <div className="flex h-full items-center justify-center text-sm text-gray-500">{emptyMessage}</div>;
  }

  return (
    <div className="flex h-full min-h-0 flex-col gap-2">
      <div className="min-h-0 flex-1 overflow-x-auto">
        <div
          className="grid h-full min-w-[420px] gap-1 text-xs"
          style={{ gridTemplateColumns: `minmax(100px, 1.2fr) repeat(${columns.length}, minmax(52px, 1fr))` }}
        >
          <div className="flex items-end px-2 pb-1 text-gray-500">{rowLabel}</div>
          {columns.map((column) => <div key={column.key} className="flex items-end justify-center px-1 pb-1 text-center text-gray-300">{column.label}</div>)}
          {rows.map((row, rowIndex) => (
            <div key={row.key} className="contents">
              <div className="flex min-h-10 items-center rounded-lg bg-white/[0.03] px-2 text-gray-300">{row.label}</div>
              {columns.map((column, columnIndex) => {
                const count = counts.get(`${row.key}|${column.key}`) ?? 0;
                const cellIndex = rowIndex * columns.length + columnIndex;
                const selectedCell = selected?.row.key === row.key && selected.column.key === column.key;
                const intensity = max > 0 ? count / max : 0;
                const backgroundColor = theme === 'light'
                  ? count === 0
                    ? '#eee5d9'
                    : intensity >= 0.67
                      ? '#e9b18f'
                      : intensity >= 0.34
                        ? '#f0cdb5'
                        : '#f6e2d1'
                  : count === 0
                    ? '#28231f'
                    : intensity >= 0.67
                      ? '#f05a28'
                      : intensity >= 0.34
                        ? '#a93613'
                        : '#54200f';
                const foregroundColor = theme === 'light' || intensity >= 0.67
                  ? '#514233'
                  : '#f5e9dd';
                return (
                  <button
                    key={`${row.key}-${column.key}`}
                    type="button"
                    aria-label={`${row.label}, ${column.label}: ${count}`}
                    aria-pressed={selectedCell}
                    onClick={() => setSelected({ row, column })}
                    className={`heatmap-cell-reveal flex min-h-10 items-center justify-center rounded-lg border text-sm font-semibold transition-colors duration-200 hover:border-orange-500 ${selectedCell ? 'border-orange-500 ring-2 ring-orange-500/40' : 'border-white/5'}`}
                    style={{
                      backgroundColor,
                      color: foregroundColor,
                      borderColor: selectedCell ? undefined : 'var(--theme-border)',
                      animationDelay: `${cellIndex * 45}ms`,
                    }}
                    title={`${row.label} · ${column.label} · ${count} ticket(s)`}
                  >
                    {count}
                  </button>
                );
              })}
            </div>
          ))}
        </div>
      </div>
      <p className="min-h-5 shrink-0 text-center text-xs text-gray-300 transition-all duration-300" aria-live="polite">
        {selected
          ? `Sélection : ${selected.row.label} · ${selected.column.label} — ${selectedCount} ticket(s)${selectedShare == null ? '' : ` · ${selectedShare.toLocaleString('fr-FR', { maximumFractionDigits: 1 })}%`}.`
          : 'Sélectionnez une cellule pour afficher son volume.'}
      </p>
    </div>
  );
}
