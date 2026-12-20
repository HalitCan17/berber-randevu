import { describe, expect, it } from "vitest";
import { addDays, formatDuration, formatTime, formatWeekdayShort, localDate, upcomingDates } from "./time";

const IST = "Europe/Istanbul"; // UTC+3 all year

describe("shop-local dates", () => {
  it("uses the shop's date, not the visitor's", () => {
    // 22:30 UTC on 6 Jan is already 01:30 on 7 Jan in Istanbul.
    expect(localDate(new Date("2030-01-06T22:30:00Z"), IST)).toBe("2030-01-07");
  });

  it("adds days across month and year ends", () => {
    expect(addDays("2030-12-31", 1)).toBe("2031-01-01");
    expect(addDays("2030-03-01", -1)).toBe("2030-02-28");
  });

  it("lists upcoming dates from the shop's today", () => {
    expect(upcomingDates(new Date("2030-01-06T22:30:00Z"), IST, 3)).toEqual(["2030-01-07", "2030-01-08", "2030-01-09"]);
  });

  it("formats weekdays and times in Turkish, in the shop's zone", () => {
    expect(formatWeekdayShort("2030-01-07")).toBe("Pzt");
    expect(formatTime("2030-01-07T11:30:00Z", IST)).toBe("14:30");
  });

  it("formats durations for people", () => {
    expect(formatDuration(30)).toBe("30 dk");
    expect(formatDuration(60)).toBe("1 sa");
    expect(formatDuration(90)).toBe("1 sa 30 dk");
  });
});

describe("shop-local wall clock", () => {
  it("turns a local time into the right instant", async () => {
    const { zonedToUtc } = await import("./time");
    expect(zonedToUtc("2030-01-07", "10:00", "Europe/Istanbul").toISOString()).toBe("2030-01-07T07:00:00.000Z");
    expect(zonedToUtc("2030-01-07", "00:00", "Europe/Istanbul").toISOString()).toBe("2030-01-06T21:00:00.000Z");
  });

  it("handles a zone on a daylight-saving change day", async () => {
    const { zonedToUtc } = await import("./time");
    // Berlin moves from +1 to +2 on 31 March 2030 at 02:00.
    expect(zonedToUtc("2030-03-31", "01:00", "Europe/Berlin").toISOString()).toBe("2030-03-31T00:00:00.000Z");
    expect(zonedToUtc("2030-03-31", "12:00", "Europe/Berlin").toISOString()).toBe("2030-03-31T10:00:00.000Z");
  });

  it("measures minutes into the shop's day", async () => {
    const { minutesIntoDay } = await import("./time");
    expect(minutesIntoDay("2030-01-07T07:30:00Z", "2030-01-07", "Europe/Istanbul")).toBe(630);
  });
});
