"use client";

import type { TooltipContentProps } from "recharts";

// The hover and focus bubble of a chart: what the x position is, then one line
// per series with its colour swatch and value.
export function ChartTooltip({
  active,
  payload,
  label,
  formatLabel,
  formatValue,
}: TooltipContentProps & {
  formatLabel: (label: number | string) => string;
  formatValue: (value: number) => string;
}) {
  if (!active || !payload || payload.length === 0) return null;
  return (
    <div className="rounded-[var(--radius-card)] border border-border bg-popover px-3 py-2 text-xs text-popover-foreground shadow-[var(--shadow-floating)]">
      <p className="font-medium">{formatLabel(label ?? "")}</p>
      <ul className="mt-1 space-y-0.5 tabular-nums">
        {payload.map((item) =>
          typeof item.value === "number" ? (
            <li key={String(item.dataKey)} className="flex items-center gap-2">
              <span
                aria-hidden="true"
                className="inline-block h-2 w-2 rounded-full"
                style={{ background: item.color }}
              />
              <span className="text-muted-foreground">{item.name}</span>
              <span className="ml-auto pl-3">{formatValue(item.value)}</span>
            </li>
          ) : null,
        )}
      </ul>
    </div>
  );
}
