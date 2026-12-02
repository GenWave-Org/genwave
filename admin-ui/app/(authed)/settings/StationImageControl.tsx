"use client";

import { useRef, useState, type ChangeEvent, type ReactNode } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import { toast } from "@/components/ui/toast";
import { readErrorMessage } from "@/lib/problem-details";

/** Advisory mirror of `ImageNormalizeService.MaxInputBytes` (Host); the server enforces its own limit. */
const MAX_UPLOAD_BYTES = 4 * 1024 * 1024;

/**
 * gh-#552, SPEC F131.1 — the station image's upload and remove controls. PUTs the file's raw bytes to
 * `/api/station/image` (no FormData, the `PersonaFaceEditor` idiom) and shows the server's own per-reason
 * error. The image is the station's face: the listener page, its tab icon, and the cover art when a song has
 * none. Writes apply at once, never through the page-wide Save.
 */
export interface StationImageControlProps {
  /** The current image's token off `GET /api/stations`; null when the station uses the GenWave logo. */
  initialToken: string | null;
}

export function StationImageControl({ initialToken }: StationImageControlProps): ReactNode {
  const router = useRouter();
  const [isBusy, setIsBusy] = useState(false);
  // The token doubles as the preview's cache-bust; null = the GenWave logo, so no image route is probed.
  const [token, setToken] = useState<string | null>(initialToken);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  function changed(next: string | null): void {
    setToken(next);
    // The layout's tab icon reads the image token server-side.
    router.refresh();
  }

  async function handleFileChange(e: ChangeEvent<HTMLInputElement>): Promise<void> {
    const file = e.currentTarget.files?.[0];
    if (file === undefined) return;

    if (file.size > MAX_UPLOAD_BYTES) {
      toast.error(`"${file.name}" is over the ${MAX_UPLOAD_BYTES / (1024 * 1024)} MiB limit.`);
      if (fileInputRef.current !== null) fileInputRef.current.value = "";
      return;
    }

    setIsBusy(true);
    try {
      const resp = await fetch("/api/station/image", {
        method: "PUT",
        headers: { "Content-Type": file.type || "application/octet-stream" },
        body: file,
      });
      if (resp.ok) {
        const written = (await resp.json()) as { token?: string };
        toast.success("Station image updated.");
        changed(written.token ?? String(Date.now()));
      } else {
        toast.error(await readErrorMessage(resp));
      }
    } catch {
      toast.error("Network error — check your connection");
    }
    if (fileInputRef.current !== null) fileInputRef.current.value = "";
    setIsBusy(false);
  }

  async function handleRemove(): Promise<void> {
    setIsBusy(true);
    try {
      const resp = await fetch("/api/station/image", { method: "DELETE" });
      if (resp.status === 204) {
        toast.success("Station image removed. The GenWave logo is back.");
        changed(null);
      } else {
        toast.error(await readErrorMessage(resp));
      }
    } catch {
      toast.error("Network error — check your connection");
    }
    setIsBusy(false);
  }

  return (
    <section aria-label="Station image" className="rounded-[6px] border border-line bg-surface p-5">
      <h2 className="font-display text-[1.1rem] text-ink">Station image</h2>
      <p className="mt-1 text-[0.82rem] text-mute">
        Your station&rsquo;s picture. It shows on the listener page, in the browser tab, and as the cover when a
        song has no art of its own. PNG or JPEG, up to 4 MiB. Changes apply right away.
      </p>
      <div className="mt-3 flex items-center gap-4">
        {token !== null ? (
          // eslint-disable-next-line @next/next/no-img-element -- authed, cache-busted admin route (the PersonaFace idiom)
          <img
            key={token}
            src={`/api/station/image?v=${token}`}
            alt="Current station image"
            width={96}
            height={96}
            className="h-24 w-24 rounded-[6px] border border-line object-cover"
            onError={() => setToken(null)}
          />
        ) : (
          <p className="w-24 text-[0.78rem] text-mute">Using the GenWave logo</p>
        )}
        <div className="flex flex-col gap-1.5">
          <label htmlFor="station-image-file" className="text-[0.82rem] font-semibold text-mute">
            Upload a new image
          </label>
          <input
            id="station-image-file"
            ref={fileInputRef}
            type="file"
            accept="image/png,image/jpeg"
            disabled={isBusy}
            onChange={(e) => {
              void handleFileChange(e);
            }}
            className="text-[0.82rem] text-ink disabled:opacity-50"
          />
          {token !== null && (
            <Button
              type="button"
              variant="secondary"
              disabled={isBusy}
              onClick={() => {
                void handleRemove();
              }}
              className="w-fit"
            >
              Remove image
            </Button>
          )}
        </div>
      </div>
    </section>
  );
}
