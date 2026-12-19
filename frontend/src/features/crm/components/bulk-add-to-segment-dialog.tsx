"use client";

import { Check, Loader2, Search } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState, type SyntheticEvent } from "react";

import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Modal, ModalFooter } from "@/components/ui/modal";
import { LIMITS } from "@/constants/limits";
import { useDebouncedValue } from "@/features/campaigns/hooks/use-debounced-value";
import { useSegments } from "@/features/campaigns/hooks/use-library";
import { isUnsettledWrite } from "@/features/orders/lib/unsettled-write";
import { describeError, toApiError } from "@/lib/errors";
import { AttemptKey } from "@/lib/idempotency/attempt-key";
import { cn } from "@/lib/utils";

const SEGMENT_FORM_ID = "bulk-add-to-segment-form";

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  selectedCount: number;
  onSubmit: (
    segmentId: string,
    segmentName: string,
    idempotencyKey: string,
  ) => Promise<void>;
}

// Pick one saved segment for the selected contacts. Mounted only while open.
export function BulkAddToSegmentDialog({
  open,
  onOpenChange,
  selectedCount,
  onSubmit,
}: Props) {
  const t = useTranslations("crm.bulk");
  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={t("addToSegmentDialogTitle")}
      description={t("addToSegmentDialogDescription", {
        count: selectedCount,
      })}
      size="sm"
    >
      {open ? <BulkAddToSegmentForm onSubmit={onSubmit} /> : null}
    </Modal>
  );
}

interface SegmentOption {
  id: string;
  name: string;
}

function BulkAddToSegmentForm({
  onSubmit,
}: {
  onSubmit: (
    segmentId: string,
    segmentName: string,
    idempotencyKey: string,
  ) => Promise<void>;
}) {
  const t = useTranslations("crm.bulk");
  const tErrors = useTranslations("errors.kinds");
  const [search, setSearch] = useState("");
  const debouncedSearch = useDebouncedValue(search, LIMITS.searchDebounceMs);
  const trimmedSearch = debouncedSearch.trim();
  const segmentsQuery = useSegments({
    q:
      trimmedSearch.length >= LIMITS.searchMinQueryLength
        ? trimmedSearch
        : undefined,
    limit: LIMITS.crmLookupLimit,
  });
  const segments = segmentsQuery.data?.items ?? [];
  const [selectedSegment, setSelectedSegment] = useState<SegmentOption | null>(
    null,
  );
  const [pending, setPending] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [attempt] = useState(() => new AttemptKey());

  const queryError = segmentsQuery.error
    ? describeError(toApiError(segmentsQuery.error), (kind) => tErrors(kind))
    : null;

  async function handleSubmit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!selectedSegment || pending) return;
    setPending(true);
    setErrorMessage(null);
    try {
      await onSubmit(
        selectedSegment.id,
        selectedSegment.name,
        attempt.next(selectedSegment.id),
      );
      attempt.finish();
    } catch (caught) {
      if (!isUnsettledWrite(caught)) attempt.finish();
      setErrorMessage(
        describeError(toApiError(caught), (kind) => tErrors(kind)),
      );
    } finally {
      setPending(false);
    }
  }

  return (
    <form
      id={SEGMENT_FORM_ID}
      onSubmit={handleSubmit}
      noValidate
      className="flex flex-col gap-4"
    >
      {errorMessage ? <Alert tone="error">{errorMessage}</Alert> : null}

      <div className="relative">
        <Search
          className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-muted-foreground"
          aria-hidden="true"
        />
        <Input
          value={search}
          onChange={(event) => setSearch(event.target.value)}
          placeholder={t("searchSegments")}
          aria-label={t("searchSegments")}
          className="bg-background pl-8 text-xs"
        />
      </div>

      {queryError ? (
        <div className="space-y-2">
          <Alert tone="error">{queryError}</Alert>
          <Button
            type="button"
            variant="secondary"
            onClick={() => void segmentsQuery.refetch()}
            className="px-2.5 text-xs"
          >
            {t("retry")}
          </Button>
        </div>
      ) : segmentsQuery.isPending && !segmentsQuery.data ? (
        <div aria-busy="true" className="space-y-1.5">
          {Array.from({ length: 3 }).map((_, index) => (
            <span
              key={index}
              className="block h-8 animate-pulse rounded-[var(--radius-control)] bg-muted motion-reduce:animate-none"
            />
          ))}
        </div>
      ) : segments.length === 0 ? (
        <p className="text-xs text-muted-foreground">{t("noSegments")}</p>
      ) : (
        <div
          role="listbox"
          aria-label={t("segmentListLabel")}
          className="max-h-56 space-y-1 overflow-y-auto"
        >
          {segments.map((segment) => {
            const selected = selectedSegment?.id === segment.id;
            return (
              <button
                key={segment.id}
                type="button"
                role="option"
                aria-selected={selected}
                onClick={() =>
                  setSelectedSegment({ id: segment.id, name: segment.name })
                }
                className={cn(
                  "flex w-full cursor-pointer items-center justify-between gap-2 rounded-[var(--radius-control)] border px-2.5 py-1.5 text-left text-xs font-medium transition-colors focus-visible:outline-2 focus-visible:outline-ring",
                  selected
                    ? "border-ring bg-muted text-foreground"
                    : "border-border bg-background text-foreground hover:bg-muted/60",
                )}
              >
                <span className="truncate">{segment.name}</span>
                {selected ? (
                  <Check
                    className="h-3.5 w-3.5 shrink-0 text-foreground"
                    aria-hidden="true"
                  />
                ) : null}
              </button>
            );
          })}
        </div>
      )}

      <ModalFooter>
        <Button
          type="submit"
          form={SEGMENT_FORM_ID}
          disabled={!selectedSegment || pending}
          className="w-full gap-1.5"
        >
          {pending ? (
            <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />
          ) : null}
          <span>{t("segmentAddSubmit")}</span>
        </Button>
      </ModalFooter>
    </form>
  );
}
