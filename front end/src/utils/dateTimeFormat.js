const IST_TIME_ZONE = "Asia/Kolkata";

const isDateOnly = (value) =>
  typeof value === "string" && /^(?:\d{4}-\d{2}-\d{2}|\d{1,2}[/-]\d{1,2}[/-]\d{4})$/.test(value.trim());

const parseUtcTimestamp = (value) => {
  if (value == null || value === "") return null;
  if (value instanceof Date) {
    return Number.isNaN(value.getTime()) ? null : value;
  }

  const raw = String(value).trim();
  if (!raw || isDateOnly(raw)) return null;

  // Backend DateTime.UtcNow values can arrive either with an explicit UTC
  // suffix/offset or as an ISO timestamp without one. The latter is UTC here.
  const hasTimeZone = /(?:Z|[+-]\d{2}:?\d{2})$/i.test(raw);
  const normalized = /^\d{4}-\d{2}-\d{2}[T ]/.test(raw) && !hasTimeZone
    ? `${raw.replace(" ", "T")}Z`
    : raw;
  const parsed = new Date(normalized);
  return Number.isNaN(parsed.getTime()) ? null : parsed;
};

const datePartsInIST = (date) => new Intl.DateTimeFormat("en-GB", {
  timeZone: IST_TIME_ZONE,
  day: "2-digit",
  month: "2-digit",
  year: "numeric",
}).formatToParts(date).reduce((parts, part) => {
  if (part.type !== "literal") parts[part.type] = part.value;
  return parts;
}, {});

/** Format a date-only value without timezone conversion. */
export const formatDateOnlyDMY = (value, fallback = "-") => {
  if (value == null || value === "") return fallback;
  const raw = String(value).trim();
  const iso = raw.match(/^(\d{4})-(\d{2})-(\d{2})$/);
  if (iso) return `${iso[3]}/${iso[2]}/${iso[1]}`;
  const dmy = raw.match(/^(\d{1,2})[/-](\d{1,2})[/-](\d{4})$/);
  if (dmy) return `${dmy[1].padStart(2, "0")}/${dmy[2].padStart(2, "0")}/${dmy[3]}`;
  return fallback;
};

/** Format a UTC event timestamp in IST, independent of the browser timezone. */
export const formatUtcDateTimeIST = (value, fallback = "-") => {
  if (value == null || value === "") return fallback;
  if (isDateOnly(value)) return formatDateOnlyDMY(value, fallback);
  const date = parseUtcTimestamp(value);
  if (!date) return fallback;

  const dateParts = datePartsInIST(date);
  const timeParts = new Intl.DateTimeFormat("en-IN", {
    timeZone: IST_TIME_ZONE,
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hour12: true,
  }).formatToParts(date).reduce((parts, part) => {
    if (part.type !== "literal") parts[part.type] = part.value;
    return parts;
  }, {});

  return `${dateParts.day}/${dateParts.month}/${dateParts.year}, ${timeParts.hour}:${timeParts.minute}:${timeParts.second} ${String(timeParts.dayPeriod || "").toUpperCase()}`;
};

/** Format a UTC event date in IST; true date-only values are preserved as entered. */
export const formatUtcDateIST = (value, fallback = "-") => {
  if (value == null || value === "") return fallback;
  if (isDateOnly(value)) return formatDateOnlyDMY(value, fallback);
  const date = parseUtcTimestamp(value);
  if (!date) return fallback;
  const parts = datePartsInIST(date);
  return `${parts.day}/${parts.month}/${parts.year}`;
};
