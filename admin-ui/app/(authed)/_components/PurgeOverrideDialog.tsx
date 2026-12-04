"use client";

import { useState, type ReactNode } from "react";
import * as Dialog from "@radix-ui/react-dialog";
import { Button } from "@/components/ui/button";
import { DialogShell } from "@/components/ui/dialog-shell";
import { useRestoreFocus } from "@/lib/use-restore-focus";

export interface PurgeOverrideDialogProps {
  /** The server's plain-words explanation of the refusal (or of the count having changed). */
  message: string;
  /** The exact candidate count the server last reported — what the operator must type. */
  candidates: number;
  busy: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}

/**
 * gh-#656 — the typed-count override for the server's over-half tripwire. The destructive button
 * stays disabled until the input equals the candidate count exactly. Mounted fresh by the caller
 * only while a refusal is pending (the "on-mount" focus-restore timing).
 */
export function PurgeOverrideDialog({
  message,
  candidates,
  busy,
  onConfirm,
  onCancel,
}: PurgeOverrideDialogProps): ReactNode {
  const restoreFocus = useRestoreFocus("on-mount");
  const [typed, setTyped] = useState("");
  const matches = typed.trim() === String(candidates);
  const plural = candidates === 1 ? "track" : "tracks";

  return (
    <DialogShell
      open
      onOpenChange={(open) => {
        if (!open) onCancel();
      }}
      onCloseAutoFocus={restoreFocus.onCloseAutoFocus}
    >
      <Dialog.Title className="font-display text-[1.1rem] text-ink">Delete more than half the library?</Dialog.Title>
      <Dialog.Description className="mt-2 text-[0.85rem] text-mute">{message}</Dialog.Description>
      <div className="mt-4 flex flex-col gap-1.5">
        <label htmlFor="purge-confirm-count" className="text-[0.82rem] font-semibold text-mute">
          {`To delete them anyway, type ${candidates}`}
        </label>
        <input
          id="purge-confirm-count"
          type="text"
          inputMode="numeric"
          autoComplete="off"
          value={typed}
          onChange={(event) => setTyped(event.target.value)}
          className="h-10 rounded-[6px] border border-line bg-surface px-3 text-[0.85rem] text-ink outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
        />
      </div>
      <div className="mt-6 flex justify-end gap-2">
        <Button variant="secondary" onClick={onCancel}>
          Cancel
        </Button>
        <Button variant="destructive" disabled={!matches || busy} onClick={onConfirm}>
          {`Delete ${candidates} ${plural}`}
        </Button>
      </div>
    </DialogShell>
  );
}
