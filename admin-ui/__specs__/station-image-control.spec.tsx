// @jest-environment jsdom
// gh-#552, SPEC F131.1 — the station image gets an upload UI on the Settings page.
//
// Runner: Jest (jsdom) + @testing-library/react. fetch is mocked; the api half (PUT/DELETE /api/station/image)
// is pinned in GenWave.Host.Tests.

jest.mock("next/navigation", () => ({
  ...jest.requireActual<typeof import("next/navigation")>("next/navigation"),
  useRouter: jest.fn(),
}));

import { describe, it, expect, jest, beforeAll, beforeEach, afterEach } from "@jest/globals";
import { render, screen, cleanup, fireEvent, waitFor } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import type { useRouter } from "next/navigation";
import { Toaster } from "@/components/ui/toast";
import type { StationImageControl as StationImageControlType } from "../app/(authed)/settings/StationImageControl";

const mockedUseRouter = jest
  .requireMock<{ useRouter: typeof useRouter }>("next/navigation")
  .useRouter as jest.MockedFunction<typeof useRouter>;

let StationImageControl: typeof StationImageControlType;
let refresh: jest.Mock;

beforeAll(async () => {
  ({ StationImageControl } = await import("../app/(authed)/settings/StationImageControl"));
});
let fetchMock: jest.Mock<(input: RequestInfo | URL, init?: RequestInit) => Promise<Response>>;

function respond(status: number, body?: unknown): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: async () => body,
  } as unknown as Response;
}

function renderControl(initialToken: string | null = "b".repeat(32)): void {
  render(
    <>
      <StationImageControl initialToken={initialToken} />
      <Toaster />
    </>,
  );
}

function pick(file: File): void {
  fireEvent.change(screen.getByLabelText("Upload a new image"), { target: { files: [file] } });
}

beforeEach(() => {
  refresh = jest.fn();
  mockedUseRouter.mockReturnValue({ refresh } as unknown as ReturnType<typeof useRouter>);
  fetchMock = jest.fn<(input: RequestInfo | URL, init?: RequestInit) => Promise<Response>>();
  global.fetch = fetchMock as unknown as typeof fetch;
});

afterEach(() => {
  cleanup();
  jest.restoreAllMocks();
});

describe("Feature: The station owner sets the station image from the console", () => {
  it("PUTs the chosen file's raw bytes, previews the new image and refreshes the page chrome", async () => {
    fetchMock.mockResolvedValue(respond(200, { token: "a".repeat(32), updatedAt: "2026-12-01T00:00:00Z" }));
    renderControl(null);

    const file = new File([new Uint8Array([0x89, 0x50, 0x4e, 0x47])], "face.png", { type: "image/png" });
    pick(file);

    await screen.findByText("Station image updated.");
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toBe("/api/station/image");
    expect(init?.method).toBe("PUT");
    expect(init?.body).toBe(file);
    expect((init?.headers as Record<string, string>)["Content-Type"]).toBe("image/png");
    expect(refresh).toHaveBeenCalledTimes(1);
    expect(screen.getByAltText("Current station image")).toHaveAttribute("src", `/api/station/image?v=${"a".repeat(32)}`);
  });

  it("shows the server's own reason when the upload is refused", async () => {
    fetchMock.mockResolvedValue(respond(400, { detail: "The uploaded file is not a recognized PNG or JPEG image." }));
    renderControl();

    pick(new File(["nope"], "x.png", { type: "image/png" }));

    expect(await screen.findByText("The uploaded file is not a recognized PNG or JPEG image.")).toBeInTheDocument();
    expect(refresh).not.toHaveBeenCalled();
  });

  it("refuses an over-size file without a round trip", async () => {
    renderControl();

    pick(new File([new Uint8Array(4 * 1024 * 1024 + 1)], "huge.jpg", { type: "image/jpeg" }));

    expect(await screen.findByText(/over the 4 MiB limit/)).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("removes the image and says the GenWave logo is back", async () => {
    fetchMock.mockResolvedValue(respond(204));
    renderControl();

    fireEvent.click(screen.getByRole("button", { name: "Remove image" }));

    await screen.findByText("Station image removed. The GenWave logo is back.");
    expect(fetchMock).toHaveBeenCalledWith("/api/station/image", { method: "DELETE" });
    expect(refresh).toHaveBeenCalledTimes(1);
    expect(screen.getByText("Using the GenWave logo")).toBeInTheDocument();
  });

  it("says the GenWave logo is in use, and probes no image, when the station has none", () => {
    renderControl(null);

    expect(screen.getByText("Using the GenWave logo")).toBeInTheDocument();
    expect(screen.queryByAltText("Current station image")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Remove image" })).not.toBeInTheDocument();
  });

  it("falls back to the logo line when the image fails to load", async () => {
    renderControl();

    fireEvent.error(screen.getByAltText("Current station image"));

    await waitFor(() => expect(screen.getByText("Using the GenWave logo")).toBeInTheDocument());
  });
});
