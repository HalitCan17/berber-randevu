import { describe, expect, it } from "vitest";
import { buildWall } from "./wall";

const at = (hhmm: string) => `2030-01-07T${hhmm}:00Z`;

describe("buildWall", () => {
  it("is empty when nothing is free", () => {
    expect(buildWall([])).toEqual([]);
  });

  it("fills the gaps between free times with taken tiles, every 15 minutes", () => {
    const wall = buildWall([
      { startUtc: at("06:00"), barberIds: ["a"] },
      { startUtc: at("06:15"), barberIds: ["a"] },
      { startUtc: at("07:00"), barberIds: ["b"] },
    ]);

    expect(wall.map((t) => [t.startUtc.slice(11, 16), t.free])).toEqual([
      ["06:00", true],
      ["06:15", true],
      ["06:30", false],
      ["06:45", false],
      ["07:00", true],
    ]);
    expect(wall[4]?.barberIds).toEqual(["b"]);
  });

  it("accepts the API's offset format and returns ISO UTC strings", () => {
    const wall = buildWall([{ startUtc: "2030-01-07T06:00:00+00:00", barberIds: [] }]);
    expect(wall[0]?.startUtc).toBe("2030-01-07T06:00:00.000Z");
  });
});
