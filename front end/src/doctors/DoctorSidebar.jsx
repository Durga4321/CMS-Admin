import React, { useEffect, useMemo, useState } from "react";
import { NavLink } from "react-router-dom";
import {
  CalendarClock,
  CalendarDays,
  FileText,
  LayoutDashboard,
  Stethoscope,
} from "lucide-react";
import "./DoctorSidebar.css";
import { getRoleProfile } from "../profile/sessionProfile";
import { getClinicDisplayName } from "../utils/clinicDisplay";
import { getDefaultClinicLogo, useClinicInvoiceBranding } from "../utils/clinicBranding";
import { apiUrl, getApiSessionToken, readJwtClaims } from "../config/api";
import { getLoggedInDoctor } from "./utils/doctorSession";
import { filterItemsByViewPermission, hasAnySavedModulePermissions, useRolePermissionsSync } from "../utils/rolePermissions";

const NAV_ITEMS = [
  { label: "Dashboard", icon: LayoutDashboard, path: "/doctor/dashboard", colorScheme: "cyan", tag: "LIVE" },
  { label: "Consultation", icon: Stethoscope, path: "/doctor/consultation", colorScheme: "blue", tag: "EXAM" },
  { label: "Prescription", icon: FileText, path: "/doctor/prescription", colorScheme: "purple", tag: "Rx" },
  { label: "Appointments", icon: CalendarDays, path: "/doctor/appointments", colorScheme: "amber", tag: "QUEUE" },
  { label: "My Schedule", icon: CalendarClock, path: "/doctor/schedule", colorScheme: "emerald", tag: "ROSTER" },
];

const getInitials = (name) =>
  String(name || "D")
    .split(" ")
    .filter(Boolean)
    .map((part) => part[0])
    .join("")
    .slice(0, 2)
    .toUpperCase() || "D";

const parseList = (data) => {
  return [data, data?.data, data?.items, data?.branches, data?.result, data?.data?.items, data?.data?.branches].find(Array.isArray) || [];
};

const getBranchId = (branch = {}) =>
  String(
    branch != null && typeof branch === "object"
      ? branch.branchId ?? branch.BranchId ?? branch.id ?? branch.Id ?? branch.clinicBranchId ?? ""
      : branch ?? ""
  ).trim();

const getBranchName = (branch = {}) =>
  String(
    branch != null && typeof branch === "object"
      ? branch.branchName ?? branch.BranchName ?? branch.name ?? branch.Name ?? branch.branch ?? ""
      : branch ?? ""
  ).trim();

const rememberDoctorBranch = (branch = {}) => {
  const branchId = getBranchId(branch);
  const branchName = getBranchName(branch);
  if (!branchId) return;

  localStorage.setItem("doctorBranchId", branchId);
  localStorage.setItem("DoctorBranchId", branchId);
  localStorage.setItem("branchId", branchId);
  localStorage.setItem("BranchId", branchId);
  if (branchName) {
    localStorage.setItem("doctorBranchName", branchName);
    localStorage.setItem("DoctorBranchName", branchName);
    localStorage.setItem("branchName", branchName);
    localStorage.setItem("BranchName", branchName);
  }

  window.dispatchEvent(
    new CustomEvent("doctorBranchChanged", {
      detail: { branchId, branchName },
    })
  );
};

function DoctorSidebar() {
  const profile = getRoleProfile("doctor");
  const hospitalName = getClinicDisplayName(profile, "Clinic Name");
  const token = getApiSessionToken();
  const claims = readJwtClaims(token);
  const doctor = getLoggedInDoctor();
  const doctorId = String(claims?.DoctorId ?? claims?.doctorId ?? doctor.id ?? "").trim();
  const [branchOptions, setBranchOptions] = useState([]);
  const [branchLoading, setBranchLoading] = useState(true);
  const [branchError, setBranchError] = useState("");
  const [activeBranchId, setActiveBranchId] = useState(String(doctor.branchId || "").trim());
  const branchName = useMemo(() => {
    const selectedBranch = branchOptions.find((branch) => getBranchId(branch) === String(activeBranchId));
    if (branchError) return "";
    return getBranchName(selectedBranch) || String(localStorage.getItem("doctorBranchName") || profile.branchName || "").trim();
  }, [activeBranchId, branchOptions, profile.branchName, branchError]);
  const displayName = profile.name || "Dr. Doctor";
  const permissionProfile = {
    ...profile,
    id: profile.id || doctor.id,
    userId: profile.userId || profile.id || doctor.id,
    doctorId: doctorId || profile.doctorId,
    email: doctor.email || profile.email,
    name: doctor.name || profile.name,
    role: "Doctor",
  };
  const { loading: permissionsLoading } = useRolePermissionsSync(permissionProfile);
  const navItems =
    permissionsLoading && !hasAnySavedModulePermissions(permissionProfile)
      ? []
      : filterItemsByViewPermission(NAV_ITEMS, permissionProfile);
  const clinicBranding = useClinicInvoiceBranding({
    clinicId: profile.clinicId || profile.hospitalId || doctor.clinicId || doctor.hospitalId || localStorage.getItem("hospitalId") || localStorage.getItem("clinicId") || "",
    clinicName: hospitalName,
  });
  const clinicIdForLogo = profile.clinicId || profile.hospitalId || doctor.clinicId || doctor.hospitalId || localStorage.getItem("hospitalId") || localStorage.getItem("clinicId") || "";

  useEffect(() => {
    let isCurrent = true;
    const controller = new AbortController();
    const loadBranches = async () => {
      setBranchLoading(true);
      setBranchError("");
      try {
        if (!token) throw new Error("Doctor session expired. Please log in again.");
        if (!doctorId) throw new Error("Doctor ID is missing.");
        const response = await fetch(apiUrl(`Doctor/${encodeURIComponent(doctorId)}/branches`), {
          headers: { Authorization: `Bearer ${token}`, Accept: "application/json", "ngrok-skip-browser-warning": "true" },
          cache: "no-store",
          signal: controller.signal,
        });
        if (!response.ok) {
          const messages = { 401: "Session expired. Please log in again.", 403: "Branch access denied. Check permissions and subscription.", 500: "Server error while loading branches." };
          throw new Error(messages[response.status] || `Unable to load branches (${response.status}).`);
        }
        const data = await response.json();
        const branches = parseList(data).map((branch) => ({
          ...(branch && typeof branch === "object" ? branch : {}),
          id: getBranchId(branch), branchId: getBranchId(branch),
          name: getBranchName(branch) || getBranchId(branch),
          branchName: getBranchName(branch) || getBranchId(branch),
        })).filter((branch) => branch.id);
        if (!isCurrent) return;
        setBranchOptions(branches);
        const storedBranchId = String(localStorage.getItem("doctorBranchId") || localStorage.getItem("branchId") || "").trim();
        const matchedBranch = branches.find((branch) => branch.id === storedBranchId);
        const nextBranch = matchedBranch || branches[0];
        if (nextBranch) {
          if (!matchedBranch) rememberDoctorBranch(nextBranch);
          setActiveBranchId(nextBranch.id);
        } else {
          setActiveBranchId("");
          setBranchError("No branches returned for this doctor.");
        }
      } catch (error) {
        if (!isCurrent || controller.signal.aborted) return;
        setBranchOptions([]);
        setActiveBranchId("");
        setBranchError(error.message || "Unable to load branches.");
      } finally {
        if (isCurrent) setBranchLoading(false);
      }
    };
    loadBranches();
    return () => { isCurrent = false; controller.abort(); };
  }, [doctorId, token]);

  useEffect(() => {
    const handleBranchChanged = (event) => {
      const nextBranchId = String(event.detail?.branchId || localStorage.getItem("doctorBranchId") || "").trim();
      if (nextBranchId) setActiveBranchId(nextBranchId);
    };

    window.addEventListener("doctorBranchChanged", handleBranchChanged);
    return () => window.removeEventListener("doctorBranchChanged", handleBranchChanged);
  }, []);

  return (
    <aside className="dr-sidebar">
      <div className="dr-brand">
        <div className="dr-brand-icon dr-clinic-logo dr-clinic-logo--emerald">
          <img src={clinicBranding.logoUrl} alt="" onError={(event) => { event.currentTarget.src = getDefaultClinicLogo(hospitalName, clinicIdForLogo); }} />
        </div>
        <div>
          <p className="dr-brand-sub">Clinic Name</p>
          <p className="dr-brand-name">{hospitalName}</p>
          {branchName ? <p className="dr-brand-branch">{branchName}</p> : null}
        </div>
      </div>

      <nav className="dr-nav">
        {permissionsLoading && <p role="status">Loading permissions...</p>}
        {branchLoading && <p role="status">Loading branches...</p>}
        {branchError && <p role="alert">{branchError}</p>}
        {!permissionsLoading && navItems.length === 0 && <p role="status">No accessible modules. Contact your administrator.</p>}
        {navItems.map(({ label, icon: Icon, path, colorScheme, tag }) => (
          <NavLink
            key={path}
            to={path}
            className={({ isActive }) =>
              `dr-nav-link dr-nav-link--${colorScheme || "cyan"} ${isActive ? "active" : ""}`
            }
          >
            <span className="dr-nav-icon-bezel">
              <Icon size={18} className="dr-nav-icon" />
            </span>
            <span className="dr-nav-label">{label}</span>
            {tag ? <span className="dr-nav-tag">{tag}</span> : null}
            <span className="dr-nav-active-pill" aria-hidden="true" />
          </NavLink>
        ))}
      </nav>

      <div className="dr-sidebar-profile">
        <div className="dr-sidebar-avatar">{getInitials(displayName)}</div>
        <div className="dr-sidebar-profile-info">
          <p className="dr-sidebar-profile-name">{displayName}</p>
          <p className="dr-sidebar-profile-role">{hospitalName}</p>
          {branchName ? (
            <p className="dr-sidebar-profile-branch">{branchName}</p>
          ) : null}
          <p className="dr-sidebar-profile-status">
            <span className="dr-status-dot" /> Online
          </p>
        </div>
      </div>
    </aside>
  );
}

export default DoctorSidebar;
