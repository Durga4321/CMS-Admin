import {
  API_ENDPOINTS,
  apiUrl,
  getApiSessionToken,
} from "../config/api";

import { getStoredHospitalId } from "./branchApi.jsx";

import {
  createCmsPaymentOrder,
  resumeCmsSubscriptionPayment,
  verifyCmsPayment,
  fetchCmsPaymentStatus,
  reconcileCmsSubscriptionPayment,
  runVerifiedCheckout,
} from "./paymentApi";

export const CMS_MODULES = [
  "Dashboard",
  "Branches",
  "Doctors",
  "Receptionists",
  "Nurses",
  "Lab Technicians",
  "Lab Files",
  "Patients",
  "Appointments",
  "Schedule Settings",
  "Roles & Permissions",
  "User Management",
  "Reports",
  "Settings",
].map((key) => ({
  key,
  label: key === "Branches" ? "Branches / Clinics" : key,
  monthlyPrice:
    {
      Dashboard: 0,
      Branches: 400,
      Doctors: 700,
      Receptionists: 450,
      Nurses: 450,
      "Lab Technicians": 500,
      "Lab Files": 350,
      Patients: 650,
      Appointments: 600,
      "Schedule Settings": 300,
      "Roles & Permissions": 300,
      "User Management": 450,
      Reports: 800,
      Settings: 250,
    }[key] || 0,
}));

export const LAB_MODULE_KEYS = [
  "Lab Technicians",
  "Lab Files",
];

export const NON_LAB_MODULE_KEYS = CMS_MODULES
  .map((module) => module.key)
  .filter((key) => !LAB_MODULE_KEYS.includes(key));

export const SUBSCRIPTION_PLANS = [];

export const SUBSCRIPTIONS_STORAGE_KEY =
  "cms_admin_subscriptions";

export const SUBSCRIPTION_TX_STORAGE_KEY =
  "cms_subscription_transactions";

export const SUBSCRIPTION_PLANS_STORAGE_KEY =
  "cms_subscription_plans";

export const LANDING_SUBSCRIPTION_REQUESTS_KEY =
  "cms_landing_subscription_requests";

export const SUBSCRIPTION_RETURN_PATH_KEY =
  "cmsSubscriptionReturnPath";

const todayIso = () =>
  new Date().toISOString().slice(0, 10);

const getAuthToken = () => getApiSessionToken();

const subscriptionSessionValue = (key) =>
  sessionStorage.getItem(key) ||
  localStorage.getItem(key) ||
  "";

const adminRole = (role) =>
  ["admin", "clinicadmin"].includes(
    String(role || "")
      .toLowerCase()
      .replace(/[^a-z0-9]/g, "")
  );

export const getAdminSubscriptionAccount = () => {
  const token =
    subscriptionSessionValue("adminToken") ||
    subscriptionSessionValue("token");

  if (!token || token === "static-superadmin-token") {
    return null;
  }

  let claims = {};

  try {
    const payload = token
      .split(".")[1]
      .replace(/-/g, "+")
      .replace(/_/g, "/");

    const bytes = Uint8Array.from(
      atob(
        payload.padEnd(
          Math.ceil(payload.length / 4) * 4,
          "="
        )
      ),
      (character) => character.charCodeAt(0)
    );

    claims = JSON.parse(
      new TextDecoder().decode(bytes)
    );
  } catch {
    return null;
  }

  const role =
    claims.role ||
    claims[
      "http://schemas.microsoft.com/ws/2008/06/identity/claims/role"
    ];

  if (!adminRole(role)) {
    return null;
  }

  if (
    !Number.isFinite(Number(claims.exp)) ||
    Number(claims.exp) * 1000 <= Date.now()
  ) {
    return null;
  }

  const email =
    claims.email ||
    claims[
      "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress"
    ] ||
    subscriptionSessionValue("adminEmail");

  let registration = {};

  try {
    registration = JSON.parse(
      sessionStorage.getItem("cmsAdminRegistration") ||
        "{}"
    );
  } catch {
    registration = {};
  }

  const matchingRegistration =
    String(registration.email || "").toLowerCase() ===
    String(email || "").toLowerCase()
      ? registration
      : {};

  return {
    role,
    email,

    name:
      claims.name ||
      claims[
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name"
      ] ||
      subscriptionSessionValue("adminName") ||
      matchingRegistration.name ||
      "",

    mobileNumber:
      claims.mobileNumber ||
      claims.phone_number ||
      subscriptionSessionValue("adminMobileNumber") ||
      matchingRegistration.mobileNumber ||
      "",
  };
};

export const hasVerifiedAdminSession = () =>
  Boolean(getAdminSubscriptionAccount());

export const getSubscriptionReturnPath = (candidate) => {
  const path =
    candidate ||
    sessionStorage.getItem(
      SUBSCRIPTION_RETURN_PATH_KEY
    ) ||
    "";

  return /^\/(?:plans|subscribe\/[1-9]\d*)$/.test(path)
    ? path
    : "";
};

export const rememberSubscriptionPlan = (plan) => {
  if (
    !Number.isInteger(Number(plan?.id)) ||
    Number(plan.id) < 1
  ) {
    return;
  }

  sessionStorage.setItem(
    "cmsSelectedSubscriptionPlan",
    JSON.stringify(plan)
  );

  sessionStorage.setItem(
    SUBSCRIPTION_RETURN_PATH_KEY,
    `/subscribe/${Number(plan.id)}`
  );
};

export const fetchAdminSubscriptionAccount =
  async () => {
    const account = getAdminSubscriptionAccount();

    if (!account) {
      throw new Error(
        "Sign in with your verified Admin account to purchase a plan."
      );
    }

    const response = await requestJson(
      API_ENDPOINTS.auth.me
    );

    const current = response?.data ?? response;

    if (!adminRole(current?.role ?? current?.roleName)) {
      throw new Error(
        "Sign in with an Admin account to purchase a clinic subscription."
      );
    }

    if (
      current.isEmailVerified === false ||
      current.emailVerified === false
    ) {
      throw new Error(
        "Verify your registration email before purchasing a subscription."
      );
    }

    const email = current.email || account.email;

    const sameAccount =
      String(email).toLowerCase() ===
      String(account.email).toLowerCase();

    if (!sameAccount) {
      throw new Error(
        "Your account session changed. Sign in again before purchasing a subscription."
      );
    }

    return {
      ...account,
      email,

      name:
        current.name ||
        current.fullName ||
        account.name,

      mobileNumber:
        current.mobileNumber ||
        current.phoneNumber ||
        current.phone ||
        account.mobileNumber,
    };
  };

export const getAdminSubscriptionDestination =
  async (candidate) => {
    if (!getStoredHospitalId()) {
      sessionStorage.removeItem(
        SUBSCRIPTION_RETURN_PATH_KEY
      );

      sessionStorage.removeItem(
        "cmsSelectedSubscriptionPlan"
      );

      return "/clinic/setup";
    }

    const returnPath =
      getSubscriptionReturnPath(candidate);

    sessionStorage.removeItem(
      SUBSCRIPTION_RETURN_PATH_KEY
    );

    if (returnPath) {
      return returnPath;
    }

    try {
      const subscription =
        await fetchMySubscription().catch((error) => {
          if (error.status === 404) {
            return null;
          }

          throw error;
        });

      if (
        String(subscription?.status || "")
          .toLowerCase() === "active"
      ) {
        return "/dashboard";
      }

      const history =
        await fetchSubscriptionHistory();

      return subscription || history.length
        ? "/subscription"
        : "/plans";
    } catch (error) {
      return error.status === 403
        ? "/plans"
        : "/subscription";
    }
  };

// Common API request handler.
// Preserve backend HTTP status codes.

const requestJson = async (path, options = {}) => {
  const {
    body,
    headers,
    skipAuth = false,
    ...rest
  } = options;

  const token = skipAuth ? "" : getAuthToken();

  const response = await fetch(apiUrl(path), {
    ...rest,

    cache: "no-store",

    headers: {
      "Content-Type": "application/json",
      "ngrok-skip-browser-warning": "true",

      ...(token
        ? {
            Authorization: `Bearer ${token}`,
          }
        : {}),

      ...headers,
    },

    body:
      body !== undefined
        ? JSON.stringify(body)
        : undefined,
  });

  const text = await response.text();

  let payload = null;

  if (text) {
    try {
      payload = JSON.parse(text);
    } catch {
      payload = text;
    }
  }

  if (!response.ok) {
    const detail =
      payload?.message ||
      payload?.title ||
      payload?.error;

    const error = new Error(
      detail ||
        (response.status === 403
          ? `Access denied for /api/${path} (403). Sign in with the required account role.`
          : `Request to /api/${path} failed with status ${response.status}`)
    );

    error.status = response.status;
    error.endpoint = path;
    error.payload = payload;

    throw error;
  }

  return payload;
};

const parseList = (value) => {
  if (Array.isArray(value)) {
    return value;
  }

  const keys = [
    "data",
    "items",
    "results",
    "records",
    "subscriptions",
    "subscriptionRequests",
    "requests",
    "plans",
    "methods",
    "paymentMethods",
    "renewals",
    "renewalPurchases",
    "pendingPayments",
    "pendingPurchases",
    "payments",
    "purchases",
    "history",
  ];

  for (const key of keys) {
    if (Array.isArray(value?.[key])) {
      return value[key];
    }
  }

  return [];
};

export const addMonths = (dateValue, months) => {
  const date = new Date(
    (dateValue || todayIso()) + "T00:00:00"
  );

  date.setMonth(
    date.getMonth() + Number(months || 1)
  );

  return date.toISOString().slice(0, 10);
};

export const readStoredJson = (key, fallback) => {
  try {
    const value = JSON.parse(
      localStorage.getItem(key) || "null"
    );

    return value == null ? fallback : value;
  } catch {
    return fallback;
  }
};

export const writeStoredJson = (key, value) =>
  localStorage.setItem(key, JSON.stringify(value));

export const getModulePrice = (moduleKey) =>
  CMS_MODULES.find(
    (module) => module.key === moduleKey
  )?.monthlyPrice || 0;

export const isLabModule = (moduleKey = "") =>
  LAB_MODULE_KEYS.some(
    (key) =>
      String(key).toLowerCase() ===
      String(moduleKey || "").toLowerCase()
  );

export const sanitizeModulesForLabAccess = (
  modules = [],
  includesLab = true
) => {
  const set = new Set(
    (Array.isArray(modules) ? modules : [])
      .filter(Boolean)
  );

  const source = set.size
    ? Array.from(set)
    : CMS_MODULES.map((module) => module.key);

  return source.filter(
    (key) => includesLab || !isLabModule(key)
  );
};

export const BILLING_CYCLES = [
  { months: 1, label: "Monthly" },
  { months: 3, label: "3 Months" },
  { months: 6, label: "6 Months" },
  { months: 12, label: "Yearly" },
];

export const SUBSCRIPTION_PLAN_TYPES = [
  "Basic",
  "Super",
  "Premium",
];

export const getBillingCycle = (months) =>
  BILLING_CYCLES.find(
    (cycle) => cycle.months === Number(months)
  )?.label || "-";

const unwrap = (value) => value?.data ?? value;

const asBoolean = (value) =>
  value === true ||
  value === 1 ||
  String(value).toLowerCase() === "true";

const dateOnly = (value) =>
  value ? String(value).slice(0, 10) : "";

const optionalNumber = (value) =>
  value == null || value === ""
    ? null
    : Number(value);

const firstNonEmpty = (...values) =>
  values.find(
    (value) =>
      value != null &&
      String(value).trim() !== ""
  ) ?? "";

export const normalizePlanBenefits = (value) => [
  ...new Set(
    (
      Array.isArray(value)
        ? value
        : String(value || "").split(/\r?\n/)
    )
      .map(String)
      .map((item) => item.trim())
      .filter(Boolean)
  ),
];

const planConfiguration = (plan) => {
  const limits = {};

  for (const key of [
    "maxBranches",
    "dailyAppointmentLimit",
  ]) {
    const value = Number(plan[key]);

    if (
      plan[key] === "" ||
      plan[key] == null ||
      !Number.isSafeInteger(value) ||
      value < 1
    ) {
      throw new Error(
        "Enter positive whole numbers for branch and daily appointment limits."
      );
    }

    limits[key] = value;
  }

  return {
    ...limits,
    benefits: normalizePlanBenefits(plan.benefits),
  };
};

export const normalizeSubscriptionPlan = (plan = {}) => {
  const id =
    plan.id ??
    plan.subscriptionPlanId ??
    plan.planId ??
    plan.SubscriptionPlanId ??
    plan.Id ??
    "";

  const durationMonths = Number(
    plan.durationMonths ??
      plan.DurationMonths ??
      plan.months ??
      1
  );

  const name = plan.name ?? plan.Name ?? "";

  const labAccess =
    plan.includesLab ??
    plan.IncludesLab ??
    plan.labIncluded ??
    plan.hasLab;

  const pharmacyAccess =
    plan.includesPharmacy ??
    plan.IncludesPharmacy ??
    plan.pharmacyIncluded ??
    plan.hasPharmacy;

  const cmsAccess =
    plan.includesCms ??
    plan.IncludesCms ??
    plan.cmsIncluded ??
    plan.hasCms;

  const namedLabAccess =
    /\bwithout\s+lab\b/i.test(name)
      ? false
      : /\bwith\s+lab\b/i.test(name)
        ? true
        : null;

  const namedPharmacyAccess =
    /\bwithout\s+pharmacy\b/i.test(name)
      ? false
      : /\bwith\s+pharmacy\b/i.test(name)
        ? true
        : null;

  const includesLab =
    labAccess == null
      ? namedLabAccess ?? false
      : asBoolean(labAccess);

  const includesPharmacy =
    pharmacyAccess == null
      ? namedPharmacyAccess ?? false
      : asBoolean(pharmacyAccess);

  const price = Number(
    plan.price ??
      plan.Price ??
      plan.amount ??
      plan.basePrice ??
      0
  );

  const explicitType =
    plan.planType ??
    plan.PlanType ??
    plan.tier ??
    plan.Tier;

  const normalizedType = String(explicitType || name)
    .trim()
    .split(/[\s-]/)[0]
    ?.toLowerCase();

  const planType =
    SUBSCRIPTION_PLAN_TYPES.find(
      (type) => type.toLowerCase() === normalizedType
    ) || "Basic";

  const planTypeKnown =
    SUBSCRIPTION_PLAN_TYPES.some(
      (type) => type.toLowerCase() === normalizedType
    );

  return {
    id,
    subscriptionPlanId: id,
    name,
    planType,
    planTypeKnown,
    durationMonths,

    includesCms:
      cmsAccess == null
        ? true
        : asBoolean(cmsAccess),

    includesLab,
    includesPharmacy,
    price,
    basePrice: price,

    isActive: asBoolean(
      plan.isActive ?? plan.IsActive ?? true
    ),

    billingCycle:
      plan.billingCycle ??
      plan.BillingCycle ??
      getBillingCycle(durationMonths),

    modules: sanitizeModulesForLabAccess(
      CMS_MODULES.map((module) => module.key),
      includesLab
    ),

    maxBranches: optionalNumber(
      plan.maxBranches ?? plan.MaxBranches
    ),

    dailyAppointmentLimit: optionalNumber(
      plan.dailyAppointmentLimit ??
        plan.DailyAppointmentLimit
    ),

    benefits: normalizePlanBenefits(
      plan.benefits ?? plan.Benefits
    ),

    raw: plan,
  };
};

export const readPurchasedEntitlements = (
  record = {},
  plan = {}
) => {
  const flags = {};

  for (const key of [
    "includesCms",
    "includesLab",
    "includesPharmacy",
  ]) {
    const pascal =
      key[0].toUpperCase() + key.slice(1);

    const value =
      record[key] ??
      record[pascal] ??
      plan[key] ??
      plan[pascal];

    flags[key] =
      value == null ? null : asBoolean(value);
  }

  for (const key of [
    "maxBranches",
    "dailyAppointmentLimit",
  ]) {
    const pascal =
      key[0].toUpperCase() + key.slice(1);

    flags[key] = optionalNumber(
      record["purchased" + pascal] ??
        record["Purchased" + pascal] ??
        record[key] ??
        record[pascal]
    );
  }

  return flags;
};

export const formatPurchasedModules = (record) =>
  [
    ["CMS", record.includesCms],
    ["Lab", record.includesLab],
    ["Pharmacy", record.includesPharmacy],
  ]
    .map(
      ([label, enabled]) =>
        label +
        ": " +
        (enabled == null
          ? "Unknown"
          : enabled
            ? "Yes"
            : "No")
    )
    .join(" / ");
    export const normalizeClinicSubscription = (
  subscription = {},
  plans = []
) => {
  const current =
    subscription.currentSubscription ??
    subscription.CurrentSubscription ??
    null;

  const previous =
    subscription.previousSubscription ??
    subscription.PreviousSubscription ??
    null;

  const fallbackPlanSource =
    current && typeof current === "object"
      ? current
      : previous && typeof previous === "object"
        ? previous
        : {};

  // Strip Status/status from fallback when currentSubscription is absent so an
  // expired term from previousSubscription never masquerades as active.
  const sanitizedFallback =
    current && typeof current === "object"
      ? fallbackPlanSource
      : { ...fallbackPlanSource, status: undefined, Status: undefined };

  const record =
    sanitizedFallback && typeof sanitizedFallback === "object"
      ? { ...sanitizedFallback, ...subscription }
      : subscription;

  const purchase =
    record.purchase ?? record.Purchase ?? {};

  const payment =
    record.payment ??
    record.Payment ??
    record.paymentDetails ??
    record.PaymentDetails ??
    {};

  const purchasePayment =
    purchase.payment ?? purchase.Payment ?? {};

  const planId = firstNonEmpty(
    record.subscriptionPlanId,
    record.SubscriptionPlanId,
    record.planId,
    record.PlanId,
    previous?.subscriptionPlanId,
    previous?.SubscriptionPlanId,
    previous?.planId,
    previous?.PlanId
  );

  const catalogPlan = (
    Array.isArray(plans) ? plans : []
  ).find(
    (item) => String(item.id) === String(planId)
  );

  const embeddedPlan =
    record.plan ||
    record.subscriptionPlan ||
    record.SubscriptionPlan;

  const plan = normalizeSubscriptionPlan({
    ...(catalogPlan?.raw || {}),
    ...(embeddedPlan || {}),
  });

  const durationMonths = optionalNumber(
    record.durationMonths ??
      record.DurationMonths ??
      record.months ??
      (embeddedPlan || catalogPlan
        ? plan.durationMonths
        : null)
  );

  const labValue =
    record.includesLab ??
    record.IncludesLab ??
    (embeddedPlan || catalogPlan
      ? plan.includesLab
      : null);

  const includesLab =
    labValue == null
      ? null
      : asBoolean(labValue);

  const startDate = dateOnly(
    record.startDate ??
      record.StartDate ??
      record.createdAt
  );

  const amount = optionalNumber(
    record.amount ??
      record.Amount ??
      record.price ??
      record.Price ??
      (embeddedPlan || catalogPlan
        ? plan.price
        : null)
  );

  return {
    ...subscription,

    id: firstNonEmpty(
      record.id,
      record.clinicSubscriptionId,
      record.ClinicSubscriptionId,
      record.subscriptionId,
      record.SubscriptionId,
      record.hospitalId,
      record.HospitalId
    ),

    hospitalId: firstNonEmpty(
      record.clinicId,
      record.ClinicId,
      record.hospitalId,
      record.HospitalId,
      record.clinicID,
      ""
    ),

    clinicId: firstNonEmpty(
      record.clinicId,
      record.ClinicId,
      record.hospitalId,
      record.HospitalId,
      ""
    ),

    adminId: firstNonEmpty(
      record.adminId,
      record.AdminId,
      ""
    ),

    adminEmail: firstNonEmpty(
      record.adminEmail,
      record.AdminEmail,
      record.email,
      record.Email,
      ""
    ),

    email: firstNonEmpty(
      record.email,
      record.Email,
      record.adminEmail,
      record.AdminEmail,
      ""
    ),

    adminName: firstNonEmpty(
      record.adminName,
      record.AdminName,
      record.admin?.name,
      record.name,
      ""
    ),

    clinicName: firstNonEmpty(
      record.clinicName,
      record.ClinicName,
      record.hospitalName,
      record.HospitalName,
      ""
    ),

    phone: firstNonEmpty(
      record.mobileNumber,
      record.MobileNumber,
      record.phone,
      record.Phone,
      record.phoneNumber,
      record.PhoneNumber,
      ""
    ),

    mobileNumber: firstNonEmpty(
      record.mobileNumber,
      record.MobileNumber,
      record.phone,
      record.Phone,
      record.phoneNumber,
      record.PhoneNumber,
      ""
    ),

    address: firstNonEmpty(
      record.address,
      record.Address,
      ""
    ),

    paymentMethod: firstNonEmpty(
      record.paymentMethod,
      record.PaymentMethod,
      ""
    ),

    source: firstNonEmpty(
      record.recordSource,
      record.RecordSource,
      record.source,
      record.Source,
      ""
    ),

    recordSource: firstNonEmpty(
      record.recordSource,
      record.RecordSource,
      record.source,
      record.Source,
      ""
    ),

    planId: planId ?? plan.id,

    subscriptionPlanId: planId ?? plan.id,

    planName: firstNonEmpty(
      record.planName,
      record.PlanName,
      embeddedPlan || catalogPlan
        ? plan.name
        : ""
    ),

    status: subscription.active === false
      ? firstNonEmpty(
          record.subscriptionStatus,
          record.SubscriptionStatus,
          record.lifecycleStatus,
          record.LifecycleStatus,
          record.status,
          record.Status,
          "Inactive"
        )
      : firstNonEmpty(
          record.status,
          record.Status,
          record.subscriptionStatus,
          record.SubscriptionStatus,
          record.lifecycleStatus,
          record.LifecycleStatus,
          ""
        ),

    billingCycle: firstNonEmpty(
      record.billingCycle,
      record.BillingCycle,
      getBillingCycle(durationMonths)
    ),

    startDate,

    renewalDate: dateOnly(
      record.expiryDate ??
        record.ExpiryDate ??
        record.endDate ??
        record.EndDate ??
        record.renewalDate ??
        record.RenewalDate ??
        record.subscriptionEndDate ??
        record.SubscriptionEndDate
    ),

    months: durationMonths,

    durationMonths,

    ...readPurchasedEntitlements(
      record,
      embeddedPlan || catalogPlan?.raw || {}
    ),

    includesLab,

    subscriptionType:
      includesLab == null
        ? "-"
        : includesLab
          ? "With Lab"
          : "Without Lab",

    modules:
      includesLab == null
        ? []
        : sanitizeModulesForLabAccess(
            CMS_MODULES.map((item) => item.key),
            includesLab
          ),

    amount,

    paidAmount: optionalNumber(
      firstNonEmpty(
        record.paidAmount,
        record.PaidAmount,
        record.amountPaid,
        record.AmountPaid,
        payment.paidAmount,
        payment.PaidAmount,
        payment.amountPaid,
        payment.AmountPaid,
        payment.amount,
        payment.Amount,
        purchase.paidAmount,
        purchase.PaidAmount,
        purchase.amountPaid,
        purchase.AmountPaid,
        purchasePayment.paidAmount,
        purchasePayment.PaidAmount,
        purchasePayment.amountPaid,
        purchasePayment.AmountPaid,
        purchasePayment.amount,
        purchasePayment.Amount
      )
    ),

    paymentStatus: firstNonEmpty(
      record.paymentStatus,
      record.PaymentStatus,
      record.paymentLifecycleStatus,
      record.PaymentLifecycleStatus,
      payment.status,
      payment.Status,
      payment.paymentStatus,
      payment.PaymentStatus,
      purchase.paymentStatus,
      purchase.PaymentStatus,
      purchasePayment.status,
      purchasePayment.Status,
      purchasePayment.paymentStatus,
      purchasePayment.PaymentStatus
    ),

    paymentReference: firstNonEmpty(
      record.paymentReference,
      record.PaymentReference,
      record.transactionId,
      record.TransactionId,
      record.gatewayPaymentId,
      record.GatewayPaymentId,
      record.orderId,
      record.OrderId,
      payment.paymentReference,
      payment.PaymentReference,
      payment.transactionId,
      payment.TransactionId,
      payment.gatewayPaymentId,
      payment.GatewayPaymentId,
      payment.orderId,
      payment.OrderId,
      purchase.paymentReference,
      purchase.PaymentReference,
      purchase.transactionId,
      purchase.TransactionId,
      purchasePayment.paymentReference,
      purchasePayment.PaymentReference,
      purchasePayment.transactionId,
      purchasePayment.TransactionId
    ),

    lastPaymentDate: firstNonEmpty(
      record.lastPaymentDate,
      record.LastPaymentDate,
      record.paymentDate,
      record.PaymentDate,
      record.paidAt,
      record.PaidAt,
      record.verifiedAt,
      record.VerifiedAt,
      payment.lastPaymentDate,
      payment.LastPaymentDate,
      payment.paymentDate,
      payment.PaymentDate,
      payment.paidAt,
      payment.PaidAt,
      payment.verifiedAt,
      payment.VerifiedAt,
      purchase.paymentDate,
      purchase.PaymentDate,
      purchase.paidAt,
      purchase.PaidAt,
      purchasePayment.paymentDate,
      purchasePayment.PaymentDate,
      purchasePayment.paidAt,
      purchasePayment.PaidAt
    ),

    raw: subscription,
  };
};


// Merge current subscription with its payment history.

export const mergeCurrentSubscriptionPayment = (
  subscription,
  purchaseHistory = []
) => {
  if (
    !subscription ||
    !Array.isArray(purchaseHistory)
  ) {
    return subscription;
  }

  const raw = subscription.raw || {};

  const current =
    raw.currentSubscription ??
    raw.CurrentSubscription ??
    {};

  const subscriptionId = firstNonEmpty(
    current.subscriptionId,
    current.SubscriptionId,
    current.id,
    current.Id,
    raw.subscriptionId,
    raw.SubscriptionId,
    subscription.id
  );

  if (!subscriptionId) {
    return subscription;
  }

  const relatedPurchase = purchaseHistory.find(
    (purchase) => {
      const nested =
        purchase?.purchase ??
        purchase?.Purchase ??
        {};

      const nestedSubscription =
        purchase?.subscription ??
        purchase?.Subscription ??
        nested.subscription ??
        nested.Subscription ??
        {};

      const linkedId = firstNonEmpty(
        purchase?.subscriptionId,
        purchase?.SubscriptionId,
        purchase?.activatedSubscriptionId,
        purchase?.ActivatedSubscriptionId,
        purchase?.currentSubscriptionId,
        purchase?.CurrentSubscriptionId,
        nested.subscriptionId,
        nested.SubscriptionId,
        nestedSubscription.subscriptionId,
        nestedSubscription.SubscriptionId,
        nestedSubscription.id,
        nestedSubscription.Id
      );

      return (
        linkedId !== "" &&
        String(linkedId) ===
          String(subscriptionId)
      );
    }
  );

  if (!relatedPurchase) {
    return subscription;
  }

  const purchaseDetails =
    normalizeClinicSubscription(relatedPurchase);

  return {
    ...subscription,

    paidAmount: firstNonEmpty(
      subscription.paidAmount,
      purchaseDetails.paidAmount
    ),

    paymentStatus: firstNonEmpty(
      subscription.paymentStatus,
      purchaseDetails.paymentStatus
    ),

    paymentReference: firstNonEmpty(
      subscription.paymentReference,
      purchaseDetails.paymentReference
    ),

    lastPaymentDate: firstNonEmpty(
      subscription.lastPaymentDate,
      purchaseDetails.lastPaymentDate
    ),

    paymentHistoryRaw: relatedPurchase,
  };
};


// Normalize scheduled subscriptions and renewals.

export const normalizeScheduledSubscription = (
  subscription,
  purchaseHistory = [],
  renewals = [],
  plans = []
) => {
  const scheduledRaw =
    subscription?.raw?.scheduledSubscription ??
    subscription?.raw?.ScheduledSubscription ??
    subscription?.scheduledSubscription ??
    subscription?.ScheduledSubscription;

  if (
    !scheduledRaw ||
    typeof scheduledRaw !== "object" ||
    Array.isArray(scheduledRaw)
  ) {
    return null;
  }

  const planId = firstNonEmpty(
    scheduledRaw.planId,
    scheduledRaw.PlanId,
    scheduledRaw.subscriptionPlanId,
    scheduledRaw.SubscriptionPlanId
  );

  const catalogPlan = (
    Array.isArray(plans) ? plans : []
  ).find(
    (item) => String(item.id) === String(planId)
  );

  const durationMonths = optionalNumber(
    scheduledRaw.durationMonths ??
      scheduledRaw.DurationMonths ??
      catalogPlan?.durationMonths
  );

  const amount = optionalNumber(
    scheduledRaw.amount ??
      scheduledRaw.Amount ??
      catalogPlan?.price
  );

  const startDate = firstNonEmpty(
    scheduledRaw.startDate,
    scheduledRaw.StartDate,
    ""
  );

  const endDate = firstNonEmpty(
    scheduledRaw.endDate,
    scheduledRaw.EndDate,
    ""
  );

  const subscriptionId = firstNonEmpty(
    scheduledRaw.subscriptionId,
    scheduledRaw.SubscriptionId,
    scheduledRaw.id,
    scheduledRaw.Id
  );

  // Deduplicate candidate purchase records.

  const candidates = [];
  const seenIds = new Set();

  for (const item of [
    ...(Array.isArray(renewals)
      ? renewals
      : []),

    ...(Array.isArray(purchaseHistory)
      ? purchaseHistory
      : []),
  ]) {
    const rawItem =
      item?.raw && typeof item.raw === "object"
        ? item.raw
        : item;

    if (
      !rawItem ||
      typeof rawItem !== "object"
    ) {
      continue;
    }

    const itemId = firstNonEmpty(
      rawItem.purchaseId,
      rawItem.PurchaseId,
      rawItem.id,
      rawItem.Id,
      item?.id
    );

    const key = itemId
      ? String(itemId)
      : "";

    if (key && seenIds.has(key)) {
      continue;
    }

    if (key) {
      seenIds.add(key);
    }

    const activatedAt = firstNonEmpty(
      rawItem.activatedAt,
      rawItem.ActivatedAt,
      item?.activatedAt
    );

    if (!activatedAt) {
      continue;
    }

    const itemPlanId = firstNonEmpty(
      rawItem.subscriptionPlanId,
      rawItem.SubscriptionPlanId,
      rawItem.planId,
      rawItem.PlanId
    );

    const itemAmount = optionalNumber(
      rawItem.amount ??
        rawItem.Amount ??
        rawItem.finalPayableAmount ??
        rawItem.FinalPayableAmount
    );

    if (
      String(itemPlanId) === String(planId) &&
      (
        amount == null ||
        itemAmount == null ||
        Number(itemAmount) === Number(amount)
      )
    ) {
      candidates.push({
        rawItem,
        itemId,
      });
    }
  }

  const matched =
    candidates.length === 1
      ? candidates[0].rawItem
      : null;

  const paymentMethod = firstNonEmpty(
    scheduledRaw.paymentMethod,
    scheduledRaw.PaymentMethod,
    matched?.paymentMethod,
    matched?.PaymentMethod,
    ""
  );

  const purchaseType = firstNonEmpty(
    scheduledRaw.purchaseType,
    scheduledRaw.PurchaseType,
    scheduledRaw.recordSource,
    scheduledRaw.RecordSource,
    matched?.purchaseType,
    matched?.PurchaseType,
    matched ? "Renewal" : ""
  );

  const paidAmount = optionalNumber(
    firstNonEmpty(
      scheduledRaw.paidAmount,
      scheduledRaw.PaidAmount,
      matched?.amount,
      matched?.Amount,
      matched?.paidAmount,
      matched?.PaidAmount
    )
  );

  const paymentStatus = firstNonEmpty(
    scheduledRaw.paymentStatus,
    scheduledRaw.PaymentStatus,
    matched?.paymentStatus,
    matched?.PaymentStatus,
    ""
  );

  const paymentReference = firstNonEmpty(
    scheduledRaw.paymentReference,
    scheduledRaw.PaymentReference,
    scheduledRaw.gatewayPaymentId,
    scheduledRaw.GatewayPaymentId,
    matched?.gatewayPaymentId,
    matched?.GatewayPaymentId,
    matched?.transactionReference,
    matched?.TransactionReference,
    matched?.paymentReference,
    matched?.PaymentReference,
    ""
  );

  const lastPaymentDate = firstNonEmpty(
    scheduledRaw.lastPaymentDate,
    scheduledRaw.LastPaymentDate,
    scheduledRaw.paidAt,
    scheduledRaw.PaidAt,
    matched?.paidAt,
    matched?.PaidAt,
    matched?.lastPaymentDate,
    matched?.LastPaymentDate,
    ""
  );

  return {
    subscriptionId,

    planId,

    planName: firstNonEmpty(
      scheduledRaw.planName,
      scheduledRaw.PlanName,
      catalogPlan?.name,
      ""
    ),

    planType: firstNonEmpty(
      scheduledRaw.planType,
      scheduledRaw.PlanType,
      catalogPlan?.planType,
      ""
    ),

    durationMonths,

    billingCycle: firstNonEmpty(
      scheduledRaw.billingCycle,
      scheduledRaw.BillingCycle,
      getBillingCycle(durationMonths)
    ),

    amount,

    startDate,

    endDate,

    status:
      startDate &&
      new Date(startDate) > new Date()
        ? "Scheduled"
        : firstNonEmpty(
            scheduledRaw.status,
            scheduledRaw.Status,
            "Scheduled"
          ),

    ...readPurchasedEntitlements(
      scheduledRaw,
      catalogPlan?.raw || {}
    ),

    purchaseId: firstNonEmpty(
      scheduledRaw.purchaseId,
      scheduledRaw.PurchaseId,
      matched?.purchaseId,
      matched?.PurchaseId,
      matched?.id,
      matched?.Id,
      ""
    ),

    purchaseType,

    recordSource: purchaseType,

    paymentMethod,

    paidAmount,

    paymentStatus,

    paymentReference,

    lastPaymentDate,

    raw: scheduledRaw,
  };
};


// Subscription storage utilities.

export const readSubscriptionPlans = () =>
  readStoredJson(
    SUBSCRIPTION_PLANS_STORAGE_KEY,
    []
  ).map(normalizeSubscriptionPlan);


export const saveSubscriptionPlans = (items) =>
  writeStoredJson(
    SUBSCRIPTION_PLANS_STORAGE_KEY,
    items.map(normalizeSubscriptionPlan)
  );


export const readLandingSubscriptionRequests = () =>
  readStoredJson(
    LANDING_SUBSCRIPTION_REQUESTS_KEY,
    []
  );


export const saveLandingSubscriptionRequest = (
  request
) => {
  const current =
    readLandingSubscriptionRequests();

  const record = {
    id: "landing-" + Date.now(),

    source: "Landing page",

    createdAt: new Date().toISOString(),

    status: "Pending",

    paymentStatus: request.paymentConfirmed
      ? "Confirmation submitted"
      : "Pending confirmation",

    paymentMethod:
      request.paymentMethod || "",

    paymentReference: "",

    paidAmount: 0,

    adminName:
      request.customer?.name || "",

    adminEmail:
      request.customer?.email || "",

    phone:
      request.customer?.phone || "",

    address:
      request.customer?.address || "",

    subscriptionPlanId:
      request.plan?.id || "",

    planId:
      request.plan?.id || "",

    planName:
      request.plan?.name || "",

    planType:
      request.plan?.planType || "",

    includesLab:
      Boolean(request.plan?.includesLab),

    durationMonths:
      request.plan?.durationMonths || 1,

    billingCycle: getBillingCycle(
      request.plan?.durationMonths
    ),

    amount: Number(
      request.plan?.price || 0
    ),

    lastPaymentDate:
      request.paymentConfirmed
        ? todayIso()
        : "",
  };

  writeStoredJson(
    LANDING_SUBSCRIPTION_REQUESTS_KEY,
    [
      record,

      ...current.filter(
        (item) =>
          String(item.adminEmail).toLowerCase() !==
          String(record.adminEmail).toLowerCase()
      ),
    ]
  );

  return record;
};


// Do not use locally stored subscriptions
// as authoritative backend subscription records.

export const readSubscriptions = () => [];


export const saveSubscriptions = (items) =>
  writeStoredJson(
    SUBSCRIPTIONS_STORAGE_KEY,
    items.map(normalizeClinicSubscription)
  );


export const readSubscriptionTransactions =
  () => [];


export const saveSubscriptionTransactions = (
  items
) =>
  writeStoredJson(
    SUBSCRIPTION_TX_STORAGE_KEY,
    items
  );


// Calculate subscription plan amount.

export const calculateSubscriptionAmount = (
  planId,
  moduleKeys = [],
  months = 1,
  plans = []
) => {
  const plan = plans.find(
    (item) =>
      String(item.id) === String(planId) ||
      String(item.subscriptionPlanId) ===
        String(planId)
  );

  return plan
    ? Number(
        plan.price ??
          plan.basePrice ??
          0
      )
    : 0;
};


// Fetch available subscription plans.

export const fetchSubscriptionPlans =
  async () => {
    let response;

    try {
      response = await requestJson(
        API_ENDPOINTS.subscriptions.publicPlans,
        {
          skipAuth: true,
        }
      );
    } catch (publicError) {
      response = await requestJson(
        API_ENDPOINTS.subscriptions.publicPlans
      );
    }

    const plans = parseList(response).map(
      normalizeSubscriptionPlan
    );

    saveSubscriptionPlans(plans);

    return plans;
  };


// Fetch configured payment methods.

export const fetchSubscriptionPaymentMethods =
  async () => {
    const response = unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.paymentMethods,
        {
          skipAuth: true,
        }
      )
    );

    const methods = parseList(response)
      .map((method) => ({
        code: String(
          method.code ??
            method.Code ??
            method.id ??
            method.Id ??
            ""
        ).trim(),

        name: String(
          method.name ??
            method.Name ??
            method.label ??
            method.Label ??
            method.code ??
            method.Code ??
            ""
        ).trim(),

        enabled: asBoolean(
          method.enabled ??
            method.Enabled ??
            false
        ),

        liveProcessingAvailable: asBoolean(
          method.liveProcessingAvailable ??
            method.LiveProcessingAvailable ??
            false
        ),
      }))
      .filter(
        (method) =>
          method.code && method.enabled
      );

    return {
      gatewayConfigured: asBoolean(
        response?.gatewayConfigured ??
          response?.GatewayConfigured ??
          false
      ),

      merchant: String(
        response?.merchant ??
          response?.Merchant ??
          ""
      ),

      mode: String(
        response?.mode ??
          response?.Mode ??
          ""
      ),

      methods,
    };
  };


// Fetch subscription plans for management.

export const fetchAdminSubscriptionPlans =
  async () => {
    const response = unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.adminPlans
      )
    );

    return parseList(response).map(
      normalizeSubscriptionPlan
    );
  };


// Create a subscription plan.

export const createAdminSubscriptionPlan =
  async (plan) => {
    const durationMonths = Number(
      plan.durationMonths || plan.months
    );

    const price = Number(plan.price);

    if (
      !BILLING_CYCLES.some(
        (cycle) =>
          cycle.months === durationMonths
      ) ||
      !Number.isFinite(price) ||
      price < 0
    ) {
      throw new Error(
        "Enter a valid cycle and price."
      );
    }

    const payload = {
      ...planConfiguration(plan),

      name: String(
        plan.name || ""
      ).trim(),

      planType:
        SUBSCRIPTION_PLAN_TYPES.includes(
          plan.planType
        )
          ? plan.planType
          : "Basic",

      durationMonths,

      includesCms: true,

      includesLab: asBoolean(
        plan.includesLab
      ),

      includesPharmacy: asBoolean(
        plan.includesPharmacy
      ),

      price,

      isActive: plan.isActive !== false,
    };

    if (!payload.name) {
      throw new Error(
        "Enter a plan name."
      );
    }

    const result = unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.adminPlans,
        {
          method: "POST",
          body: payload,
        }
      )
    );

    return result &&
      typeof result === "object"
      ? normalizeSubscriptionPlan(result)
      : normalizeSubscriptionPlan(payload);
  };


// Update subscription plan price.

export const updateAdminSubscriptionPlanPrice =
  async (
    id,
    { price, isActive } = {}
  ) => {
    if (
      id == null ||
      String(id).trim() === ""
    ) {
      throw new Error(
        "A subscription plan ID is required."
      );
    }

    const numericPrice = Number(price);

    if (
      !Number.isFinite(numericPrice) ||
      numericPrice < 0
    ) {
      throw new Error(
        "Enter a valid plan price."
      );
    }

    const path =
      API_ENDPOINTS.subscriptions.adminPlanPrice
        .replace(
          "{id}",
          encodeURIComponent(id)
        );

    const body = {
      price: numericPrice,
    };

    if (typeof isActive === "boolean") {
      body.isActive = isActive;
    }

    const result = unwrap(
      await requestJson(path, {
        method: "PUT",
        body,
      })
    );

    return result &&
      typeof result === "object"
      ? normalizeSubscriptionPlan(result)
      : {
          id: String(id),
          price: numericPrice,
        };
  };


// Update complete subscription plan.

export const updateAdminSubscriptionPlan =
  async (id, plan) => {
    if (
      id == null ||
      String(id).trim() === ""
    ) {
      throw new Error(
        "A subscription plan ID is required."
      );
    }

    const durationMonths = Number(
      plan.durationMonths || plan.months
    );

    const price = Number(plan.price);

    if (
      !BILLING_CYCLES.some(
        (cycle) =>
          cycle.months === durationMonths
      ) ||
      !Number.isFinite(price) ||
      price < 0
    ) {
      throw new Error(
        "Enter a valid cycle and price."
      );
    }

    const payload = {
      ...planConfiguration(plan),

      name: String(
        plan.name || ""
      ).trim(),

      planType:
        SUBSCRIPTION_PLAN_TYPES.includes(
          plan.planType
        )
          ? plan.planType
          : "Basic",

      durationMonths,

      includesCms: true,

      includesLab: asBoolean(
        plan.includesLab
      ),

      includesPharmacy: asBoolean(
        plan.includesPharmacy
      ),

      price,

      isActive: plan.isActive !== false,
    };

    if (!payload.name) {
      throw new Error(
        "Enter a plan name."
      );
    }

    const path =
      API_ENDPOINTS.subscriptions.adminPlanById
        .replace(
          "{id}",
          encodeURIComponent(id)
        );

    const result = unwrap(
      await requestJson(path, {
        method: "PUT",
        body: payload,
      })
    );

    return result &&
      typeof result === "object"
      ? normalizeSubscriptionPlan(result)
      : normalizeSubscriptionPlan({
          ...payload,
          id,
        });
  };
  // Create subscription checkout.

export const createSubscriptionCheckout = async ({
  subscriptionPlanId,
  paymentMethod,
}) => {
  const account = await fetchAdminSubscriptionAccount();

  const payload = {
    ...(account.name
      ? { name: String(account.name).trim() }
      : {}),

    ...(account.email
      ? { email: String(account.email).trim() }
      : {}),

    ...(account.mobileNumber
      ? {
          mobileNumber: String(
            account.mobileNumber
          ).trim(),
        }
      : {}),

    subscriptionPlanId: Number(subscriptionPlanId),

    paymentMethod: String(
      paymentMethod || ""
    ).trim(),
  };

  if (
    !Number.isInteger(payload.subscriptionPlanId) ||
    payload.subscriptionPlanId < 1 ||
    !payload.paymentMethod
  ) {
    throw new Error(
      "Select a plan and an available payment method."
    );
  }

  return unwrap(
    await requestJson(
      API_ENDPOINTS.subscriptions.checkout,
      {
        method: "POST",
        body: payload,
      }
    )
  );
};


// Extract subscription purchase ID.

export const getSubscriptionPurchaseId = (
  purchase
) => {
  const value =
    purchase?.purchaseId ??
    purchase?.PurchaseId ??
    purchase?.purchaseID ??
    purchase?.PurchaseID ??
    purchase?.subscriptionPurchaseId ??
    purchase?.SubscriptionPurchaseId ??
    purchase?.purchase?.purchaseId ??
    purchase?.purchase?.id ??
    purchase?.Purchase?.PurchaseId ??
    purchase?.Purchase?.Id ??
    purchase?.id ??
    purchase?.Id ??
    purchase?.data?.purchaseId ??
    purchase?.data?.PurchaseId ??
    purchase?.data?.subscriptionPurchaseId ??
    purchase?.data?.id ??
    purchase?.data?.Id;

  return value == null ||
    String(value).trim() === ""
    ? ""
    : String(value);
};


// Extract signed demo checkout token.

export const getDemoCheckoutToken = (
  purchase
) => {
  const value =
    purchase?.demoToken ??
    purchase?.DemoToken ??
    purchase?.signedCheckoutToken ??
    purchase?.SignedCheckoutToken ??
    purchase?.signedToken ??
    purchase?.SignedToken ??
    purchase?.checkoutToken ??
    purchase?.CheckoutToken ??
    purchase?.simulationToken ??
    purchase?.SimulationToken ??
    purchase?.paymentSimulationToken ??
    purchase?.PaymentSimulationToken ??
    purchase?.purchase?.demoToken ??
    purchase?.purchase?.DemoToken ??
    purchase?.purchase?.signedCheckoutToken ??
    purchase?.purchase?.SignedCheckoutToken ??
    purchase?.data?.demoToken ??
    purchase?.data?.DemoToken ??
    purchase?.data?.signedCheckoutToken ??
    purchase?.data?.SignedCheckoutToken ??
    purchase?.data?.signedToken ??
    purchase?.data?.SignedToken ??
    purchase?.data?.purchase?.demoToken;

  return value == null ||
    String(value).trim() === ""
    ? ""
    : String(value).trim();
};


// Initiate Cashfree subscription payment.

export const initiateSubscriptionPayment =
  async (
    purchaseId,
    paymentMethod,
    { authenticated = true, restart = false } = {}
  ) => {
    if (
      !Number.isInteger(Number(purchaseId)) ||
      Number(purchaseId) < 1
    ) {
      throw new Error(
        "The checkout response did not include a valid purchase ID."
      );
    }

    const method = String(
      paymentMethod || ""
    ).trim();

    if (!method) {
      throw new Error(
        "Select a payment method."
      );
    }

    const order =
      await createCmsPaymentOrder(purchaseId, { restart });

    return unwrap(
      await runVerifiedCheckout({
        response: order,

        verify: (body) =>
          verifyCmsPayment({
            purchaseId: Number(purchaseId),
            ...body,
          }),
      })
    );
  };


// Confirm signed demo subscription payment.
// Actual payment acceptance must be validated
// by the backend.

export const confirmDemoSubscriptionPayment =
  async (
    purchaseId,
    paymentMethod,
    simulateResult,
    demoToken
  ) => {
    if (
      !Number.isInteger(Number(purchaseId)) ||
      Number(purchaseId) < 1
    ) {
      throw new Error(
        "The checkout response did not include a valid purchase ID."
      );
    }

    const method = String(
      paymentMethod || ""
    ).trim();

    const result = String(
      simulateResult || ""
    ).trim();

    const token = String(
      demoToken || ""
    ).trim();

    if (!method) {
      throw new Error(
        "Select a payment method."
      );
    }

    if (!["Success", "Failed"].includes(result)) {
      throw new Error(
        "Select Success or Failed for the demo payment result."
      );
    }

    if (!token) {
      throw new Error(
        "The checkout did not return a signed demo payment token. No payment confirmation was sent."
      );
    }

    return unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.confirmDemoPayment,
        {
          method: "POST",

          body: {
            purchaseId: Number(purchaseId),
            paymentMethod: method,
            simulateResult: result,
            demoToken: token,
          },

          skipAuth: true,
        }
      )
    );
  };


// Fetch pending subscription payments.

export const fetchPendingSubscriptionPayments =
  async () => {
    const response = unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.pendingPayments
      )
    );

    const rows = Array.isArray(
      response?.pendingPayments
    )
      ? response.pendingPayments
      : Array.isArray(response?.pendingPurchases)
        ? response.pendingPurchases
        : parseList(response);

    return rows.map((row) => ({
      ...row,

      id: getSubscriptionPurchaseId(row),

      customerName:
        row.name ??
        row.Name ??
        row.customerName ??
        row.CustomerName ??
        "",

      email:
        row.email ??
        row.Email ??
        row.customerEmail ??
        row.CustomerEmail ??
        "",

      planName:
        row.planName ??
        row.PlanName ??
        row.subscriptionPlan?.name ??
        row.SubscriptionPlan?.Name ??
        row.plan?.name ??
        row.Plan?.Name ??
        "",

      amount: optionalNumber(
        row.amount ??
          row.Amount ??
          row.price ??
          row.Price
      ),

      paymentMethod:
        row.paymentMethod ??
        row.PaymentMethod ??
        "",

      paymentStatus:
        row.paymentStatus ??
        row.PaymentStatus ??
        row.payment?.status ??
        row.Payment?.Status ??
        row.status ??
        row.Status ??
        "",

      paymentAttempts:
        row.paymentAttempts ??
        row.PaymentAttempts ??
        row.attempts ??
        row.Attempts ??
        row.attemptCount ??
        row.AttemptCount ??
        [],

      ...readPurchasedEntitlements(
        row,
        row.purchasedPlan ??
          row.subscriptionPlan ??
          row.plan ??
          {}
      ),
    }));
  };


// Demo purchase history compatibility function.

export const fetchAdminDemoPurchases =
  async () => {
    throw new Error(
      "Demo purchase history is unavailable. Review pending purchases and Admin onboarding instead."
    );
  };


// Fetch subscription payment status.

export const fetchSubscriptionPaymentStatus =
  async (purchaseId, options = {}) => {
    if (
      !Number.isInteger(Number(purchaseId)) ||
      Number(purchaseId) < 1
    ) {
      throw new Error(
        "A valid purchase ID is required to check payment status."
      );
    }

    return unwrap(
      await fetchCmsPaymentStatus(purchaseId, options)
    );
  };


// Reconcile pending Cashfree subscription payment directly with gateway.

export const reconcileSubscriptionPayment =
  async (purchaseId) => {
    if (
      !Number.isInteger(Number(purchaseId)) ||
      Number(purchaseId) < 1
    ) {
      throw new Error(
        "A valid purchase ID is required to reconcile payment status."
      );
    }

    return unwrap(
      await reconcileCmsSubscriptionPayment(purchaseId)
    );
  };


// Resume pending Cashfree subscription payment.

export const resumeSubscriptionPayment =
  async (purchaseId, options = {}) => {
    const id = Number(purchaseId);

    if (
      !Number.isSafeInteger(id) ||
      id < 1
    ) {
      throw new Error(
        "A valid purchase ID is required to resume payment."
      );
    }

    const response =
      await resumeCmsSubscriptionPayment(id, options);

    let checkout = response;

    // Support nested backend response structures.

    for (let depth = 0; depth < 5; depth++) {
      const next =
        checkout?.data ??
        checkout?.result;

      if (
        !next ||
        typeof next !== "object"
      ) {
        break;
      }

      checkout = next;
    }

    const checkoutOptions =
      checkout?.checkoutOptions ??
      checkout?.checkout ??
      checkout;

    const hasPaymentSession = Boolean(
      checkoutOptions?.paymentSessionId ??
      checkoutOptions?.payment_session_id ??
      checkout?.paymentSessionId ??
      checkout?.payment_session_id
    );

    if (!hasPaymentSession) {
      const status =
        await fetchSubscriptionPaymentStatus(id);

      const values = [
        status?.paymentStatus,
        status?.PaymentStatus,

        status?.purchaseStatus,
        status?.PurchaseStatus,

        status?.lifecycleStatus,
        status?.LifecycleStatus,

        status?.paymentLifecycleStatus,
        status?.PaymentLifecycleStatus,

        status?.gatewayPaymentStatus,
        status?.GatewayPaymentStatus,

        status?.gatewayStatus,
        status?.GatewayStatus,

        status?.activationStatus,
        status?.ActivationStatus,

        status?.activationState,
        status?.ActivationState,

        status?.subscriptionStatus,
        status?.SubscriptionStatus,

        status?.payment?.status,
        status?.Payment?.Status,

        status?.purchase?.paymentStatus,
        status?.purchase?.PaymentStatus,

        status?.purchase?.lifecycleStatus,
        status?.purchase?.LifecycleStatus,

        status?.purchase?.status,
        status?.Purchase?.Status,

        status?.data?.paymentStatus,
        status?.data?.PaymentStatus,

        status?.data?.lifecycleStatus,
        status?.data?.LifecycleStatus,

        status?.data?.paymentLifecycleStatus,
        status?.data?.PaymentLifecycleStatus,

        status?.data?.activationStatus,
        status?.data?.ActivationStatus,

        status?.data?.subscriptionStatus,
        status?.data?.SubscriptionStatus,

        status?.data?.payment?.status,

        status?.data?.purchase?.paymentStatus,

        status?.data?.purchase?.status,

        status?.data?.status,
        status?.data?.Status,
      ];

      const completed = values.some(
        (value) =>
          [
            "paid",
            "success",
            "successful",
            "succeeded",
            "completed",
            "verified",
            "approved",
            "active",
            "activated",
          ].includes(
            String(value ?? "")
              .trim()
              .toLowerCase()
          )
      );

      // Always verify with the backend.
      // Do not activate a subscription using
      // frontend payment status alone.

      if (completed) {
        return unwrap(
          await verifyCmsPayment({
            purchaseId: id,
          })
        );
      }

      const reusableOrder =
        await createCmsPaymentOrder(id);

      return unwrap(
        await runVerifiedCheckout({
          response: reusableOrder,

          verify: (body) =>
            verifyCmsPayment({
              purchaseId: id,
              ...body,
            }),
        })
      );
    }

    return unwrap(
      await runVerifiedCheckout({
        response,

        verify: (body) =>
          verifyCmsPayment({
            purchaseId: id,
            ...body,
          }),
      })
    );
  };


// Fetch subscription purchase history.

export const fetchSubscriptionHistory =
  async () => {
    const response = unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.history
      )
    );

    if (Array.isArray(response)) {
      return response;
    }

    const keys = [
      "history",
      "subscriptionHistory",
      "subscriptionPurchaseHistory",
      "purchaseHistory",
      "subscriptionPurchases",
      "purchases",
      "purchaseRecords",
      "records",
      "items",
      "results",
    ];

    for (const key of keys) {
      if (Array.isArray(response?.[key])) {
        return response[key];
      }
    }

    return parseList(response);
  };


// Create subscription renewal checkout.

export const createRenewalCheckout =
  async ({
    subscriptionPlanId,
    paymentMethod,
  }) => {
    const planId = Number(
      subscriptionPlanId
    );

    const method = String(
      paymentMethod || ""
    ).trim();

    if (
      !Number.isInteger(planId) ||
      planId < 1 ||
      !method
    ) {
      throw new Error(
        "Select a plan and payment method for renewal."
      );
    }

    return unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.renewalCheckout,
        {
          method: "POST",

          body: {
            subscriptionPlanId: planId,
            paymentMethod: method,
          },
        }
      )
    );
  };


// Fetch subscription renewal history.

export const fetchRenewalHistory =
  async () => {
    const response = unwrap(
      await requestJson(
        API_ENDPOINTS.subscriptions.renewalHistory
      )
    );

    return parseList(response);
  };


// Activate verified subscription renewal.

export const activateSubscriptionRenewal =
  async (purchaseId) => {
    if (
      purchaseId == null ||
      String(purchaseId).trim() === ""
    ) {
      throw new Error(
        "A renewal purchase ID is required."
      );
    }

    const path =
      API_ENDPOINTS.subscriptions.activateRenewal
        .replace(
          "{purchaseId}",
          encodeURIComponent(purchaseId)
        );

    return unwrap(
      await requestJson(path, {
        method: "POST",
      })
    );
  };
  // Fetch subscription requests.

export const fetchSubscriptionRequests = async () => {
  const response = unwrap(
    await requestJson(
      API_ENDPOINTS.subscriptions.requests
    )
  );

  return parseList(response).map((request) => ({
    id:
      request.subscriptionRequestId ??
      request.SubscriptionRequestId ??
      request.id ??
      request.Id ??
      request.requestId ??
      "",

    customerName:
      request.name ??
      request.Name ??
      request.customerName ??
      request.CustomerName ??
      request.adminName ??
      request.AdminName ??
      request.fullName ??
      "",

    email:
      request.email ??
      request.Email ??
      request.customerEmail ??
      request.CustomerEmail ??
      request.adminEmail ??
      request.AdminEmail ??
      "",

    clinicName:
      request.clinicName ??
      request.ClinicName ??
      request.hospitalName ??
      request.HospitalName ??
      request.clinic?.name ??
      request.Clinic?.Name ??
      "",

    planName:
      request.planName ??
      request.PlanName ??
      request.plan?.name ??
      request.Plan?.Name ??
      "",

    amount: optionalNumber(
      request.amount ??
        request.Amount ??
        request.price ??
        request.Price
    ),

    paymentStatus:
      request.paymentStatus ??
      request.PaymentStatus ??
      request.payment?.status ??
      request.Payment?.Status ??
      "",

    status:
      request.status ??
      request.Status ??
      "",

    ...readPurchasedEntitlements(
      request,
      request.purchasedPlan ??
        request.subscriptionPlan ??
        request.plan ??
        {}
    ),

    durationMonths: optionalNumber(
      request.durationMonths ??
        request.DurationMonths
    ),

    raw: request,
  }));
};


// Fetch pending Admin account creations.

export const fetchPendingAdminCreations = async () => {
  const response = unwrap(
    await requestJson(
      API_ENDPOINTS.superAdmin.pendingAdminCreations
    )
  );

  const rows = Array.isArray(
    response?.pendingAdminCreations
  )
    ? response.pendingAdminCreations
    : parseList(response);

  return rows.map((row) => ({
    ...row,

    id: getSubscriptionPurchaseId(row),

    eligibleForAdminCreation:
      row.eligibleForAdminCreation ??
      row.EligibleForAdminCreation ??
      true,

    ...readPurchasedEntitlements(
      row,
      row.purchasedPlan ??
        row.subscriptionPlan ??
        row.plan ??
        {}
    ),
  }));
};


// Fetch individual pending Admin creation.

export const fetchPendingAdminCreation = async (id) => {
  const path = subscriptionRequestActionPath(
    API_ENDPOINTS.superAdmin.pendingAdminCreation,
    id
  );

  return unwrap(
    await requestJson(path)
  );
};


// Create Admin account from subscription purchase.
// Backend must validate purchase and authorization.

export const createAdminFromPurchase = async (id) => {
  const path = subscriptionRequestActionPath(
    API_ENDPOINTS.superAdmin.createAdminFromPurchase,
    id
  );

  return unwrap(
    await requestJson(path, {
      method: "POST",
    })
  );
};


// Fetch individual subscription request.

export const fetchSubscriptionRequest = async (id) => {
  if (
    id == null ||
    String(id).trim() === ""
  ) {
    throw new Error(
      "A subscription request ID is required."
    );
  }

  const path =
    API_ENDPOINTS.subscriptions.requestById.replace(
      "{id}",
      encodeURIComponent(id)
    );

  return unwrap(
    await requestJson(path)
  );
};


// Build subscription request action URL.

const subscriptionRequestActionPath = (
  template,
  id
) => {
  if (
    id == null ||
    String(id).trim() === ""
  ) {
    throw new Error(
      "A subscription request ID is required."
    );
  }

  return template.replace(
    "{id}",
    encodeURIComponent(id)
  );
};


// Save or update subscription plan.

export const saveSubscriptionPlan = async (
  plan,
  id
) => {
  const durationMonths = Number(
    plan.durationMonths || plan.months
  );

  const price = Number(plan.price);

  if (
    !BILLING_CYCLES.some(
      (cycle) => cycle.months === durationMonths
    ) ||
    !Number.isFinite(price) ||
    price < 0
  ) {
    throw new Error(
      "Enter a valid cycle and price."
    );
  }

  const planType =
    SUBSCRIPTION_PLAN_TYPES.includes(plan.planType)
      ? plan.planType
      : "Basic";

  const name = String(
    plan.name || ""
  ).trim();

  if (!name) {
    throw new Error(
      "Enter a plan name."
    );
  }

  const payload = {
    name,

    planType,

    durationMonths,

    billingCycle: getBillingCycle(
      durationMonths
    ),

    includesCms: true,

    includesLab: asBoolean(
      plan.includesLab
    ),

    includesPharmacy: asBoolean(
      plan.includesPharmacy
    ),

    price,

    isActive: plan.isActive !== false,
  };

  const path = id
    ? API_ENDPOINTS.subscriptions.planById.replace(
        "{id}",
        encodeURIComponent(id)
      )
    : API_ENDPOINTS.subscriptions.plans;

  const result = unwrap(
    await requestJson(path, {
      method: id ? "PUT" : "POST",
      body: payload,
    })
  );

  const saved =
    result && typeof result === "object"
      ? normalizeSubscriptionPlan(result)
      : normalizeSubscriptionPlan({
          ...payload,
          id,
        });

  if (saved?.id) {
    saveSubscriptionPlans([
      saved,

      ...readSubscriptionPlans().filter(
        (item) =>
          String(item.id) !== String(saved.id)
      ),
    ]);
  }

  return saved;
};


// Fetch all subscriptions.

export const fetchAllSubscriptions = async () => {
  const [response, plans] = await Promise.all([
    requestJson(
      API_ENDPOINTS.subscriptions.all
    ),

    fetchSubscriptionPlans(),
  ]);

  return [
    ...parseList(response).map((item) =>
      normalizeClinicSubscription(item, plans)
    ),

    ...readLandingSubscriptionRequests(),
  ];
};


// Fetch Admin subscriptions.

export const fetchAdminSubscriptions = async () => {
  const [response, plans] = await Promise.all([
    requestJson(
      API_ENDPOINTS.subscriptions.all
    ),

    fetchAdminSubscriptionPlans(),
  ]);

  return parseList(response).map((item) =>
    normalizeClinicSubscription(item, plans)
  );
};


// Fetch current logged-in clinic subscription.
//
// Important:
// Do not allow an optional subscription catalogue
// request returning 403 to block valid clinic
// subscription information already received.

export const fetchMySubscription = async () => {
  let response = unwrap(
    await requestJson(
      API_ENDPOINTS.subscriptions.my
    )
  );

  const responseKeys = [
    "subscription",
    "Subscription",
    "clinicSubscription",
    "ClinicSubscription",
    "mySubscription",
    "MySubscription",
  ];

  for (const key of responseKeys) {
    if (
      response?.[key] &&
      typeof response[key] === "object" &&
      !Array.isArray(response[key])
    ) {
      response = {
        ...response[key],
        ...response,
      };

      break;
    }
  }

  if (
    !response ||
    typeof response !== "object" ||
    Array.isArray(response) ||
    !Object.keys(response).length
  ) {
    return null;
  }

  const subscription =
    normalizeClinicSubscription(response);

  const hasDetails =
    subscription.durationMonths != null &&
    subscription.includesLab != null &&
    subscription.amount != null &&
    subscription.planName;

  if (
    hasDetails ||
    response.plan ||
    response.subscriptionPlan ||
    response.SubscriptionPlan
  ) {
    return subscription;
  }

  // Older backend versions may return only a plan ID.
  // Fetch the catalogue to enrich subscription details.

  try {
    const plans = await fetchSubscriptionPlans();

    return normalizeClinicSubscription(
      response,
      plans
    );
  } catch (error) {
    // Preserve valid subscription information if
    // only the optional catalogue request is forbidden.

    if (error.status === 403) {
      return subscription;
    }

    throw error;
  }
};


// Fetch subscription by hospital or clinic ID.

export const fetchClinicSubscription = async (
  hospitalId = getStoredHospitalId()
) => {
  if (!hospitalId) {
    throw new Error(
      "Clinic ID is missing. Set up or sign in to the clinic before loading its subscription."
    );
  }

  const path =
    API_ENDPOINTS.subscriptions.clinicByHospitalId.replace(
      "{hospitalId}",
      encodeURIComponent(hospitalId)
    );

  let response = unwrap(
    await requestJson(path)
  );

  response =
    response?.clinicSubscription ??
    response?.ClinicSubscription ??
    response?.subscription ??
    response?.Subscription ??
    response;

  if (
    !response ||
    typeof response !== "object" ||
    Array.isArray(response) ||
    !Object.keys(response).length
  ) {
    return null;
  }

  const subscription =
    normalizeClinicSubscription(response);

  const hasDetails =
    subscription.durationMonths != null &&
    subscription.includesLab != null &&
    subscription.amount != null &&
    subscription.planName;

  if (
    hasDetails ||
    response.plan ||
    response.subscriptionPlan ||
    response.SubscriptionPlan
  ) {
    return subscription;
  }

  // Catalogue access must not block existing
  // authorized clinic subscription details.

  try {
    const plans = await fetchSubscriptionPlans();

    return normalizeClinicSubscription(
      response,
      plans
    );
  } catch (error) {
    if (error.status === 403) {
      return subscription;
    }

    throw error;
  }
};


// Manual subscription assignment is disabled.
// Subscription activation must happen through
// authorized backend checkout or renewal.

export const assignSubscriptionToClinic = async () => {
  throw new Error(
    "Manual subscription assignment is unavailable. The Admin must use subscription checkout or renewal."
  );
};


// Legacy compatibility functions.

export const buildDefaultSubscription = () => null;


// Save local subscription display records.
// Local storage is not authoritative for access
// control or payment verification.

export const upsertSubscription = (subscription) => {
  const current = readSubscriptions();

  const key = String(
    subscription.hospitalId ||
      subscription.adminEmail ||
      subscription.adminId ||
      ""
  ).toLowerCase();

  const next = current.filter(
    (item) =>
      String(
        item.hospitalId ||
          item.adminEmail ||
          item.adminId ||
          ""
      ).toLowerCase() !== key
  );

  const saved =
    normalizeClinicSubscription(subscription);

  saveSubscriptions([
    saved,
    ...next,
  ]);

  saveSubscriptionTransactions([
    {
      id: "txn-" + Date.now(),

      type:
        subscription.transactionType ||
        "Subscription",

      adminEmail: saved.adminEmail,

      adminName: saved.adminName,

      clinicName: saved.clinicName,

      planName: saved.planName,

      modules: saved.modules,

      amount: saved.amount,

      date: todayIso(),

      status: saved.status,
    },

    ...readSubscriptionTransactions(),
  ]);

  return saved;
};


// Preserve legacy exports without granting
// subscription access from local storage.

export const getSubscriptionForAdmin = () => null;

export const seedSubscriptionsForAdmins = () => [];


// Create subscription upgrade checkout.

export const createUpgradeCheckout = async ({
  subscriptionPlanId,
  paymentMethod,
}) => {
  const planId = Number(
    subscriptionPlanId
  );

  if (
    !Number.isSafeInteger(planId) ||
    planId < 1 ||
    !paymentMethod
  ) {
    throw new Error(
      "Select a plan and payment method for upgrade."
    );
  }

  return unwrap(
    await requestJson(
      API_ENDPOINTS.subscriptions.upgradeCheckout,
      {
        method: "POST",

        body: {
          subscriptionPlanId: planId,
          paymentMethod,
        },
      }
    )
  );
};


export const SUBSCRIPTION_PURCHASE_TYPES = Object.freeze({
  RENEWAL: "Renewal",
  UPGRADE: "Upgrade",
});

export const resolveSubscriptionPurchaseType = (record) => {
  const rawType =
    typeof record === "string"
      ? record
      : record?.purchaseType ??
        record?.PurchaseType ??
        record?.raw?.purchaseType ??
        record?.raw?.PurchaseType ??
        record?.purchase?.purchaseType ??
        record?.purchase?.PurchaseType ??
        "";
  const normalized = String(rawType || "").trim().toLowerCase();
  if (normalized === "renewal") return SUBSCRIPTION_PURCHASE_TYPES.RENEWAL;
  if (normalized === "upgrade") return SUBSCRIPTION_PURCHASE_TYPES.UPGRADE;
  return null;
};

export const notifySubscriptionUpdated = (subscription = null) => {
  if (typeof window === "undefined") return;
  window.dispatchEvent(
    new CustomEvent("subscriptionUpdated", {
      detail: subscription,
    })
  );
};

// Activate subscription upgrade.
// Payment verification and authorization
// must be enforced by the backend.

export const activateSubscriptionUpgrade = async (
  purchaseId
) => {
  if (
    purchaseId == null ||
    String(purchaseId).trim() === ""
  ) {
    throw new Error(
      "An upgrade purchase ID is required."
    );
  }

  const path =
    API_ENDPOINTS.subscriptions.activateUpgrade.replace(
      "{purchaseId}",
      encodeURIComponent(purchaseId)
    );

  return unwrap(
    await requestJson(path, {
      method: "POST",
    })
  );
};

// Activate a paid Renewal or Upgrade purchase based strictly
// on the individual purchase record's purchaseType.
export const activateSubscriptionPurchase = async (
  purchase
) => {
  const purchaseId =
    typeof purchase === "object" && purchase !== null
      ? getSubscriptionPurchaseId(purchase) ||
        purchase.id ||
        purchase.Id ||
        ""
      : "";

  if (
    purchaseId == null ||
    String(purchaseId).trim() === ""
  ) {
    throw new Error(
      "A valid subscription purchase ID is required for activation."
    );
  }

  const resolvedType = resolveSubscriptionPurchaseType(purchase);
  if (resolvedType === SUBSCRIPTION_PURCHASE_TYPES.UPGRADE) {
    return activateSubscriptionUpgrade(purchaseId);
  }
  if (resolvedType === SUBSCRIPTION_PURCHASE_TYPES.RENEWAL) {
    return activateSubscriptionRenewal(purchaseId);
  }

  const rawType =
    purchase?.purchaseType ??
    purchase?.PurchaseType ??
    purchase?.raw?.purchaseType ??
    purchase?.raw?.PurchaseType ??
    "";
  throw new Error(
    `Cannot activate purchase ${purchaseId}: ${
      String(rawType || "").trim()
        ? `unsupported purchaseType "${String(rawType).trim()}"`
        : "purchaseType is missing"
    }.`
  );
};