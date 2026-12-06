// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

// @vitest-environment jsdom

import { afterEach, describe, expect, test, vi } from "vitest";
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

  test("follow mode retries the same replay time after a stalled request", () => {
    vi.useFakeTimers();
    let cleanup: void | (() => void) = undefined;
    try {
      const seekPlayback = vi.fn();
      const fetchMock = vi.fn((_endpoint: string, _init?: RequestInit) => new Promise<Response>(() => {}));
      vi.stubGlobal("fetch", fetchMock);
      const context = makeReplayCursorPanelTestContext({ followUnity: true });
      (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
      cleanup = initPanel(context);

      context.onRender?.({ currentTime: { sec: 5, nsec: 120_000_000 } }, vi.fn());
      expect(fetchMock).toHaveBeenCalledTimes(1);

      vi.advanceTimersByTime(2000);
      vi.runOnlyPendingTimers();

      expect(fetchMock).toHaveBeenCalledTimes(2);
      const firstPayload = JSON.parse(fetchMock.mock.calls[0]![1]!.body as string);
      const secondPayload = JSON.parse(fetchMock.mock.calls[1]![1]!.body as string);
      expect(secondPayload.replayTime).toEqual(firstPayload.replayTime);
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

  test("follow parks at the end and does not run away", async () => {
    vi.useFakeTimers();
    let cleanup: void | (() => void) = undefined;
    try {
      const seekPlayback = vi.fn();
      const fetchMock = vi.fn(async () => new Response("{}", { status: 202 }));
      vi.stubGlobal("fetch", fetchMock);
      const context = makeReplayCursorPanelTestContext({ followUnity: true });
      (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
      cleanup = initPanel(context);

      // Seed just shy of the end so the loop reaches it within a few steps.
      const bounds = { startTime: { sec: 0, nsec: 0 }, endTime: { sec: 10, nsec: 120_000_000 } };
      context.onRender?.({ currentTime: { sec: 10, nsec: 0 }, ...bounds }, vi.fn());

      await vi.advanceTimersByTimeAsync(1000);
      const parkedCount = fetchMock.mock.calls.length;
      expect(parkedCount).toBeGreaterThan(0);

      await vi.advanceTimersByTimeAsync(500);
      expect(fetchMock.mock.calls.length).toBe(parkedCount);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("scrubbing before the end resumes follow after the loop parked", async () => {
    vi.useFakeTimers();
    let cleanup: void | (() => void) = undefined;
    try {
      const seekPlayback = vi.fn();
      const fetchMock = vi.fn(async () => new Response("{}", { status: 202 }));
      vi.stubGlobal("fetch", fetchMock);
      const context = makeReplayCursorPanelTestContext({ followUnity: true });
      (context as unknown as { seekPlayback: unknown }).seekPlayback = seekPlayback;
      cleanup = initPanel(context);

      const bounds = { startTime: { sec: 0, nsec: 0 }, endTime: { sec: 10, nsec: 120_000_000 } };
      context.onRender?.({ currentTime: { sec: 10, nsec: 0 }, ...bounds }, vi.fn());

      await vi.advanceTimersByTimeAsync(1000);
      const parkedCount = fetchMock.mock.calls.length;
      expect(parkedCount).toBeGreaterThan(0);

      context.onRender?.({ currentTime: { sec: 2, nsec: 0 }, didSeek: true, ...bounds }, vi.fn());
      await vi.advanceTimersByTimeAsync(200);
      expect(fetchMock.mock.calls.length).toBeGreaterThan(parkedCount + 1);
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
