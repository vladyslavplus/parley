"use client";

import { useTranslations } from "next-intl";
import { Input } from "@/components/ui/input";

interface Props {
  from: string;
  to: string;
  onChange: (range: { from: string; to: string }) => void;
}

// Two calendar days of the display time zone. Picking a start after the end
// (or an end before the start) moves the other day along, so the range stays valid.
export function OrderDateRangeFilter({ from, to, onChange }: Props) {
  const t = useTranslations("crm.orders");

  return (
    <div className="flex items-center gap-1.5">
      <Input
        type="date"
        aria-label={t("filters.from")}
        value={from}
        max={to || undefined}
        onChange={(e) => {
          const nextFrom = e.target.value;
          onChange({
            from: nextFrom,
            to: nextFrom && to && nextFrom > to ? nextFrom : to,
          });
        }}
        className="w-auto text-xs bg-background px-2"
      />
      <span className="text-xs text-muted-foreground">—</span>
      <Input
        type="date"
        aria-label={t("filters.to")}
        value={to}
        min={from || undefined}
        onChange={(e) => {
          const nextTo = e.target.value;
          onChange({
            from: nextTo && from && nextTo < from ? nextTo : from,
            to: nextTo,
          });
        }}
        className="w-auto text-xs bg-background px-2"
      />
    </div>
  );
}
