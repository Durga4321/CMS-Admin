import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Bell, ExternalLink } from "lucide-react";
import { useLocation, useNavigate } from "react-router-dom";
import { fetchNotifications, markNotificationRead } from "../pages/SUPERADMIN/superAdminApi";
import { Trash2 } from "lucide-react";
import { readJwtClaims } from "../config/api";
import { getRoleSessionToken } from "../profile/sessionProfile";
import { fetchMySubscription } from "../utils/subscriptionFlow";
import { resolveNotificationPath } from "../utils/notificationNavigation";
import "./NotificationPopup.css";

const normalizeRole = (role = "") =>
  String(role).trim().toLowerCase().replace(/[^a-z0-9]+/g, "");

const getCurrentRole = () => {
  const explicitRole =
    localStorage.getItem("superAdminRole") ||
    sessionStorage.getItem("superAdminRole") ||
    localStorage.getItem("adminRole") ||
    sessionStorage.getItem("adminRole") ||
    localStorage.getItem("doctorRole") ||
    sessionStorage.getItem("doctorRole") ||
    localStorage.getItem("receptionistRole") ||
    sessionStorage.getItem("receptionistRole") ||
    localStorage.getItem("labRole") ||
    sessionStorage.getItem("labRole") ||
    localStorage.getItem("userRole") ||
    sessionStorage.getItem("userRole") ||
    "";

  const roleKey = normalizeRole(explicitRole);
  if (roleKey.includes("superadmin")) return "superadmin";
  if (roleKey.includes("admin") || roleKey.includes("clinicadmin")) return "admin";
  if (roleKey.includes("doctor")) return "doctor";
  if (roleKey.includes("reception")) return "receptionist";
  if (roleKey.includes("nurse")) return "nurse";
  if (roleKey.includes("lab")) return "labtechnician";
  if (roleKey.includes("pharmac")) return "pharmacist";
  if (roleKey.includes("patient") || roleKey.includes("user")) return "patient";

  const path = String(window.location?.pathname || "").toLowerCase();
  if (path.startsWith("/pharmacy")) return "pharmacist";
  const isAdminPath =
    path &&
    !path.startsWith("/superadmin") &&
    !path.startsWith("/doctor") &&
    !path.startsWith("/reception") &&
    !path.startsWith("/nurse") &&
    !path.startsWith("/lab") &&
    !path.startsWith("/patient");

  if (localStorage.getItem("adminToken") || sessionStorage.getItem("adminToken")) return "admin";
  if (isAdminPath && (localStorage.getItem("token") || sessionStorage.getItem("token"))) return "admin";
  if (localStorage.getItem("doctorToken") || sessionStorage.getItem("doctorToken")) return "doctor";
  if (localStorage.getItem("receptionistToken") || sessionStorage.getItem("receptionistToken")) return "receptionist";
  if (localStorage.getItem("nurseToken") || sessionStorage.getItem("nurseToken")) return "nurse";
  if (localStorage.getItem("labToken") || sessionStorage.getItem("labToken")) return "labtechnician";
  if (localStorage.getItem("patientToken") || sessionStorage.getItem("patientToken")) return "patient";

  return explicitRole;
};

const getCurrentUserKey = () =>
  [
    localStorage.getItem("userEmail"),
    localStorage.getItem("adminEmail"),
    localStorage.getItem("doctorEmail"),
    localStorage.getItem("receptionistEmail"),
    localStorage.getItem("labEmail"),
    localStorage.getItem("email"),
    getCurrentRole(),
  ]
    .filter(Boolean)
    .join("_")
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "_") || "current_user";

const getReadStorageKey = () => `read_notifications_${getCurrentUserKey()}`;
const getDeletedStorageKey = () => `deleted_notifications_${getCurrentUserKey()}`;

const getNotificationKey = (notification = {}) =>
  String(
    notification.id ||
    [
      notification.title,
      notification.message,
      notification.targetUsers,
      notification.createdAt,
    ].join("|")
  );

const readNotificationKeys = () => {
  try {
    const value = JSON.parse(localStorage.getItem(getReadStorageKey()) || "[]");
    return Array.isArray(value) ? value : [];
  } catch {
    return [];
  }
};

const readDeletedNotificationKeys = () => {
  try {
    const value = JSON.parse(localStorage.getItem(getDeletedStorageKey()) || "[]");
    return Array.isArray(value) ? value : [];
  } catch {
    return [];
  }
};

const saveReadNotificationKey = (notification) => {
  const key = getNotificationKey(notification);
  const keys = new Set(readNotificationKeys());
  keys.add(key);
  localStorage.setItem(getReadStorageKey(), JSON.stringify(Array.from(keys)));
  window.dispatchEvent(
    new CustomEvent("cms:notification-read", {
      detail: { key, notification: { ...notification, status: "Read" } },
    })
  );
};

const saveDeletedNotificationKey = (notification) => {
  const key = getNotificationKey(notification);
  const keys = new Set(readDeletedNotificationKeys());
  keys.add(key);
  localStorage.setItem(getDeletedStorageKey(), JSON.stringify(Array.from(keys)));
};

const isDeletedNotification = (notification = {}) => {
  const deletedKeys = new Set(readDeletedNotificationKeys());
  return deletedKeys.has(getNotificationKey(notification));
};

const isSentNotification = (notification = {}) =>
  String(notification.status || "").toLowerCase() === "sent";

const isReadNotification = (notification = {}) =>
  String(notification.status || "").toLowerCase() === "read";

const isUnreadNotification = (notification = {}) =>
  !isSentNotification(notification) && !isReadNotification(notification);

const getStatusLabel = (notification = {}) =>
  isReadNotification(notification) ? "Read" : "Unread";

const isVisibleNotification = (notification = {}) =>
  isSentNotification(notification) || isReadNotification(notification) || isUnreadNotification(notification);

const ADMIN_ROLES = ["admin", "clinicadmin"];
const ACTIVE_USER_ROLES = [
  ...ADMIN_ROLES,
  "doctor",
  "nurse",
  "receptionist",
  "lab",
  "labtechnician",
  "laboratory",
  "user",
  "patient",
];

const matchesTargetUsers = (notification = {}, role = "") => {
  const target = String(notification.targetUsers || "all active users").trim().toLowerCase();
  const r = normalizeRole(role);

  if (!target) return true;

  if (target.includes("all active user") || target === "active users") {
    return ACTIVE_USER_ROLES.includes(r);
  }

  if (target.includes("admin")) {
    return ADMIN_ROLES.includes(r);
  }

  if (target.includes("doctor")) {
    return r === "doctor";
  }

  if (target.includes("nurse")) {
    return r === "nurse";
  }

  if (target.includes("receptionist") || target.includes("reception")) {
    return r === "receptionist";
  }

  if (target.includes("lab") || target.includes("laboratory")) {
    return ["lab", "labtechnician", "laboratory"].includes(r);
  }

  if (target.includes("user") || target.includes("patient")) {
    return ["user", "patient"].includes(r);
  }

  // fallback: show to everyone
  return true;
};

function NotificationPopup({ isSuperAdmin = false }) {
  const [open, setOpen] = useState(false);
  const [notifications, setNotifications] = useState([]);
  const [activeNotification, setActiveNotification] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const ref = useRef(null);
  const navigate = useNavigate();
  const location = useLocation();
  const role = useMemo(() => normalizeRole(getCurrentRole()), []);
  const pathname = String(location.pathname || "").toLowerCase();
  const isOnboardingPath = ["/clinic/setup", "/subscription", "/unauthorized"].some(
    (prefix) => pathname === prefix || pathname.startsWith(`${prefix}/`)
  );
  const roleToken = isSuperAdmin ? getRoleSessionToken("superadmin") : getRoleSessionToken("admin");
  const claims = readJwtClaims(roleToken) || {};
  const hasAdminClinic = Boolean(
    claims.HospitalId ||
    claims.hospitalId ||
    claims.ClinicId ||
    claims.clinicId ||
    localStorage.getItem("hospitalId") ||
    sessionStorage.getItem("hospitalId")
  );
  const shouldFetchNotifications =
    Boolean(roleToken) &&
    (isSuperAdmin || (ADMIN_ROLES.includes(role) && hasAdminClinic && !isOnboardingPath));

  const loadNotifications = useCallback(async () => {
    if (!shouldFetchNotifications) {
      setNotifications([]);
      setActiveNotification(null);
      setLoading(false);
      setError("");
      return true;
    }

    setLoading(true);
    setError("");

    try {
      const items = await fetchNotifications();
      const readKeys = new Set(readNotificationKeys());
      const filtered = items
        .filter(
          (item) =>
            !isDeletedNotification(item) &&
            isVisibleNotification(item) &&
            (isSuperAdmin || matchesTargetUsers(item, role))
        )
        .map((item) =>
          readKeys.has(getNotificationKey(item)) && !isReadNotification(item)
            ? { ...item, status: "Read" }
            : item
        );
      setNotifications(filtered);
      return true;
    } catch (requestError) {
      if (requestError?.status === 401 || requestError?.status === 403) {
        setNotifications([]);
        setError("");
        return false;
      }
      setError(requestError.message || "Unable to load notifications.");
      return true;
    } finally {
      setLoading(false);
    }
  }, [isSuperAdmin, role, shouldFetchNotifications]);

  useEffect(() => {
    if (!shouldFetchNotifications) {
      setNotifications([]);
      setActiveNotification(null);
      setLoading(false);
      setError("");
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

    const runLoad = async () => {
      if (!active) return;
      const shouldContinue = await loadNotifications();
      if (!shouldContinue) {
        stopPolling();
      }
    };

    const startPolling = async () => {
      if (!isSuperAdmin) {
        try {
          const sub = await fetchMySubscription();
          if (!active) return;
          if (String(sub?.status || "").trim().toLowerCase() !== "active") {
            setNotifications([]);
            return;
          }
        } catch {
          if (active) setNotifications([]);
          return;
        }
      }

      if (!active) return;
      await runLoad();
      if (!active) return;

      intervalId = window.setInterval(runLoad, 30000);
      onFocusHandler = () => {
        runLoad();
      };
      window.addEventListener("focus", onFocusHandler);
    };

    startPolling();

    return () => {
      stopPolling();
    };
  }, [isSuperAdmin, loadNotifications, shouldFetchNotifications]);

  useEffect(() => {
    const handleClickOutside = (event) => {
      if (ref.current && !ref.current.contains(event.target)) {
        setOpen(false);
      }
    };

    document.addEventListener("mousedown", handleClickOutside);
    return () => document.removeEventListener("mousedown", handleClickOutside);
  }, []);

  const visibleNotifications = notifications;
  const notificationCount = visibleNotifications.filter((item) => !isReadNotification(item)).length;

  const handleToggle = () => {
    setOpen((current) => !current);
  };

  const handleViewAll = () => {
    setOpen(false);
    if (isSuperAdmin) {
      navigate("/superadmin/notifications");
    }
  };

  return (
    <div className="notification-popup" ref={ref}>
      <button
        type="button"
        className="notification-trigger"
        onClick={handleToggle}
        aria-label="Open notifications"
      >
        <Bell size={18} />
        {notificationCount > 0 ? (
          <span className="notification-badge">
            {notificationCount > 99 ? "99+" : notificationCount}
          </span>
        ) : null}
      </button>

      {open ? (
        <div className="notification-dropdown">
          <div className="notification-dropdown-header">
            <span>Notifications</span>
            {isSuperAdmin ? (
              <button
                type="button"
                className="notification-view-all"
                onClick={handleViewAll}
              >
                View All
                <ExternalLink size={14} />
              </button>
            ) : null}
          </div>

          {loading ? (
            <div className="notification-empty">Loading notifications...</div>
          ) : error ? (
            <div className="notification-empty notification-error">{error}</div>
          ) : visibleNotifications.length === 0 && !activeNotification ? (
            <div className="notification-empty">No notifications available.</div>
          ) : (
            <div className="notification-items">
              <div className="notification-list">
                {visibleNotifications.map((item) => (
                  <button
                    type="button"
                    key={getNotificationKey(item)}
                    className={`notification-item-button ${
                      activeNotification &&
                      getNotificationKey(activeNotification) === getNotificationKey(item)
                        ? "is-active"
                        : ""
                    }`}
                    onClick={async () => {
                      const readItem = { ...item, status: "Read" };
                      setActiveNotification(readItem);
                      saveReadNotificationKey(item);
                      try {
                        if (isSuperAdmin && item.id) await markNotificationRead(item.id);
                      } catch {}
                      setNotifications((current) =>
                        current.map((n) =>
                          getNotificationKey(n) === getNotificationKey(item)
                            ? { ...n, status: "Read" }
                            : n
                        )
                      );
                      if (!isSuperAdmin) {
                        setOpen(false);
                        navigate(resolveNotificationPath(item, { isSuperAdmin }));
                      }
                    }}
                  >
                    <div>
                      <b>{item.title}</b>
                      <p>{item.message}</p>
                    </div>
                    <span
                      className={`notification-status ${
                        isReadNotification(item) ? "is-muted" : "is-active"
                      }`}
                    >
                      {getStatusLabel(item)}
                    </span>
                  </button>
                ))}
                {!visibleNotifications.length ? (
                  <div className="notification-empty">No notifications available.</div>
                ) : null}
              </div>

              <div className="notification-detail">
                {activeNotification ? (
                  <>
                    <div className="notification-detail-header">
                      <div>
                        <h4>{activeNotification.title}</h4>
                      </div>
                      <div style={{ display: "flex", gap: 8, alignItems: "center" }}>
                        <button
                          type="button"
                          className="notification-close"
                          onClick={() => setActiveNotification(null)}
                        >
                          Close
                        </button>
                        <button
                          type="button"
                          className="notification-delete-icon"
                          onClick={() => {
                            if (!activeNotification) return;
                            saveDeletedNotificationKey(activeNotification);
                            setNotifications((current) =>
                              current.filter((n) => getNotificationKey(n) !== getNotificationKey(activeNotification))
                            );
                            setActiveNotification(null);
                          }}
                          aria-label="Delete notification"
                          title="Delete"
                        >
                          <Trash2 size={16} />
                        </button>
                      </div>
                    </div>
                    <p>{activeNotification.message}</p>
                  </>
                ) : (
                  <div className="notification-detail-empty">
                    Select a message to view its full content.
                  </div>
                )}
              </div>
            </div>
          )}
        </div>
      ) : null}
    </div>
  );
}

export default NotificationPopup;









