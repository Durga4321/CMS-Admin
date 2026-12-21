import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Link } from "react-router-dom";
import "./AdminSubscription.css";
import "../../../Landing/LandingPage.css";
import SubscriptionPlans from "../../../Landing/SubscriptionPlans";
import { CheckCircle2, RefreshCw } from "lucide-react";
import Header from "../../../components/superadmin/Header";
import DataTable from "../../../components/superadmin/DataTable";
import { useToast } from "../../../components/ToastProvider";
import { formatIndianCurrency } from "../../../utils/format";
import { formatUtcDateIST, formatUtcDateTimeIST } from "../../../utils/dateTimeFormat";
import {
  SUBSCRIPTION_PURCHASE_TYPES,
  activateSubscriptionUpgrade,
  createUpgradeCheckout,
  activateSubscriptionRenewal,
  createRenewalCheckout,
  fetchMySubscription,
  fetchSubscriptionHistory,
  mergeCurrentSubscriptionPayment,
  normalizeScheduledSubscription,
  fetchRenewalHistory,
  fetchSubscriptionPaymentMethods,
  fetchSubscriptionPaymentStatus,
  fetchSubscriptionPlans,
  getSubscriptionPurchaseId,
  initiateSubscriptionPayment,
  notifySubscriptionUpdated,
  reconcileSubscriptionPayment,
  resolveSubscriptionPurchaseType,
  resumeSubscriptionPayment,
} from "../../../utils/subscriptionFlow";

const readRenewalValue = (renewal, ...keys) => {
  for (const key of keys) {
    const value = key.split(".").reduce((current, part) => current?.[part], renewal);
    if (value !== undefined && value !== null && String(value).trim() !== "") return value;
  }
  return "";
};

const normalizeRenewal = (renewal) => {
  const paymentStatus = readRenewalValue(renewal, "paymentStatus", "PaymentStatus", "payment.status", "Payment.Status");
  const activatedAt = readRenewalValue(renewal, "activatedAt", "ActivatedAt");
  const status = readRenewalValue(renewal, "status", "Status", "activationStatus", "ActivationStatus") ||
    (activatedAt ? "Activated" : paymentStatus);
  const rawPurchaseType = readRenewalValue(
    renewal,
    "purchaseType",
    "PurchaseType",
    "purchase.purchaseType",
    "purchase.PurchaseType"
  );
  const resolvedPurchaseType = resolveSubscriptionPurchaseType(rawPurchaseType);
  return {
    id: readRenewalValue(renewal, "purchaseId", "PurchaseId", "id", "Id", "subscriptionPurchaseId", "SubscriptionPurchaseId"),
    purchaseType: resolvedPurchaseType || String(rawPurchaseType || "").trim(),
    planName: readRenewalValue(renewal, "planName", "PlanName", "subscriptionPlan.name", "SubscriptionPlan.Name"),
    amount: readRenewalValue(renewal, "amount", "Amount", "price", "Price"),
    paymentMethod: readRenewalValue(renewal, "paymentMethod", "PaymentMethod"),
    paymentStatus,
    paymentReference: readRenewalValue(renewal, "paymentReference", "PaymentReference", "gatewayPaymentId", "GatewayPaymentId", "transactionReference", "TransactionReference"),
    status,
    paidAt: readRenewalValue(renewal, "paidAt", "PaidAt", "lastPaymentDate", "LastPaymentDate"),
    activatedAt,
    createdAt: readRenewalValue(renewal, "createdAt", "CreatedAt", "purchaseDate", "PurchaseDate", "date", "Date"),
    raw: renewal,
  };
};

const mergePaymentRow = (existing, incoming) => {
  if (!existing) return incoming;
  const pick = (a, b) => (String(a ?? "").trim() !== "" ? a : b);
  return {
    ...existing,
    ...incoming,
    id: pick(incoming.id, existing.id),
    purchaseType: resolveSubscriptionPurchaseType(incoming.purchaseType) ||
      resolveSubscriptionPurchaseType(existing.purchaseType) ||
      pick(incoming.purchaseType, existing.purchaseType),
    planName: pick(incoming.planName, existing.planName),
    amount: pick(incoming.amount, existing.amount),
    paymentMethod: pick(incoming.paymentMethod, existing.paymentMethod),
    paymentStatus: pick(incoming.paymentStatus, existing.paymentStatus),
    paymentReference: pick(incoming.paymentReference, existing.paymentReference),
    status: pick(incoming.status, existing.status),
    paidAt: pick(incoming.paidAt, existing.paidAt),
    activatedAt: pick(incoming.activatedAt, existing.activatedAt),
    createdAt: pick(incoming.createdAt, existing.createdAt),
    raw: incoming.raw || existing.raw,
  };
};

const isPaidRenewal = (renewal) =>
  ["paid", "success", "successful", "succeeded", "completed", "verified", "approved"].includes(
    String(renewal.paymentStatus || renewal.status).trim().toLowerCase()
  );

const isActivatedRenewal = (renewal) =>
  Boolean(renewal.activatedAt) || ["active", "activated"].includes(String(renewal.status).trim().toLowerCase());

const readPaymentStatus = (value) =>
  readRenewalValue(value, "paymentStatus", "PaymentStatus", "purchaseStatus", "PurchaseStatus", "lifecycleStatus", "LifecycleStatus", "paymentLifecycleStatus", "PaymentLifecycleStatus", "gatewayPaymentStatus", "GatewayPaymentStatus", "gatewayStatus", "GatewayStatus", "paymentState", "PaymentState", "activationStatus", "ActivationStatus", "activationState", "ActivationState", "subscriptionStatus", "SubscriptionStatus", "payment.status", "Payment.Status", "status", "Status", "data.paymentStatus", "data.PaymentStatus", "data.lifecycleStatus", "data.LifecycleStatus", "data.paymentLifecycleStatus", "data.PaymentLifecycleStatus", "data.activationStatus", "data.ActivationStatus", "data.subscriptionStatus", "data.SubscriptionStatus", "data.status", "data.Status");
const isPaymentConfirmed = (value) => ["paymentStatus", "PaymentStatus", "purchaseStatus", "PurchaseStatus", "lifecycleStatus", "LifecycleStatus", "paymentLifecycleStatus", "PaymentLifecycleStatus", "gatewayPaymentStatus", "GatewayPaymentStatus", "gatewayStatus", "GatewayStatus", "activationStatus", "ActivationStatus", "activationState", "ActivationState", "subscriptionStatus", "SubscriptionStatus", "payment.status", "Payment.Status", "data.paymentStatus", "data.PaymentStatus", "data.lifecycleStatus", "data.LifecycleStatus", "data.activationStatus", "data.ActivationStatus", "data.subscriptionStatus", "data.SubscriptionStatus", "data.status", "data.Status"]
  .map((path) => String(readRenewalValue(value, path) || "").trim().toLowerCase())
  .some((status) => ["paid", "success", "successful", "succeeded", "completed", "verified", "approved", "active", "activated"].includes(status));

const isPendingPurchase = (purchase) => {
  const isPendingState = (value) => {
    const status = String(value || "").trim().toLowerCase().replace(/[_-]+/g, " ");
    return ["pending", "initiated", "processing", "created", "unpaid", "awaiting payment", "requires action", "action required"].some((candidate) => status.includes(candidate));
  };
  return isPendingState(purchase.paymentStatus) || isPendingState(purchase.status);
};
const isSubscriptionChangePurchase = (purchase) => Boolean(purchase.isRenewal || purchase.IsRenewal || purchase.isUpgrade || purchase.IsUpgrade || purchase.purchase?.isRenewal || purchase.purchase?.IsRenewal || purchase.purchase?.isUpgrade || purchase.purchase?.IsUpgrade) || /renew|upgrade/i.test(String(purchase.purchaseType || purchase.PurchaseType || purchase.type || purchase.Type || purchase.purchaseKind || purchase.kind || purchase.purchase?.purchaseType || purchase.purchase?.PurchaseType || purchase.purchase?.type || purchase.purchase?.Type || ""));
const normalizeHistoryPurchase = (purchase) => ({
  ...purchase,
  id: readRenewalValue(purchase, "purchaseId", "PurchaseId", "subscriptionPurchaseId", "SubscriptionPurchaseId", "id", "Id", "purchase.purchaseId", "purchase.PurchaseId", "purchase.id", "purchase.Id"),
  paymentStatus: readRenewalValue(purchase, "paymentStatus", "PaymentStatus", "paymentLifecycleStatus", "PaymentLifecycleStatus", "gatewayPaymentStatus", "GatewayPaymentStatus", "paymentState", "PaymentState", "lifecycleStatus", "LifecycleStatus", "payment.status", "Payment.Status", "purchase.paymentStatus", "purchase.PaymentStatus", "purchase.lifecycleStatus", "purchase.LifecycleStatus", "purchase.payment.status", "purchase.Payment.Status"),
  status: readRenewalValue(purchase, "status", "Status", "purchaseStatus", "PurchaseStatus", "activationStatus", "ActivationStatus", "subscriptionStatus", "SubscriptionStatus", "purchase.status", "purchase.Status", "purchase.activationStatus", "purchase.ActivationStatus"),
  raw: purchase,
});

export default function AdminSubscription() {
  const toast = useToast();
  const [subscription, setSubscription] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [purchaseHistory, setPurchaseHistory] = useState([]);
  const [historyLoading, setHistoryLoading] = useState(true);
  const [historyError, setHistoryError] = useState("");
  const [initialResumeAction, setInitialResumeAction] = useState(false);
  const [checkingInitialStatus, setCheckingInitialStatus] = useState(false);
  const [initialPurchaseNotice, setInitialPurchaseNotice] = useState("");
  const [initialPurchaseError, setInitialPurchaseError] = useState("");
  const [initialReconciliation, setInitialReconciliation] = useState(null);
  const [provisioningNoticeDismissed, setProvisioningNoticeDismissed] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [plans, setPlans] = useState([]);
  const [paymentMethods, setPaymentMethods] = useState([]);
  const [gatewayConfigured, setGatewayConfigured] = useState(false);
  const [renewals, setRenewals] = useState([]);
  const [renewalLoading, setRenewalLoading] = useState(true);
  const [renewalError, setRenewalError] = useState("");
  const [renewalNotice, setRenewalNotice] = useState("");
  const [renewalPlanId, setRenewalPlanId] = useState("");
  const [renewalPaymentMethod, setRenewalPaymentMethod] = useState("");
  const [purchaseType, setPurchaseType] = useState("renewal");
  const [pendingPurchase, setPendingPurchase] = useState(null);
  const [renewalReconciliation, setRenewalReconciliation] = useState(null);
  const [upgradePurchases, setUpgradePurchases] = useState([]);
  const [renewalAction, setRenewalAction] = useState("");
  const actionInFlightRef = useRef(false);
  const hasPurchaseHistory = purchaseHistory.length > 0;
  const currentStatus = String(subscription?.status || "").trim().toLowerCase().replace(/[_-]+/g, " ");
  const hasExplicitSubscriptionStatus = ["active", "expired", "past due", "overdue", "renewal due", "cancelled", "canceled", "suspended"].includes(currentStatus);
  const hasSubscriptionHistory = hasPurchaseHistory || hasExplicitSubscriptionStatus;

  const loadSubscriptionOverview = useCallback(async ({ showRefreshToast = false, isActiveCheck } = {}) => {
    setLoading(true);
    setError("");
    setHistoryLoading(true);
    setHistoryError("");
    try {
      const [subscriptionResult, historyResult] = await Promise.allSettled([
        fetchMySubscription(),
        fetchSubscriptionHistory(),
      ]);
      if (isActiveCheck && !isActiveCheck()) return null;

      let nextSubscription = null;
      if (subscriptionResult.status === "fulfilled") {
        nextSubscription = subscriptionResult.value;
        setSubscription(nextSubscription);
      } else if (subscriptionResult.reason?.status === 404) {
        setSubscription(null);
      } else {
        setSubscription(null);
        const message = subscriptionResult.reason?.message || "Unable to load subscription.";
        setError(message);
        toast.error(message);
      }

      if (historyResult.status === "fulfilled") {
        setPurchaseHistory(historyResult.value.map(normalizeHistoryPurchase));
      } else {
        setPurchaseHistory([]);
        setHistoryError(historyResult.reason?.message || "Unable to load subscription purchase history.");
      }

      if (showRefreshToast) toast.success("Subscription refreshed.");
      return nextSubscription;
    } finally {
      if (!isActiveCheck || isActiveCheck()) {
        setLoading(false);
        setHistoryLoading(false);
      }
    }
  }, [toast]);

  const loadRenewals = useCallback(async () => {
    setRenewalLoading(true);
    setRenewalError("");
    const [plansResult, methodsResult, historyResult] = await Promise.allSettled([
      fetchSubscriptionPlans(),
      fetchSubscriptionPaymentMethods(),
      fetchRenewalHistory(),
    ]);
    const failures = [];
    if (plansResult.status === "fulfilled") {
      const activePlans = plansResult.value.filter((plan) => plan.isActive);
      setPlans(activePlans);
      setRenewalPlanId((current) =>
        activePlans.some((plan) => String(plan.id) === String(current))
          ? current
          : String(activePlans[0]?.id || "")
      );
    } else {
      setPlans([]);
      failures.push(plansResult.reason?.message || "Unable to load active plans.");
    }
    if (methodsResult.status === "fulfilled") {
      const paymentOptions = methodsResult.value;
      setPaymentMethods(paymentOptions.methods);
      setGatewayConfigured(paymentOptions.gatewayConfigured);
      setRenewalPaymentMethod((current) =>
        paymentOptions.methods.some((method) => method.code === current)
          ? current
          : paymentOptions.methods[0]?.code || ""
      );
    } else {
      setPaymentMethods([]);
      failures.push(methodsResult.reason?.message || "Unable to load payment methods.");
    }
    if (historyResult.status === "fulfilled") {
      setRenewals(historyResult.value.map(normalizeRenewal));
    } else {
      setRenewals([]);
      failures.push(historyResult.reason?.message || "Unable to load renewal history.");
    }
    setRenewalError(failures.join(" "));
    setRenewalLoading(false);
  }, []);

  useEffect(() => {
    let active = true;
    loadSubscriptionOverview({
      showRefreshToast: Boolean(refresh),
      isActiveCheck: () => active,
    });
    return () => { active = false; };
  }, [refresh, loadSubscriptionOverview]);

  useEffect(() => {
    if (subscription && hasSubscriptionHistory) loadRenewals();
  }, [subscription, hasSubscriptionHistory, loadRenewals]);

  useEffect(() => {
    if (subscription || !purchaseHistory.length) return undefined;
    let active = true;
    fetchSubscriptionPaymentMethods()
      .then((paymentOptions) => {
        if (!active) return;
        setPaymentMethods(paymentOptions.methods);
        setGatewayConfigured(paymentOptions.gatewayConfigured);
      })
      .catch(() => {
        if (!active) return;
        setGatewayConfigured(false);
      });
    return () => { active = false; };
  }, [subscription, purchaseHistory]);
  const getSelectablePlans = () => {
    const currentPlanId =
      subscription?.subscriptionPlanId ||
      subscription?.planId ||
      subscription?.previousSubscription?.planId ||
      "";
    const isCurrentActive = currentStatus === "active";

    if (purchaseType === "upgrade") {
      const upgraded = plans.filter(
        (plan) => !currentPlanId || String(plan.id) !== String(currentPlanId)
      );
      return upgraded.length ? upgraded : plans;
    }

    // Expired subscribers can renew into any active plan (e.g., higher MaxBranches).
    if (!subscription || !isCurrentActive) {
      return [...plans].sort((a, b) => {
        const aCurrent = currentPlanId && String(a.id) === String(currentPlanId) ? 0 : 1;
        const bCurrent = currentPlanId && String(b.id) === String(currentPlanId) ? 0 : 1;
        if (aCurrent !== bCurrent) return aCurrent - bCurrent;
        return Number(a.price || 0) - Number(b.price || 0);
      });
    }

    const samePlan = currentPlanId
      ? plans.filter((plan) => String(plan.id) === String(currentPlanId))
      : [];
    return samePlan.length ? samePlan : plans;
  };

  useEffect(() => {
    if (pendingPurchase) return;
    const eligible = getSelectablePlans();
    setRenewalPlanId((current) =>
      eligible.some((plan) => String(plan.id) === String(current))
        ? current
        : String(eligible[0]?.id || "")
    );
  }, [plans, subscription, purchaseType, pendingPurchase, currentStatus]);
  const pendingInitialPurchase = purchaseHistory.find((purchase) =>
    !isSubscriptionChangePurchase(purchase) && isPendingPurchase(purchase) && purchase.id &&
    (!subscription || !hasSubscriptionHistory || currentStatus !== "active")
  );
  const fetchLatestReconciliationState = async (purchaseId) => {
    try {
      return await reconcileSubscriptionPayment(purchaseId);
    } catch (reconcileFailure) {
      if (reconcileFailure?.status === 409 && reconcileFailure?.payload) {
        return reconcileFailure.payload;
      }
      try {
        return await fetchSubscriptionPaymentStatus(purchaseId, { refresh: true });
      } catch {
        return null;
      }
    }
  };
  const applyReconciliationPayload = (payload, setState, setNotice, setErr, fallbackError = null) => {
    const confirmed = Boolean(payload?.paymentConfirmed) || isPaymentConfirmed(payload);
    if (confirmed) {
      setState({
        requiresReconciliation: false,
        canResumePayment: false,
        canRestartPayment: false,
        gatewayOrderStatus: payload?.gatewayOrderStatus ?? "PAID",
        gatewayTransactionStatus: payload?.gatewayTransactionStatus ?? "SUCCESS",
        hasPendingTransaction: false,
        isTerminationPending: false,
      });
      setErr("");
      setNotice("Payment verified. Subscription activation status is refreshing.");
      return { confirmed: true, needsReconciliation: false };
    }

    const explicitlyEligible = Boolean(payload?.canResumePayment || payload?.canRestartPayment) &&
      !payload?.hasPendingTransaction &&
      !payload?.isTerminationPending &&
      payload?.requiresReconciliation !== true;
    const needsReconciliation = Boolean(
      payload?.requiresReconciliation ||
      payload?.hasPendingTransaction ||
      payload?.isTerminationPending ||
      (fallbackError?.status === 409 && !explicitlyEligible)
    );

    setState({
      requiresReconciliation: needsReconciliation,
      canResumePayment: payload?.canResumePayment ?? !needsReconciliation,
      canRestartPayment: payload?.canRestartPayment ?? !needsReconciliation,
      gatewayOrderStatus: payload?.gatewayOrderStatus ?? fallbackError?.payload?.gatewayOrderStatus ?? null,
      gatewayTransactionStatus: payload?.gatewayTransactionStatus ?? fallbackError?.payload?.gatewayTransactionStatus ?? null,
      hasPendingTransaction: Boolean(payload?.hasPendingTransaction ?? fallbackError?.payload?.hasPendingTransaction),
      isTerminationPending: Boolean(payload?.isTerminationPending ?? fallbackError?.payload?.isTerminationPending),
    });

    if (needsReconciliation) {
      setNotice("Your previous payment attempt is being verified with Cashfree. Click Check Payment Status below to confirm whether a retry is safe.");
      setErr(payload?.message || fallbackError?.message || "");
    } else if (fallbackError?.checkoutCancelled) {
      setErr("");
      setNotice(payload?.message || "Cashfree checkout was closed before payment was completed. You can safely Resume payment or Restart payment session.");
    } else if (payload?.message && !fallbackError) {
      setErr("");
      setNotice(payload.message);
    } else {
      setErr(payload?.message || fallbackError?.message || "");
    }
    return { confirmed: false, needsReconciliation };
  };
  const checkInitialPaymentStatus = async () => {
    if (!pendingInitialPurchase?.id || checkingInitialStatus || initialResumeAction || Boolean(renewalAction) || actionInFlightRef.current) return;
    actionInFlightRef.current = true;
    setCheckingInitialStatus(true);
    setInitialPurchaseError("");
    try {
      const latest = await fetchLatestReconciliationState(pendingInitialPurchase.id);
      if (!latest) {
        setInitialPurchaseError("Unable to reach Cashfree right now. Click Check Payment Status again shortly.");
        setInitialReconciliation((prev) => ({ ...(prev || {}), requiresReconciliation: true, canResumePayment: false, canRestartPayment: false }));
        return;
      }
      const outcome = applyReconciliationPayload(
        latest,
        setInitialReconciliation,
        setInitialPurchaseNotice,
        setInitialPurchaseError
      );
      const refreshed = await loadSubscriptionOverview();
      if (outcome.confirmed) {
        toast.success("Payment verified.");
        notifySubscriptionUpdated(refreshed);
      }
    } finally {
      actionInFlightRef.current = false;
      setCheckingInitialStatus(false);
    }
  };
  const resumeInitialPurchase = async (options = {}) => {
    if (!pendingInitialPurchase?.id || initialResumeAction || checkingInitialStatus || Boolean(renewalAction) || actionInFlightRef.current) return;
    if (!gatewayConfigured) {
      setInitialPurchaseError("Online payment is currently unavailable. Please contact the platform administrator.");
      return;
    }
    actionInFlightRef.current = true;
    setInitialResumeAction(true);
    setInitialPurchaseNotice("");
    setInitialPurchaseError("");
    try {
      const resumed = await resumeSubscriptionPayment(pendingInitialPurchase.id, {
        restart: options?.restart === true,
      });
      let latestLifecycle = resumed;
      try {
        const latestStatus = await fetchLatestReconciliationState(pendingInitialPurchase.id);
        if (latestStatus) latestLifecycle = latestStatus;
      } catch { /* Keep the verified resume response if status refresh is unavailable. */ }
      if (isPaymentConfirmed(latestLifecycle) || isPaymentConfirmed(resumed)) {
        setInitialReconciliation(null);
        setInitialPurchaseNotice("Payment verified. Subscription activation status is refreshing.");
        toast.success("Payment verified.");
        const refreshed = await loadSubscriptionOverview();
        notifySubscriptionUpdated(refreshed);
      } else {
        applyReconciliationPayload(
          latestLifecycle,
          setInitialReconciliation,
          setInitialPurchaseNotice,
          setInitialPurchaseError
        );
      }
    } catch (failure) {
      const latestState = await fetchLatestReconciliationState(pendingInitialPurchase.id);
      const payload = latestState || failure?.payload || null;
      const outcome = applyReconciliationPayload(
        payload,
        setInitialReconciliation,
        setInitialPurchaseNotice,
        setInitialPurchaseError,
        failure
      );
      const refreshed = await loadSubscriptionOverview();
      if (outcome.confirmed) {
        toast.success("Payment verified.");
        notifySubscriptionUpdated(refreshed);
      }
    } finally {
      actionInFlightRef.current = false;
      setInitialResumeAction(false);
    }
  };
  const checkoutRenewal = async (event, options = {}) => {
    event?.preventDefault?.();
    if (renewalAction || initialResumeAction || checkingInitialStatus || actionInFlightRef.current) return;
    if (!gatewayConfigured) {
      setRenewalError("Online payment is currently unavailable. Please contact the platform administrator.");
      return;
    }
    actionInFlightRef.current = true;
    setRenewalAction("checkout");
    setRenewalError("");
    setRenewalNotice("");
    try {
      if (pendingPurchase?.id) {
        const existingRow = paymentRows.find((row) => String(row.id) === String(pendingPurchase.id));
        if (existingRow && isPaidRenewal(existingRow)) {
          setPendingPurchase(null);
          setRenewalReconciliation(null);
          setRenewalNotice(`Purchase #${pendingPurchase.id} is already paid. Activate it from Renewal and upgrade payments below.`);
          return;
        }
      }
      const purchase = pendingPurchase?.purchase || await (purchaseType === "upgrade" ? createUpgradeCheckout : createRenewalCheckout)({
        subscriptionPlanId: renewalPlanId,
        paymentMethod: renewalPaymentMethod,
      });
      const purchaseId = getSubscriptionPurchaseId(purchase);
      if (!purchaseId) {
        throw new Error("The checkout was created, but the API response did not include a purchase ID. Contact support before retrying.");
      }
      const createdType = resolveSubscriptionPurchaseType(purchase) ||
        (purchaseType === "upgrade" ? SUBSCRIPTION_PURCHASE_TYPES.UPGRADE : SUBSCRIPTION_PURCHASE_TYPES.RENEWAL);
      if (!pendingPurchase) {
        setPendingPurchase({ purchase, id: purchaseId, type: createdType.toLowerCase(), method: renewalPaymentMethod });
        setRenewalReconciliation(null);
        if (createdType === SUBSCRIPTION_PURCHASE_TYPES.UPGRADE) {
          setUpgradePurchases((current) => [
            { ...normalizeRenewal(purchase), id: purchaseId, purchaseType: SUBSCRIPTION_PURCHASE_TYPES.UPGRADE },
            ...current,
          ]);
        }
        setRenewalNotice("Checkout created. Review the server-calculated amount, then continue to payment.");
        return;
      }
      const initiated = await initiateSubscriptionPayment(purchaseId, renewalPaymentMethod, {
        authenticated: true,
        restart: options?.restart === true,
      });
      let paymentStatus;
      let latestState = initiated;
      let statusCheckMessage = "";
      try {
        const currentStatus = await fetchLatestReconciliationState(purchaseId);
        if (currentStatus) latestState = currentStatus;
        paymentStatus = readPaymentStatus(latestState) || readPaymentStatus(initiated);
      } catch (statusFailure) {
        paymentStatus = readPaymentStatus(initiated);
        statusCheckMessage = statusFailure.message || "Status check failed.";
      }
      if (createdType === SUBSCRIPTION_PURCHASE_TYPES.UPGRADE) {
        setUpgradePurchases((current) => current.map((row) =>
          String(row.id) === String(purchaseId) ? { ...row, paymentStatus } : row
        ));
      }
      const normalizedStatus = String(paymentStatus || "").trim().toLowerCase();
      if (["paid", "success", "successful", "succeeded", "completed", "verified", "approved"].includes(normalizedStatus)) {
        setPendingPurchase(null);
        setRenewalReconciliation(null);
      }
      if (statusCheckMessage) {
        setRenewalNotice(`${createdType} purchase ${purchaseId} was initiated, but its payment status could not be confirmed: ${statusCheckMessage}`);
      } else if (["paid", "success", "successful", "succeeded", "completed", "verified", "approved"].includes(normalizedStatus)) {
        toast.success(`${createdType} payment confirmed. Activate it from payment history when ready.`);
      } else if (["failed", "failure", "rejected", "declined", "cancelled", "canceled"].includes(normalizedStatus)) {
        setRenewalNotice(`Payment for ${createdType.toLowerCase()} purchase ${purchaseId} was ${paymentStatus}.`);
      } else {
        applyReconciliationPayload(latestState, setRenewalReconciliation, setRenewalNotice, setRenewalError);
      }
      await loadSubscriptionOverview();
    } catch (failure) {
      if (pendingPurchase?.id) {
        const latestState = await fetchLatestReconciliationState(pendingPurchase.id);
        const outcome = applyReconciliationPayload(
          latestState || failure?.payload || null,
          setRenewalReconciliation,
          setRenewalNotice,
          setRenewalError,
          failure
        );
        await loadSubscriptionOverview();
        if (outcome.confirmed) {
          setPendingPurchase(null);
          toast.success("Payment verified. Activate it from payment history when ready.");
        }
      } else {
        setRenewalError(failure.message || "Unable to create the checkout.");
      }
    } finally {
      actionInFlightRef.current = false;
      setRenewalAction("");
    }
  };
  const checkRenewalPaymentStatus = async (renewal) => {
    if (!renewal?.id || renewalAction || initialResumeAction || checkingInitialStatus || actionInFlightRef.current) return;
    actionInFlightRef.current = true;
    setRenewalAction(String(renewal.id));
    setRenewalError("");
    setRenewalNotice("");
    try {
      const result = await fetchLatestReconciliationState(renewal.id);
      if (!result) throw new Error("Unable to confirm payment status with Cashfree. Please try again.");
      const paymentStatus = readPaymentStatus(result);
      const rowType = resolveSubscriptionPurchaseType(renewal);
      const label = rowType ? rowType.toLowerCase() : "subscription";
      if (rowType === SUBSCRIPTION_PURCHASE_TYPES.UPGRADE) {
        setUpgradePurchases((current) => current.map((row) =>
          String(row.id) === String(renewal.id) ? { ...row, paymentStatus: paymentStatus || row.paymentStatus, rawPaymentStatus: result } : row
        ));
      } else if (rowType === SUBSCRIPTION_PURCHASE_TYPES.RENEWAL) {
        setRenewals((current) => current.map((row) =>
          String(row.id) === String(renewal.id) ? { ...row, paymentStatus: paymentStatus || row.paymentStatus, rawPaymentStatus: result } : row
        ));
      }
      if (String(pendingPurchase?.id) === String(renewal.id)) {
        applyReconciliationPayload(result, setRenewalReconciliation, setRenewalNotice, setRenewalError);
      } else {
        setRenewalNotice(result.message || `Purchase ${renewal.id} (${label}) payment status: ${paymentStatus || "Pending"}.`);
      }
      await loadSubscriptionOverview();
    } catch (failure) {
      setRenewalError(failure.message || `Unable to check payment status for purchase ${renewal.id}.`);
    } finally {
      actionInFlightRef.current = false;
      setRenewalAction("");
    }
  };
  const activateRenewal = async (renewal) => {
    if (!renewal?.id || renewalAction || actionInFlightRef.current || !isPaidRenewal(renewal) || isActivatedRenewal(renewal)) return;

    const resolvedType = resolveSubscriptionPurchaseType(renewal);
    if (!resolvedType) {
      const rawType = String(renewal.purchaseType || "").trim();
      const message = `Cannot activate purchase ${renewal.id}: ${
        rawType ? `unknown purchaseType "${rawType}"` : "purchaseType is missing"
      }. Refresh payment history or contact support.`;
      setRenewalError(message);
      toast.error(message);
      return;
    }

    if (!window.confirm(`Activate paid ${resolvedType.toLowerCase()} ${renewal.id}?`)) return;
    actionInFlightRef.current = true;
    setRenewalAction(String(renewal.id));
    setRenewalError("");
    setRenewalNotice("");
    try {
      if (resolvedType === SUBSCRIPTION_PURCHASE_TYPES.UPGRADE) {
        await activateSubscriptionUpgrade(renewal.id);
        setUpgradePurchases((current) => current.map((row) =>
          String(row.id) === String(renewal.id)
            ? { ...row, purchaseType: SUBSCRIPTION_PURCHASE_TYPES.UPGRADE, status: "Activated" }
            : row
        ));
      } else {
        await activateSubscriptionRenewal(renewal.id);
        setRenewals((current) => current.map((row) =>
          String(row.id) === String(renewal.id)
            ? { ...row, purchaseType: SUBSCRIPTION_PURCHASE_TYPES.RENEWAL, status: "Activated" }
            : row
        ));
      }

      if (String(pendingPurchase?.id) === String(renewal.id)) setPendingPurchase(null);
      toast.success(`Paid ${resolvedType.toLowerCase()} activated.`);
      const refreshedSubscription = await loadSubscriptionOverview();
      notifySubscriptionUpdated(refreshedSubscription);
    } catch (failure) {
      const message = failure.message || `Unable to activate this ${resolvedType.toLowerCase()}.`;
      setRenewalError(message);
      toast.error(message);
    } finally {
      actionInFlightRef.current = false;
      setRenewalAction("");
    }
  };
  const currency = (value) => value == null ? "-" : formatIndianCurrency(value);
  const currentSubscriptionRaw = subscription?.raw?.currentSubscription || subscription?.raw?.CurrentSubscription || subscription?.raw || {};
  const paymentSubscription = mergeCurrentSubscriptionPayment(subscription, purchaseHistory);
  const showProvisioningNotice = Boolean(subscription) && paymentSubscription.paidAmount == null && !paymentSubscription.paymentStatus;
  useEffect(() => {
    if (!showProvisioningNotice) {
      setProvisioningNoticeDismissed(false);
      return undefined;
    }

    const timer = window.setTimeout(() => setProvisioningNoticeDismissed(true), 5000);
    return () => window.clearTimeout(timer);
  }, [showProvisioningNotice]);
  const paymentRaw = paymentSubscription?.paymentHistoryRaw || currentSubscriptionRaw;
  const scheduledSubscription = normalizeScheduledSubscription(subscription, purchaseHistory, renewals, plans);
  const allowedActions = subscription?.raw?.allowedActions ?? subscription?.allowedActions ?? null;
  const hasAllowedActions = Boolean(allowedActions && typeof allowedActions === "object");
  const canRenewAction = hasAllowedActions ? Boolean(allowedActions.renew) : true;
  const canUpgradeAction = hasAllowedActions ? Boolean(allowedActions.upgrade) : true;
  const serverPendingPurchaseRaw = subscription?.raw?.pendingPurchase ?? subscription?.pendingPurchase ?? null;
  const serverPendingPurchaseRow = useMemo(() => {
    if (!serverPendingPurchaseRaw || typeof serverPendingPurchaseRaw !== "object") return null;
    const normalized = normalizeRenewal(serverPendingPurchaseRaw);
    if (!normalized.id) return null;
    if (String(normalized.purchaseType || "").trim().toLowerCase() === "initial") return null;
    return normalized;
  }, [serverPendingPurchaseRaw]);
  const paymentRows = useMemo(() => {
    const persistedUpgradeRows = purchaseHistory
      .filter((purchase) => {
        const type = resolveSubscriptionPurchaseType(purchase);
        return type === SUBSCRIPTION_PURCHASE_TYPES.UPGRADE ||
          Boolean(purchase.isUpgrade || purchase.IsUpgrade);
      })
      .map(normalizeRenewal);
    const mergedById = new Map();
    const unkeyed = [];
    for (const row of [
      ...persistedUpgradeRows,
      ...renewals,
      ...(serverPendingPurchaseRow ? [serverPendingPurchaseRow] : []),
      ...upgradePurchases,
    ]) {
      const key = row.id ? String(row.id) : "";
      if (!key) {
        unkeyed.push(row);
        continue;
      }
      mergedById.set(key, mergePaymentRow(mergedById.get(key), row));
    }
    return [...mergedById.values(), ...unkeyed];
  }, [purchaseHistory, renewals, serverPendingPurchaseRow, upgradePurchases]);
  const hasPaidServerPendingPurchase = Boolean(
    pendingPurchase?.id &&
    paymentRows.some((row) => String(row.id) === String(pendingPurchase.id) && isPaidRenewal(row))
  );
  const canSubmitCheckout = (Boolean(pendingPurchase) && !hasPaidServerPendingPurchase) ||
    (purchaseType === "upgrade" ? canUpgradeAction : canRenewAction);
  const details = subscription ? [
    ["Plan", subscription.planName],
    ["Plan ID", subscription.subscriptionPlanId],
    ["Purchased branch limit", subscription.maxBranches ?? "Unknown"],
    ["Purchased daily appointment limit", subscription.dailyAppointmentLimit ?? "Unknown"],
    ...[["CMS access", subscription.includesCms], ["Lab access", subscription.includesLab], ["Pharmacy access", subscription.includesPharmacy]].map(([label, value]) => [label, value == null ? "Unknown" : value ? "Yes" : "No"]),
    ["Subscription type", subscription.subscriptionType],
    ["Billing cycle", subscription.billingCycle],
    ["Duration (months)", subscription.durationMonths],
    ["Subscription amount", currency(subscription.amount)],
    ["Paid amount", currency(paymentSubscription.paidAmount)],
    ["Payment status", paymentSubscription.paymentStatus],
    ["Payment reference", paymentSubscription.paymentReference],
    ["Last payment date", formatUtcDateIST(readRenewalValue(paymentRaw, "lastPaymentDate", "LastPaymentDate", "paymentDate", "PaymentDate", "paidAt", "PaidAt", "verifiedAt", "VerifiedAt", "payment.paidAt", "Payment.PaidAt", "payment.paymentDate", "Payment.PaymentDate", "payment.verifiedAt", "Payment.VerifiedAt", "purchase.paymentDate", "Purchase.PaymentDate", "purchase.paidAt", "Purchase.PaidAt", "purchase.payment.paidAt", "Purchase.Payment.PaidAt", "purchase.payment.paymentDate", "Purchase.Payment.PaymentDate"), paymentSubscription.lastPaymentDate || "-")],
    ["Start date", formatUtcDateIST(readRenewalValue(currentSubscriptionRaw, "startDate", "StartDate"), subscription.startDate || "-")],
    ["Renewal date", formatUtcDateIST(readRenewalValue(currentSubscriptionRaw, "endDate", "EndDate", "expiryDate", "ExpiryDate", "renewalDate", "RenewalDate"), subscription.renewalDate || "-")],
    ["Subscription status", subscription.status],
    ["Clinic", subscription.clinicName],
    ["Clinic ID", subscription.hospitalId],
    ["Admin", subscription.adminName],
    ["Email", subscription.adminEmail],
    ["Phone", subscription.phone],
    ["Address", subscription.address],
    ["Payment option", paymentSubscription.paymentMethod],
    ["Record source", paymentSubscription.source],
  ] : [];
  const scheduledDetails = scheduledSubscription ? [
    ["Plan", scheduledSubscription.planName],
    ["Plan ID", scheduledSubscription.planId],
    ["Plan tier", scheduledSubscription.planType],
    ["Billing cycle", scheduledSubscription.billingCycle],
    ["Duration (months)", scheduledSubscription.durationMonths],
    ["Purchased branch limit", scheduledSubscription.maxBranches ?? "Unknown"],
    ["Purchased daily appointment limit", scheduledSubscription.dailyAppointmentLimit ?? "Unknown"],
    ...[["CMS access", scheduledSubscription.includesCms], ["Lab access", scheduledSubscription.includesLab], ["Pharmacy access", scheduledSubscription.includesPharmacy]].map(([label, value]) => [label, value == null ? "Unknown" : value ? "Yes" : "No"]),
    ["Subscription amount", currency(scheduledSubscription.amount)],
    ["Paid amount", currency(scheduledSubscription.paidAmount)],
    ["Payment status", scheduledSubscription.paymentStatus],
    ["Payment reference", scheduledSubscription.paymentReference],
    ["Last payment date", formatUtcDateIST(scheduledSubscription.lastPaymentDate, "-")],
    ["Start date", formatUtcDateIST(scheduledSubscription.startDate, "-")],
    ["End date", formatUtcDateIST(scheduledSubscription.endDate, "-")],
    ["Subscription status", scheduledSubscription.status],
    ["Payment option", scheduledSubscription.paymentMethod],
    ["Record source", scheduledSubscription.recordSource],
  ] : [];
  const checkoutRestrictionMessage = !pendingPurchase && hasAllowedActions ? (
    !canRenewAction && !canUpgradeAction
      ? scheduledSubscription
        ? `A renewal is already scheduled (${formatUtcDateIST(scheduledSubscription.startDate, "-")} to ${formatUtcDateIST(scheduledSubscription.endDate, "-")}). Another renewal or upgrade cannot be queued until it becomes active.`
        : serverPendingPurchaseRow
          ? `${serverPendingPurchaseRow.purchaseType || "Subscription"} purchase #${serverPendingPurchaseRow.id} (${serverPendingPurchaseRow.paymentStatus || serverPendingPurchaseRow.status || "Pending"}) is already open in Renewal and upgrade payments below. Complete or activate it before starting another checkout.`
          : "Renewals and upgrades are currently unavailable for this subscription."
      : purchaseType === "upgrade" && !canUpgradeAction
        ? "Upgrade requires a higher plan tier and no active scheduled renewal. Choose Renew current plan to extend your subscription."
        : purchaseType === "renewal" && !canRenewAction
          ? "Renewal is currently unavailable for this subscription."
          : ""
  ) : "";
  return <div className="admin-subscription-page">
    <Header title="Subscription Details" action={<button type="button" className="sa-btn" title="Refresh subscription" aria-label="Refresh subscription" disabled={loading || historyLoading} onClick={() => setRefresh((value) => value + 1)}><RefreshCw size={16} /></button>} />
    {error && <div className="sa-state sa-state--error" role="alert">{error} <Link to="/plans">View available plans</Link></div>}
    {historyError && <div className="sa-state sa-state--error" role="alert">{historyError}</div>}
    {loading || (!hasSubscriptionHistory && historyLoading) ? <div className="sa-state">Loading...</div> : subscription && hasSubscriptionHistory && !pendingInitialPurchase ? <>
    <section className="sa-form-card">
      <h3>Plan Summary</h3>
      {showProvisioningNotice && !provisioningNoticeDismissed && <p className="sa-state" role="status">This active subscription term was provisioned without an online purchase record{scheduledSubscription ? "; details of your paid renewal are shown in Scheduled Renewal below" : ""}.</p>}
      <div className="sa-form-grid">{details.map(([label, value], index) => <div className="sa-form-field" key={label}><label htmlFor={"subscription-detail-" + index}>{label}</label><input id={"subscription-detail-" + index} readOnly value={value == null || value === "" ? "-" : value} /></div>)}</div>
    </section>
    {scheduledSubscription && <section className="sa-form-card" aria-label="Scheduled renewal">
      <h3>Scheduled Renewal</h3>
      <div className="sa-form-grid">{scheduledDetails.map(([label, value], index) => <div className="sa-form-field" key={label}><label htmlFor={"scheduled-subscription-detail-" + index}>{label}</label><input id={"scheduled-subscription-detail-" + index} readOnly value={value == null || value === "" ? "-" : value} /></div>)}</div>
    </section>}
    </> : (pendingInitialPurchase || (!error && !historyError)) && <>
      {pendingInitialPurchase ? <section className="sa-form-card" aria-label="Resume pending subscription purchase">
        <h3>Complete your subscription purchase</h3>
        <p>
          Purchase #{pendingInitialPurchase.id}
          {pendingInitialPurchase.planName ? ` (${pendingInitialPurchase.planName})` : ""}
          {pendingInitialPurchase.amount != null && pendingInitialPurchase.amount !== "" ? ` · ${currency(pendingInitialPurchase.amount)}` : ""}
          {` · Status: ${pendingInitialPurchase.paymentStatus || pendingInitialPurchase.status || "Pending"}`}
          . Resume payment to continue without creating a duplicate purchase.
        </p>
        {initialReconciliation?.requiresReconciliation ? (
          <div className="sa-state" role="status">
            <strong>Payment verification in progress:</strong>{" "}
            We are verifying your previous payment with Cashfree before allowing another charge.
            {initialReconciliation.gatewayTransactionStatus ? ` (Gateway transaction: ${initialReconciliation.gatewayTransactionStatus})` : ""}
          </div>
        ) : null}
        {initialPurchaseError && <div className="sa-state sa-state--error" role="alert">{initialPurchaseError}</div>}
        {initialPurchaseNotice && <div className="sa-state" role="status">{initialPurchaseNotice}</div>}
        <div className="sa-subscription-actions" style={{ display: "flex", gap: 8, flexWrap: "wrap" }}>
          {initialReconciliation?.requiresReconciliation ? (
            <button
              type="button"
              className="sa-btn sa-btn-primary"
              onClick={checkInitialPaymentStatus}
              disabled={checkingInitialStatus || initialResumeAction || Boolean(renewalAction)}
            >
              {checkingInitialStatus ? "Checking Payment Status..." : "Check Payment Status"}
            </button>
          ) : null}
          <button
            type="button"
            className="sa-btn sa-btn-primary"
            onClick={() => resumeInitialPurchase()}
            disabled={initialResumeAction || checkingInitialStatus || Boolean(renewalAction) || !gatewayConfigured || (Boolean(initialReconciliation?.requiresReconciliation) && !initialReconciliation?.canResumePayment)}
          >
            {initialResumeAction ? "Resuming payment..." : "Resume payment"}
          </button>
          <button
            type="button"
            className="sa-btn"
            onClick={() => resumeInitialPurchase({ restart: true })}
            disabled={initialResumeAction || checkingInitialStatus || Boolean(renewalAction) || !gatewayConfigured || (Boolean(initialReconciliation?.requiresReconciliation) && !initialReconciliation?.canRestartPayment)}
          >
            Restart payment session
          </button>
          {!initialReconciliation?.requiresReconciliation ? (
            <button
              type="button"
              className="sa-btn"
              onClick={checkInitialPaymentStatus}
              disabled={checkingInitialStatus || initialResumeAction || Boolean(renewalAction)}
            >
              {checkingInitialStatus ? "Checking Payment Status..." : "Check Payment Status"}
            </button>
          ) : null}
        </div>
      </section> : !historyLoading && !hasPurchaseHistory ? <section aria-label="Purchase your first subscription"><p>Choose a plan for your clinic. Your signed-in Admin account details will be used automatically at checkout.</p><SubscriptionPlans /></section> : !historyLoading && <section className="sa-form-card" aria-label="Existing subscription purchase history">
        <h3>Subscription history found</h3>
        <p>Your account has previous subscription purchases, but no current subscription was returned. Refresh the status before starting another purchase.</p>
        <button type="button" className="sa-btn" onClick={() => setRefresh((value) => value + 1)} disabled={loading || historyLoading}>Refresh subscription status</button>
      </section>}
    </>}
    {subscription && hasSubscriptionHistory && !pendingInitialPurchase && <>
    <section className="sa-form-card" style={{ marginTop: 16 }}>
      <h3>Renew or upgrade subscription</h3>
      <div className="sa-form-field"><label htmlFor="purchase-type">Purchase type</label><select id="purchase-type" value={purchaseType} disabled={Boolean(renewalAction) || Boolean(pendingPurchase) || (!canRenewAction && !canUpgradeAction)} onChange={event => setPurchaseType(event.target.value)}><option value="renewal">Renew current plan</option><option value="upgrade">Upgrade to another plan</option></select></div>
      <p>Renewals extend the current expiry when renewed early. Upgrade credit and payable amounts are calculated by the server. Activation requires verified payment.</p>
      {checkoutRestrictionMessage && <div className="sa-state" role="status">{checkoutRestrictionMessage}</div>}
      {pendingPurchase && <div role="status"><p>Purchase #{pendingPurchase.id} ? Amount payable: {currency(pendingPurchase.purchase.amountPayable ?? pendingPurchase.purchase.payableAmount ?? pendingPurchase.purchase.amount ?? null)} ? Credit: {currency(pendingPurchase.purchase.creditAmount ?? pendingPurchase.purchase.unusedCredit ?? null)}</p></div>}
      {renewalError ? <div className="sa-state sa-state--error" role="alert">{renewalError}</div> : null}
      {renewalNotice ? <div className="sa-state" role="status">{renewalNotice}</div> : null}
      {renewalLoading ? <div className="sa-state">Loading renewal options...</div> : (
        <form onSubmit={checkoutRenewal}>
          <div className="sa-form-grid">
            <div className="sa-form-field">
              <label htmlFor="renewal-plan">Plan</label>
              <select id="renewal-plan" required value={renewalPlanId} onChange={(event) => setRenewalPlanId(event.target.value)} disabled={Boolean(renewalAction) || Boolean(pendingPurchase) || !plans.length || !canSubmitCheckout}>
                <option value="">Select plan</option>
                {getSelectablePlans().map((plan) => (
                  <option key={plan.id} value={plan.id}>
                    {plan.name} - {currency(plan.price)}
                    {plan.maxBranches ? ` (Up to ${plan.maxBranches} branch${plan.maxBranches === 1 ? "" : "es"})` : ""}
                  </option>
                ))}
              </select>
            </div>
            <div className="sa-form-field">
              <label htmlFor="renewal-payment-method">Payment method</label>
              <select id="renewal-payment-method" required value={renewalPaymentMethod} onChange={(event) => setRenewalPaymentMethod(event.target.value)} disabled={Boolean(renewalAction) || Boolean(pendingPurchase) || !gatewayConfigured || !paymentMethods.length || !canSubmitCheckout}>
                <option value="">Select payment method</option>
                {paymentMethods.map((method) => <option key={method.code} value={method.code}>{method.name}</option>)}
              </select>
            </div>
          </div>
          {!gatewayConfigured || !paymentMethods.length ? <p role="status">Online payment is currently unavailable. Please contact the platform administrator.</p> : null}
          <div className="sa-subscription-actions" style={{ display: "flex", gap: 8, flexWrap: "wrap" }}>
            {pendingPurchase && renewalReconciliation?.requiresReconciliation ? (
              <button
                type="button"
                className="sa-btn sa-btn-primary"
                onClick={() => checkRenewalPaymentStatus({ id: pendingPurchase.id, purchaseType: pendingPurchase.type })}
                disabled={Boolean(renewalAction) || checkingInitialStatus || initialResumeAction}
              >
                {renewalAction === String(pendingPurchase.id) ? "Checking Payment Status..." : "Check Payment Status"}
              </button>
            ) : null}
            <button
              className="sa-btn sa-btn-primary"
              type="submit"
              disabled={Boolean(renewalAction) || checkingInitialStatus || initialResumeAction || !gatewayConfigured || !renewalPlanId || !renewalPaymentMethod || !canSubmitCheckout || (Boolean(pendingPurchase) && Boolean(renewalReconciliation?.requiresReconciliation) && !renewalReconciliation?.canResumePayment)}
            >
              {renewalAction === "checkout" ? "Processing..." : pendingPurchase ? "Continue payment for this purchase" : "Create checkout"}
            </button>
            {pendingPurchase ? (
              <>
                <button
                  type="button"
                  className="sa-btn"
                  onClick={(event) => checkoutRenewal(event, { restart: true })}
                  disabled={Boolean(renewalAction) || checkingInitialStatus || initialResumeAction || !gatewayConfigured || !renewalPlanId || !renewalPaymentMethod || !canSubmitCheckout || (Boolean(renewalReconciliation?.requiresReconciliation) && !renewalReconciliation?.canRestartPayment)}
                >
                  Restart payment session
                </button>
                {!renewalReconciliation?.requiresReconciliation ? (
                  <button
                    type="button"
                    className="sa-btn"
                    onClick={() => checkRenewalPaymentStatus({ id: pendingPurchase.id, purchaseType: pendingPurchase.type })}
                    disabled={Boolean(renewalAction) || checkingInitialStatus || initialResumeAction}
                  >
                    {renewalAction === String(pendingPurchase.id) ? "Checking Payment Status..." : "Check Payment Status"}
                  </button>
                ) : null}
              </>
            ) : null}
          </div>
        </form>
      )}
    </section>
    <section className="sa-subscription-table-section" style={{ marginTop: 16 }}>
      <div className="sa-subscription-panel-head">
        <h3>Renewal and upgrade payments</h3>
        <button type="button" className="sa-btn" onClick={() => Promise.all([loadSubscriptionOverview(), loadRenewals()])} disabled={renewalLoading || Boolean(renewalAction)}>
          <RefreshCw size={16} />Refresh
        </button>
      </div>
      <DataTable columns={[
        { key: "id", label: "Purchase", width: "90px" },
        { key: "purchaseType", label: "Type", width: "100px", render: (row) => resolveSubscriptionPurchaseType(row) || row.purchaseType || "Unknown" },
        { key: "planName", label: "Plan", width: "minmax(180px, 1fr)", render: (row) => row.planName || "-" },
        { key: "amount", label: "Amount", width: "120px", render: (row) => row.amount === "" ? "-" : currency(row.amount) },
        { key: "paymentMethod", label: "Payment Method", width: "130px", render: (row) => row.paymentMethod || "-" },
        { key: "paymentReference", label: "Reference", width: "180px", render: (row) => row.paymentReference || "-" },
        { key: "paymentStatus", label: "Payment", width: "110px", render: (row) => row.paymentStatus || "-" },
        { key: "status", label: "Status", width: "110px", render: (row) => row.status || "-" },
        { key: "createdAt", label: "Date", width: "150px", render: (row) => formatUtcDateTimeIST(row.createdAt) },
        { key: "actions", label: "Action", width: "160px", render: (row) => isActivatedRenewal(row) ? "Activated" : (
          <>
            {!isPaidRenewal(row) ? <button type="button" className="sa-btn" onClick={() => checkRenewalPaymentStatus(row)} disabled={!row.id || Boolean(renewalAction)}>{renewalAction === String(row.id) ? "Checking..." : "Check status"}</button> : null}
            {isPaidRenewal(row) ? <button type="button" className="sa-btn sa-btn-primary" onClick={() => activateRenewal(row)} disabled={!row.id || Boolean(renewalAction)}>
              <CheckCircle2 size={15} />{renewalAction === String(row.id) ? "Activating..." : "Activate"}
            </button> : null}
          </>
        ) },
      ]} rows={paymentRows} loading={renewalLoading} emptyMessage="No renewal history found." />
    </section>
    </>}
  </div>;
}
