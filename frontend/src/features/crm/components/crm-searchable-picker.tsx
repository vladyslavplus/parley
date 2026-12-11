"use client";

import * as Popover from "@radix-ui/react-popover";
import { Check, ChevronsUpDown, type LucideIcon } from "lucide-react";
import {
  useEffect,
  useId,
  useRef,
  useState,
  type KeyboardEvent,
  type ReactNode,
} from "react";

import { TableProgressBar } from "@/components/data-table/table-progress-bar";
import { PICKER_TRIGGER } from "@/components/ui/input";
import { PickerSearch } from "@/components/ui/picker-search";
import { LIMITS } from "@/constants/limits";
import { cn } from "@/lib/utils";

interface PickerItem {
  id: string;
}

export interface PickerOptionsArgs<T, C> {
  query: string;
  open: boolean;
  value: string | null;
  /** Last item the picker resolved or the user picked, kept across list refreshes. */
  known: T | null;
  context: C;
}

export interface PickerOptions<T> {
  items: T[];
  isFetching: boolean;
  /** The item the current `value` resolves to, or null when unknown. */
  selected: T | null;
}

interface PickerLabels {
  searchPlaceholder: string;
  clearSearch: string;
  listLabel: string;
  loading: string;
  empty: string;
  resultsCount: (count: number) => string;
}

interface Props<T extends PickerItem, C> {
  value?: string | null;
  onChange: (id: string | null, item: T | null) => void;
  useOptions: (args: PickerOptionsArgs<T, C>) => PickerOptions<T>;
  context: C;
  renderOption: (item: T) => ReactNode;
  /** Trigger text for the current selection; null shows the placeholder. */
  renderValue: (selected: T | null) => ReactNode;
  /** Shown as the first option; selecting it clears the value. */
  clearOption?: ReactNode;
  /** `always` shows the empty text for any empty result; `withQuery` only after a search. */
  emptyPolicy: "always" | "withQuery";
  labels: PickerLabels;
  placeholder: string;
  ariaLabel: string;
  icon?: LucideIcon;
  variant?: "control" | "inline";
  /** Text colour for an inline trigger that shows a selection. */
  inlineValueClassName?: string;
  disabled?: boolean;
  className?: string;
  contentClassName: string;
  listClassName: string;
}

const INLINE_TRIGGER =
  "inline-flex items-center gap-1.5 rounded-[var(--radius-control)] px-1.5 py-0.5 text-xs font-medium text-left transition-colors hover:bg-muted/80 focus-visible:outline-2 focus-visible:outline-ring cursor-pointer group";
const INLINE_EMPTY_VALUE = "text-muted-foreground/80 italic";
const OPTION_BASE =
  "flex w-full items-center justify-between rounded-[var(--radius-control)] px-2 py-1.5 text-xs hover:bg-muted cursor-pointer transition-colors";

export function SearchablePicker<T extends PickerItem, C>({
  value,
  onChange,
  useOptions,
  context,
  renderOption,
  renderValue,
  clearOption,
  emptyPolicy,
  labels,
  placeholder,
  ariaLabel,
  icon: Icon,
  variant = "control",
  inlineValueClassName = "text-foreground",
  disabled = false,
  className,
  contentClassName,
  listClassName,
}: Props<T, C>) {
  const listboxId = useId();

  const [open, setOpen] = useState(false);
  const [searchInput, setSearchInput] = useState("");
  const [debouncedQ, setDebouncedQ] = useState("");
  const [prevDebouncedQ, setPrevDebouncedQ] = useState("");
  const [activeIndex, setActiveIndex] = useState(0);
  const [known, setKnown] = useState<T | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);

  if (debouncedQ !== prevDebouncedQ) {
    setPrevDebouncedQ(debouncedQ);
    setActiveIndex(0);
  }

  useEffect(() => {
    const timer = setTimeout(() => {
      setDebouncedQ(searchInput.trim());
    }, LIMITS.searchDebounceMs);

    return () => clearTimeout(timer);
  }, [searchInput]);

  const { items, isFetching, selected } = useOptions({
    query: debouncedQ,
    open,
    value: value ?? null,
    known,
    context,
  });

  if (selected && known?.id !== selected.id) {
    setKnown(selected);
  }

  const valueNode = renderValue(selected) ?? null;
  const hasValue = valueNode !== null;

  const clearOffset = clearOption !== undefined ? 1 : 0;
  const totalOptions = items.length + clearOffset;

  const activeOptionId =
    clearOffset === 1 && activeIndex === 0
      ? `${listboxId}-option-clear`
      : items[activeIndex - clearOffset]
        ? `${listboxId}-option-${items[activeIndex - clearOffset].id}`
        : undefined;

  function handleSelect(id: string | null, item: T | null) {
    setKnown(item);
    onChange(id, item);
    setOpen(false);
    setSearchInput("");
  }

  function handleKeyDown(e: KeyboardEvent) {
    if (totalOptions === 0) {
      if (e.key === "Escape") {
        e.preventDefault();
        setOpen(false);
      }
      return;
    }
    if (e.key === "ArrowDown") {
      e.preventDefault();
      setActiveIndex((prev) => (prev + 1) % totalOptions);
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      setActiveIndex((prev) => (prev - 1 + totalOptions) % totalOptions);
    } else if (e.key === "Enter") {
      e.preventDefault();
      if (clearOffset === 1 && activeIndex === 0) {
        handleSelect(null, null);
      } else {
        const item = items[activeIndex - clearOffset];
        if (item) handleSelect(item.id, item);
      }
    } else if (e.key === "Escape") {
      e.preventDefault();
      setOpen(false);
    }
  }

  if (disabled) {
    return (
      <span className={cn("text-xs text-muted-foreground", className)}>
        {valueNode ?? placeholder}
      </span>
    );
  }

  const liveRegionStatus = isFetching
    ? labels.loading
    : items.length === 0 && debouncedQ
      ? labels.empty
      : labels.resultsCount(items.length);

  const showEmpty =
    items.length === 0 &&
    !isFetching &&
    (emptyPolicy === "always" || debouncedQ !== "");

  return (
    <Popover.Root open={open} onOpenChange={setOpen}>
      <Popover.Trigger asChild>
        <button
          type="button"
          aria-expanded={open}
          aria-haspopup="listbox"
          aria-controls={open ? listboxId : undefined}
          aria-label={ariaLabel}
          className={
            variant === "inline"
              ? cn(
                  INLINE_TRIGGER,
                  hasValue ? inlineValueClassName : INLINE_EMPTY_VALUE,
                  className,
                )
              : cn(PICKER_TRIGGER, className)
          }
        >
          {variant === "inline" ? (
            <>
              <span className="truncate">{valueNode ?? placeholder}</span>
              <ChevronsUpDown className="h-3 w-3 text-muted-foreground/60 opacity-0 group-hover:opacity-100 transition-opacity shrink-0" />
            </>
          ) : (
            <>
              {Icon && (
                <Icon className="h-4 w-4 shrink-0 text-muted-foreground" />
              )}
              <span
                className={cn(
                  "min-w-0 flex-1 truncate text-left",
                  !hasValue && "text-muted-foreground",
                )}
              >
                {valueNode ?? placeholder}
              </span>
              <ChevronsUpDown className="h-3.5 w-3.5 text-muted-foreground shrink-0 opacity-70" />
            </>
          )}
        </button>
      </Popover.Trigger>

      <Popover.Portal>
        <Popover.Content
          align="start"
          sideOffset={4}
          onKeyDown={handleKeyDown}
          className={cn(
            "z-50 w-[var(--radix-popover-trigger-width)] rounded-[var(--radius-card)] border border-border bg-card p-1 text-foreground shadow-floating outline-none relative overflow-hidden",
            contentClassName,
          )}
        >
          <TableProgressBar active={isFetching} />

          <div className="sr-only" role="status" aria-live="polite">
            {liveRegionStatus}
          </div>

          <PickerSearch
            inputRef={inputRef}
            autoFocus
            role="combobox"
            aria-expanded={open}
            aria-haspopup="listbox"
            aria-controls={listboxId}
            aria-activedescendant={activeOptionId}
            aria-autocomplete="list"
            aria-label={labels.searchPlaceholder}
            value={searchInput}
            onValueChange={setSearchInput}
            placeholder={labels.searchPlaceholder}
            clearLabel={labels.clearSearch}
          />

          <div
            id={listboxId}
            role="listbox"
            aria-label={labels.listLabel}
            data-max-visible-rows={LIMITS.comboboxMaxVisibleRows}
            className={cn("overflow-y-auto p-1 space-y-0.5", listClassName)}
          >
            {clearOption !== undefined && (
              <button
                id={`${listboxId}-option-clear`}
                role="option"
                aria-selected={!value}
                type="button"
                onClick={() => handleSelect(null, null)}
                className={cn(
                  "flex w-full items-center justify-between rounded-[var(--radius-control)] px-2 py-1.5 text-xs text-muted-foreground hover:bg-muted hover:text-foreground cursor-pointer transition-colors",
                  activeIndex === 0 && "bg-muted text-foreground",
                )}
              >
                {clearOption}
                {!value && (
                  <Check className="h-3.5 w-3.5 text-primary shrink-0" />
                )}
              </button>
            )}

            {showEmpty && (
              <div className="py-3 px-2 text-center text-xs text-muted-foreground">
                {labels.empty}
              </div>
            )}

            {items.map((item, idx) => {
              const isSelected = item.id === value;
              const isHighlighted = activeIndex === idx + clearOffset;

              return (
                <button
                  key={item.id}
                  id={`${listboxId}-option-${item.id}`}
                  role="option"
                  aria-selected={isSelected}
                  type="button"
                  onClick={() => handleSelect(item.id, item)}
                  className={cn(
                    OPTION_BASE,
                    "text-foreground text-left",
                    isHighlighted && "bg-muted",
                  )}
                >
                  {renderOption(item)}
                  {isSelected && (
                    <Check className="h-3.5 w-3.5 text-primary shrink-0 ml-1" />
                  )}
                </button>
              );
            })}
          </div>
        </Popover.Content>
      </Popover.Portal>
    </Popover.Root>
  );
}
