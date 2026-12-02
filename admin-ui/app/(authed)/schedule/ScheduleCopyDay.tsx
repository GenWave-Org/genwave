"use client";

import { useState, type ReactNode } from "react";
import { Button } from "@/components/ui/button";
import { DAY_COUNT, DAY_FULL_NAMES, DAY_LABELS } from "./schedule-grid-model";

export interface ScheduleCopyDayProps {
  /** Copies `fromDay` onto `toDays`. Resolves false when the owner backed out (e.g. declined replacing a day). */
  onCopy: (fromDay: number, toDays: number[]) => Promise<boolean>;
}

/**
 * "Copy a day" (gh-#262): pick a day, tick the days to copy it onto, click Copy. Only changes the unsaved edit —
 * nothing reaches the station until "Save schedule".
 */
export function ScheduleCopyDay({ onCopy }: ScheduleCopyDayProps): ReactNode {
  const [fromDay, setFromDay] = useState(1);
  const [toDays, setToDays] = useState<ReadonlySet<number>>(new Set());
  const [copied, setCopied] = useState<string | null>(null);

  function toggle(day: number): void {
    setCopied(null);
    setToDays((prev) => {
      const next = new Set(prev);
      if (next.has(day)) next.delete(day);
      else next.add(day);
      return next;
    });
  }

  async function handleCopy(): Promise<void> {
    const targets = [...toDays]
      .filter((d) => d !== fromDay)
      .sort((a, b) => a - b);
    if (targets.length === 0) return;
    if (!(await onCopy(fromDay, targets))) return;
    setCopied(
      `Copied ${DAY_FULL_NAMES[fromDay]} onto ${targets.map((d) => DAY_FULL_NAMES[d]).join(", ")}. Click "Save schedule" to keep it.`,
    );
    setToDays(new Set());
  }

  const targetCount = [...toDays].filter((d) => d !== fromDay).length;

  return (
    <fieldset className="flex flex-wrap items-center gap-x-3 gap-y-2 rounded-[6px] border border-line px-3 py-2 text-[0.85rem]">
      <legend className="px-1 text-[0.78rem] text-mute">Copy a day</legend>
      <label className="flex items-center gap-2">
        <span className="text-mute">Copy</span>
        <select
          aria-label="Day to copy"
          className="rounded-[4px] border border-line bg-bg px-2 py-1 text-ink"
          value={fromDay}
          onChange={(e) => {
            setFromDay(Number(e.target.value));
            setCopied(null);
          }}
        >
          {Array.from({ length: DAY_COUNT }, (_, d) => (
            <option key={d} value={d}>
              {DAY_FULL_NAMES[d]}
            </option>
          ))}
        </select>
      </label>
      <span className="text-mute">onto</span>
      <div
        className="flex flex-wrap items-center gap-2"
        role="group"
        aria-label="Days to copy onto"
      >
        {Array.from({ length: DAY_COUNT }, (_, d) => (
          <label
            key={d}
            className={
              d === fromDay
                ? "flex items-center gap-1 opacity-40"
                : "flex items-center gap-1"
            }
          >
            <input
              type="checkbox"
              aria-label={DAY_FULL_NAMES[d]}
              checked={d !== fromDay && toDays.has(d)}
              disabled={d === fromDay}
              onChange={() => toggle(d)}
            />
            {DAY_LABELS[d]}
          </label>
        ))}
      </div>
      <Button
        type="button"
        variant="secondary"
        disabled={targetCount === 0}
        onClick={() => {
          void handleCopy();
        }}
      >
        Copy
      </Button>
      {copied !== null && (
        <span role="status" className="basis-full text-[0.78rem] text-mute">
          {copied}
        </span>
      )}
    </fieldset>
  );
}
