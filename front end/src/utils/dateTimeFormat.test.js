import { formatDateOnlyDMY, formatUtcDateIST, formatUtcDateTimeIST } from "./dateTimeFormat";

describe("IST date and time formatting", () => {
  test("converts UTC timestamps to IST and formats DD/MM/YYYY with 12-hour time", () => {
    expect(formatUtcDateTimeIST("2026-12-01T10:15:10Z")).toBe("01/12/2026, 03:45:10 PM");
  });

  test("treats timezone-less backend ISO timestamps as UTC", () => {
    expect(formatUtcDateTimeIST("2026-12-01T10:15:10")).toBe("01/12/2026, 03:45:10 PM");
  });

  test("does not convert an explicit IST offset a second time", () => {
    expect(formatUtcDateTimeIST("2026-12-01T15:45:10+05:30")).toBe("01/12/2026, 03:45:10 PM");
  });

  test("preserves date-only values without timezone conversion", () => {
    expect(formatUtcDateTimeIST("2026-12-01")).toBe("01/12/2026");
    expect(formatDateOnlyDMY("2026-12-01")).toBe("01/12/2026");
    expect(formatUtcDateIST("01/12/2026")).toBe("01/12/2026");
  });

  test("handles midnight date transitions in IST", () => {
    expect(formatUtcDateTimeIST("2026-12-31T20:00:00Z")).toBe("01/01/2027, 01:30:00 AM");
    expect(formatUtcDateIST("2026-12-31T20:00:00Z")).toBe("01/01/2027");
  });

  test("handles null, undefined, and invalid values safely", () => {
    expect(formatUtcDateTimeIST(null)).toBe("-");
    expect(formatUtcDateTimeIST(undefined, "Not available")).toBe("Not available");
    expect(formatUtcDateTimeIST("not a timestamp", "Not available")).toBe("Not available");
  });
});
