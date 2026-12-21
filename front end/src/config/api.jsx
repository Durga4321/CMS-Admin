const DEFAULT_API_BASE_URL = "";
const DEFAULT_API_ASSET_BASE_URL = DEFAULT_API_BASE_URL;
export const CMS_GLOBAL_SETTINGS_KEY = "cms_global_settings";

const normalizeBaseOrigin = (value) =>
  String(value || "")
    .trim()
    .replace(/\/+$/, "")
    .replace(/\/api$/i, "");

export const API_BASE_URL = normalizeBaseOrigin(
  process.env.REACT_APP_API_BASE_URL ||
    (process.env.NODE_ENV === "development" ? "" : DEFAULT_API_BASE_URL)
);

export const API_ASSET_BASE_URL = normalizeBaseOrigin(
  process.env.REACT_APP_API_ASSET_BASE_URL ||
    (process.env.NODE_ENV === "development" ? "" : API_BASE_URL || DEFAULT_API_ASSET_BASE_URL)
);

export const apiUrl = (path) => {
  const cleanPath = String(path || "")
    .replace(/^\/+/, "")
    .replace(/^api(?:\/|$)/i, "");

  return `${API_BASE_URL}/api/${cleanPath}`;
};

export const assetUrl = (path) => {
  const raw = String(path || "").trim();
  if (!raw) return "";
  if (/^(data:|blob:|https?:\/\/)/i.test(raw)) return raw;

  const cleanPath = raw
    .replace(/\\/g, "/")
    .replace(/^[a-z]:\/+/i, "")
    .replace(/^\/+/, "");

  return `${API_ASSET_BASE_URL}/${cleanPath}`;
};

export const replacePathParams = (path, params = {}) =>
  String(path || "").replace(/{([^}]+)}/g, (_, key) => {
    const value = params[key];
    if (value === undefined || value === null || String(value).trim() === "") {
      throw new Error(`Missing API path parameter: ${key}`);
    }
    return encodeURIComponent(String(value));
  });

export const patientApiUrl = (path, params = {}) => apiUrl(replacePathParams(path, params));

export const getCachedGlobalSettings = () => {
  try {
    const settings = JSON.parse(localStorage.getItem(CMS_GLOBAL_SETTINGS_KEY) || "{}");
    return settings && typeof settings === "object" ? settings : {};
  } catch {
    return {};
  }
};

export const cacheGlobalSettings = (settings = {}) => {
  try {
    localStorage.setItem(CMS_GLOBAL_SETTINGS_KEY, JSON.stringify(settings));
  } catch {
    // Ignore storage failures; API settings are still the source of truth.
  }
  return settings;
};

export const BILLING_API = {
  op: "Billing/op",
  lab: "Billing/lab",
  diagnostic: "Billing/lab",
  pharmacy: "Billing/pharmacy",
};

export const BILLING_API_PATHS = [
  BILLING_API.op,
  BILLING_API.lab,
  BILLING_API.pharmacy,
];

export const getBillingApiPath = (type = "op") => {
  const normalized = String(type || "").trim().toLowerCase();
  if (normalized.includes("pharmacy") || normalized.includes("medicine")) return BILLING_API.pharmacy;
  if (normalized.includes("lab") || normalized.includes("diagnostic") || normalized.includes("diagnosis") || normalized.includes("test")) return BILLING_API.lab;
  return BILLING_API.op;
};

export const PATIENT_API = {
  publicClinics: "public/clinics",
  checkAvailability: "patient-portal/check-availability",
  register: "patient-portal/register",
  dashboard: "patient-portal/dashboard",
  profile: "patient-portal/profile",
  branches: "patient-portal/branches",
  branchDepartments: "patient-portal/branches/{branchId}/departments",
  doctors: "patient-portal/doctors",
  doctorSlots: "patient-portal/doctors/{doctorId}/slots",
  appointments: "patient-portal/appointments",
  appointmentById: "patient-portal/appointments/{id}",
  appointmentQueueStatus: "patient-portal/appointments/{id}/queue-status",
  appointmentToken: "patient-portal/appointments/{id}/token",
  cancelAppointment: "patient-portal/appointments/{id}/cancel",
  rescheduleAppointment: "patient-portal/appointments/{id}/reschedule",
  medicalHistory: "patient-portal/medical-history",
  prescriptions: "patient-portal/prescriptions",
  prescriptionById: "patient-portal/prescriptions/{id}",
  bills: "patient-portal/bills",
  billDetails: "patient-portal/bills/{id}",
  billPay: "patient-portal/bills/{id}/pay",
  notifications: "patient-portal/notifications",
  notificationRead: "patient-portal/notifications/{id}/read",
  notificationDelete: "patient-portal/notifications/{id}",
};


export const API_ENDPOINTS = {
  auth: {
    login: "Auth/login",
    logout: "Auth/logout",
    me: "Auth/me",
    forgotPassword: "Auth/forgot-password",
    verifyOtp: "Auth/verify-otp",
    resetPassword: "Auth/reset-password",
    changePassword: "Auth/change-password",
    registerDoctor: "Auth/register-doctor",
    registerReceptionist: "Auth/register-receptionist",
    registerNurse: "Auth/register-nurse",
  },
  superAdmin: {
    dashboard: "SuperAdmin/dashboard",
    pendingAdminCreations: "superadmin/pending-admin-creations",
    pendingAdminCreation: "superadmin/pending-admin-creations/{id}",
    createAdminFromPurchase: "superadmin/pending-admin-creations/{id}/create-admin",
    summary: "SuperAdmin/summary",
    reportSummary: "SuperAdminReports/summary",
  },
  subscriptions: {
    plans: "subscriptions/plans",
    planById: "subscriptions/plans/{id}",
    publicPlans: "subscriptions/public/plans",
    adminPlans: "subscriptions/admin/plans",
    adminPlanById: "subscriptions/admin/plans/{id}",
    adminPlanPrice: "subscriptions/admin/plans/{id}/price",
    checkout: "subscriptions/checkout",
    history: "subscriptions/history",
    paymentMethods: "subscriptions/payment-methods",
    initiatePayment: "subscriptions/payments/initiate",
    confirmDemoPayment: "subscriptions/demo/payments/confirm",
    pendingPayments: "subscriptions/payments/pending",
    paymentStatus: "subscriptions/payments/{purchaseId}/status",
    upgradeCheckout: "subscriptions/upgrades/checkout",
    activateUpgrade: "subscriptions/upgrades/{purchaseId}/activate",
    renewalCheckout: "subscriptions/renewals/checkout",
    renewalHistory: "subscriptions/renewals/history",
    activateRenewal: "subscriptions/renewals/{purchaseId}/activate",
    requests: "subscription-requests",
    requestById: "subscription-requests/{id}",
    clinicByHospitalId: "clinic-subscriptions/{hospitalId}",
    all: "subscriptions/all",
    my: "subscriptions/my",
  },
  users: {
    list: "users",
    byId: "users/{id}",
    status: "users/{id}/status",
  },
  admins: {
    list: "admins",
    byId: "admins/{id}",
    status: "admins/{id}/status",
  },
  pharmacists: {
    create: "pharmacists",
    list: "pharmacists",
  },
  pharmacy: {
    medicinesImport: "pharmacy/medicines/import",
    medicines: "pharmacy/medicines",
    medicineById: "pharmacy/medicines/{id}",
    medicineActivate: "pharmacy/medicines/{id}/activate",
    pendingPrescriptions: "pharmacy/prescriptions/pending",
    prescriptionById: "pharmacy/prescriptions/{id}",
    dispensePrescription: "pharmacy/prescriptions/{id}/dispense",
    updateDispensingQuantities: "pharmacy/prescriptions/{id}/dispense/quantities",
    appointmentDispensedMedicines: "Billing/appointments/{appointmentId}/dispensed-medicines",
    createOtcSaleDraft: "pharmacy/otc-sales/draft",
    otcSaleById: "pharmacy/otc-sales/{id}",
    confirmOtcSale: "pharmacy/otc-sales/{id}/confirm",
  },
  roles: {
    admins: "roles/admins",
    list: "roles",
    byId: "roles/{id}",
    permissions: "roles/{id}/permissions",
    roleNames: "roles/roles",
  },
  clinics: {
    list: "clinics",
    byId: "clinics/{id}",
  },
  location: {
    pincode: "Location/pincode/{pincode}",
  },
  branches: {
    list: "Branch",
    byId: "Branch/{id}",
  },
  doctors: {
    list: "Doctor",
    byId: "Doctor/{id}",
    status: "Doctor/{id}/status",
    specializations: "Doctor/specializations",
    qualifications: "Doctor/qualifications",
    branches: "Doctor/{doctorId}/branches",
    byBranch: "Doctor/branch/{branchId}",
    dashboard: "Doctor/dashboard",
    patients: "Doctor/patients",
  },
  staff: {
    list: "Staff",
    byId: "Staff/{id}",
    labTechnicians: "Staff/lab-technicians",
    toggleStatus: "Staff/{id}/toggle-status",
  },
  userPermissions: {
    eligibleUsers: "user-permissions/eligible-users",
    user: "user-permissions/users/{userId}",
    me: "user-permissions/me",
  },
  schedule: {
    list: "Schedule",
    byId: "Schedule/{id}",
    doctor: "Schedule/doctor/{doctorId}",
    daySlots: "Schedule/day-slots",
    overrides: "Schedule/overrides",
    leave: "Schedule/overrides/leave",
    leaveById: "Schedule/overrides/leave/{id}",
    timeChange: "Schedule/overrides/time-change",
    branchShift: "Schedule/overrides/branch-shift",
    overrideById: "Schedule/overrides/{id}",
  },
  scheduleSettings: {
    list: "ScheduleSettings",
    byId: "ScheduleSettings/{id}",
    holidays: "ScheduleSettings/holidays",
  },
  patients: {
    list: "Patient",
    byId: "Patient/{id}",
    bloodGroups: "Patient/blood-groupsDropdown",
  },
  patientPortal: PATIENT_API,
  appointments: {
    list: "Appointment",
    status: "Appointment/{id}/status",
    byBranch: "Appointment/branch/{branchId}",
    online: "Appointment/online",
    offline: "Appointment/offline",
    documents: "Appointment/{appointmentId}/documents",
    chiefComplaints: "Appointment/chief-complaints",
  },
  nurse: {
    dashboard: "Nurse/dashboard",
    patients: "Nurse/patients",
    patientById: "Nurse/patients/{patientId}",
    vitals: "Nurse/appointments/{appointmentId}/vitals",
    vitalsHistory: "Nurse/patients/{patientId}/vitals",
  },
  medicalHistory: {
    list: "MedicalHistory/all/{patientId}",
    latest: "MedicalHistory/{patientId}",
    byId: "MedicalHistory/{id}",
  },
  consultation: {
    list: "Consultation",
    byAppointment: "Consultation/appointment/{appointmentId}",
    vitals: "Consultation/appointment/{appointmentId}/vitals",
    diagnosisDropdown: "Consultation/diagnosis-dropdown",
    clinicalNoteTemplates: "Consultation/clinical-note-templates",
  },
  prescription: {
    list: "Prescription",
    byAppointment: "Prescription/appointment/{appointmentId}",
    dosages: "Prescription/dosages",
    frequencies: "Prescription/frequencies",
    medicines: "Prescription/medicineDropdown",
    instructions: "Prescription/Instructiondropdown",
    medicineNotes: "Prescription/medicine-notes",
  },
  lab: {
    dashboard: "Lab/dashboard",
    master: "Lab/master",
    masterById: "Lab/master/{id}",
    importMaster: "Lab/master/import",
    orders: "Lab/orders",
    orderById: "Lab/orders/{id}",
    sampleCollected: "Lab/orders/{id}/sample-collected",
    start: "Lab/orders/{id}/start",
    result: "Lab/orders/{id}/result",
    report: "Lab/orders/{id}/report",
    complete: "Lab/orders/{id}/complete",
  },
  billing: {
    appointments: "Billing/appointments",
    appointmentPrescription: "Billing/appointments/{appointmentId}/prescription",
    op: "Billing/op",
    lab: "Billing/lab",
    pharmacy: "Billing/pharmacy",
    list: "Billing",
    byId: "Billing/{id}",
    payment: "Billing/{billId}/payment",
    paymentHistory: "Billing/{billId}/payments",
  },
  payment: {
    create: "payment/create",
    success: "payment/success",
  },
  dashboard: {
    clinic: "Dashboard",
    revenue: "Dashboard/revenue",
    dailyAppointments: "Dashboard/reports/daily-appointments",
    revenueReport: "Dashboard/reports/revenue",
    doctors: "Dashboard/reports/doctors",
  },
  reports: {
    dailyAppointments: "Report/daily-appointments",
    revenue: "Report/revenue",
    gstSummary: "Report/gst-summary",
    doctorWise: "Report/doctor-wise",
  },
  auditLogs: {
    list: "AuditLogs",
    loginHistory: "AuditLogs/login-history",
    loginHistoryByDate: "login-history",
  },
};

export const endpointUrl = (path, params = {}) => apiUrl(replacePathParams(path, params));

// Share only concurrent API reads. Completed reads are never reused here.
export const createApiReadCoordinator = (fetchRequest, baseUrl) => {
  const pending = new Map();
  let generation = 0;
  return (input, init = {}) => {
    const request = typeof Request !== "undefined" && input instanceof Request ? input : null;
    const method = String(init.method || request?.method || "GET").toUpperCase();
    const rawUrl = typeof input === "string" ? input : input instanceof URL ? input.href : input?.url;
    let url;
    try { url = new URL(rawUrl, baseUrl); } catch { return fetchRequest(input, init); }
    if (!url.pathname.toLowerCase().startsWith("/api/")) return fetchRequest(input, init);
    if (method !== "GET") {
      if (method === "HEAD") return fetchRequest(input, init);
      generation += 1; pending.clear();
      return Promise.resolve(fetchRequest(input, init)).finally(() => {
        generation += 1; pending.clear();
      });
    }
    // Each caller must retain its own cancellation and explicit reload semantics.
    const cache = init.cache || request?.cache || "default";
    if (init.signal || request || ["reload", "no-cache", "no-store"].includes(cache) || init.keepalive) {
      return fetchRequest(input, init);
    }
    const headers = Array.from(new Headers(init.headers).entries()).sort(([a], [b]) => a.localeCompare(b));
    const key = JSON.stringify([generation, url.href, headers, init.credentials || "same-origin", cache,
      init.mode || "cors", init.redirect || "follow", init.referrer || "", init.referrerPolicy || "", init.integrity || ""]);
    let shared = pending.get(key);
    if (!shared) {
      shared = Promise.resolve().then(() => fetchRequest(input, init));
      pending.set(key, shared);
      const cleanup = () => { if (pending.get(key) === shared) pending.delete(key); };
      shared.then(cleanup, cleanup);
    }
    // Every consumer gets an independent body stream.
    return shared.then((response) => response.clone());
  };
};

export const getApiSessionToken = (context = globalThis.window) => {
  const pathname = context.location.pathname.toLowerCase();
  const keys = /^\/superadmin(?:\/|$)/.test(pathname) ? ["superAdminToken"]
    : /^\/pharmacy(?:\/|$)/.test(pathname) ? ["pharmacistToken", "pharmacyToken"]
    : /^\/reception(?:\/|$)/.test(pathname) ? ["receptionistToken", "receptionToken"]
    : /^\/nurse(?:\/|$)/.test(pathname) ? ["nurseToken"]
    : /^\/lab(?:\/|$)/.test(pathname) ? ["labToken"]
    : /^\/doctor(?:\/|$)/.test(pathname) ? ["doctorToken"]
    : /^\/(patient(?:\/|$)|login\/patient(?:\/|$))/.test(pathname) ? ["patientToken"] : ["adminToken"];
  for (const key of [...keys, "token"]) {
    for (const storage of [context.sessionStorage, context.localStorage]) {
      const value = storage?.getItem(key);
      if (!value || value === "static-superadmin-token") continue;
      if (keys[0] === "doctorToken") {
        const claims = readJwtClaims(value);
        if (readJwtRole(claims) !== "doctor") continue;
        if (claims?.exp && Number(claims.exp) <= Date.now() / 1000) continue;
      }
      return value;
    }
  }
  return "";
};

export const readJwtClaims = (token) => {
  const parts = String(token || "").split(".");
  if (parts.length !== 3 || typeof atob !== "function") return null;
  try {
    const normalized = parts[1].replace(/-/g, "+").replace(/_/g, "/");
    const claims = JSON.parse(atob(normalized + "=".repeat((4 - (normalized.length % 4)) % 4)));
    return claims && typeof claims === "object" ? claims : null;
  } catch {
    return null;
  }
};

export const readJwtRole = (claims) =>
  String(
    claims?.role ||
    claims?.["http://schemas.microsoft.com/ws/2008/06/identity/claims/role"] ||
    ""
  ).trim().toLowerCase().replace(/[^a-z0-9]/g, "");

// Only the configured CMS API receives automatic session headers.
export const createApiFetch = (fetchImpl, context = globalThis.window) => {
  const origin = context.location.origin;
  const apiRoot = new URL(apiUrl(""), origin);
  const coordinatedFetch = createApiReadCoordinator(fetchImpl, origin);
  const publicAuthPaths = new Set([
    "/api/auth/login", "/api/auth/forgot-password", "/api/auth/verify-otp",
    "/api/auth/reset-password", "/api/auth/admin/register",
    "/api/auth/admin/verify-otp", "/api/auth/admin/resend-otp",
    "/api/patient-portal/check-availability",
    "/api/patient-portal/register",
    "/api/subscriptions/demo/payments/confirm",
  ]);
  return (input, init = {}) => {
    const request = typeof Request !== "undefined" && input instanceof Request ? input : null;
    const rawUrl = typeof input === "string" ? input : input instanceof URL ? input.href : input?.url;
    let url;
    try { url = new URL(rawUrl, origin); } catch { return fetchImpl(input, init); }
    if (url.origin !== apiRoot.origin || !url.pathname.toLowerCase().startsWith(apiRoot.pathname.toLowerCase())) {
      return fetchImpl(input, init);
    }
    const headers = new Headers(init.headers || request?.headers || {});
    headers.set("ngrok-skip-browser-warning", "true");
    const relativePath = `/api/${url.pathname.slice(apiRoot.pathname.length)}`.toLowerCase().replace(/\/+$/, "");
    const method = String(init.method || request?.method || "GET").toUpperCase();
    const isPublic = publicAuthPaths.has(relativePath) || relativePath.startsWith("/api/public/") ||
      (method === "GET" && (
        relativePath.startsWith("/api/location/pincode/") ||
        ["/api/subscriptions/public/plans", "/api/subscriptions/payment-methods"].includes(relativePath)
      ));
    if (isPublic) {
      headers.delete("Authorization");
    } else if (!headers.has("Authorization")) {
      const token = getApiSessionToken(context);
      if (token) headers.set("Authorization", `Bearer ${token}`);
    }
    const controller = !["GET", "HEAD"].includes(method) ? new AbortController() : null;
    const signal = init.signal || request?.signal;
    const abort = () => controller?.abort(signal?.reason);
    const timeoutMs =
      relativePath === "/api/pharmacy/medicines/import" ||
      (typeof FormData !== "undefined" && init.body instanceof FormData)
        ? 120000
        : 20000;
    let timeout;
    if (controller) {
      if (signal?.aborted) abort();
      else signal?.addEventListener("abort", abort, { once: true });
      timeout = context.setTimeout(() => controller.abort(new Error("Request timed out. Check its status before retrying.")), timeoutMs);
    }
    // Do not reuse completed responses: payment/status reads must remain current.
    return Promise.resolve().then(() => coordinatedFetch(input, {
      ...init, headers, ...(method === "GET" ? { cache: "no-store" } : {}),
      ...(controller ? { signal: controller.signal } : {}),
    })).finally(() => {
      if (timeout) context.clearTimeout(timeout);
      signal?.removeEventListener("abort", abort);
    });
  };
};

// Contracts aligned with the live backend Swagger. Webhook receivers are server-only.
export const PAYMENT_API_CONTRACTS = {
  "POST auth/admin/register": {
    "method": "POST",
    "path": "auth/admin/register",
    "auth": "public",
    "query": [],
    "fields": [
      "name",
      "email",
      "mobileNumber",
      "password"
    ],
    "required": [
      "email",
      "mobileNumber",
      "name",
      "password"
    ]
  },
  "POST auth/admin/verify-otp": {
    "method": "POST",
    "path": "auth/admin/verify-otp",
    "auth": "public",
    "query": [],
    "fields": [
      "email",
      "otp"
    ],
    "required": [
      "email",
      "otp"
    ]
  },
  "POST auth/admin/resend-otp": {
    "method": "POST",
    "path": "auth/admin/resend-otp",
    "auth": "public",
    "query": [],
    "fields": [
      "email"
    ],
    "required": [
      "email"
    ]
  },
  "GET cms-owner/payment-settings": {
    "method": "GET",
    "path": "cms-owner/payment-settings",
    "auth": "superadmin",
    "query": []
  },
  "POST cms-owner/payment-settings": {
    "method": "POST",
    "path": "cms-owner/payment-settings",
    "auth": "superadmin",
    "query": [],
    "fields": [
      "merchantName",
      "mode",
      "appId",
      "secretKey",
      "credentialReference"
    ],
    "required": [
      "appId",
      "merchantName",
      "mode",
      "secretKey"
    ]
  },
  "PUT cms-owner/payment-settings": {
    "method": "PUT",
    "path": "cms-owner/payment-settings",
    "auth": "superadmin",
    "query": [],
    "fields": [
      "merchantName",
      "mode",
      "isEnabled",
      "credentialReference",
      "appId",
      "secretKey",
      "saveCredentialsOnly",
      "confirmLiveMode"
    ],
    "required": [
      "merchantName",
      "mode"
    ]
  },
  "DELETE cms-owner/payment-settings": {
    "method": "DELETE",
    "path": "cms-owner/payment-settings",
    "auth": "superadmin",
    "query": []
  },
  "GET cms-owner/payment-settings/credentials": {
    "method": "GET",
    "path": "cms-owner/payment-settings/credentials",
    "auth": "superadmin",
    "query": []
  },
  "GET cms/payments/reports/subscriptions": {
    "method": "GET",
    "path": "cms/payments/reports/subscriptions",
    "auth": "superadmin",
    "query": [
      "from",
      "to",
      "mode"
    ]
  },
  "POST cms/payments/reports/settlements/reconcile": {
    "method": "POST",
    "path": "cms/payments/reports/settlements/reconcile",
    "auth": "superadmin",
    "query": [],
    "fields": [
      "rows"
    ],
    "required": [],
    "disabled": true
  },
  "POST cms/payments/reports/settlements/sync": {
    "method": "POST",
    "path": "cms/payments/reports/settlements/sync",
    "auth": "superadmin",
    "query": [
      "mode",
      "from",
      "to"
    ]
  },
  "POST cms/payments/reports/disputes/{disputeId}/documents": {
    "method": "POST",
    "path": "cms/payments/reports/disputes/{disputeId}/documents",
    "auth": "superadmin",
    "query": [],
    "upload": true,
    "disabled": true
  },
  "POST cms/payments/reports/disputes/{disputeId}/contest": {
    "method": "POST",
    "path": "cms/payments/reports/disputes/{disputeId}/contest",
    "auth": "superadmin",
    "query": [],
    "fields": [
      "amount",
      "summary",
      "evidenceType",
      "documentIds"
    ],
    "required": [],
    "disabled": true
  },
  "POST cms/payments/reports/disputes/{disputeId}/accept": {
    "method": "POST",
    "path": "cms/payments/reports/disputes/{disputeId}/accept",
    "auth": "superadmin",
    "query": [],
    "disabled": true
  },
  "GET cms/payments/reports/disputes": {
    "method": "GET",
    "path": "cms/payments/reports/disputes",
    "auth": "superadmin",
    "query": [
      "mode",
      "status"
    ]
  },
  "POST cms/subscription-payments/create-order/{purchaseId}": {
    "method": "POST",
    "path": "cms/subscription-payments/create-order/{purchaseId}",
    "auth": "hospital",
    "query": [
      "restart"
    ]
  },
  "POST cms/subscription-payments/verify": {
    "method": "POST",
    "path": "cms/subscription-payments/verify",
    "auth": "admin",
    "query": [],
    "fields": [
      "purchaseId",
      "orderId"
    ],
    "required": []
  },
  "GET cms/subscription-payments/{purchaseId}/status": {
    "method": "GET",
    "path": "cms/subscription-payments/{purchaseId}/status",
    "auth": "hospital",
    "query": [
      "refresh"
    ]
  },
  "POST cms/subscription-payments/{purchaseId}/reconcile": {
    "method": "POST",
    "path": "cms/subscription-payments/{purchaseId}/reconcile",
    "auth": "admin",
    "query": []
  },
  "POST cms/subscription-payments/{purchaseId}/resume": {
    "method": "POST",
    "path": "cms/subscription-payments/{purchaseId}/resume",
    "auth": "admin",
    "query": [
      "restart"
    ]
  },
  "POST cms/subscription-payments/refunds/{purchaseId}": {
    "method": "POST",
    "path": "cms/subscription-payments/refunds/{purchaseId}",
    "auth": "superadmin",
    "query": [],
    "fields": [
      "amount",
      "reason",
      "idempotencyKey"
    ],
    "required": []
  },
  "POST cms/subscription-payments/refunds/{refundId}/reconcile": {
    "method": "POST",
    "path": "cms/subscription-payments/refunds/{refundId}/reconcile",
    "auth": "superadmin",
    "query": []
  },
  "GET hospital/payment-onboarding": {
    "method": "GET",
    "path": "hospital/payment-onboarding",
    "auth": "hospital",
    "query": []
  },
  "POST hospital/payment-onboarding/submit": {
    "method": "POST",
    "path": "hospital/payment-onboarding/submit",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/orders": {
    "method": "POST",
    "path": "hospital-payments/orders",
    "auth": "hospital",
    "query": [],
    "fields": [
      "billingId",
      "amount",
      "idempotencyKey"
    ],
    "required": []
  },
  "GET hospital-payments/orders/{localOrderId}": {
    "method": "GET",
    "path": "hospital-payments/orders/{localOrderId}",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/bills/{billingId}/orders": {
    "method": "GET",
    "path": "hospital-payments/bills/{billingId}/orders",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/gateway-status": {
    "method": "GET",
    "path": "hospital-payments/gateway-status",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/orders/{localOrderId}/cancel": {
    "method": "POST",
    "path": "hospital-payments/orders/{localOrderId}/cancel",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/verify": {
    "method": "POST",
    "path": "hospital-payments/verify",
    "auth": "hospital",
    "query": [],
    "fields": [
      "localOrderId",
      "cashfreePaymentId"
    ],
    "required": []
  },
  "POST hospital-payments/transactions/{transactionId}/refunds": {
    "method": "POST",
    "path": "hospital-payments/transactions/{transactionId}/refunds",
    "auth": "hospital",
    "query": [],
    "fields": [
      "amount",
      "reason",
      "idempotencyKey"
    ],
    "required": [
      "idempotencyKey"
    ]
  },
  "POST hospital-payments/refunds/{refundId}/reconcile": {
    "method": "POST",
    "path": "hospital-payments/refunds/{refundId}/reconcile",
    "auth": "hospital",
    "query": [
      "refundId"
    ]
  },
  "POST hospital-payments/disputes/{disputeId}/documents": {
    "method": "POST",
    "path": "hospital-payments/disputes/{disputeId}/documents",
    "auth": "hospital",
    "query": [],
    "upload": true,
    "idempotent": true
  },
  "POST hospital-payments/disputes/{disputeId}/contest": {
    "method": "POST",
    "path": "hospital-payments/disputes/{disputeId}/contest",
    "auth": "hospital",
    "query": [],
    "fields": [
      "amount",
      "summary",
      "evidenceType",
      "documentIds"
    ],
    "required": [],
    "idempotent": true
  },
  "POST hospital-payments/disputes/{disputeId}/accept": {
    "method": "POST",
    "path": "hospital-payments/disputes/{disputeId}/accept",
    "auth": "hospital",
    "query": [],
    "idempotent": true
  },
  "GET hospital-payments/disputes": {
    "method": "GET",
    "path": "hospital-payments/disputes",
    "auth": "hospital",
    "query": [
      "status"
    ]
  },
  "POST hospital-payments/settlements/sync": {
    "method": "POST",
    "path": "hospital-payments/settlements/sync",
    "auth": "hospital",
    "query": [
      "from",
      "to"
    ]
  },
  "POST hospital-payments/settlements/reconcile": {
    "method": "POST",
    "path": "hospital-payments/settlements/reconcile",
    "auth": "hospital",
    "query": [
      "settlementRecordId"
    ],
    "fields": [
      "rows"
    ],
    "required": [
      "rows"
    ]
  },
  "GET hospital-payments/reports/revenue": {
    "method": "GET",
    "path": "hospital-payments/reports/revenue",
    "auth": "hospital",
    "query": [
      "from",
      "to",
      "mode"
    ]
  },
  "GET hospital/payment-settings": {
    "method": "GET",
    "path": "hospital/payment-settings",
    "auth": "hospital",
    "query": []
  },
  "POST hospital/payment-settings": {
    "method": "POST",
    "path": "hospital/payment-settings",
    "auth": "hospital",
    "query": [],
    "fields": [
      "merchantName",
      "mode",
      "appId",
      "secretKey",
      "credentialReference"
    ],
    "required": [
      "appId",
      "merchantName",
      "mode",
      "secretKey"
    ]
  },
  "PUT hospital/payment-settings": {
    "method": "PUT",
    "path": "hospital/payment-settings",
    "auth": "hospital",
    "query": [],
    "fields": [
      "merchantName",
      "mode",
      "isEnabled",
      "credentialReference",
      "appId",
      "secretKey",
      "saveCredentialsOnly",
      "confirmLiveMode"
    ],
    "required": [
      "merchantName",
      "mode"
    ]
  },
  "DELETE hospital/payment-settings": {
    "method": "DELETE",
    "path": "hospital/payment-settings",
    "auth": "hospital",
    "query": []
  },
  "GET hospital/payment-settings/credentials": {
    "method": "GET",
    "path": "hospital/payment-settings/credentials",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/qrs": {
    "method": "POST",
    "path": "hospital-payments/qrs",
    "auth": "hospital",
    "query": [],
    "fields": [
      "billingId",
      "amount",
      "idempotencyKey",
      "desktopBrowser",
      "desktopOs"
    ],
    "required": []
  },
  "GET hospital-payments/qrs/{id}": {
    "method": "GET",
    "path": "hospital-payments/qrs/{id}",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/links": {
    "method": "POST",
    "path": "hospital-payments/links",
    "auth": "hospital",
    "query": [],
    "fields": [
      "billingId",
      "amount",
      "idempotencyKey",
      "expiryHours",
      "purpose"
    ],
    "required": []
  },
  "POST hospital-payments/links/{id}/revoke": {
    "method": "POST",
    "path": "hospital-payments/links/{id}/revoke",
    "auth": "hospital",
    "query": [
      "reason"
    ]
  },
  "GET public/hospital-payments/{token}": {
    "method": "GET",
    "path": "public/hospital-payments/{token}",
    "auth": "public",
    "query": []
  },
  "GET public/hospital-payments/{token}/status": {
    "method": "GET",
    "path": "public/hospital-payments/{token}/status",
    "auth": "public",
    "query": []
  },
  "GET hospital-payments/reports/export": {
    "method": "GET",
    "path": "hospital-payments/reports/export",
    "auth": "hospital",
    "query": [
      "fromUtc",
      "toUtc"
    ],
    "responseType": "blob"
  },
  "GET hospital-payments/reconciliation/candidates": {
    "method": "GET",
    "path": "hospital-payments/reconciliation/candidates",
    "auth": "hospital",
    "query": [
      "limit"
    ]
  },
  "POST hospital-payments/reconciliation/run": {
    "method": "POST",
    "path": "hospital-payments/reconciliation/run",
    "auth": "hospital",
    "query": [],
    "fields": [
      "paymentSource",
      "gatewayPaymentId",
      "orderId",
      "qrId"
    ],
    "required": []
  },
  "POST hospital-payments/reconciliation/batch": {
    "method": "POST",
    "path": "hospital-payments/reconciliation/batch",
    "auth": "hospital",
    "query": [],
    "fields": [
      "payments"
    ],
    "required": []
  },
  "GET hospital-payments/reconciliation/summary": {
    "method": "GET",
    "path": "hospital-payments/reconciliation/summary",
    "auth": "hospital",
    "query": [
      "minimumAgeMinutes"
    ]
  },
  "GET hospital-payments/recovery/summary": {
    "method": "GET",
    "path": "hospital-payments/recovery/summary",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/reconciliation/history": {
    "method": "GET",
    "path": "hospital-payments/reconciliation/history",
    "auth": "hospital",
    "query": [
      "limit"
    ]
  },
  "POST hospital-payments/reconciliation/discovered-batch": {
    "method": "POST",
    "path": "hospital-payments/reconciliation/discovered-batch",
    "auth": "hospital",
    "query": [
      "limit",
      "minimumAgeMinutes",
      "dryRun"
    ]
  },
  "GET platform/payment-onboarding/hospitals": {
    "method": "GET",
    "path": "platform/payment-onboarding/hospitals",
    "auth": "superadmin",
    "query": []
  },
  "PUT platform/payment-onboarding/hospitals/{hospitalId}": {
    "method": "PUT",
    "path": "platform/payment-onboarding/hospitals/{hospitalId}",
    "auth": "superadmin",
    "query": [],
    "fields": [
      "status",
      "providerMerchantAccountId",
      "notes",
      "mode"
    ],
    "required": []
  },
  "GET platform/payment-onboarding/cms-owner": {
    "method": "GET",
    "path": "platform/payment-onboarding/cms-owner",
    "auth": "superadmin",
    "query": []
  },
  "POST platform/payment-onboarding/cms-owner/submit": {
    "method": "POST",
    "path": "platform/payment-onboarding/cms-owner/submit",
    "auth": "superadmin",
    "query": []
  },
  "PUT platform/payment-onboarding/cms-owner": {
    "method": "PUT",
    "path": "platform/payment-onboarding/cms-owner",
    "auth": "superadmin",
    "query": [],
    "fields": [
      "status",
      "providerMerchantAccountId",
      "notes",
      "mode"
    ],
    "required": []
  },
  "GET superadmin/admin-onboarding": {
    "method": "GET",
    "path": "superadmin/admin-onboarding",
    "auth": "superadmin",
    "query": []
  },
  "GET superadmin/admin-onboarding/{adminId}": {
    "method": "GET",
    "path": "superadmin/admin-onboarding/{adminId}",
    "auth": "superadmin",
    "query": []
  },
  "GET hospital-payments/settlements": {
    "method": "GET",
    "path": "hospital-payments/settlements",
    "auth": "hospital",
    "query": [
      "mode",
      "page",
      "pageSize"
    ]
  },
  "POST hospital-payments/settlements/{settlementRecordId}/reconcile": {
    "method": "POST",
    "path": "hospital-payments/settlements/{settlementRecordId}/reconcile",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/qrs/orders/{localOrderId}": {
    "method": "GET",
    "path": "hospital-payments/qrs/orders/{localOrderId}",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/qrs/orders/{localOrderId}/reconcile": {
    "method": "POST",
    "path": "hospital-payments/qrs/orders/{localOrderId}/reconcile",
    "auth": "hospital",
    "query": [
      "waitForPayment"
    ]
  },
  "GET hospital-payments/links/{id}": {
    "method": "GET",
    "path": "hospital-payments/links/{id}",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/links/{id}/reconcile": {
    "method": "POST",
    "path": "hospital-payments/links/{id}/reconcile",
    "auth": "hospital",
    "query": []
  },
  "POST hospital/payment-settings/test-connection": {
    "method": "POST",
    "path": "hospital/payment-settings/test-connection",
    "auth": "hospital",
    "query": [],
    "fields": [
      "mode",
      "credentialId",
      "orderId"
    ],
    "required": [
      "mode"
    ]
  },
  "POST cms-owner/payment-settings/test-connection": {
    "method": "POST",
    "path": "cms-owner/payment-settings/test-connection",
    "auth": "superadmin",
    "query": [],
    "fields": ["mode"],
    "required": ["mode"]
  },
  "GET hospital-payments/reports/revenue/branches": {
    "method": "GET",
    "path": "hospital-payments/reports/revenue/branches",
    "auth": "hospital",
    "query": [
      "from",
      "to",
      "mode"
    ]
  },
  "GET Appointment/{appointmentId}/payment-context": {
    "method": "GET",
    "path": "Appointment/{appointmentId}/payment-context",
    "auth": "hospital",
    "query": []
  },
  "GET patient/appointments/{appointmentId}/payment-status": {
    "method": "GET",
    "path": "patient/appointments/{appointmentId}/payment-status",
    "auth": "patient",
    "query": []
  },
  "GET hospital-payments/disputes/paged": {
    "method": "GET",
    "path": "hospital-payments/disputes/paged",
    "auth": "hospital",
    "query": [
      "status",
      "page",
      "pageSize"
    ]
  },
  "GET hospital-payments/disputes/{disputeId}": {
    "method": "GET",
    "path": "hospital-payments/disputes/{disputeId}",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/transactions/{transactionId}/disputes/discover": {
    "method": "POST",
    "path": "hospital-payments/transactions/{transactionId}/disputes/discover",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/disputes/{disputeId}/verify-payment": {
    "method": "POST",
    "path": "hospital-payments/disputes/{disputeId}/verify-payment",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/disputes/{disputeId}/reconcile": {
    "method": "POST",
    "path": "hospital-payments/disputes/{disputeId}/reconcile",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/disputes/{disputeId}/chargeback/reconcile": {
    "method": "POST",
    "path": "hospital-payments/disputes/{disputeId}/chargeback/reconcile",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/disputes/{disputeId}/validate-action": {
    "method": "POST",
    "path": "hospital-payments/disputes/{disputeId}/validate-action",
    "auth": "hospital",
    "query": [
      "action"
    ]
  },
  "GET hospital-payments/disputes/{disputeId}/action-status": {
    "method": "GET",
    "path": "hospital-payments/disputes/{disputeId}/action-status",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/disputes/{disputeId}/financial-exposure": {
    "method": "GET",
    "path": "hospital-payments/disputes/{disputeId}/financial-exposure",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/disputes/{disputeId}/actions/{actionId}": {
    "method": "GET",
    "path": "hospital-payments/disputes/{disputeId}/actions/{actionId}",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/disputes/{disputeId}/actions": {
    "method": "GET",
    "path": "hospital-payments/disputes/{disputeId}/actions",
    "auth": "hospital",
    "query": [
      "page",
      "pageSize"
    ]
  },
  "GET hospital-payments/webhooks/disputes/inbox": {
    "method": "GET",
    "path": "hospital-payments/webhooks/disputes/inbox",
    "auth": "hospital",
    "query": [
      "page",
      "pageSize",
      "mode"
    ]
  },
  "POST hospital-payments/webhooks/disputes/inbox/{eventId}/recover": {
    "method": "POST",
    "path": "hospital-payments/webhooks/disputes/inbox/{eventId}/recover",
    "auth": "hospital",
    "query": []
  },
  "POST hospital-payments/settlements/{settlementRecordId}/chargeback/candidates/import": {
    "method": "POST",
    "path": "hospital-payments/settlements/{settlementRecordId}/chargeback/candidates/import",
    "auth": "hospital",
    "query": []
  },
  "GET hospital-payments/settlements/{settlementRecordId}/chargeback/adjustments": {
    "method": "GET",
    "path": "hospital-payments/settlements/{settlementRecordId}/chargeback/adjustments",
    "auth": "hospital",
    "query": [
      "page",
      "pageSize"
    ]
  },
  "GET cms/payments/reports/hospital-chargebacks": {
    "method": "GET",
    "path": "cms/payments/reports/hospital-chargebacks",
    "auth": "superadmin",
    "query": [
      "hospitalId",
      "mode",
      "from",
      "to"
    ]
  },
  "GET cms/payments/reports/disputes/paged": {
    "method": "GET",
    "path": "cms/payments/reports/disputes/paged",
    "auth": "superadmin",
    "query": [
      "mode",
      "status",
      "page",
      "pageSize"
    ]
  },
  "POST cms/payments/reports/disputes/{disputeId}/verify-payment": {
    "method": "POST",
    "path": "cms/payments/reports/disputes/{disputeId}/verify-payment",
    "auth": "superadmin",
    "query": []
  },
  "POST cms/payments/reports/disputes/{disputeId}/reconcile": {
    "method": "POST",
    "path": "cms/payments/reports/disputes/{disputeId}/reconcile",
    "auth": "superadmin",
    "query": []
  },
  "POST cms/payments/reports/disputes/{disputeId}/validate-action": {
    "method": "POST",
    "path": "cms/payments/reports/disputes/{disputeId}/validate-action",
    "auth": "superadmin",
    "query": [
      "action"
    ]
  },
  "GET cms/payments/reports/disputes/inbox": {
    "method": "GET",
    "path": "cms/payments/reports/disputes/inbox",
    "auth": "superadmin",
    "query": [
      "mode",
      "page",
      "pageSize"
    ]
  },
  "GET cms/payments/reports/settlements": {
    "method": "GET",
    "path": "cms/payments/reports/settlements",
    "auth": "superadmin",
    "query": [
      "mode",
      "page",
      "pageSize"
    ]
  },
  "POST cms/payments/reports/settlements/{settlementRecordId}/reconcile": {
    "method": "POST",
    "path": "cms/payments/reports/settlements/{settlementRecordId}/reconcile",
    "auth": "superadmin",
    "query": []
  },
  "POST patient/appointments/{appointmentId}/payment-order": {
    "method": "POST",
    "path": "patient/appointments/{appointmentId}/payment-order",
    "auth": "patient",
    "query": [],
    "fields": [
      "idempotencyKey"
    ],
    "required": [
      "idempotencyKey"
    ]
  },
  "POST patient/appointments/{appointmentId}/payment-verify": {
    "method": "POST",
    "path": "patient/appointments/{appointmentId}/payment-verify",
    "auth": "patient",
    "query": []
  },
  "POST hospital-payments/refunds/reconcile": {
    "method": "POST",
    "path": "hospital-payments/refunds/reconcile",
    "auth": "hospital",
    "query": [
      "refundId"
    ]
  },
  "POST superadmin/pending-admin-creations/{id}/resend-credentials": {
    "method": "POST",
    "path": "superadmin/pending-admin-creations/{id}/resend-credentials",
    "auth": "superadmin",
    "query": []
  },
  "GET InvoiceSettings": {
    "method": "GET",
    "path": "InvoiceSettings",
    "auth": "hospital",
    "query": []
  },
  "POST InvoiceSettings": {
    "method": "POST",
    "path": "InvoiceSettings",
    "auth": "hospital",
    "query": [
      "clinicName"
    ],
    "fields": [
      "invoiceTemplate",
      "headerTitle",
      "headerSubtitle",
      "clinicAddress",
      "clinicPhone",
      "clinicEmail",
      "gstNumber",
      "registrationNumber",
      "footerNote",
      "accentColor"
    ],
    "required": []
  },
  "PUT InvoiceSettings": {
    "method": "PUT",
    "path": "InvoiceSettings",
    "auth": "hospital",
    "query": [
      "clinicName"
    ],
    "fields": [
      "invoiceTemplate",
      "headerTitle",
      "headerSubtitle",
      "clinicAddress",
      "clinicPhone",
      "clinicEmail",
      "gstNumber",
      "registrationNumber",
      "footerNote",
      "accentColor"
    ],
    "required": []
  },
  "GET Billing/payment-instructions": {
    "method": "GET",
    "path": "Billing/payment-instructions",
    "auth": "hospital",
    "query": []
  },
  "GET Billing/{id}": {
    "method": "GET",
    "path": "Billing/{id}",
    "auth": "hospital",
    "query": []
  }
};
