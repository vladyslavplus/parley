"use client";

import type { TooltipContentProps } from "recharts";

export interface ChartTooltipRowData {
  id: string;
  color?: string;
  name: string;
  value: string;
}

// One line of a chart tooltip: an optional colour swatch, the series name and
// the formatted value.
export function ChartTooltipRow({ row }: { row: ChartTooltipRowData }) {
  return (
    <li className="flex items-center gap-2">
      {row.color ? (
        <span
          aria-hidden="true"
          className="inline-block h-2 w-2 rounded-full"
          style={{ background: row.color }}
        />
      ) : null}
      <span className="text-muted-foreground">{row.name}</span>
      <span className="ml-auto pl-3">{row.value}</span>
    </li>
  );
}

// The hover and focus bubble of a chart: what the x position is, then one line
// per series with its colour swatch and value. A chart with custom rows can
// format grouped values (for example an estimate and its interval) itself.
export function ChartTooltip({
  active,
  payload,
  label,
  formatLabel,
  formatValue,
  rows,
}: TooltipContentProps & {
  formatLabel: (label: number | string) => string;
  formatValue?: (value: number) => string;
  rows?: (
    payload: NonNullable<TooltipContentProps["payload"]>,
    label: number | string,
  ) => ChartTooltipRowData[];
}) {
  if (!active || !payload) return null;
  const labelText = formatLabel(label ?? "");
  const items: ChartTooltipRowData[] = rows
    ? rows(payload, label ?? "")
    : payload.flatMap((item) =>
        typeof item.value === "number" && formatValue
          ? [
              {
                id: String(item.dataKey),
                color: typeof item.color === "string" ? item.color : undefined,
                name: String(item.name ?? ""),
                value: formatValue(item.value),
              },
            ]
          : [],
      );
  if (items.length === 0) return null;
  return (
    <div className="rounded-[var(--radius-card)] border border-border bg-popover px-3 py-2 text-xs text-popover-foreground shadow-[var(--shadow-floating)]">
      <p className="font-medium">{labelText}</p>
      <ul className="mt-1 space-y-0.5 tabular-nums">
        {items.map((row) => (
          <ChartTooltipRow key={row.id} row={row} />
        ))}
      </ul>
    </div>
  );
}
