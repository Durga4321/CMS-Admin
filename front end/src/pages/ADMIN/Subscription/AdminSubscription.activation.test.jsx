import React from "react";
import "@testing-library/jest-dom";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import AdminSubscription from "./AdminSubscription";
import {
  SUBSCRIPTION_PURCHASE_TYPES,
  activateSubscriptionPurchase,
  resolveSubscriptionPurchaseType,
} from "../../../utils/subscriptionFlow";

jest.mock("react-router-dom", () => ({
  Link: ({ to, children, ...rest }) => (
    <a href={typeof to === "string" ? to : "#"} {...rest}>
      {children}
    </a>
  ),
}));

const mockToast = {
  success: jest.fn(),
  error: jest.fn(),
  info: jest.fn(),
  warning: jest.fn(),
};

jest.mock("../../../components/ToastProvider", () => ({
  useToast: () => mockToast,
}));

jest.mock("../../../components/superadmin/Header", () => function MockHeader({ title, action }) {
  return (
    <header>
      <h1>{title}</h1>
      {action}
    </header>
  );
});

jest.mock("../../../components/superadmin/DataTable", () => function MockDataTable({ columns = [], rows = [], emptyMessage = "Empty" }) {
  if (!rows.length) return <div>{emptyMessage}</div>;
  return (
    <table>
      <thead>
        <tr>
          {columns.map((col) => (
            <th key={col.key}>{col.label}</th>
          ))}
        </tr>
      </thead>
      <tbody>
        {rows.map((row, index) => (
          <tr key={row.id || index}>
            {columns.map((col) => (
              <td key={col.key}>{col.render ? col.render(row) : row[col.key]}</td>
            ))}
          </tr>
        ))}
      </tbody>
    </table>
  );
});

jest.mock("../../../Landing/SubscriptionPlans", () => function MockSubscriptionPlans() {
  return <div>Mock Plans</div>;
});

function jsonResponse(body, status = 200) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    text: () => Promise.resolve(JSON.stringify(body)),
  });
}

describe("AdminSubscription renewal and upgrade activation routing", () => {
  const originalFetch = global.fetch;
  const originalConfirm = window.confirm;
  const originalCashfree = window.Cashfree;

  beforeEach(() => {
    jest.clearAllMocks();
    localStorage.setItem("token", "test-admin-jwt");
    window.confirm = jest.fn(() => true);
  });

  afterEach(() => {
    global.fetch = originalFetch;
    window.confirm = originalConfirm;
    if (originalCashfree === undefined) {
      delete window.Cashfree;
    } else {
      window.Cashfree = originalCashfree;
    }
    localStorage.clear();
  });

  test("resolves purchaseType case-insensitively and rejects missing or unsupported values", async () => {
    expect(resolveSubscriptionPurchaseType({ purchaseType: "Upgrade" })).toBe(SUBSCRIPTION_PURCHASE_TYPES.UPGRADE);
    expect(resolveSubscriptionPurchaseType({ PurchaseType: "upgrade" })).toBe(SUBSCRIPTION_PURCHASE_TYPES.UPGRADE);
    expect(resolveSubscriptionPurchaseType({ purchaseType: "Renewal" })).toBe(SUBSCRIPTION_PURCHASE_TYPES.RENEWAL);
    expect(resolveSubscriptionPurchaseType({ purchaseType: "" })).toBeNull();
    expect(resolveSubscriptionPurchaseType({ purchaseType: "Initial" })).toBeNull();

    global.fetch = jest.fn();
    await expect(activateSubscriptionPurchase({ id: 7, purchaseType: "" })).rejects.toThrow(/missing/i);
    await expect(activateSubscriptionPurchase({ id: 7, purchaseType: "Initial" })).rejects.toThrow(/unsupported/i);
    expect(global.fetch).not.toHaveBeenCalled();
  });

  test("calls POST /api/subscriptions/upgrades/7/activate for paid pending Upgrade even while current active subscription is Renewal (#5), then refreshes entitlements and allowedActions", async () => {
    let mySubscriptionCallCount = 0;
    let upgradeActivated = false;

    const initialMyPayload = {
      active: true,
      activePurchaseId: 5,
      purchaseType: "Renewal",
      recordSource: "Renewal",
      pendingStatus: "PendingUpgrade",
      hasUnresolvedPurchase: true,
      hasSubscriptionHistory: true,
      subscriptionStatus: "Active",
      status: "Active",
      planId: 4,
      planName: "Basic Plan",
      amount: 1000,
      includesCms: true,
      includesLab: false,
      includesPharmacy: false,
      maxBranches: 1,
      dailyAppointmentLimit: 20,
      currentSubscription: {
        subscriptionId: 5,
        planId: 4,
        planName: "Basic Plan",
        planType: "Basic",
        durationMonths: 1,
        amount: 1000,
        status: "Active",
        includesCms: true,
        includesLab: false,
        includesPharmacy: false,
        maxBranches: 1,
        dailyAppointmentLimit: 20,
      },
      pendingPurchase: {
        purchaseId: 7,
        purchaseType: "Upgrade",
        planId: 11,
        planName: "Premium Plan",
        amount: 5000,
        paymentMethod: "UPI",
        paymentStatus: "Paid",
        isGatewayPaymentVerified: true,
      },
      allowedActions: {
        purchase: false,
        renew: false,
        upgrade: false,
        resumePayment: false,
        checkPaymentStatus: true,
      },
    };

    const upgradedMyPayload = {
      ...initialMyPayload,
      activePurchaseId: 7,
      purchaseType: "Upgrade",
      recordSource: "Upgrade",
      pendingStatus: null,
      hasUnresolvedPurchase: false,
      pendingPurchase: null,
      planId: 11,
      planName: "Premium Plan",
      amount: 5000,
      includesLab: true,
      includesPharmacy: true,
      maxBranches: 5,
      dailyAppointmentLimit: 200,
      currentSubscription: {
        subscriptionId: 9,
        planId: 11,
        planName: "Premium Plan",
        planType: "Premium",
        durationMonths: 3,
        amount: 5000,
        status: "Active",
        includesCms: true,
        includesLab: true,
        includesPharmacy: true,
        maxBranches: 5,
        dailyAppointmentLimit: 200,
      },
      allowedActions: {
        purchase: false,
        renew: true,
        upgrade: false,
        resumePayment: false,
        checkPaymentStatus: false,
      },
    };

    const calls = [];
    global.fetch = jest.fn((url, opts = {}) => {
      const target = String(url);
      const method = String(opts.method || "GET").toUpperCase();
      calls.push({ method, url: target, headers: opts.headers });

      if (target.endsWith("/api/subscriptions/my")) {
        mySubscriptionCallCount += 1;
        return jsonResponse(upgradeActivated ? upgradedMyPayload : initialMyPayload);
      }
      if (target.endsWith("/api/subscriptions/history")) {
        return jsonResponse([
          {
            purchaseId: 7,
            purchaseType: "Upgrade",
            planName: "Premium Plan",
            amount: 5000,
            paymentMethod: "UPI",
            paymentStatus: "Paid",
            status: upgradeActivated ? "Activated" : "Paid",
            activatedAt: upgradeActivated ? "2026-12-18T05:30:00Z" : null,
          },
        ]);
      }
      if (target.endsWith("/api/subscriptions/renewals/history")) {
        return jsonResponse([]);
      }
      if (target.endsWith("/api/subscriptions/public/plans") || target.endsWith("/api/subscriptions/plans")) {
        return jsonResponse([
          { id: 4, name: "Basic Plan", planType: "Basic", durationMonths: 1, price: 1000, isActive: true, includesCms: true, includesLab: false, includesPharmacy: false, maxBranches: 1, dailyAppointmentLimit: 20 },
          { id: 11, name: "Premium Plan", planType: "Premium", durationMonths: 3, price: 5000, isActive: true, includesCms: true, includesLab: true, includesPharmacy: true, maxBranches: 5, dailyAppointmentLimit: 200 },
        ]);
      }
      if (target.endsWith("/api/subscriptions/payment-methods")) {
        return jsonResponse({ gatewayConfigured: true, paymentMethods: [{ code: "UPI", name: "UPI" }] });
      }
      if (target.endsWith("/api/subscriptions/upgrades/7/activate") && method === "POST") {
        upgradeActivated = true;
        return jsonResponse({ message: "Verified paid upgrade activated successfully.", purchaseId: 7 });
      }
      if (target.includes("/activate")) {
        return jsonResponse({ message: `Unexpected endpoint: ${target}` }, 500);
      }
      return jsonResponse({});
    });

    const subscriptionUpdatedListener = jest.fn();
    window.addEventListener("subscriptionUpdated", subscriptionUpdatedListener);

    render(<AdminSubscription />);

    const table = await screen.findByRole("table");
    const row7 = within(table).getByText("Premium Plan");
    const tr = row7.closest("tr");
    expect(tr).not.toBeNull();
    expect(within(tr).getByText("Upgrade")).toBeInTheDocument();

    const activateBtn = within(tr).getByRole("button", { name: /Activate/i });
    await userEvent.click(activateBtn);

    await waitFor(() => {
      expect(calls.some((c) => c.method === "POST" && c.url.endsWith("/api/subscriptions/upgrades/7/activate"))).toBe(true);
    });

    expect(calls.some((c) => c.url.endsWith("/api/subscriptions/renewals/7/activate"))).toBe(false);
    const activateCall = calls.find((c) => c.url.endsWith("/api/subscriptions/upgrades/7/activate"));
    expect(activateCall.headers.Authorization).toBe("Bearer test-admin-jwt");

    await waitFor(() => {
      expect(mySubscriptionCallCount).toBeGreaterThanOrEqual(2);
      expect(screen.getByLabelText("Lab access")).toHaveValue("Yes");
      expect(screen.getByLabelText("Pharmacy access")).toHaveValue("Yes");
      expect(screen.getByLabelText("Purchased branch limit")).toHaveValue("5");
    });

    expect(subscriptionUpdatedListener).toHaveBeenCalled();
    window.removeEventListener("subscriptionUpdated", subscriptionUpdatedListener);
  });

  test("calls POST /api/subscriptions/renewals/8/activate when activating a paid Renewal purchase", async () => {
    let renewalActivated = false;
    const calls = [];

    global.fetch = jest.fn((url, opts = {}) => {
      const target = String(url);
      const method = String(opts.method || "GET").toUpperCase();
      calls.push({ method, url: target });

      if (target.endsWith("/api/subscriptions/my")) {
        return jsonResponse({
          active: true,
          activePurchaseId: 5,
          purchaseType: "Upgrade",
          hasSubscriptionHistory: true,
          subscriptionStatus: "Active",
          status: "Active",
          planId: 11,
          planName: "Premium Plan",
          amount: 5000,
          includesCms: true,
          includesLab: true,
          includesPharmacy: true,
          allowedActions: { purchase: false, renew: false, upgrade: false },
        });
      }
      if (target.endsWith("/api/subscriptions/history")) {
        return jsonResponse([]);
      }
      if (target.endsWith("/api/subscriptions/renewals/history")) {
        return jsonResponse([
          {
            purchaseId: 8,
            purchaseType: "Renewal",
            planName: "Premium Plan",
            amount: 5000,
            paymentMethod: "UPI",
            paymentStatus: "Paid",
            status: renewalActivated ? "Activated" : "Paid",
            activatedAt: renewalActivated ? "2026-12-18T05:31:00Z" : null,
          },
        ]);
      }
      if (target.endsWith("/api/subscriptions/public/plans") || target.endsWith("/api/subscriptions/plans")) {
        return jsonResponse([{ id: 11, name: "Premium Plan", planType: "Premium", durationMonths: 3, price: 5000, isActive: true, includesCms: true, includesLab: true, includesPharmacy: true }]);
      }
      if (target.endsWith("/api/subscriptions/payment-methods")) {
        return jsonResponse({ gatewayConfigured: true, paymentMethods: [{ code: "UPI", name: "UPI" }] });
      }
      if (target.endsWith("/api/subscriptions/renewals/8/activate") && method === "POST") {
        renewalActivated = true;
        return jsonResponse({ message: "Verified paid renewal activated.", purchaseId: 8 });
      }
      return jsonResponse({});
    });

    render(<AdminSubscription />);

    const table = await screen.findByRole("table");
    const rowPlan = within(table).getByText("Premium Plan");
    const tr = rowPlan.closest("tr");
    const activateBtn = within(tr).getByRole("button", { name: /Activate/i });
    await userEvent.click(activateBtn);

    await waitFor(() => {
      expect(calls.some((c) => c.method === "POST" && c.url.endsWith("/api/subscriptions/renewals/8/activate"))).toBe(true);
    });
    expect(calls.some((c) => c.url.endsWith("/api/subscriptions/upgrades/8/activate"))).toBe(false);
  });

  test("prevents activation and displays a meaningful error when purchaseType is missing or unknown", async () => {
    const calls = [];
    global.fetch = jest.fn((url, opts = {}) => {
      const target = String(url);
      const method = String(opts.method || "GET").toUpperCase();
      calls.push({ method, url: target });

      if (target.endsWith("/api/subscriptions/my")) {
        return jsonResponse({
          active: true,
          activePurchaseId: 5,
          purchaseType: "Renewal",
          hasSubscriptionHistory: true,
          subscriptionStatus: "Active",
          status: "Active",
          planId: 4,
          planName: "Basic Plan",
          amount: 1000,
          includesCms: true,
          includesLab: false,
          includesPharmacy: false,
        });
      }
      if (target.endsWith("/api/subscriptions/history")) {
        return jsonResponse([]);
      }
      if (target.endsWith("/api/subscriptions/renewals/history")) {
        return jsonResponse([
          {
            purchaseId: 9,
            purchaseType: "",
            planName: "Mystery Plan",
            amount: 2000,
            paymentMethod: "UPI",
            paymentStatus: "Paid",
            status: "Paid",
          },
        ]);
      }
      if (target.endsWith("/api/subscriptions/public/plans") || target.endsWith("/api/subscriptions/plans")) {
        return jsonResponse([{ id: 4, name: "Basic Plan", planType: "Basic", durationMonths: 1, price: 1000, isActive: true, includesCms: true }]);
      }
      if (target.endsWith("/api/subscriptions/payment-methods")) {
        return jsonResponse({ gatewayConfigured: true, paymentMethods: [{ code: "UPI", name: "UPI" }] });
      }
      return jsonResponse({});
    });

    render(<AdminSubscription />);

    const table = await screen.findByRole("table");
    const rowPlan = within(table).getByText("Mystery Plan");
    const tr = rowPlan.closest("tr");
    expect(within(tr).getByText("Unknown")).toBeInTheDocument();

    const activateBtn = within(tr).getByRole("button", { name: /Activate/i });
    await userEvent.click(activateBtn);

    await waitFor(() => {
      expect(mockToast.error).toHaveBeenCalledWith(expect.stringMatching(/Cannot activate purchase 9.*missing/i));
    });
    expect(calls.some((c) => c.url.includes("/activate"))).toBe(false);
  });

  test("prevents duplicate activation POST requests on rapid double clicks", async () => {
    let resolveActivate;
    const activateCalls = [];

    global.fetch = jest.fn((url, opts = {}) => {
      const target = String(url);
      const method = String(opts.method || "GET").toUpperCase();
      if (target.endsWith("/api/subscriptions/upgrades/7/activate") && method === "POST") {
        activateCalls.push(target);
        return new Promise((resolve) => {
          resolveActivate = () => resolve({
            ok: true,
            status: 200,
            text: () => Promise.resolve(JSON.stringify({ purchaseId: 7 })),
          });
        });
      }
      if (target.endsWith("/api/subscriptions/my")) {
        return jsonResponse({
          active: true,
          hasSubscriptionHistory: true,
          subscriptionStatus: "Active",
          status: "Active",
          planId: 4,
          planName: "Basic Plan",
          pendingPurchase: {
            purchaseId: 7,
            purchaseType: "Upgrade",
            planName: "Premium Plan",
            amount: 5000,
            paymentMethod: "UPI",
            paymentStatus: "Paid",
          },
          allowedActions: { renew: false, upgrade: false },
        });
      }
      if (target.endsWith("/api/subscriptions/history") || target.endsWith("/api/subscriptions/renewals/history")) {
        return jsonResponse([]);
      }
      if (target.endsWith("/api/subscriptions/public/plans") || target.endsWith("/api/subscriptions/plans")) {
        return jsonResponse([{ id: 4, name: "Basic Plan", isActive: true, includesCms: true }]);
      }
      if (target.endsWith("/api/subscriptions/payment-methods")) {
        return jsonResponse({ gatewayConfigured: true, paymentMethods: [{ code: "UPI", name: "UPI" }] });
      }
      return jsonResponse({});
    });

    render(<AdminSubscription />);

    const table = await screen.findByRole("table");
    const rowPlan = within(table).getByText("Premium Plan");
    const tr = rowPlan.closest("tr");
    const activateBtn = within(tr).getByRole("button", { name: /Activate/i });

    await userEvent.click(activateBtn);
    await userEvent.click(activateBtn);

    expect(activateCalls).toHaveLength(1);
    resolveActivate();
    await waitFor(() => expect(mockToast.success).toHaveBeenCalledWith("Paid upgrade activated."));
  });

  test("keeps subscription details visible on 409 requiresReconciliation, displays Check Payment Status, and re-enables Resume/Restart once Cashfree confirms eligibility", async () => {
    let reconcileAttempt = 0;
    const calls = [];

    global.fetch = jest.fn((url, opts = {}) => {
      const target = String(url);
      const method = String(opts.method || "GET").toUpperCase();
      calls.push({ method, url: target });

      if (target.endsWith("/api/subscriptions/my")) {
        return jsonResponse({ message: "No active subscription" }, 404);
      }
      if (target.endsWith("/api/subscriptions/history")) {
        return jsonResponse([
          {
            purchaseId: 4,
            purchaseType: "Initial",
            planName: "Annual Clinic Plan",
            amount: 7999,
            paymentMethod: "Cashfree",
            paymentStatus: "Pending",
            status: "Pending",
          },
        ]);
      }
      if (target.endsWith("/api/subscriptions/payment-methods")) {
        return jsonResponse({ gatewayConfigured: true, paymentMethods: [{ code: "Cashfree", name: "Cashfree" }] });
      }
      if (target.endsWith("/api/cms/subscription-payments/4/resume") && method === "POST") {
        return jsonResponse(
          {
            message: "A Cashfree payment attempt is currently pending bank confirmation. Check payment status before retrying.",
            purchaseId: 4,
            orderId: "cms-b1b69219c63c430e807ee33abd003632",
            gatewayOrderStatus: "ACTIVE",
            gatewayTransactionStatus: "PENDING",
            hasPendingTransaction: true,
            requiresReconciliation: true,
            canResumePayment: false,
            canRestartPayment: false,
          },
          409
        );
      }
      if (target.endsWith("/api/cms/subscription-payments/4/reconcile") && method === "POST") {
        reconcileAttempt += 1;
        if (reconcileAttempt === 1) {
          return jsonResponse({
            purchaseId: 4,
            paymentConfirmed: false,
            hasPendingTransaction: true,
            requiresReconciliation: true,
            canResumePayment: false,
            canRestartPayment: false,
            gatewayOrderStatus: "ACTIVE",
            gatewayTransactionStatus: "PENDING",
            message: "Previous payment is still being verified with Cashfree.",
          });
        }
        return jsonResponse({
          purchaseId: 4,
          paymentConfirmed: false,
          hasPendingTransaction: false,
          requiresReconciliation: false,
          canResumePayment: true,
          canRestartPayment: true,
          gatewayOrderStatus: "ACTIVE",
          gatewayTransactionStatus: "USER_DROPPED",
          message: "No pending payment at Cashfree. You can safely Resume Payment or Restart Payment Session.",
        });
      }
      return jsonResponse({});
    });

    render(<AdminSubscription />);

    const purchaseCard = await screen.findByLabelText("Resume pending subscription purchase");
    expect(within(purchaseCard).getByText(/Purchase #4/i)).toBeInTheDocument();

    const resumeBtn = within(purchaseCard).getByRole("button", { name: /^Resume payment$/i });
    await waitFor(() => expect(resumeBtn).not.toBeDisabled());
    await userEvent.click(resumeBtn);

    // On 409 conflict: Subscription card MUST remain visible and render Check Payment Status + verification banner.
    await waitFor(() => {
      expect(screen.getByLabelText("Resume pending subscription purchase")).toBeInTheDocument();
      expect(screen.getByText(/Payment verification in progress:/i)).toBeInTheDocument();
    });
    const checkStatusBtn = within(purchaseCard).getByRole("button", { name: /Check Payment Status/i });
    expect(within(purchaseCard).getByRole("button", { name: /^Resume payment$/i })).toBeDisabled();
    expect(within(purchaseCard).getByRole("button", { name: /Restart payment session/i })).toBeDisabled();

    // Clicking Check Payment Status reconciles with backend and re-enables Resume & Restart once cleared.
    await userEvent.click(checkStatusBtn);

    await waitFor(() => {
      expect(calls.filter((c) => c.url.endsWith("/api/cms/subscription-payments/4/reconcile")).length).toBeGreaterThanOrEqual(2);
      expect(within(purchaseCard).getByRole("button", { name: /^Resume payment$/i })).not.toBeDisabled();
      expect(within(purchaseCard).getByRole("button", { name: /Restart payment session/i })).not.toBeDisabled();
    });
  });

  test("returns admin cleanly when Cashfree modal is closed before QR payment and disables rapid double-clicks", async () => {
    let resolveResume;
    const resumeUrls = [];

    window.Cashfree = jest.fn(() => ({
      checkout: jest.fn().mockResolvedValue({
        error: { message: "User closed modal without paying", code: "payment_aborted" },
      }),
    }));

    global.fetch = jest.fn((url, opts = {}) => {
      const target = String(url);
      const method = String(opts.method || "GET").toUpperCase();

      if (target.endsWith("/api/subscriptions/my")) {
        return jsonResponse({ message: "No active subscription" }, 404);
      }
      if (target.endsWith("/api/subscriptions/history")) {
        return jsonResponse([
          {
            purchaseId: 4,
            purchaseType: "Initial",
            planName: "Annual Clinic Plan",
            amount: 7999,
            paymentMethod: "Cashfree",
            paymentStatus: "Pending",
            status: "Pending",
          },
        ]);
      }
      if (target.endsWith("/api/subscriptions/payment-methods")) {
        return jsonResponse({ gatewayConfigured: true, paymentMethods: [{ code: "Cashfree", name: "Cashfree" }] });
      }
      if (target.includes("/api/cms/subscription-payments/4/resume") && method === "POST") {
        resumeUrls.push(target);
        return new Promise((resolve) => {
          resolveResume = () =>
            resolve({
              ok: true,
              status: 200,
              text: () =>
                Promise.resolve(
                  JSON.stringify({
                    purchaseId: 4,
                    orderId: "cms-b1b69219c63c430e807ee33abd003632",
                    cfOrderId: "cf_4",
                    paymentSessionId: "session_live_qr_1",
                    mode: "Test",
                    reusedExistingOrder: true,
                  })
                ),
            });
        });
      }
      if (target.endsWith("/api/cms/subscription-payments/4/reconcile") && method === "POST") {
        return jsonResponse({
          purchaseId: 4,
          paymentConfirmed: false,
          hasPendingTransaction: false,
          requiresReconciliation: false,
          canResumePayment: true,
          canRestartPayment: true,
          gatewayOrderStatus: "ACTIVE",
          gatewayTransactionStatus: "NOT_ATTEMPTED",
          message: "No pending payment at Cashfree. You can safely Resume Payment or Restart Payment Session.",
        });
      }
      return jsonResponse({});
    });

    render(<AdminSubscription />);

    const purchaseCard = await screen.findByLabelText("Resume pending subscription purchase");
    const resumeBtn = within(purchaseCard).getByRole("button", { name: /^Resume payment$/i });
    await waitFor(() => expect(resumeBtn).not.toBeDisabled());

    // Rapid double click triggers only one API call.
    await userEvent.click(resumeBtn);
    await userEvent.click(resumeBtn);
    expect(resumeUrls).toHaveLength(1);

    resolveResume();

    await waitFor(() => {
      expect(screen.getByLabelText("Resume pending subscription purchase")).toBeInTheDocument();
      expect(within(purchaseCard).getByRole("button", { name: /^Resume payment$/i })).not.toBeDisabled();
      expect(within(purchaseCard).getByRole("button", { name: /Restart payment session/i })).not.toBeDisabled();
    });
  });
});
