import React, { useEffect, useMemo, useState } from "react";
import { NavLink, useLocation } from "react-router-dom";
import {
  Bell,
  Building2,
  LayoutDashboard,
  Stethoscope,
  Users,
  UserRound,
  UserCheck,
  CalendarDays,
  FlaskConical,
  FolderUp,
  Settings2,
  FileBarChart2,
  ListChecks,
  UserCog,
  ShieldCheck,
  ChevronRight,
  Activity,
  ReceiptIndianRupee,
  CreditCard,
  Pill,
} from "lucide-react";

import "./Sidebar.css";
import { getRoleSessionToken, getRoleProfile } from "../profile/sessionProfile";
import { getClinicDisplayName } from "../utils/clinicDisplay";
import { getDefaultClinicLogo, useClinicInvoiceBranding } from "../utils/clinicBranding";
import { filterItemsByViewPermission, hasAnySavedModulePermissions, useRolePermissionsSync } from "../utils/rolePermissions";
import { fetchMySubscription } from "../utils/subscriptionFlow";

const items = [
  { to: "/dashboard", label: "Dashboard", icon: LayoutDashboard, tone: "blue" },
  { to: "/branches", label: "Branches", icon: Building2, tone: "pink" },
  { to: "/doctors", label: "Doctors", icon: Stethoscope, tone: "green" },
  { to: "/receptionists", label: "Receptionists", icon: UserCheck, tone: "rose" },
  { to: "/nurses", label: "Nurses", icon: UserCog, tone: "orange" },
  { to: "/lab-technicians", label: "Lab Technicians", icon: FlaskConical, tone: "cyan" },
  { to: "/lab-files", label: "Lab Files", icon: FolderUp, tone: "indigo" },
  { to: "/patients", label: "Patients", icon: UserRound, tone: "purple" },
  { to: "/appointments", label: "Appointments", icon: CalendarDays, tone: "emerald" },
  { to: "/DoctorSchedule/schedule", label: "Schedule Settings", icon: Settings2, tone: "red" },
  { to: "/roles", label: "Roles & Permissions", icon: ShieldCheck, tone: "amber" },
  { to: "/users", label: "User Management", icon: Users, tone: "teal" },
  { to: "/pharmacists", label: "Pharmacists", module: "User Management", icon: Pill, tone: "cyan" },
  { to: "/settings", label: "Settings", icon: Settings2, tone: "blue" },
  { to: "/payment-settings", label: "Payment Settings", module: "Settings", icon: CreditCard, tone: "teal" },
  { to: "/subscription", label: "Subscription", icon: ReceiptIndianRupee, tone: "green", alwaysVisible: true },
  { to: "/audit-logs", label: "Audit Logs", icon: ListChecks, tone: "emerald", alwaysVisible: true },
  { to: "/reports", label: "Reports", icon: FileBarChart2, tone: "violet" },
];

const patientItems = [
  { to: "/patient/dashboard", label: "Dashboard", icon: LayoutDashboard, tone: "blue" },
  { to: "/patient/appointments/book", label: "Book Appointment", icon: Stethoscope, tone: "green" },
  { to: "/patient/appointments", label: "Appointments", icon: CalendarDays, tone: "emerald" },
  { to: "/patient/medical-history", label: "Medical History", icon: FileBarChart2, tone: "purple" },
  { to: "/patient/prescriptions", label: "Prescriptions", icon: ListChecks, tone: "orange" },
  { to: "/patient/bills", label: "Billing & Payments", icon: Building2, tone: "blue" },
  { to: "/patient/notifications", label: "Notifications", icon: Bell, tone: "rose" },
];

const superAdminItems = [
  { to: "/superadmin/dashboard", label: "Dashboard", icon: LayoutDashboard, tone: "blue" },
  { to: "/superadmin/admins", label: "Admins", icon: UserCog, tone: "orange" },
  { to: "/superadmin/subscriptions", label: "Subscriptions", icon: ReceiptIndianRupee, tone: "green" },
  { to: "/superadmin/roles", label: "Roles & Permissions", icon: ShieldCheck, tone: "amber" },
  { to: "/superadmin/settings", label: "Settings", icon: Settings2, tone: "blue" },
  { to: "/superadmin/reports", label: "Reports", icon: FileBarChart2, tone: "violet" },
  { to: "/superadmin/audit-logs", label: "Audit Logs", icon: ListChecks, tone: "emerald" },
  { to: "/superadmin/notifications", label: "Notifications", icon: Bell, tone: "rose" },
];

const getProfileClinicId = (profile = {}) =>
  profile.clinicId ||
  profile.hospitalId ||
  profile.assignedClinicId ||
  localStorage.getItem("hospitalId") ||
  localStorage.getItem("clinicId") ||
  "";

function Sidebar({ collapsed = false }) {
  const location = useLocation();

  const isSuperAdmin = location.pathname.startsWith("/superadmin") && Boolean(getRoleSessionToken("superadmin"));
  const isPatient = (location.pathname === "/patient" || location.pathname.startsWith("/patient/")) && Boolean(getRoleSessionToken("patient"));
  const isAdmin = !isSuperAdmin && !isPatient && Boolean(getRoleSessionToken("admin"));
  const profile = getRoleProfile(isSuperAdmin ? "superadmin" : isPatient ? "patient" : "admin");
  const { loading: permissionsLoading } = useRolePermissionsSync(profile);
  const [subscription, setSubscription] = useState(null);
  useEffect(() => {
    let active = true;
    const loadSubscription = () => {
      if (!isAdmin) {
        setSubscription(null);
        return;
      }
      fetchMySubscription()
        .then((value) => { if (active) setSubscription(value); })
        .catch(() => { if (active) setSubscription(null); });
    };
    loadSubscription();
    window.addEventListener("subscriptionUpdated", loadSubscription);
    return () => {
      active = false;
      window.removeEventListener("subscriptionUpdated", loadSubscription);
    };
  }, [isAdmin, profile.hospitalId, profile.userId]);
  const labEntitled = subscription?.includesLab === true && String(subscription.status).toLowerCase() === "active";
  const moduleScopedItems = labEntitled ? items : items.filter((item) => !["Lab Technicians", "Lab Files"].includes(item.label));
  const baseNavItems = isSuperAdmin ? superAdminItems : isPatient ? patientItems : moduleScopedItems;
  const navItems = useMemo(() => {
    if (isSuperAdmin || isPatient) return baseNavItems;
    if (!isAdmin) return [];

    const alwaysVisibleItems = baseNavItems.filter((item) => item.alwaysVisible);
    if (permissionsLoading && !hasAnySavedModulePermissions(profile)) return alwaysVisibleItems;

    const permittedItems = filterItemsByViewPermission(baseNavItems, profile);
    const permittedPaths = new Set(permittedItems.map((item) => item.to));
    return [
      ...permittedItems,
      ...alwaysVisibleItems.filter((item) => !permittedPaths.has(item.to)),
    ];
  }, [baseNavItems, isPatient, isSuperAdmin, isAdmin, permissionsLoading, profile]);

  const clinicId = getProfileClinicId(profile);
  const brandName = isSuperAdmin
    ? "Super Admin"
    : isPatient
      ? "Patient Portal"
      : clinicId
        ? getClinicDisplayName(profile, "Clinic")
        : "Clinic Setup Pending";
  const clinicBrandingScope = useMemo(
    () => ({
      clinicId,
      clinicName: brandName,
      enabled: isAdmin,
    }),
    [brandName, clinicId, isAdmin]
  );
  const clinicBranding = useClinicInvoiceBranding(clinicBrandingScope);
  const defaultSidebarLogoUrl = getDefaultClinicLogo(brandName, clinicId);
  const sidebarLogoUrl = !isSuperAdmin && !isPatient
    ? clinicBranding.logoUrl || defaultSidebarLogoUrl
    : "";

  return (
    <>
      <div className={`sidebar ${!isSuperAdmin && !isPatient ? "sidebar--admin" : ""} ${collapsed ? "collapsed" : ""}`}>

      {/* BRAND LOGO HEADER (NO CROSS SYMBOL) */}
      <div className="sidebar-header" title={brandName}>
        <div className="sidebar-brand-icon">
          {sidebarLogoUrl ? (
            <img
              src={sidebarLogoUrl}
              alt=""
              onError={(event) => {
                event.currentTarget.src = defaultSidebarLogoUrl;
              }}
            />
          ) : (
            <Activity size={20} className="brand-icon" />
          )}
        </div>
        <div className="sidebar-brand-text">
          <h3 title={brandName}>{brandName}</h3>
          <span>{isSuperAdmin ? "Super Admin Console" : "Admin Console"}</span>
        </div>
      </div>

      {/* NAV ITEMS LIST WITH COLORFUL NAMES */}
      <div className="nav">
        {!collapsed && isAdmin && !hasAnySavedModulePermissions(profile) && (
          <p role="status" style={{ padding: 12 }}>
            {permissionsLoading
              ? "Loading permissions..."
              : !clinicId
                ? "Complete clinic setup to unlock modules."
                : "Module permissions unavailable. Contact your administrator."}
          </p>
        )}
        {navItems.map(({ to, label, icon: Icon, tone = "blue" }) => (
          <NavLink
            key={to}
            to={to}
            title={collapsed ? label : undefined}
            className={({ isActive }) =>
              `nav-item nav-item-${tone} ${isActive ? "active" : ""}`
            }
          >
            <div className={`nav-icon-box tone-${tone}`}>
              <Icon size={18} />
            </div>
            <span className={`nav-label text-${tone}`}>{label}</span>
            <ChevronRight size={14} className="nav-arrow" />
          </NavLink>
        ))}
      </div>

      </div>
    </>
  );
}

export default Sidebar;
