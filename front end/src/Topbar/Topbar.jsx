// import React, { useState } from "react";
// import { Bell, Menu, Search, ChevronDown } from "lucide-react";
// import "./Topbar.css";

// function Topbar({ onMenu }) {
//   const [open, setOpen] = useState(false);

//   return (
//     <header className="topbar">

//       {/* LEFT */}
//       <div className="topbar-left">
//         <button className="topbar-menu-btn" onClick={onMenu}>
//           <Menu size={20} />
//         </button>

//         <div className="topbar-search-box">
//           <Search size={16} className="topbar-search-icon" />
//           <input
//             type="text"
//             placeholder="Search patients, doctors, appointments..."
//           />
//         </div>
//       </div>

//       {/* RIGHT */}
//       <div className="topbar-right">

//         {/* Notification */}
//         <div className="topbar-notification">
//           <Bell size={18} />
//           <span className="topbar-dot"></span>
//         </div>

//         {/* Profile */}
//         <div className="topbar-profile" onClick={() => setOpen(!open)}>
//           <div className="topbar-avatar">A</div>

//           <div className="topbar-user-info">
//             <p>Admin</p>
//             <span>Administrator</span>
//           </div>

//           <ChevronDown size={14} />

//           {open && (
//             <div className="topbar-dropdown">
//               <div className="topbar-dropdown-header">
//                 <p className="topbar-name">Admin</p>
//                 <span className="topbar-email">admin@medicore.io</span>
//               </div>

//               <div className="topbar-dropdown-item topbar-logout">
//                 Sign out
//               </div>
//             </div>
//           )}
//         </div>

//       </div>
//     </header>
//   );
// }

// export default Topbar;



import React, { useEffect, useMemo, useState } from "react";

import {
  Menu,
  Search,
  ChevronRight,
} from "lucide-react";
import { useLocation, useNavigate } from "react-router-dom";

import "./Topbar.css";
import NotificationPopup from "../components/NotificationPopup";
import ThemePicker from "../components/ThemePicker";
import UserProfileMenu from "../profile/UserProfileMenu";
import { apiUrl, readJwtClaims } from "../config/api";
import { getRoleSessionToken } from "../profile/sessionProfile";
import { fetchMySubscription } from "../utils/subscriptionFlow";
import {
  adminModuleSearchItems,
  searchModuleItems,
  superAdminModuleSearchItems,
} from "../utils/moduleSearch";

const DASHBOARD_API = apiUrl("Dashboard");
const ONBOARDING_PATHS = ["/clinic/setup", "/subscription", "/unauthorized"];

const getAdminToken = () => getRoleSessionToken("admin");

const hasAdminClinic = (token) => {
  const claims = readJwtClaims(token) || {};
  return Boolean(
    claims.HospitalId ||
    claims.hospitalId ||
    claims.ClinicId ||
    claims.clinicId ||
    localStorage.getItem("hospitalId") ||
    sessionStorage.getItem("hospitalId")
  );
};

const getActivityCount = (data) => {
  const activities =
    data?.recentActivities ||
    data?.data?.recentActivities ||
    data?.result?.recentActivities;

  if (Array.isArray(activities)) return activities.length;

  return Number(
    data?.recentActivityCount ||
    data?.data?.recentActivityCount ||
    data?.result?.recentActivityCount ||
    0
  );
};

function Topbar({ onMenu }) {
  const navigate = useNavigate();
  const location = useLocation();
  const [query, setQuery] = useState("");
  const [showResults, setShowResults] = useState(false);
  const [activityCount, setActivityCount] = useState(0);
  const sessionRole = String(
    localStorage.getItem("adminRole") || sessionStorage.getItem("adminRole") || ""
  )
    .trim()
    .toLowerCase()
    .replace(/[\s_-]+/g, "");
  const isSuperAdmin = location.pathname.startsWith("/superadmin") || sessionRole === "superadmin";
  const searchItems = isSuperAdmin ? superAdminModuleSearchItems : adminModuleSearchItems;
  const areaLabel = isSuperAdmin ? "Super Admin" : "Admin";
  const currentPage = searchItems
    .filter(({ path }) => location.pathname === path || location.pathname.startsWith(`${path}/`))
    .sort((a, b) => b.path.length - a.path.length)[0];
  const fallbackTitle = location.pathname.split("/").filter(Boolean).pop()
    ?.replace(/[-_]/g, " ").replace(/\b\w/g, (letter) => letter.toUpperCase());
  const pageTitle = currentPage?.label === "Dashboard"
    ? `${areaLabel} Dashboard`
    : currentPage?.label || fallbackTitle || `${areaLabel} Dashboard`;
  const placeholder = isSuperAdmin
    ? "Search dashboard, clinics, admins, reports..."
    : "Search patients, doctors, appointments...";

  const results = useMemo(() => {
    const value = query.trim().toLowerCase();
    if (!value) return searchItems;

    return searchModuleItems(searchItems, value);
  }, [query, searchItems]);

  const goTo = (path) => {
    setQuery("");
    setShowResults(false);
    navigate(path);
  };

  const submitSearch = (event) => {
    event.preventDefault();
    if (results[0]) goTo(results[0].path);
  };

  useEffect(() => {
    const pathname = String(location.pathname || "").toLowerCase();
    const isOnboardingPath = ONBOARDING_PATHS.some(
      (prefix) => pathname === prefix || pathname.startsWith(`${prefix}/`)
    );
    const token = getAdminToken();
    const isAdminSession = !isSuperAdmin && Boolean(token) && (!sessionRole || sessionRole === "admin" || sessionRole === "clinicadmin");

    if (!isAdminSession || isOnboardingPath || !hasAdminClinic(token)) {
      setActivityCount(0);
      return undefined;
    }

    let active = true;
    let intervalId = null;
    let onFocusHandler = null;

    const stopPolling = () => {
      active = false;
      if (intervalId !== null) {
        window.clearInterval(intervalId);
        intervalId = null;
      }
      if (onFocusHandler) {
        window.removeEventListener("focus", onFocusHandler);
        onFocusHandler = null;
      }
    };

    const loadActivityCount = async () => {
      if (!active) return;
      try {
        const currentToken = getAdminToken();
        if (!currentToken) {
          stopPolling();
          return;
        }
        const response = await fetch(DASHBOARD_API, {
          headers: {
            "ngrok-skip-browser-warning": "true",
            Authorization: `Bearer ${currentToken}`,
          },
        });

        if (response.status === 401 || response.status === 403) {
          stopPolling();
          if (active) setActivityCount(0);
          return;
        }

        if (!response.ok) return;

        const data = await response.json();
        if (active) setActivityCount(getActivityCount(data));
      } catch {
        // Keep the last successful count when a background refresh fails.
      }
    };

    fetchMySubscription()
      .then((sub) => {
        if (!active) return;
        const isSubActive = String(sub?.status || "").trim().toLowerCase() === "active";
        if (!isSubActive) {
          setActivityCount(0);
          return;
        }

        loadActivityCount();
        intervalId = window.setInterval(loadActivityCount, 30000);
        onFocusHandler = () => loadActivityCount();
        window.addEventListener("focus", onFocusHandler);
      })
      .catch(() => {
        if (active) setActivityCount(0);
      });

    return () => {
      stopPolling();
    };
  }, [isSuperAdmin, sessionRole, location.pathname]);

  return (

    <header className="topbar">

      {/* LEFT */}

      <div className="topbar-left">

        <button
          className="topbar-menu-btn"
          onClick={onMenu}
        >
          <Menu size={20} />
        </button>

        <div className="topbar-title-wrap">
          <h1>{pageTitle}</h1>
          <div className="topbar-crumbs">
            <span>Home</span><ChevronRight size={13} /><span>{areaLabel}</span>
          </div>
        </div>

        <form
          className="topbar-search-box"
          onSubmit={submitSearch}
          onBlur={() => window.setTimeout(() => setShowResults(false), 120)}
        >

          <Search
            size={16}
            className="topbar-search-icon"
          />

          <input
            type="text"
            value={query}
            onChange={(event) => {
              setQuery(event.target.value);
              setShowResults(true);
            }}
            onFocus={() => setShowResults(true)}
            placeholder={placeholder}
          />

          {showResults ? (
            <div className="topbar-search-results">
              {results.length ? (
                results.slice(0, 7).map((item) => (
                  <button
                    type="button"
                    key={item.path}
                    onMouseDown={(event) => event.preventDefault()}
                    onClick={() => goTo(item.path)}
                  >
                    {item.label}
                  </button>
                ))
              ) : (
                <span>No matching module</span>
              )}
            </div>
          ) : null}

        </form>

      </div>

      {/* RIGHT */}

      <div className="topbar-right">
        <ThemePicker />
        <NotificationPopup isSuperAdmin={isSuperAdmin} activityCount={activityCount} />

        <UserProfileMenu roleType="admin" />

      </div>

    </header>
  );
}

export default Topbar;
