import { toTimeInputValue } from "./scheduleSettings";

describe("toTimeInputValue", () => {
  it("converts PM schedule times to 24-hour input values", () => {
    expect(toTimeInputValue("08:00 PM")).toBe("20:00");
  });

  it("converts AM and noon/midnight schedule times", () => {
    expect(toTimeInputValue("08:00 AM")).toBe("08:00");
    expect(toTimeInputValue("12:00 AM")).toBe("00:00");
    expect(toTimeInputValue("12:00 PM")).toBe("12:00");
  });

  it("preserves API times already in 24-hour format", () => {
    expect(toTimeInputValue("20:00:00")).toBe("20:00");
  });
});
