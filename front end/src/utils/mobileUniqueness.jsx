import { apiUrl, getApiSessionToken } from "../config/api";

export const MOBILE_DUPLICATE_MESSAGE = "Mobile number already exists.";

export const normalizeMobileNumber = (value) =>
  String(value ?? "").replace(/\D/g, "");

const PHONE_KEYS = [
  "phone",
  "Phone",
  "phoneNumber",
  "PhoneNumber",
  "mobile",
  "Mobile",
  "mobileNumber",
  "MobileNumber",
  "contactNumber",
  "ContactNumber",
];

const ID_KEYS = [
  "id",
  "Id",
  "_id",
  "doctorId",
  "DoctorId",
  "patientId",
  "PatientId",
  "receptionistId",
  "ReceptionistId",
  "clinicId",
  "ClinicId",
  "userId",
  "UserId",
  "adminId",
  "AdminId",
];

const UNIQUE_PHONE_SOURCES = [
  { source: "Doctor", path: "Doctor", roles: ["admin", "superadmin", "receptionist"] },
  { source: "Receptionist", path: "Receptionist", roles: ["admin"] },
  { source: "Patient", path: "Patient", roles: ["admin", "superadmin", "receptionist", "doctor", "nurse", "pharmacist", "labtechnician"] },
  { source: "Clinics", path: "Clinics", roles: ["admin"] },
  { source: "Branch", path: "Branch", roles: ["admin"] },
  { source: "admins", path: "admins", roles: ["superadmin"] },
  { source: "users", path: "users", roles: ["admin"] },
];

const extractJwtRole = (token) => {
  try {
    const parts = String(token || "").split(".");
    if (parts.length !== 3 || !parts[1]) return "";
    const base64 = parts[1].replace(/-/g, "+").replace(/_/g, "/");
    const padded = base64 + "=".repeat((4 - (base64.length % 4)) % 4);
    const json =
      typeof atob === "function"
        ? atob(padded)
        : Buffer.from(padded, "base64").toString("utf8");
    const claims = JSON.parse(json || "{}");
    const roleClaim =
      claims?.role ??
      claims?.roles ??
      claims?.["http://schemas.microsoft.com/ws/2008/06/identity/claims/role"] ??
      "";
    const resolved = Array.isArray(roleClaim) ? roleClaim[0] : roleClaim;
    return String(resolved || "").trim().toLowerCase();
  } catch {
    return "";
  }
};

const parseListResponse = (data) => {
  if (Array.isArray(data)) return data;
  if (Array.isArray(data?.data)) return data.data;
  if (Array.isArray(data?.items)) return data.items;
  if (Array.isArray(data?.records)) return data.records;
  if (Array.isArray(data?.result)) return data.result;
  if (Array.isArray(data?.branches)) return data.branches;
  return [];
};

const getRecordId = (record = {}) => {
  for (const key of ID_KEYS) {
    const value = record?.[key];
    if (value !== undefined && value !== null && String(value).trim()) {
      return String(value).trim();
    }
  }

  return "";
};

const getRecordPhones = (record = {}) =>
  PHONE_KEYS.map((key) => normalizeMobileNumber(record?.[key])).filter(Boolean);

const isSameRecord = (record, source, current = {}) => {
  if (!current.id) return false;
  if (current.source && current.source !== source) return false;
  return getRecordId(record) === String(current.id).trim();
};

const hasDuplicateInRecords = (records = [], phone, source, current = {}) =>
  records.some(
    (record) =>
      !isSameRecord(record, source, current) &&
      getRecordPhones(record).includes(phone)
  );

const fetchSourceRecords = async ({ path, roles = [] }) => {
  const token =
    getApiSessionToken() ||
    localStorage.getItem("token") ||
    localStorage.getItem("adminToken") ||
    localStorage.getItem("superAdminToken") ||
    localStorage.getItem("patientToken");
  if (!token) return [];
  const role = extractJwtRole(token);
  if (role && roles.length > 0 && !roles.includes(role)) return [];
  const response = await fetch(apiUrl(path), {
    headers: {
      "ngrok-skip-browser-warning": "true",
      Authorization: `Bearer ${token}`,
    },
  });

  if (!response.ok) return [];
  return parseListResponse(await response.json());
};

export const findDuplicateMobileNumber = async (
  mobileNumber,
  {
    current = {},
    localRecords = [],
    localSource = "",
    sources = UNIQUE_PHONE_SOURCES,
  } = {}
) => {
  const phone = normalizeMobileNumber(mobileNumber);
  if (!phone) return null;

  if (
    localRecords.length &&
    hasDuplicateInRecords(localRecords, phone, localSource, current)
  ) {
    return { source: localSource || "local" };
  }

  const results = await Promise.allSettled(
    sources.map(async (sourceConfig) => ({
      ...sourceConfig,
      records: await fetchSourceRecords(sourceConfig),
    }))
  );

  for (const result of results) {
    if (result.status !== "fulfilled") continue;
    const { source, records } = result.value;
    if (hasDuplicateInRecords(records, phone, source, current)) {
      return { source };
    }
  }

  return null;
};

export const validateUniqueMobileNumber = async (mobileNumber, options = {}) => {
  // Editing unrelated fields must not treat an existing linked login as a new duplicate.
  const original = normalizeMobileNumber(options.originalMobileNumber);
  if (options.current?.id && original && normalizeMobileNumber(mobileNumber) === original) {
    return "";
  }
  return (await findDuplicateMobileNumber(mobileNumber, options))
    ? MOBILE_DUPLICATE_MESSAGE
    : "";
};
