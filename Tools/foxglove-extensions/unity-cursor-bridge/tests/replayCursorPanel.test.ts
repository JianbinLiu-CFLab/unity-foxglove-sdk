// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

// @vitest-environment jsdom

import { afterEach, describe, expect, test, vi } from "vitest";
import { makeReplayCursorPanelTestContext } from "./panelTestContext";

import {
  buildPayload,
  cloneTimeIfChanged,
  escapeHtml,
  formatReplayTimeUtc,
  initPanel,
  isBeforeTime,
  readPanelState,
  sendCursor,
  shouldSendCursor,
  summarizeResponseText,
  tokenEndpointWarningMessage,
} from "../src/index";

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Unity Replay Sync panel helpers", () => {
  test("buildPayload preserves seek state and optional timeline bounds", () => {
    const payload = buildPayload(
      {
        currentTime: { sec: 10, nsec: 20 },
        didSeek: true,
        startTime: { sec: 1, nsec: 2 },
        endTime: { sec: 30, nsec: 40 },
      },
      7,
    );

    expect(payload).toEqual({
      source: "foxglove-unity-cursor-bridge",
      sequence: 7,
      time: { sec: 10, nsec: 20 },
      mode: "seek",
      didSeek: true,
      startTime: { sec: 1, nsec: 2 },
      endTime: { sec: 30, nsec: 40 },
    });
  });

  test("escapeHtml covers text and attribute contexts", () => {
    expect(escapeHtml(`&<>"'`)).toBe("&amp;&lt;&gt;&quot;&#39;");
  });

  test("summarizeResponseText truncates long HTTP bodies", () => {
    const summary = summarizeResponseText("x".repeat(260), 40);

    expect(summary).toHaveLength(41);
    expect(summary.endsWith("…")).toBe(true);
  });

  test("sendCursor does not consume a successful response body", async () => {
    const getReader = vi.fn();
    const cancel = vi.fn(async () => undefined);
    const text = vi.fn();
    vi.stubGlobal("fetch", vi.fn(async () => ({
      ok: true,
      status: 202,
      body: { getReader, cancel },
      text,
    } as unknown as Response)));

    const payload = buildPayload({ currentTime: { sec: 1, nsec: 2 } }, 1)!;
    await expect(sendCursor("http://127.0.0.1/cursor", "", payload)).resolves.toEqual({
      ok: true,
      message: "Unity is following Foxglove",
    });
    expect(getReader).not.toHaveBeenCalled();
    expect(cancel).toHaveBeenCalledTimes(1);
    expect(text).not.toHaveBeenCalled();
  });

  test("sendCursor preserves a duplicate rejection for an explicit seek", async () => {
    vi.stubGlobal("fetch", vi.fn(async () =>
      Response.json({ accepted: false, message: "Duplicate cursor ignored." }, { status: 409 }),
    ));
    const payload = buildPayload({ currentTime: { sec: 1, nsec: 2 }, didSeek: true }, 1)!;
    await expect(sendCursor("http://127.0.0.1/cursor", "", payload)).resolves.toMatchObject({
      ok: false,
      message: expect.stringContaining("HTTP 409"),
    });
  });

  test("sendCursor cancels an oversized error response after a bounded prefix", async () => {
    const encoder = new TextEncoder();
    const read = vi.fn()
      .mockResolvedValueOnce({ done: false, value: encoder.encode("x".repeat(512)) })
      .mockResolvedValueOnce({ done: false, value: encoder.encode("x".repeat(512)) })
      .mockResolvedValueOnce({ done: false, value: encoder.encode("must-not-be-read") });
    const cancel = vi.fn(async () => undefined);
    const releaseLock = vi.fn();
    const text = vi.fn();
    vi.stubGlobal("fetch", vi.fn(async () => ({
      ok: false,
      status: 413,
      body: { getReader: () => ({ read, cancel, releaseLock }) },
      text,
    } as unknown as Response)));

    const payload = buildPayload({ currentTime: { sec: 1, nsec: 2 } }, 1)!;
    await expect(sendCursor("http://127.0.0.1/cursor", "", payload)).resolves.toEqual({
      ok: false,
      message: `Unity rejected replay time (HTTP 413): ${"x".repeat(200)}\u2026`,
    });
    expect(read).toHaveBeenCalledTimes(2);
    expect(cancel).toHaveBeenCalledTimes(1);
    expect(releaseLock).toHaveBeenCalledTimes(1);
    expect(text).not.toHaveBeenCalled();
  });

  test("readPanelState restores safe persisted fields but not token", () => {
    const state = readPanelState({
      endpoint: " http://127.0.0.1:9999/custom ",
      enabled: false,
      token: "do-not-restore",
    });

    expect(state).toEqual({
      endpoint: "http://127.0.0.1:9999/custom",
      enabled: false,
      token: "",
      maxHz: 60,
      followUnity: false,
    });
  });

  test("readPanelState rejects invalid or non-http endpoints", () => {
    expect(readPanelState({ endpoint: "not a url" }).endpoint).toBe("http://127.0.0.1:8892/v1/replay-cursor");
    expect(readPanelState({ endpoint: "javascript:alert(1)" }).endpoint).toBe("http://127.0.0.1:8892/v1/replay-cursor");
    expect(readPanelState({ endpoint: "https://example.com/replay" }).endpoint).toBe("https://example.com/replay");
  });

  test("readPanelState restores a valid persisted cursor rate and follow flag", () => {
    const state = readPanelState({ maxHz: 30, followUnity: true });
    expect(state.maxHz).toBe(30);
    expect(state.followUnity).toBe(true);

    const fallback = readPanelState({ maxHz: 0, followUnity: "yes" });
    expect(fallback.maxHz).toBe(60);
    expect(fallback.followUnity).toBe(false);
  });

  test("shouldSendCursor rate-limits duplicate and too-fast cursor updates", () => {
    expect(shouldSendCursor(true, { sec: 1, nsec: 2 }, 1, 2, 100, 110, 16)).toBe(false);
    expect(shouldSendCursor(true, { sec: 1, nsec: 3 }, 1, 2, 100, 110, 16)).toBe(false);
    expect(shouldSendCursor(true, { sec: 1, nsec: 3 }, 1, 2, 100, 120, 16)).toBe(true);
  });

  test("shouldSendCursor always sends an explicit seek within the rate window", () => {
    expect(shouldSendCursor(true, { sec: 1, nsec: 2 }, 1, 2, 100, 101, 16, true)).toBe(true);
  });

  test("isBeforeTime compares epoch-scale times without nanosecond multiplication", () => {
    expect(isBeforeTime({ sec: 1_800_000_000, nsec: 999_999_999 }, { sec: 1_800_000_001, nsec: 0 })).toBe(true);
    expect(isBeforeTime({ sec: 1_800_000_001, nsec: 0 }, { sec: 1_800_000_000, nsec: 999_999_999 })).toBe(false);
    expect(isBeforeTime({ sec: 1_800_000_000, nsec: 2 }, { sec: 1_800_000_000, nsec: 3 })).toBe(true);
  });

  test("cloneTimeIfChanged preserves object identity when bounds do not change", () => {
    const first = cloneTimeIfChanged(undefined, { sec: 1, nsec: 2 });
    const second = cloneTimeIfChanged(first, { sec: 1, nsec: 2 });
    const third = cloneTimeIfChanged(second, { sec: 1, nsec: 3 });

    expect(second).toBe(first);
    expect(third).not.toBe(first);
    expect(third).toEqual({ sec: 1, nsec: 3 });
  });

  test("formatReplayTimeUtc caches same timestamp and resets missing replay time", () => {
    const cache = { lastSec: undefined as number | undefined, lastNsec: undefined as number | undefined, text: "" };

    expect(formatReplayTimeUtc(undefined, cache)).toBe("Waiting for Foxglove playback");
    const first = formatReplayTimeUtc({ sec: 1, nsec: 0 }, cache);
    const second = formatReplayTimeUtc({ sec: 1, nsec: 0 }, cache);
    const third = formatReplayTimeUtc({ sec: 2, nsec: 0 }, cache);

    expect(second).toBe(first);
    expect(third).not.toBe(first);
    expect(formatReplayTimeUtc(undefined, cache)).toBe("Waiting for Foxglove playback");
  });
});

describe("Unity Replay Sync panel lifecycle", () => {
  test("forwards a Foxglove seek to loopback by default without seeking the host", async () => {
    vi.useFakeTimers();
    const fetchMock = vi.fn(async (_endpoint: string, _init?: RequestInit) =>
      new Response("", { status: 202 }),
    );
    vi.stubGlobal("fetch", fetchMock);
    const seekPlayback = vi.fn();
    const context = { ...makeReplayCursorPanelTestContext(), seekPlayback };
    const cleanup = initPanel(context);

    try {
      expect(context.watch).toHaveBeenCalledWith("currentTime");
      const startTime = { sec: 1_800_000_000, nsec: 0 };
      const endTime = { sec: 1_800_000_002, nsec: 0 };
      context.onRender?.({ startTime, endTime }, vi.fn());
      await vi.advanceTimersByTimeAsync(250);
      expect(fetchMock).not.toHaveBeenCalled();

      const currentTime = { sec: 1_800_000_001, nsec: 123_456_789 };
      context.onRender?.({ startTime, endTime, currentTime, didSeek: true }, vi.fn());
      await vi.advanceTimersByTimeAsync(250);
      expect(fetchMock).toHaveBeenCalledTimes(1);
      const [endpoint, request] = fetchMock.mock.calls[0]!;
      expect(endpoint).toBe("http://127.0.0.1:8892/v1/replay-cursor");
      expect(request?.method).toBe("POST");
      expect(JSON.parse(request?.body as string)).toMatchObject({
        time: currentTime,
        mode: "seek",
        didSeek: true,
      });
      expect(context.panelElement.querySelector<HTMLInputElement>("#follow")?.checked).toBe(false);
      expect(seekPlayback).not.toHaveBeenCalled();
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("initPanel keeps editable fields mounted across render ticks", () => {
    const context = makeReplayCursorPanelTestContext({ endpoint: "http://127.0.0.1:9000/custom", enabled: true });
    const cleanup = initPanel(context);
    const done = vi.fn();

    context.onRender?.({ currentTime: { sec: 1, nsec: 0 } }, done);
    const endpoint = context.panelElement.querySelector<HTMLInputElement>("#endpoint");
    expect(endpoint?.value).toBe("http://127.0.0.1:9000/custom");

    endpoint!.value = "http://127.0.0.1:9999/typing";
    context.onRender?.({ currentTime: { sec: 2, nsec: 0 } }, done);

    const endpointAfterRender = context.panelElement.querySelector<HTMLInputElement>("#endpoint");
    expect(endpointAfterRender).toBe(endpoint);
    expect(endpointAfterRender?.value).toBe("http://127.0.0.1:9999/typing");
    expect(typeof cleanup).toBe("function");
    cleanup?.();
  });

  test("initPanel persists endpoint and enabled state but not token", () => {
    const context = makeReplayCursorPanelTestContext();

    initPanel(context);
    const endpoint = context.panelElement.querySelector<HTMLInputElement>("#endpoint");
    const token = context.panelElement.querySelector<HTMLInputElement>("#token");
    const enabled = context.panelElement.querySelector<HTMLInputElement>("#enabled");

    endpoint!.value = " http://127.0.0.1:9000/custom ";
    endpoint!.dispatchEvent(new Event("change"));
    token!.value = "plain-text-token";
    token!.dispatchEvent(new Event("change"));
    enabled!.checked = false;
    enabled!.dispatchEvent(new Event("change"));

    expect(context.saveState).toHaveBeenCalledWith({
      endpoint: "http://127.0.0.1:9000/custom",
      enabled: true,
      maxHz: 60,
      followUnity: false,
    });
    expect(context.saveState).toHaveBeenLastCalledWith({
      endpoint: "http://127.0.0.1:9000/custom",
      enabled: false,
      maxHz: 60,
      followUnity: false,
    });
    for (const call of vi.mocked(context.saveState).mock.calls) {
      expect(call[0]).not.toHaveProperty("token");
    }
  });

  test("cleanup removes input listeners before remounting on the same panel element", () => {
    const context = makeReplayCursorPanelTestContext();
    const firstCleanup = initPanel(context);
    firstCleanup?.();
    initPanel(context);

    const endpoint = context.panelElement.querySelector<HTMLInputElement>("#endpoint");
    endpoint!.value = "http://127.0.0.1:9001/remounted";
    endpoint!.dispatchEvent(new Event("change"));

    expect(context.saveState).toHaveBeenCalledTimes(1);
  });

  test("token is not sent to remote plain-http endpoints", async () => {
    const fetchMock = vi.fn(async () => new Response("{}", { status: 202 }));
    vi.stubGlobal("fetch", fetchMock);
    const context = makeReplayCursorPanelTestContext({ endpoint: "http://example.com/replay" });
    initPanel(context);
    const token = context.panelElement.querySelector<HTMLInputElement>("#token");

    token!.value = "session-token";
    token!.dispatchEvent(new Event("change"));
    context.onRender?.({ currentTime: { sec: 4, nsec: 0 } }, vi.fn());

    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(fetchMock).not.toHaveBeenCalled();
    expect(context.panelElement.querySelector("#token-warning")?.textContent).toContain("localhost or HTTPS");
  });

  test("token endpoint warning distinguishes localhost, https, and remote plain-http", () => {
    expect(tokenEndpointWarningMessage("http://127.0.0.1:8892/replay", "token")).toBe("");
    expect(tokenEndpointWarningMessage("https://example.com/replay", "token")).toBe("");
    expect(tokenEndpointWarningMessage("http://example.com/replay", "")).toBe("");
    expect(tokenEndpointWarningMessage("http://example.com/replay", "token")).toContain("localhost or HTTPS");
  });

  test("cleanup aborts an in-flight cursor request", () => {
    let capturedSignal: AbortSignal | undefined;
    vi.stubGlobal(
      "fetch",
      vi.fn((_endpoint: string, init?: RequestInit) => {
        capturedSignal = init?.signal ?? undefined;
        return new Promise<Response>(() => {});
      }),
    );
    const context = makeReplayCursorPanelTestContext();
    const cleanup = initPanel(context);

    context.onRender?.({ currentTime: { sec: 10, nsec: 0 } }, vi.fn());

    expect(capturedSignal?.aborted).toBe(false);
    expect(typeof cleanup).toBe("function");
    cleanup?.();
    expect(capturedSignal?.aborted).toBe(true);
  });

  test("forward path keeps at most one cursor POST in flight until Unity ACKs", () => {
    const fetchMock = vi.fn(() => new Promise<Response>(() => {}));
    vi.stubGlobal("fetch", fetchMock);
    let now = 1_000_000;
    const nowSpy = vi.spyOn(Date, "now").mockImplementation(() => now);
    const context = makeReplayCursorPanelTestContext();
    const cleanup = initPanel(context);

    context.onRender?.({ currentTime: { sec: 1, nsec: 0 } }, vi.fn());
    now += 1000; // well past the rate-limit interval, so only in-flight backpressure can gate
    context.onRender?.({ currentTime: { sec: 2, nsec: 0 } }, vi.fn());

    expect(fetchMock).toHaveBeenCalledTimes(1);
    cleanup?.();
    nowSpy.mockRestore();
  });

  test("forwards the latest cursor observed while the prior POST is in flight", async () => {
    vi.useFakeTimers();
    let resolveFirst: ((response: Response) => void) | undefined;
    let resolveSecond: ((response: Response) => void) | undefined;
    const firstResponse = new Promise<Response>((resolve) => {
      resolveFirst = resolve;
    });
    const secondResponse = new Promise<Response>((resolve) => {
      resolveSecond = resolve;
    });
    const endpoint = "http://127.0.0.1:9998/f04-latest";
    let ownCallCount = 0;
    const fetchMock = vi.fn((requestEndpoint: string, _init?: RequestInit) => {
      if (requestEndpoint !== endpoint) {
        return Promise.reject(new Error("test-only unrelated request"));
      }
      ownCallCount++;
      return ownCallCount === 1 ? firstResponse : secondResponse;
    });
    vi.stubGlobal("fetch", fetchMock);
    vi.setSystemTime(1_000_000);
    const context = makeReplayCursorPanelTestContext({ endpoint });
    const cleanup = initPanel(context);
    try {
      context.onRender?.({ currentTime: { sec: 1, nsec: 0 } }, vi.fn());
      vi.setSystemTime(1_001_000); // beyond the cadence interval; only in-flight backpressure blocks.
      context.onRender?.({ currentTime: { sec: 2, nsec: 0 } }, vi.fn());
      expect(ownCallCount).toBe(1);

      resolveFirst?.(new Response("{}", { status: 202 }));
      await vi.advanceTimersByTimeAsync(0);

      expect(ownCallCount).toBe(2);
      const ownCalls = fetchMock.mock.calls.filter((call) => call[0] === endpoint && call[1] != undefined);
      const secondCall = ownCalls[ownCalls.length - 1];
      expect(secondCall).toBeDefined();
      const secondInit = secondCall![1] as RequestInit;
      expect(JSON.parse(String(secondInit.body)).time).toEqual({ sec: 2, nsec: 0 });
      resolveSecond?.(new Response("{}", { status: 202 }));
      await vi.advanceTimersByTimeAsync(0);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("forwards an explicit same-time seek after the cursor was already delivered", async () => {
    vi.useFakeTimers();
    const endpoint = "http://127.0.0.1:9998/f04-seek";
    let ownCallCount = 0;
    const fetchMock = vi.fn((requestEndpoint: string, _init?: RequestInit) => {
      if (requestEndpoint !== endpoint) {
        return Promise.reject(new Error("test-only unrelated request"));
      }
      ownCallCount++;
      return Promise.resolve(new Response("{}", { status: 202 }));
    });
    vi.stubGlobal("fetch", fetchMock);
    vi.setSystemTime(2_000_000);
    const context = makeReplayCursorPanelTestContext({ endpoint });
    const cleanup = initPanel(context);
    try {
      context.onRender?.({ currentTime: { sec: 7, nsec: 9 }, didSeek: false }, vi.fn());
      await vi.advanceTimersByTimeAsync(0);

      vi.setSystemTime(2_000_001);
      context.onRender?.({ currentTime: { sec: 7, nsec: 9 }, didSeek: true }, vi.fn());
      await vi.advanceTimersByTimeAsync(0);

      expect(ownCallCount).toBe(2);
      const ownCalls = fetchMock.mock.calls.filter((call) => call[0] === endpoint);
      const seekPayload = JSON.parse(String(ownCalls[1]![1]?.body));
      expect(seekPayload.mode).toBe("seek");
      expect(seekPayload.didSeek).toBe(true);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });

  test("forwards an explicit same-time seek queued while an advance is in flight", async () => {
    vi.useFakeTimers();
    let resolveFirst: ((response: Response) => void) | undefined;
    let resolveSecond: ((response: Response) => void) | undefined;
    const firstResponse = new Promise<Response>((resolve) => {
      resolveFirst = resolve;
    });
    const secondResponse = new Promise<Response>((resolve) => {
      resolveSecond = resolve;
    });
    const endpoint = "http://127.0.0.1:9998/f04-same-time-inflight";
    let ownCallCount = 0;
    const fetchMock = vi.fn((requestEndpoint: string, _init?: RequestInit) => {
      if (requestEndpoint !== endpoint) {
        return Promise.reject(new Error("test-only unrelated request"));
      }
      ownCallCount++;
      return ownCallCount === 1 ? firstResponse : secondResponse;
    });
    vi.stubGlobal("fetch", fetchMock);
    vi.setSystemTime(3_000_000);
    const context = makeReplayCursorPanelTestContext({ endpoint });
    const cleanup = initPanel(context);
    try {
      context.onRender?.({ currentTime: { sec: 7, nsec: 9 }, didSeek: false }, vi.fn());
      vi.setSystemTime(3_001_000);
      context.onRender?.({ currentTime: { sec: 7, nsec: 9 }, didSeek: true }, vi.fn());
      expect(ownCallCount).toBe(1);

      resolveFirst?.(new Response("{}", { status: 202 }));
      await vi.advanceTimersByTimeAsync(0);

      expect(ownCallCount).toBe(2);
      const ownCalls = fetchMock.mock.calls.filter((call) => call[0] === endpoint);
      const secondPayload = JSON.parse(String(ownCalls[1]![1]?.body));
      expect(secondPayload.time).toEqual({ sec: 7, nsec: 9 });
      expect(secondPayload.mode).toBe("seek");
      expect(secondPayload.didSeek).toBe(true);
      resolveSecond?.(new Response("{}", { status: 202 }));
      await vi.advanceTimersByTimeAsync(0);
    } finally {
      cleanup?.();
      vi.useRealTimers();
    }
  });
});
