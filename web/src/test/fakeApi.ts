import { vi } from "vitest";

type Handler = (body: unknown, url: URL) => { status?: number; body?: unknown };

export interface FakeApi {
  calls: { method: string; path: string; body: unknown }[];
  on(method: string, path: string | RegExp, handler: Handler): FakeApi;
}

/** Replaces global fetch with a tiny router, so components talk to a predictable "server". */
export function fakeApi(): FakeApi {
  const routes: { method: string; path: string | RegExp; handler: Handler }[] = [];
  const calls: FakeApi["calls"] = [];

  vi.spyOn(globalThis, "fetch").mockImplementation(async (input, init) => {
    const url = new URL(String(input), "http://localhost");
    const method = init?.method ?? "GET";
    const body = init?.body ? JSON.parse(String(init.body)) : undefined;
    calls.push({ method, path: url.pathname + url.search, body });

    // Last registered wins, so a test can override a default route.
    const route = [...routes].reverse().find((r) =>
      r.method === method && (typeof r.path === "string" ? r.path === url.pathname : r.path.test(url.pathname + url.search)));
    if (!route) return new Response(JSON.stringify({ title: `No fake for ${method} ${url.pathname}` }), { status: 404 });

    const result = route.handler(body, url);
    return new Response(result.body === undefined ? null : JSON.stringify(result.body), {
      status: result.status ?? 200,
      headers: { "Content-Type": "application/json" },
    });
  });

  const api: FakeApi = {
    calls,
    on(method, path, handler) {
      routes.push({ method, path, handler });
      return api;
    },
  };
  return api;
}
