import type { SeriesStyle } from "@/components/charts/chart-style";

// How each evaluation chart series is drawn. Colours are design tokens (CSS
// variables, so both themes work); every series also differs by dash pattern,
// so colour is never the only carrier of the meaning.
export const SERIES_STYLES = {
  model: { color: "var(--info)", width: 2.5 },
  random: { color: "var(--muted-foreground)", dash: "4 4", width: 1.5 },
  perfect: { color: "var(--success)", dash: "2 3", width: 2 },
  predicted: { color: "var(--foreground)", width: 2 },
  true: { color: "var(--success)", dash: "5 3", width: 2 },
  observed: { color: "var(--info)", width: 1 },
} as const satisfies Record<string, SeriesStyle>;

// Up to four compared models, in the order they were chosen.
export const COMPARE_STYLES: readonly SeriesStyle[] = [
  { color: "var(--info)", width: 2.5 },
  { color: "var(--warning)", dash: "8 3", width: 2.5 },
  { color: "var(--success)", dash: "2 3", width: 2.5 },
  { color: "var(--foreground)", dash: "8 3 2 3", width: 2.5 },
];

export const SHARE_TICKS_PERCENT = [0, 20, 40, 60, 80, 100];
