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
