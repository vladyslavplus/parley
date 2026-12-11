"use client";

import { useTranslations } from "next-intl";
import { useId, type ReactNode } from "react";

import type { SeriesStyle } from "@/features/insights/components/evaluation/chart-style";

export interface LegendItem {
  id: string;
  name: string;
  style: SeriesStyle;
}

export interface ChartTable {
  caption: string;
  head: string[];
  rows: string[][];
}

const LEGEND_SAMPLE_WIDTH = 28;
const LEGEND_SAMPLE_HEIGHT = 8;

function LegendSample({ style }: { style: SeriesStyle }) {
  const middle = LEGEND_SAMPLE_HEIGHT / 2;
  return (
    <svg
      aria-hidden="true"
      width={LEGEND_SAMPLE_WIDTH}
      height={LEGEND_SAMPLE_HEIGHT}
    >
      <line
        x1={0}
        x2={LEGEND_SAMPLE_WIDTH}
        y1={middle}
        y2={middle}
        stroke={style.color}
        strokeWidth={Math.max(style.width, 2)}
        strokeDasharray={style.dash}
      />
    </svg>
  );
}

// A chart with its words around it: a title, a plain description, a legend that
// also shows the dash pattern, an image label that says what the chart shows,
// and the same numbers as a real table behind a toggle. Screen reader and
// keyboard users read the table; sighted users read the chart.
export function ChartFigure({
  title,
  description,
  ariaLabel,
  legend,
  table,
  children,
}: {
  title: string;
  description: string;
  ariaLabel: string;
  legend: LegendItem[];
  table: ChartTable;
  children: ReactNode;
}) {
  const t = useTranslations("insights.scoring.evaluation.charts");
  const headingId = useId();
  return (
    <section
      aria-labelledby={headingId}
      className="rounded-[var(--radius-card)] border border-border bg-background p-4"
    >
      <h2 id={headingId} className="text-sm font-semibold text-foreground">
        {title}
      </h2>
      <p className="mt-0.5 max-w-3xl text-xs text-muted-foreground">
        {description}
      </p>
      <ul className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-xs text-foreground">
        {legend.map((item) => (
          <li key={item.id} className="inline-flex items-center gap-1.5">
            <LegendSample style={item.style} />
            {item.name}
          </li>
        ))}
      </ul>
      <div role="img" aria-label={ariaLabel} className="mt-2 h-72 w-full">
        {children}
      </div>
      <details className="mt-3 text-xs">
        <summary className="w-fit cursor-pointer rounded-sm text-foreground underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
          {t("dataTable")}
        </summary>
        {/* Focusable so a keyboard user can scroll a long table. */}
        <div
          role="region"
          aria-label={table.caption}
          tabIndex={0}
          className="mt-2 max-h-64 overflow-auto rounded-md border border-border focus-visible:outline-2 focus-visible:outline-ring"
        >
          <table className="w-full text-left tabular-nums">
            <caption className="sr-only">{table.caption}</caption>
            <thead className="sticky top-0 bg-muted text-muted-foreground">
              <tr>
                {table.head.map((cell) => (
                  <th
                    key={cell}
                    scope="col"
                    className="px-3 py-1.5 font-medium"
                  >
                    {cell}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {table.rows.map((row) => (
                <tr key={row[0]}>
                  {row.map((cell, index) => (
                    <td key={index} className="px-3 py-1.5">
                      {cell}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </details>
    </section>
  );
}
