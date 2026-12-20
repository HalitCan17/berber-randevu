import type { Slot } from "../../api/booking";

export interface Tile {
  startUtc: string; // ISO, UTC
  free: boolean;
  barberIds: string[];
}

const STEP_MS = 15 * 60 * 1000;

/**
 * The API lists only free start times. The wall also shows the taken ones in between, as blank
 * tiles, so the day reads like a real wall: you see how busy it is, not just what is left.
 */
export function buildWall(slots: Slot[]): Tile[] {
  if (slots.length === 0) return [];
  const free = new Map(slots.map((s) => [new Date(s.startUtc).getTime(), s.barberIds]));
  const times = [...free.keys()].sort((a, b) => a - b);
  const first = times[0]!;
  const last = times[times.length - 1]!;

  const wall: Tile[] = [];
  for (let t = first; t <= last; t += STEP_MS) {
    const barberIds = free.get(t);
    wall.push({ startUtc: new Date(t).toISOString(), free: barberIds !== undefined, barberIds: barberIds ?? [] });
  }
  return wall;
}
