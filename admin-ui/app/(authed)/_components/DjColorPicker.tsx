"use client";

import type { ReactNode } from "react";
import { cn } from "@/lib/utils";
import { DJ_COLOR_LABELS, DJ_COLOR_ORDER, djColorClassName } from "./dj-color";

/** The picker's value: a palette token, or "" for Automatic (no stored colour). */
export type DjColorChoice = string;

export const AUTOMATIC_COLOR: DjColorChoice = "";

export interface DjColorPickerProps {
  value: DjColorChoice;
  onChange: (value: DjColorChoice) => void;
  disabled?: boolean;
  /** Unique per page, so two pickers never share a radio group name. */
  idPrefix: string;
}

const OPTION_BASE =
  "flex h-9 cursor-pointer items-center gap-2 rounded-[6px] border px-2.5 text-[0.82rem] text-ink peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-accent";

function optionClasses(isSelected: boolean): string {
  return cn(OPTION_BASE, isSelected ? "border-accent bg-accent/10 font-semibold" : "border-line bg-surface hover:bg-surface-2");
}

/** The request fields a colour edit adds to a PATCH or POST body (gh-#261). Untouched sends nothing (null = unchanged). */
export function colorRequestFields(
  choice: DjColorChoice,
  stored: DjColorChoice
): { color?: string; clear?: string[] } {
  if (choice === stored) return {};
  if (choice === AUTOMATIC_COLOR) return { clear: ["color"] };
  return { color: choice };
}

/** The "Colour" radio group in the persona editor: Automatic first, then the ten swatches, each with its name. */
export function DjColorPicker({ value, onChange, disabled = false, idPrefix }: DjColorPickerProps): ReactNode {
  const helpId = `${idPrefix}-help`;
  const options: readonly { token: DjColorChoice; label: string; swatch: string | null }[] = [
    { token: AUTOMATIC_COLOR, label: "Automatic", swatch: null },
    ...DJ_COLOR_ORDER.map((token) => ({ token, label: DJ_COLOR_LABELS[token], swatch: djColorClassName(token) })),
  ];

  return (
    <fieldset className="flex flex-col gap-1.5" disabled={disabled} aria-describedby={helpId}>
      <legend className="mb-1.5 text-[0.82rem] font-semibold text-mute">Colour</legend>
      <div className="flex flex-wrap gap-2">
        {options.map((option) => {
          const id = `${idPrefix}-${option.token === AUTOMATIC_COLOR ? "automatic" : option.token}`;
          const isSelected = value === option.token;
          return (
            <div key={id} className="relative">
              <input
                id={id}
                type="radio"
                name={`${idPrefix}-colour`}
                value={option.token}
                checked={isSelected}
                onChange={() => onChange(option.token)}
                className="peer sr-only"
              />
              <label htmlFor={id} className={optionClasses(isSelected)}>
                <span
                  aria-hidden="true"
                  className={cn("inline-block h-4 w-4 shrink-0 rounded-[3px] border border-line", option.swatch ?? "bg-surface")}
                />
                {option.label}
              </label>
            </div>
          );
        })}
      </div>
      <p id={helpId} className="text-[0.78rem] text-mute">
        Shown on the schedule and the DJ list.
      </p>
    </fieldset>
  );
}
