// Shared drawing constants of the charts. Colours are design tokens (CSS
// variables, so both themes work); every series also differs by dash pattern,
// so colour is never the only carrier of the meaning.
export interface SeriesStyle {
  color: string;
  dash?: string;
  width: number;
}

export const AXIS_TICK = { fill: "var(--muted-foreground)", fontSize: 11 };
export const AXIS_LINE_COLOR = "var(--border)";
export const CHART_MARGIN = { top: 8, right: 16, bottom: 20, left: 8 };
