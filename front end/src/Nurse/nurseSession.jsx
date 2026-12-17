import { getRoleSessionToken } from "../profile/sessionProfile";
import { decodeJwtPayload, getClaim } from "../Recepitionist/receptionSession";

export const NURSE_ROLE = "nurse";

const sessionValue = (key) => sessionStorage.getItem(key) || localStorage.getItem(key) || "";

export const getNurseToken = () => getRoleSessionToken("nurse");

export const getNurseProfile = () => {
  const token = getNurseToken();
  const claims = decodeJwtPayload(token);
  if (!token) return { token: "", id: "", userId: "", role: "", hospitalId: "", branchId: "", name: "", email: "" };
  const email = sessionValue("nurseEmail") || getClaim(claims, "email") || "";
  const name =
    sessionValue("nurseName") ||
    getClaim(claims, "name", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name") ||
    email ||
    "Nurse";
  const hospitalName =
    sessionValue("hospitalName") ||
    sessionValue("clinicName") ||
    getClaim(claims, "HospitalName", "hospitalName", "ClinicName", "clinicName") ||
    "";
  const hospitalId = getClaim(claims, "HospitalId", "hospitalId", "ClinicId", "clinicId", "hospital_id", "clinic_id") || sessionValue("nurseHospitalId") || sessionValue("hospitalId") || "";
  const branchName =
    getClaim(claims, "BranchName", "branchName", "Branch", "branch") ||
    sessionValue("nurseBranchName") ||
    sessionValue("branchName") ||
    sessionValue("BranchName") ||
    "";
  const branchId = getClaim(claims, "BranchId", "branchId", "BranchID", "branchID") || sessionValue("nurseBranchId") || sessionValue("branchId") || "";
  const staffId = getClaim(claims, "NurseId", "nurseId") || sessionValue("nurseId") || "";
  const userId = getClaim(claims, "UserId", "userId", "sub", "nameid", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier") || sessionValue("userId") || "";

  return {
    token,
    id: String(staffId),
    userId: String(userId),
    nurseId: String(staffId),
    email,
    name,
    role: "Nurse",
    hospitalId: String(hospitalId),
    hospitalName,
    branchName,
    branchId: String(branchId),
  };
};

export const isNurseSession = () => Boolean(getNurseToken());
