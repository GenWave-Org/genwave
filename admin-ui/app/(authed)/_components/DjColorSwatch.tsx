import type { ReactNode } from "react";
import { cn } from "@/lib/utils";
import { djColorClassName, djColorLabel } from "./dj-color";

export interface DjColorSwatchProps {
  /** The resolved palette token ("teal"); a missing or unknown one shows the default colour. */
  color: string | null | undefined;
  /** Extra layout classes (margin, size). */
  className?: string;
  /** True inside a control that already carries the DJ's name (a shelf card): the swatch then stays out of its accessible name. */
  decorative?: boolean;
  /** Test hook. */
  testId?: string;
}

/** A small colour chip for one DJ (gh-#261). Named for screen readers so the colour is never colour alone. */
export function DjColorSwatch({ color, className, decorative = false, testId }: DjColorSwatchProps): ReactNode {
  return (
    <span
      {...(decorative ? { "aria-hidden": true } : { role: "img", "aria-label": `Colour: ${djColorLabel(color)}` })}
      data-testid={testId}
      className={cn("inline-block h-3.5 w-3.5 shrink-0 rounded-[3px] border border-line", djColorClassName(color), className)}
    />
  );
}
