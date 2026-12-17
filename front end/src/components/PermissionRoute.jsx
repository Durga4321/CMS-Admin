import React, { useEffect, useState } from "react";
import { fetchMySubscription, isLabModule } from "../utils/subscriptionFlow";
import { Navigate, useLocation } from "react-router-dom";
import { getRoleProfile, getRoleSessionToken } from "../profile/sessionProfile";
import { getLabProfile } from "../Lab/labSession";
import { getNurseProfile } from "../Nurse/nurseSession";
import { getReceptionistProfile } from "../Recepitionist/receptionSession";
import { getLoggedInDoctor } from "../doctors/utils/doctorSession";
import { getStoredHospitalId } from "../utils/branchApi.jsx";
import {
  hasAnyModulePermission,
  useRolePermissionsSync,
} from "../utils/rolePermissions";

const ROLE_FALLBACK_ROUTES = {
  doctor: [
    { module: "Dashboard", to: "/doctor/dashboard" },
    { module: "Consultation", to: "/doctor/consultation" },
    { module: "Prescription", to: "/doctor/prescription" },
    { module: "Appointments", to: "/doctor/appointments" },
    { module: "My Schedule", to: "/doctor/schedule" },
  ],
  receptionist: [
    { module: "Reception Dashboard", to: "/reception/dashboard" },
    { module: "Patients", to: "/reception/patients" },
    { module: ["Appointments", "Book Appointment"], to: "/reception/appointments" },
    { module: "Billing", to: "/reception/billing" },
  ],
  nurse: [
    { module: "Nurse Dashboard", to: "/nurse/dashboard" },
    { module: "Patients", to: "/nurse/patients" },
    { module: "Medical History", to: "/nurse/medical-history" },
    { module: ["Appointments", "Book Appointment"], to: "/nurse/appointments" },
    { module: "Online Bookings", to: "/nurse/appointments/online" },
    { module: "Offline Bookings", to: "/nurse/appointments/offline" },
    { module: "Billing", to: "/nurse/billing" },
  ],
  lab: [
    { module: "Lab Dashboard", to: "/lab/dashboard" },
    { module: "Patients", to: "/lab/patients" },
    { module: "Diagnosis Tests", to: "/lab/diagnosis-tests" },
    { module: "Sample Collection", to: "/lab/sample-collection" },
    { module: "Create Report", to: "/lab/report-create" },
    { module: "Reports", to: "/lab/reports" },
  ],
  admin: [
    { module: "Dashboard", to: "/dashboard" },
    { module: "Branches", to: "/branches" },
    { module: "Doctors", to: "/doctors" },
    { module: "Receptionists", to: "/receptionists" },
    { module: "Nurses", to: "/nurses" },
    { module: "Lab Technicians", to: "/lab-technicians" },
    { module: "Lab Files", to: "/lab-files" },
    { module: "Patients", to: "/patients" },
    { module: "Appointments", to: "/appointments" },
    { module: "Schedule Settings", to: "/DoctorSchedule/schedule" },
    { module: "Roles & Permissions", to: "/roles" },
    { module: "User Management", to: "/users" },
    { module: "Settings", to: "/settings" },
    { module: "Reports", to: "/reports" },
  ],
};

const getPermissionProfile = (roleType = "admin") => {
  if (roleType === "receptionist") return getReceptionistProfile();
  if (roleType === "nurse") return getNurseProfile();
  if (roleType === "lab") return getLabProfile();
  if (roleType === "doctor") {
    const profile = getRoleProfile("doctor");
    const doctor = getLoggedInDoctor();
    return {
      ...profile,
      id: profile.userId || profile.id,
      userId: profile.userId || profile.id,
      doctorId: doctor.id || profile.doctorId,
      email: doctor.email || profile.email,
      name: doctor.name || profile.name,
    };
  }
  return getRoleProfile(roleType);
};

const getFallbackPath = (roleType = "admin", profile = {}, currentModule = "") => {
  const routes = ROLE_FALLBACK_ROUTES[roleType] || ROLE_FALLBACK_ROUTES.admin;
  const match = routes.find(
    (route) =>
      String(route.module) !== String(currentModule) &&
      hasAnyModulePermission(profile, route.module, "View")
  );
  return match?.to || null;
};

function PermissionRoute({ roleType, module, children }) {
  const location = useLocation();
  const profile = getPermissionProfile(roleType);
  const token = getRoleSessionToken(roleType);
  const { loading: permissionsLoading } = useRolePermissionsSync(profile);
  const needsLab = roleType === "admin" && isLabModule(module);
  const needsActiveSubscription = roleType === "admin" && module === "Dashboard" && Boolean(getStoredHospitalId());
  const [labAccess, setLabAccess] = useState(null);
  const [dashboardSubscriptionActive, setDashboardSubscriptionActive] = useState(null);
  useEffect(() => {
    let active = true;
    setLabAccess(null);
    if (needsLab && token) fetchMySubscription().then((subscription) => {
      if (active) setLabAccess(subscription?.includesLab === true && String(subscription.status).toLowerCase() === "active");
    }).catch(() => { if (active) setLabAccess("error"); });
    return () => { active = false; };
  }, [needsLab, module, token]);
  useEffect(() => {
    let active = true;
    if (!needsActiveSubscription || !token) {
      setDashboardSubscriptionActive(null);
      return undefined;
    }
    setDashboardSubscriptionActive(null);
    fetchMySubscription().then((subscription) => {
      if (active) setDashboardSubscriptionActive(String(subscription?.status || "").trim().toLowerCase() === "active");
    }).catch(() => {
      if (active) setDashboardSubscriptionActive("error");
    });
    return () => { active = false; };
  }, [needsActiveSubscription, token]);
  if (!token) return <Navigate to="/login" replace state={{ from: location.pathname }} />;
  if ((needsActiveSubscription && dashboardSubscriptionActive === "error") || (needsLab && labAccess === "error")) return <div className="app-route-loading" role="alert">Unable to verify subscription. Please refresh or contact your administrator.</div>;
  if (needsActiveSubscription && dashboardSubscriptionActive === null) return <div className="app-route-loading">Loading...</div>;
  if (needsActiveSubscription && !dashboardSubscriptionActive) return <Navigate to="/subscription" replace />;
  if (needsLab && labAccess === null) return <div className="app-route-loading">Loading...</div>;
  if (needsLab && !labAccess) return <Navigate to="/subscription" replace />;

  if (permissionsLoading) return <div className="app-route-loading">Loading permissions...</div>;
  const allowed = hasAnyModulePermission(profile, module, "View");
  if (!allowed) {
    const fallback = getFallbackPath(roleType, profile, module);
    if (fallback && fallback !== location.pathname) return <Navigate to={fallback} replace />;
    return <div className="app-route-loading" role="alert">Access denied or permissions unavailable. Please contact your administrator.</div>;
  }

  return children;
}

export default PermissionRoute;
