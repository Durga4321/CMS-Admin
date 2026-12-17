import { getRoleSessionToken } from "../../profile/sessionProfile";

export const getAuthToken = () => getRoleSessionToken("doctor");

export const decodeJwtPayload = (token) => {
  try {
    const payload = token?.split(".")?.[1];
    if (!payload || typeof atob !== "function") return null;

    const normalized = payload.replace(/-/g, "+").replace(/_/g, "/");
    const padding = "=".repeat((4 - (normalized.length % 4)) % 4);
    return JSON.parse(atob(normalized + padding));
  } catch {
    return null;
  }
};

const getClaim = (claims, ...keys) => {
  for (const key of keys) {
    if (claims?.[key] !== undefined && claims?.[key] !== null) {
      return claims[key];
    }
  }

  return "";
};

export const getLoggedInDoctor = () => {
  const token = getAuthToken();
  const claims = decodeJwtPayload(token);

  const id =
    getClaim(claims, "DoctorId", "doctorId") ||
    (token ? sessionStorage.getItem("doctorId") || localStorage.getItem("doctorId") : "");

  const name =
    localStorage.getItem("doctorName") ||
    getClaim(
      claims,
      "name",
      "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name"
    );

  if (!token) return { id: "", name: "", email: "", branchId: "", branchName: "", specialization: "" };
  return {
    userId: getClaim(claims, "UserId", "userId", "sub", "nameid", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier"),
    hospitalId: getClaim(claims, "HospitalId", "hospitalId", "ClinicId", "clinicId"),
    id: String(id || "").trim(),
    name: String(name || "").trim(),
    email: localStorage.getItem("doctorEmail") || "",
    branchId:
      localStorage.getItem("doctorBranchId") ||
      localStorage.getItem("branchId") ||
      localStorage.getItem("BranchId") ||
      getClaim(claims, "BranchId", "branchId") ||
      "",
    branchName:
      localStorage.getItem("doctorBranchName") ||
      localStorage.getItem("branchName") ||
      localStorage.getItem("BranchName") ||
      getClaim(claims, "BranchName", "branchName") ||
      "",
    specialization:
      localStorage.getItem("doctorSpecialization") ||
      localStorage.getItem("specialization") ||
      getClaim(claims, "Specialization", "specialization", "DoctorSpecialization", "doctorSpecialization") ||
      "",
  };
};

export const normalizeDoctorName = (value) =>
  String(value || "")
    .replace(/^dr\.?\s+/i, "")
    .replace(/\s+/g, " ")
    .trim()
    .toLowerCase();

export const getRecordDoctorId = (record) =>
  record?.doctorId ??
  record?.DoctorId ??
  record?.doctor?.id ??
  record?.doctor?.doctorId ??
  record?.appointment?.doctorId ??
  record?.appointment?.doctor?.id ??
  "";

export const getRecordDoctorName = (record) =>
  record?.doctorName ||
  record?.DoctorName ||
  record?.doctor?.name ||
  record?.doctor?.doctorName ||
  record?.appointment?.doctorName ||
  record?.appointment?.doctor?.name ||
  "";

export const getRecordBranchId = (record) =>
  record?.branchId ??
  record?.BranchId ??
  record?.branchID ??
  record?.clinicBranchId ??
  record?.ClinicBranchId ??
  record?.branch?.id ??
  record?.branch?.branchId ??
  record?.Branch?.Id ??
  record?.appointment?.branchId ??
  record?.appointment?.BranchId ??
  "";

export const getRecordBranchName = (record) =>
  record?.branchName ||
  record?.BranchName ||
  record?.branch?.name ||
  record?.branch?.branchName ||
  record?.Branch?.Name ||
  record?.appointment?.branchName ||
  record?.appointment?.BranchName ||
  "";

export const hasDoctorReference = (record) =>
  Boolean(getRecordDoctorId(record) || getRecordDoctorName(record));

export const isAssignedToLoggedInDoctor = (
  record,
  doctor = getLoggedInDoctor()
) => {
  const sessionDoctorId = String(doctor?.id || "").trim();
  const recordDoctorId = String(getRecordDoctorId(record) || "").trim();

  if (sessionDoctorId && recordDoctorId) {
    return recordDoctorId === sessionDoctorId;
  }

  const sessionDoctorName = normalizeDoctorName(doctor?.name);
  const recordDoctorName = normalizeDoctorName(getRecordDoctorName(record));

  if (sessionDoctorName && recordDoctorName) {
    return recordDoctorName === sessionDoctorName;
  }

  return false;
};

export const filterByLoggedInDoctor = (
  records,
  doctor = getLoggedInDoctor()
) => {
  const list = Array.isArray(records) ? records : [];
  if (!doctor?.id && !doctor?.name) return [];

  const doctorBranchId = String(doctor?.branchId || "").trim();
  const doctorBranchName = normalizeDoctorName(doctor?.branchName);

  return list.filter((record) => {
    if (!isAssignedToLoggedInDoctor(record, doctor)) return false;
    const recordBranchId = String(getRecordBranchId(record) || "").trim();
    const recordBranchName = normalizeDoctorName(getRecordBranchName(record));
    if (doctorBranchId && recordBranchId) return recordBranchId === doctorBranchId;
    if (doctorBranchName && recordBranchName) return recordBranchName === doctorBranchName;
    return true;
  });
};
