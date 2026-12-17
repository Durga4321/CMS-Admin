import { getRoleSessionToken } from "../profile/sessionProfile";
export const RECEPTIONIST_ROLE = "receptionist";

const sessionValue = (key) => sessionStorage.getItem(key) || localStorage.getItem(key) || "";

export const getReceptionToken = () => getRoleSessionToken("receptionist");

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

export const getClaim = (claims, ...keys) => {
  for (const key of keys) {
    if (claims?.[key] !== undefined && claims?.[key] !== null) return claims[key];
  }

  return "";
};

export const getReceptionistProfile = () => {
  const token = getReceptionToken();
  const claims = decodeJwtPayload(token);
  if (!token) return { token: "", id: "", userId: "", role: "", hospitalId: "", branchId: "", name: "", email: "" };
  const email =
    sessionValue("receptionistEmail") || getClaim(claims, "email") || "";
  const name =
    sessionValue("receptionistName") ||
    getClaim(
      claims,
      "name",
      "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name"
    ) ||
    email;
  const hospitalName =
    sessionValue("hospitalName") ||
    sessionValue("clinicName") ||
    getClaim(claims, "HospitalName", "hospitalName", "ClinicName", "clinicName") ||
    "";
  const hospitalId = getClaim(claims, "HospitalId", "hospitalId", "ClinicId", "clinicId", "hospital_id", "clinic_id") || sessionValue("receptionistHospitalId") || sessionValue("hospitalId") || "";
  const branchName =
    sessionValue("branchName") ||
    sessionValue("BranchName") ||
    getClaim(claims, "BranchName", "branchName", "Branch", "branch") ||
    "";
  const branchId = getClaim(claims, "BranchId", "branchId", "BranchID", "branchID") || sessionValue("receptionistBranchId") || sessionValue("branchId") || "";
  const staffId = getClaim(claims, "ReceptionistId", "receptionistId") || sessionValue("receptionistId") || "";
  const userId = getClaim(claims, "UserId", "userId", "sub", "nameid", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier") || sessionValue("userId") || "";

  return {
    token,
    id: String(staffId),
    userId: String(userId),
    receptionistId: String(staffId),
    email,
    name,
    role: "Receptionist",
    hospitalId: String(hospitalId),
    hospitalName,
    branchName,
    branchId: String(branchId),
  };
};

export const isReceptionistSession = () => Boolean(getReceptionToken());
