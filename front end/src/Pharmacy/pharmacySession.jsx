import { getRoleSessionToken } from "../profile/sessionProfile";
import {
  decodeJwtPayload,
  getClaim,
} from "../Recepitionist/receptionSession";

const sessionValue = (key) =>
  sessionStorage.getItem(key) ||
  localStorage.getItem(key) ||
  "";

export const getPharmacistToken = () =>
  getRoleSessionToken("pharmacist");

export const getPharmacistProfile = () => {
  const token = getPharmacistToken();
  const claims = decodeJwtPayload(token);

  if (!token) {
    return {
      token: "",
      id: "",
      userId: "",
      pharmacistId: "",
      role: "",
      hospitalId: "",
      hospitalName: "",
      branchId: "",
      branchName: "",
      name: "",
      email: "",
    };
  }

  const email =
    getClaim(claims, "email") ||
    sessionValue("pharmacistEmail") ||
    "";

  const name =
    getClaim(
      claims,
      "name",
      "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name"
    ) ||
    sessionValue("pharmacistName") ||
    email ||
    "Pharmacist";

  const hospitalName =
    getClaim(
      claims,
      "HospitalName",
      "hospitalName",
      "ClinicName",
      "clinicName"
    ) ||
    sessionValue("hospitalName") ||
    sessionValue("clinicName") ||
    "";

  const hospitalId =
    getClaim(
      claims,
      "HospitalId",
      "hospitalId",
      "ClinicId",
      "clinicId",
      "hospital_id",
      "clinic_id"
    ) ||
    sessionValue("pharmacistHospitalId") ||
    sessionValue("hospitalId") ||
    "";

  const branchName =
    getClaim(
      claims,
      "BranchName",
      "branchName",
      "Branch",
      "branch"
    ) ||
    sessionValue("pharmacistBranchName") ||
    sessionValue("branchName") ||
    sessionValue("BranchName") ||
    "";

  const branchId =
    getClaim(
      claims,
      "BranchId",
      "branchId",
      "BranchID",
      "branchID"
    ) ||
    sessionValue("pharmacistBranchId") ||
    sessionValue("branchId") ||
    "";

  const staffId =
    getClaim(
      claims,
      "PharmacistId",
      "pharmacistId"
    ) ||
    sessionValue("pharmacistId") ||
    "";

  const userId =
    getClaim(
      claims,
      "UserId",
      "userId",
      "sub",
      "nameid",
      "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier"
    ) ||
    sessionValue("userId") ||
    "";

  return {
    token,
    id: String(staffId),
    userId: String(userId),
    pharmacistId: String(staffId),
    email,
    name,
    role: "Pharmacist",
    hospitalId: String(hospitalId),
    hospitalName,
    branchName,
    branchId: String(branchId),
  };
};

export const isPharmacistSession = () =>
  Boolean(getPharmacistToken());