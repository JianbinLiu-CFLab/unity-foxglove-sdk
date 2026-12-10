// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

// @vitest-environment jsdom

import { afterEach, describe, expect, test, vi } from "vitest";
import type { CursorPayload, ReplayTime } from "../src/helpers";
import { initPanel } from "../src/index";
import { makeReplayCursorPanelTestContext } from "./panelTestContext";

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Unity Replay Sync panel lifecycle", () => {
  test("follow mode honors the master sync-enabled switch", async () => {
    vi.useFakeTimers();
    const endpoint = "http://127.0.0.1:9998/f04-enabled";
    const seekPlayback = vi.fn();
    const fetchMock = vi.fn(async (requestEndpoint: string) => {
      if (requestEndpoint !== endpoint) {
        return Promise.reject(new Error("test-only unrelated request"));
      }
      return new Response("{}", { status: 202 });
    });
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext({ enabled: false, followUnity: true, endpoint });
    (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
    const cleanup = initPanel(context);
    try {
      context.onRender?.({ currentTime: { sec: 5, nsec: 0 } }, vi.fn());
      await vi.advanceTimersByTimeAsync(0);
      expect(fetchMock).not.toHaveBeenCalled();
      expect(seekPlayback).not.toHaveBeenCalled();

      const enabledInput = context.panelElement.querySelector<HTMLInputElement>("#enabled");
      expect(enabledInput).not.toBeNull();
      enabledInput!.checked = true;
      enabledInput!.dispatchEvent(new Event("change"));
      context.onRender?.({ currentTime: { sec: 5, nsec: 0 } }, vi.fn());
      await vi.advanceTimersByTimeAsync(0);
      expect(fetchMock).toHaveBeenCalledTimes(1);
      const seekCountBeforeDisable = seekPlayback.mock.calls.length;

      enabledInput!.checked = false;
      enabledInput!.dispatchEvent(new Event("change"));
      await vi.advanceTimersByTimeAsync(2_000);
      expect(fetchMock).toHaveBeenCalledTimes(1);
      expect(seekPlayback).toHaveBeenCalledTimes(seekCountBeforeDisable);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("disabled sync clears an in-flight cursor without queuing a stale request", async () => {
    vi.useFakeTimers();
    let resolveFirst: ((response: Response) => void) | undefined;
    const firstResponse = new Promise<Response>((resolve) => {
      resolveFirst = resolve;
    });
    const endpoint = "http://127.0.0.1:9998/disabled-inflight";
    let ownCallCount = 0;
    const fetchMock = vi.fn((requestEndpoint: string) => {
      if (requestEndpoint !== endpoint) {
        return Promise.reject(new Error("test-only unrelated request"));
      }
      ownCallCount++;
      return ownCallCount === 1
        ? firstResponse
        : Promise.resolve(new Response("{}", { status: 202 }));
    });
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext({ endpoint, enabled: true });
    const cleanup = initPanel(context);
    try {
      context.onRender?.({ currentTime: { sec: 1, nsec: 0 } }, vi.fn());
      expect(ownCallCount).toBe(1);

      const enabledInput = context.panelElement.querySelector<HTMLInputElement>("#enabled");
      expect(enabledInput).not.toBeNull();
      enabledInput!.checked = false;
      enabledInput!.dispatchEvent(new Event("change"));

      // This render occurs while the first request is still in flight. The
      // disabled transition must clear any queued cursor before the response
      // can flush it.
      context.onRender?.({ currentTime: { sec: 2, nsec: 0 } }, vi.fn());

      enabledInput!.checked = true;
      enabledInput!.dispatchEvent(new Event("change"));
      resolveFirst?.(new Response("{}", { status: 202 }));
      await vi.advanceTimersByTimeAsync(0);

      expect(ownCallCount).toBe(1);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("a stalled cursor request times out, aborts, and the panel resumes sending", () => {
    vi.useFakeTimers();
    let capturedSignal: AbortSignal | undefined;
    const fetchMock = vi.fn((_endpoint: string, init?: RequestInit) => {
      capturedSignal = init?.signal ?? undefined;
      return new Promise<Response>(() => {});
    });
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext();
    const cleanup = initPanel(context);

    context.onRender?.({ currentTime: { sec: 1, nsec: 0 } }, vi.fn());
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(capturedSignal?.aborted).toBe(false);

    // Request never resolves; the stall guard fires.
    vi.advanceTimersByTime(2000);
    expect(capturedSignal?.aborted).toBe(true);

    // In-flight is released, so the next render sends again instead of wedging.
    context.onRender?.({ currentTime: { sec: 2, nsec: 0 } }, vi.fn());
    expect(fetchMock).toHaveBeenCalledTimes(2);

    cleanup?.();
    vi.useRealTimers();
  });

  test("a timed-out cursor can retry the same replay time", () => {
    vi.useFakeTimers();
    const fetchMock = vi.fn((_endpoint: string, _init?: RequestInit) => new Promise<Response>(() => {}));
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext();
    const cleanup = initPanel(context);

    context.onRender?.({ currentTime: { sec: 1, nsec: 0 } }, vi.fn());
    expect(fetchMock).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(2000);
    context.onRender?.({ currentTime: { sec: 1, nsec: 0 } }, vi.fn());
    expect(fetchMock).toHaveBeenCalledTimes(2);

    cleanup?.();
    vi.useRealTimers();
  });

  test("follow resumes after an admitted cursor times out and the retry is deduplicated", async () => {
    vi.useFakeTimers();
    const endpoint = "http://127.0.0.1:9998/follow-retry";
    const posts: CursorPayload[] = [];
    let latestAccepted: { id: string; targetTime: ReplayTime } | undefined;
    let admissionCount = 0;
    const fetchMock = vi.fn(async (_endpoint: string, init?: RequestInit) => {
      if (init?.method === "GET") {
        return Response.json({ latestAccepted });
      }
      const payload = JSON.parse(init!.body as string) as CursorPayload;
      posts.push(payload);
      const targetTime = payload.time;
      if (latestAccepted?.targetTime.sec === targetTime.sec && latestAccepted.targetTime.nsec === targetTime.nsec) {
        return Response.json({ accepted: false, message: "Duplicate cursor ignored." }, { status: 409 });
      }
      latestAccepted = { id: String(++admissionCount), targetTime };
      if (admissionCount === 1) {
        await new Promise<void>((resolve) => setTimeout(resolve, 2_100));
      }
      return Response.json({ accepted: true, message: "Cursor accepted." }, { status: 202 });
    });
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext({ endpoint, followUnity: true });
    (context as unknown as { seekPlayback: unknown }).seekPlayback = vi.fn();
    const cleanup = initPanel(context);
    try {
      const currentTime = { sec: 5, nsec: 120_000_000 };
      context.onRender?.({ currentTime }, vi.fn());
      const admitted = await (await fetch(endpoint, { method: "GET" })).json();
      expect(admitted).toEqual({ latestAccepted: { id: "1", targetTime: currentTime } });

      await vi.advanceTimersByTimeAsync(2_001);
      expect(fetchMock.mock.calls[0]![1]?.signal?.aborted).toBe(true);
      expect(posts).toHaveLength(2);
      expect(posts[1]).toMatchObject({ time: currentTime, mode: "advance", didSeek: false });
      expect(await (await fetch(endpoint, { method: "GET" })).json()).toEqual(admitted);

      await vi.advanceTimersByTimeAsync(20);
      expect(posts[2]).toMatchObject({ time: { sec: 5, nsec: 270_000_000 }, mode: "advance" });
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test.each([
    [401, '{"accepted":false,"message":"Duplicate cursor ignored."}'],
    [409, '{"accepted":false,"message":"External replay cursor control is disabled."}'],
    [409, '{"accepted":false,"message":"Replay is not available for external cursor control."}'],
    [409, '{"accepted":true,"message":"Duplicate cursor ignored."}'],
    [409, '{"accepted":"false","message":"Duplicate cursor ignored."}'],
    [409, 'Duplicate cursor ignored.'],
  ])("follow stalls after a rejected cursor (HTTP %i, %s)", async (status, body) => {
    vi.useFakeTimers();
    const seekPlayback = vi.fn();
    const fetchMock = vi.fn(async () => new Response(body, { status }));
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext({ followUnity: true });
    (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
    const cleanup = initPanel(context);
    try {
      const statusNode = context.panelElement.querySelector("#unity-status");
      context.onRender?.({ currentTime: { sec: 5, nsec: 0 } }, vi.fn());
      await vi.advanceTimersByTimeAsync(100);
      expect(fetchMock).toHaveBeenCalledTimes(1);
      expect(seekPlayback).not.toHaveBeenCalled();

      context.onRender?.({}, vi.fn());
      expect(context.panelElement.querySelector("#unity-status")).toBe(statusNode);
      expect(statusNode?.textContent).toContain(`Unity rejected replay time (HTTP ${status})`);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("follow mode self-clocks forward via seekPlayback without waiting for currentTime to change", async () => {
    const seekPlayback = vi.fn();
    vi.stubGlobal("fetch", vi.fn(async () => new Response("{}", { status: 202 })));
    const context = makeReplayCursorPanelTestContext({ followUnity: true });
    (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
    const cleanup = initPanel(context);

    // A single render seeds the internal clock; the ACK-paced loop then advances on its own,
    // even though currentTime never changes again.
    context.onRender?.({ currentTime: { sec: 5, nsec: 0 } }, vi.fn());

    await vi.waitFor(() => {
      expect(seekPlayback.mock.calls.length).toBeGreaterThanOrEqual(3);
    });
    cleanup?.();

    const targetsNs = seekPlayback.mock.calls.map((call) => {
      const t = call[0] as { sec: number; nsec: number };
      return t.sec * 1_000_000_000 + t.nsec;
    });
    const seedNs = 5 * 1_000_000_000;
    // First step seeks to the seed position; the loop then advances forward only, and every step
    // stays under the 500 ms Unity seek-jump threshold (cheap forward-advance path).
    expect(targetsNs[0]).toBe(seedNs);
    expect(targetsNs[targetsNs.length - 1]).toBeGreaterThan(seedNs);
    for (let i = 1; i < targetsNs.length; i++) {
      const stepNs = targetsNs[i]! - targetsNs[i - 1]!;
      expect(stepNs).toBeGreaterThanOrEqual(0);
      expect(stepNs).toBeLessThan(500_000_000);
    }
  });

  test.each(["seeks", "ignores", "throws"])("follow admits the exact end before parking when the host %s", async (host) => {
    vi.useFakeTimers();
    const bounds = { startTime: { sec: 0, nsec: 0 }, endTime: { sec: 11, nsec: 37 } };
    const cursorBeforeEnd = { sec: 10, nsec: 980_000_000 };
    const posts: CursorPayload[] = [];
    let endPostCount = 0;
    let resolveEnd: ((response: Response) => void) | undefined;
    const finalResponse = new Promise<Response>((resolve) => { resolveEnd = resolve; });
    const acceptedResponse = () => Response.json({ accepted: true, message: "Cursor accepted." }, { status: 202 });
    vi.stubGlobal("fetch", vi.fn(async (_endpoint: string, init?: RequestInit) => {
      const payload = JSON.parse(init!.body as string) as CursorPayload;
      posts.push(payload);
      if (payload.time.sec !== bounds.endTime.sec || payload.time.nsec !== bounds.endTime.nsec) {
        return acceptedResponse();
      }
      endPostCount++;
      return host === "ignores" && endPostCount === 2
        ? Response.json({ message: "Duplicate cursor ignored.", accepted: false }, { status: 409 })
        : finalResponse;
    }));
    const context = makeReplayCursorPanelTestContext({ followUnity: true });
    const seekPlayback = vi.fn((time: ReplayTime) => {
      if (host === "seeks") {
        context.onRender?.({ currentTime: time, didSeek: true, ...bounds }, vi.fn());
      } else if (host === "throws") {
        throw new Error("seek rejected while paused");
      }
    });
    (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
    const cleanup = initPanel(context);
    try {
      context.onRender?.({ currentTime: cursorBeforeEnd, ...bounds }, vi.fn());
      await vi.advanceTimersByTimeAsync(250);
      expect(posts[posts.length - 1]).toMatchObject({ time: bounds.endTime, mode: "advance", didSeek: false });
      expect(seekPlayback).not.toHaveBeenCalledWith(bounds.endTime);
      const finalPostCount = posts.length;
      const status = context.panelElement.querySelector("#unity-status");
      expect(status?.textContent).not.toContain("Reached end of replay.");

      if (host === "ignores") {
        await vi.advanceTimersByTimeAsync(2_000);
        expect(posts).toHaveLength(finalPostCount + 1);
        expect(posts[finalPostCount]).toMatchObject({ time: bounds.endTime, mode: "advance", didSeek: false });
        expect(status?.textContent).toContain("Reached end of replay.");
      }

      resolveEnd?.(acceptedResponse());
      await vi.advanceTimersByTimeAsync(250);
      const parkedCount = finalPostCount + (host === "ignores" ? 1 : 0);
      expect(posts).toHaveLength(parkedCount);
      expect(status?.textContent).toContain("Reached end of replay.");
      if (host !== "throws") {
        expect(seekPlayback).toHaveBeenLastCalledWith(bounds.endTime);
      }

      context.onRender?.({ currentTime: cursorBeforeEnd, ...bounds }, vi.fn());
      await vi.advanceTimersByTimeAsync(250);
      expect(posts).toHaveLength(parkedCount);

      const scrubTime = { sec: 2, nsec: 0 };
      context.onRender?.({ currentTime: scrubTime, didSeek: true, ...bounds }, vi.fn());
      await vi.advanceTimersByTimeAsync(200);
      expect(posts[parkedCount]?.time).toEqual(scrubTime);
      expect(posts.length).toBeGreaterThan(parkedCount + 1);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test.each([
    [0.25, 1], [1, 1], [12.5, 12.5], [120, 120], [240, 120],
    [-1, 60], [0, 60], [Number.NaN, 60], [Number.POSITIVE_INFINITY, 60],
  ])("uses the same rate bounds for a saved or edited value of %s Hz", (rate, expectedHz) => {
    const context = makeReplayCursorPanelTestContext({ maxHz: rate });
    const cleanup = initPanel(context);
    try {
      const input = context.panelElement.querySelector<HTMLInputElement>("#maxhz")!;
      expect(input.value).toBe(String(expectedHz));
      input.value = String(rate);
      input.dispatchEvent(new Event("change"));
      expect(input.value).toBe(String(expectedHz));
      expect(context.saveState).toHaveBeenLastCalledWith(expect.objectContaining({ maxHz: expectedHz }));
    } finally {
      cleanup?.();
    }
  });

  test("follow at 120 Hz waits through the full minimum interval", async () => {
    vi.useFakeTimers();
    const fetchMock = vi.fn(async () => new Response("{}", { status: 202 }));
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext({ followUnity: true, maxHz: 120 });
    (context as unknown as { seekPlayback: unknown }).seekPlayback = vi.fn();
    const cleanup = initPanel(context);
    try {
      context.onRender?.({ currentTime: { sec: 5, nsec: 0 } }, vi.fn());
      await vi.advanceTimersByTimeAsync(8);
      expect(fetchMock).toHaveBeenCalledTimes(1);
      await vi.advanceTimersByTimeAsync(1);
      expect(fetchMock).toHaveBeenCalledTimes(2);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("follow loop survives a host that throws on seekPlayback (keeps streaming cursors)", async () => {
    // Some Foxglove builds reject a programmatic seek while paused. The cursor stream must keep
    // advancing regardless, so Unity still receives forward cursors even if the UI cannot move.
    const seekPlayback = vi.fn(() => {
      throw new Error("seek rejected while paused");
    });
    const fetchMock = vi.fn(async () => new Response("{}", { status: 202 }));
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext({ followUnity: true });
    (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
    const cleanup = initPanel(context);

    context.onRender?.({ currentTime: { sec: 5, nsec: 0 } }, vi.fn());

    await vi.waitFor(() => {
      expect(fetchMock.mock.calls.length).toBeGreaterThanOrEqual(3);
    });
    cleanup?.();

    // seekPlayback was attempted but is no longer hammered after the first throw.
    expect(seekPlayback).toHaveBeenCalled();
  });
});
