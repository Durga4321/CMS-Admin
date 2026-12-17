import { getRoleSessionToken } from "../profile/sessionProfile";
import { decodeJwtPayload, getClaim } from "../Recepitionist/receptionSession";

export const LAB_ROLE = "labtechnician";

const sessionValue = (key) => sessionStorage.getItem(key) || localStorage.getItem(key) || "";

export const getLabToken = () => getRoleSessionToken("lab");

export const getLabProfile = () => {
  const token = getLabToken();
  const claims = decodeJwtPayload(token);
  if (!token) return { token: "", id: "", userId: "", role: "", hospitalId: "", branchId: "", name: "", email: "" };
  const email = sessionValue("labEmail") || getClaim(claims, "email") || "";
  const name =
    sessionValue("labName") ||
    getClaim(claims, "name", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name") ||
    email ||
    "Lab Technician";
  const hospitalName =
    sessionValue("hospitalName") ||
    sessionValue("clinicName") ||
    getClaim(claims, "HospitalName", "hospitalName", "ClinicName", "clinicName") ||
    "";
  const hospitalId = getClaim(claims, "HospitalId", "hospitalId", "ClinicId", "clinicId", "hospital_id", "clinic_id") || sessionValue("labHospitalId") || sessionValue("hospitalId") || "";
  const branchName =
    sessionValue("branchName") ||
    sessionValue("BranchName") ||
    getClaim(claims, "BranchName", "branchName", "Branch", "branch") ||
    "";
  const branchId = getClaim(claims, "BranchId", "branchId", "BranchID", "branchID") || sessionValue("labBranchId") || sessionValue("branchId") || "";
  const staffId = getClaim(claims, "LabTechnicianId", "labTechnicianId", "LabId", "labId") || sessionValue("labTechnicianId") || sessionValue("labId") || "";
  const userId = getClaim(claims, "UserId", "userId", "sub", "nameid", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier") || sessionValue("userId") || "";

  return {
    token,
    id: String(staffId),
    userId: String(userId),
    labId: String(staffId),
    labTechnicianId: String(staffId),
    email,
    name,
    role: "Lab Technician",
    hospitalId: String(hospitalId),
    hospitalName,
    hospitalAddress: sessionValue("hospitalAddress") || sessionValue("clinicAddress") || "",
    hospitalPhone: sessionValue("hospitalPhone") || sessionValue("clinicPhone") || sessionValue("contactNumber") || "",
    hospitalEmail: sessionValue("hospitalEmail") || sessionValue("clinicEmail") || "",
    branchName,
    branchId: String(branchId),
    branchAddress: sessionValue("branchAddress") || "",
    branchPhone: sessionValue("branchPhone") || "",
  };
};

export const isLabSession = () => Boolean(getLabToken());
