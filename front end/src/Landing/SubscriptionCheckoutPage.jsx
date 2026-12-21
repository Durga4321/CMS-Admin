import React, { useEffect, useMemo, useRef, useState } from "react";
import {
  ArrowLeft,
  ArrowRight,
  CheckCircle2,
  Clock3,
  HeartPulse,
  ShieldCheck,
  XCircle,
} from "lucide-react";
import { Link, useNavigate, useParams } from "react-router-dom";
import {
  createSubscriptionCheckout,
  fetchSubscriptionPaymentMethods,
  fetchSubscriptionPaymentStatus,
  fetchSubscriptionPlans,
  hasVerifiedAdminSession,
  fetchAdminSubscriptionAccount,
  fetchSubscriptionHistory,
  fetchMySubscription,
  rememberSubscriptionPlan,
  SUBSCRIPTION_RETURN_PATH_KEY,
  getSubscriptionPurchaseId,
  initiateSubscriptionPayment,
  reconcileSubscriptionPayment,
  resumeSubscriptionPayment,
} from "../utils/subscriptionFlow";
import { formatIndianCurrency } from "../utils/format";
import "./LandingPage.css";
import AdminRegistration from '../components/payments/AdminRegistration';

const getPaymentOutcome = (response) => {
  const statuses = [
    response?.paymentStatus,
    response?.PaymentStatus,
    response?.paymentLifecycleStatus,
    response?.PaymentLifecycleStatus,
    response?.lifecycleStatus,
    response?.LifecycleStatus,
    response?.gatewayPaymentStatus,
    response?.GatewayPaymentStatus,
    response?.paymentState,
    response?.PaymentState,
    response?.gatewayStatus,
    response?.GatewayStatus,
    response?.activationStatus,
    response?.ActivationStatus,
    response?.activationState,
    response?.ActivationState,
    response?.subscriptionStatus,
    response?.SubscriptionStatus,
    response?.purchaseStatus,
    response?.PurchaseStatus,
    response?.status,
    response?.Status,
    response?.result,
    response?.Result,
    response?.payment?.status,
    response?.Payment?.Status,
    response?.purchase?.paymentStatus,
    response?.Purchase?.PaymentStatus,
    response?.purchase?.status,
    response?.Purchase?.Status,
    response?.payment?.paymentStatus,
    response?.Payment?.PaymentStatus,
    response?.data?.paymentStatus,
    response?.data?.PaymentStatus,
    response?.data?.paymentLifecycleStatus,
    response?.data?.PaymentLifecycleStatus,
    response?.data?.lifecycleStatus,
    response?.data?.LifecycleStatus,
    response?.data?.gatewayPaymentStatus,
    response?.data?.GatewayPaymentStatus,
    response?.data?.paymentState,
    response?.data?.PaymentState,
    response?.data?.gatewayStatus,
    response?.data?.GatewayStatus,
    response?.data?.activationStatus,
    response?.data?.ActivationStatus,
    response?.data?.activationState,
    response?.data?.ActivationState,
    response?.data?.subscriptionStatus,
    response?.data?.SubscriptionStatus,
    response?.data?.purchaseStatus,
    response?.data?.PurchaseStatus,
    response?.data?.purchase?.paymentStatus,
    response?.data?.purchase?.status,
    response?.data?.status,
    response?.data?.Status,
    response?.data?.result,
    response?.data?.payment?.status,
  ].filter((value) => value !== undefined && value !== null);
  const normalized = statuses.map((value) => String(value).trim().toLowerCase());
  const messages = [
    response?.message,
    response?.Message,
    response?.data?.message,
    response?.data?.Message,
  ].filter(Boolean).map((value) => String(value).trim().toLowerCase());
  const pendingPayment = [...normalized, ...messages].some((value) =>
    /\b(payment|transaction|activation)\b.*\b(pending|initiated|processing|awaiting)\b/.test(value) ||
    /\b(pending|initiated|processing|awaiting payment|requires action)\b/.test(value)
  );
  const rejectedStatus = normalized.some((value) =>
    ["rejected", "failed", "failure", "declined", "cancelled", "canceled"].includes(value)
  );
  const rejectedMessage = messages.some((value) =>
    /\b(payment|transaction)\b.*\b(rejected|failed|declined|cancelled|canceled)\b/.test(value)
  );
  if (rejectedStatus || rejectedMessage || response?.isApproved === false || response?.IsApproved === false) return "rejected";
  if (
    normalized.some((value) =>
      ["approved", "success", "successful", "succeeded", "paid", "completed", "verified", "active", "activated"].includes(value)
    ) ||
    response?.isApproved === true ||
    response?.IsApproved === true
  ) return "approved";
  if (pendingPayment || normalized.some((value) => ["pending", "initiated", "processing", "in progress"].includes(value))) return "pending";
  if (response?.success === false || response?.Success === false) return "rejected";
  return "unknown";
};

const getPaymentMessage = (response, fallback) =>
  response?.message || response?.Message || response?.data?.message || response?.data?.Message || fallback;

const readHistoryValue = (record, ...keys) => {
  for (const key of keys) {
    const value = key.split(".").reduce((current, part) => current?.[part], record);
    if (value !== undefined && value !== null && String(value).trim() !== "") return value;
  }
  return "";
};

const getPendingInitialPurchase = (records) => (Array.isArray(records) ? records : []).find((record) => {
  const type = String(readHistoryValue(record, "purchaseType", "PurchaseType", "type", "Type", "purchaseKind", "kind", "purchase.purchaseType", "purchase.type")).toLowerCase();
  if (/renew|upgrade/.test(type) || record.isRenewal || record.IsRenewal || record.isUpgrade || record.IsUpgrade || record.purchase?.isRenewal || record.purchase?.IsRenewal || record.purchase?.isUpgrade || record.purchase?.IsUpgrade) return false;
  const paymentStatus = String(readHistoryValue(record, "paymentStatus", "PaymentStatus", "paymentLifecycleStatus", "PaymentLifecycleStatus", "lifecycleStatus", "LifecycleStatus", "payment.status", "Payment.Status", "purchase.paymentStatus", "purchase.status")).toLowerCase().replace(/[_-]+/g, " ");
  const purchaseStatus = String(readHistoryValue(record, "status", "Status", "purchaseStatus", "PurchaseStatus", "activationStatus", "ActivationStatus", "purchase.status", "purchase.activationStatus")).toLowerCase().replace(/[_-]+/g, " ");
  return [paymentStatus, purchaseStatus].some((status) => ["pending", "initiated", "processing", "created", "unpaid", "awaiting payment", "requires action", "action required"].some((item) => status.includes(item))) && Boolean(getSubscriptionPurchaseId(record));
});

export default function SubscriptionCheckoutPage() {
  const { planId } = useParams();
  const navigate = useNavigate();
  const [plan, setPlan] = useState(null);
  const [plans, setPlans] = useState([]);
  const [accessModule, setAccessModule] = useState("lab");
  const [loading, setLoading] = useState(true);
  const [paymentMethods, setPaymentMethods] = useState([]);
  const [gatewayConfigured, setGatewayConfigured] = useState(false);
  const [paymentMethodsError, setPaymentMethodsError] = useState("");
  const [account, setAccount] = useState(null);
  const [accountLoading, setAccountLoading] = useState(true);
  const [accountError, setAccountError] = useState("");
  const submitLock = useRef(false);
  const [paymentMethod, setPaymentMethod] = useState("");
  const [confirmed, setConfirmed] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState("");
  const [purchaseId, setPurchaseId] = useState("");
  const [resumingPayment, setResumingPayment] = useState(false);
  const [paymentOutcome, setPaymentOutcome] = useState(null);
  const [checkingPaymentStatus, setCheckingPaymentStatus] = useState(false);
  const [reconciliationState, setReconciliationState] = useState(null);

  useEffect(() => {
    let active = true;
    if (!hasVerifiedAdminSession()) {
      setAccountLoading(false);
      return undefined;
    }
    fetchAdminSubscriptionAccount().then(value => {
      if (!active) return;
      if (!localStorage.getItem("hospitalId")) {
        sessionStorage.removeItem(SUBSCRIPTION_RETURN_PATH_KEY);
        sessionStorage.removeItem("cmsSelectedSubscriptionPlan");
        navigate("/clinic/setup", { replace: true });
        return;
      }
      setAccount(value);
    }).catch(failure => {
      if (active) setAccountError(failure.message || "Unable to verify your Admin session. Sign in again to continue.");
    }).finally(() => { if (active) setAccountLoading(false); });
    return () => { active = false; };
  }, [navigate]);

  useEffect(() => {
    let active = true;
    setLoading(true);
    setPaymentMethodsError("");
    const historyRequest = hasVerifiedAdminSession() ? fetchSubscriptionHistory() : Promise.resolve([]);
    Promise.all([fetchSubscriptionPlans(), fetchSubscriptionPaymentMethods(), historyRequest])
      .then(([items, paymentOptions, history]) => {
        if (!active) return;
        const activePlans = items.filter((item) => item.isActive);
        const selected = activePlans.find((item) => String(item.id) === String(planId));
        setPlans(activePlans);
        setPlan(selected);
        if (selected) rememberSubscriptionPlan(selected);
        setPaymentMethods(paymentOptions.methods);
        setGatewayConfigured(paymentOptions.gatewayConfigured);
        setPaymentMethod((current) =>
          paymentOptions.methods.some((method) => method.code === current)
            ? current
            : paymentOptions.methods[0]?.code || ""
        );
        const pending = getPendingInitialPurchase(history);
        if (pending) {
          const pendingId = getSubscriptionPurchaseId(pending);
          setPurchaseId(pendingId);
          setPaymentOutcome({ status: "pending", message: "An existing subscription purchase is awaiting payment. Resume it to continue without creating a duplicate." });
          const pendingPlanId = readHistoryValue(pending, "subscriptionPlanId", "SubscriptionPlanId", "planId", "PlanId", "purchase.subscriptionPlanId", "purchase.planId");
          const matchingPlan = activePlans.find((item) => String(item.id) === String(pendingPlanId));
          if (matchingPlan) setPlan(matchingPlan);
        }
      })
      .catch((failure) => {
        if (!active) return;
        setPlans([]);
        setPlan(null);
        setPaymentMethods([]);
        setPaymentMethodsError(failure.message || "Unable to load current plans and payment methods.");
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [planId]);

  const accessVariants = useMemo(() => {
    if (!plan) return { without: null, with: null };
    const matching = plans.filter(
      (item) =>
        item.planType === plan.planType &&
        Number(item.durationMonths) === Number(plan.durationMonths)
    );
    const accessKey = accessModule === "lab" ? "includesLab" : "includesPharmacy";
    const otherAccessKey = accessModule === "lab" ? "includesPharmacy" : "includesLab";
    const findVariant = (includesAccess) =>
      matching.find((item) => item[accessKey] === includesAccess && item[otherAccessKey] === plan[otherAccessKey]) ||
      matching.find((item) => item[accessKey] === includesAccess) ||
      null;
    return {
      without: findVariant(false),
      with: findVariant(true),
    };
  }, [accessModule, plan, plans]);

  const selectAccessOption = (includesAccess) => {
    const selected = includesAccess ? accessVariants.with : accessVariants.without;
    if (!selected) return;
    setPlan(selected);
    setConfirmed(false);
    rememberSubscriptionPlan(selected);
    navigate(`/subscribe/${encodeURIComponent(selected.id)}`, { replace: true });
  };

  const continueToDashboardIfActivated = async () => {
    try {
      const subscription = await fetchMySubscription();
      if (String(subscription?.status || "").trim().toLowerCase() !== "active") return false;
      sessionStorage.removeItem(SUBSCRIPTION_RETURN_PATH_KEY);
      navigate("/dashboard", { replace: true });
      return true;
    } catch {
      return false;
    }
  };

  const submit = async (event) => {
    event.preventDefault();
    if (submitLock.current) return;
    if (!account || !hasVerifiedAdminSession()) {
      setSubmitError("Sign in with a verified Admin account before starting subscription checkout.");
      return;
    }
    if (!plan || !confirmed || !paymentMethod || !paymentMethods.some(method => method.code === paymentMethod)) {
      setSubmitError("Select an available payment method and confirm your plan before continuing.");
      return;
    }
    if (!gatewayConfigured) {
      setSubmitError("Online payment is currently unavailable. Please contact the platform administrator.");
      return;
    }
    submitLock.current = true;
    setSubmitting(true);
    setSubmitError("");
    const request = {
      plan,
      includesLab: Boolean(plan.includesLab),
      customer: { name: account.name, email: account.email, phone: account.mobileNumber },
      paymentMethod,
      paymentConfirmed: confirmed,
    };
    let activePurchaseId = purchaseId;
    try {
      if (!activePurchaseId) {
        const purchase = await createSubscriptionCheckout({
          subscriptionPlanId: plan.id,
          paymentMethod,
        });
        activePurchaseId = getSubscriptionPurchaseId(purchase);
        if (!activePurchaseId) {
          throw new Error("The checkout was created, but the API response did not include a purchase ID. Contact support before retrying to avoid creating a duplicate purchase.");
        }
        setPurchaseId(activePurchaseId);
      }
      const payment = await initiateSubscriptionPayment(activePurchaseId, paymentMethod);
      const initiatedOutcome = {
        status: getPaymentOutcome(payment),
        message: getPaymentMessage(payment, "The payment service returned no status details."),
      };
      let latestOutcome = initiatedOutcome;
      setPaymentOutcome(initiatedOutcome);
      try {
        const status = await fetchSubscriptionPaymentStatus(activePurchaseId);
        const statusOutcome = getPaymentOutcome(status);
        latestOutcome = {
          status: statusOutcome === "unknown" ? initiatedOutcome.status : statusOutcome,
          message: getPaymentMessage(status, initiatedOutcome.message),
        };
        setPaymentOutcome(latestOutcome);
      } catch (statusFailure) {
        latestOutcome = {
          ...initiatedOutcome,
          statusCheckError: statusFailure.message || "Unable to confirm the payment status.",
        };
        setPaymentOutcome(latestOutcome);
      }
      sessionStorage.setItem(
        "cmsSelectedSubscriptionPlan",
        JSON.stringify(plan)
      );
      sessionStorage.setItem(
        "cmsSubscriptionRequest",
        JSON.stringify(request)
      );
      if (latestOutcome.status === "approved") await continueToDashboardIfActivated();
    } catch (failure) {
      const rejected = getPaymentOutcome(failure.payload) === "rejected" || failure.status === 402;
      if (activePurchaseId && rejected) {
        setPaymentOutcome({
          status: "rejected",
          message: getPaymentMessage(failure.payload, failure.message || "The payment was rejected."),
        });
      } else {
        setSubmitError(failure.message || "Unable to submit the subscription request.");
      }
    } finally {
      submitLock.current = false;
      setSubmitting(false);
    }
  };
  const fetchLatestPurchaseReconciliation = async (targetPurchaseId) => {
    try {
      return await reconcileSubscriptionPayment(targetPurchaseId);
    } catch (reconcileError) {
      if (reconcileError?.status === 409 && reconcileError?.payload) {
        return reconcileError.payload;
      }
      return fetchSubscriptionPaymentStatus(targetPurchaseId, { refresh: true });
    }
  };
  const checkPaymentStatus = async () => {
    if (!purchaseId || checkingPaymentStatus || resumingPayment) return;
    setCheckingPaymentStatus(true);
    setSubmitError("");
    try {
      const status = await fetchLatestPurchaseReconciliation(purchaseId);
      const needsReconcile = Boolean(
        status?.requiresReconciliation ||
        status?.hasPendingTransaction ||
        status?.isTerminationPending
      );
      setReconciliationState({
        requiresReconciliation: needsReconcile,
        canResumePayment: status?.canResumePayment ?? !needsReconcile,
        canRestartPayment: status?.canRestartPayment ?? !needsReconcile,
      });
      const outcome = {
        status: getPaymentOutcome(status),
        message: getPaymentMessage(
          status,
          needsReconcile
            ? "Your previous payment attempt is still being verified by Cashfree."
            : "The payment service returned no status details."
        ),
      };
      setPaymentOutcome(outcome);
      if (outcome.status === "approved" || status?.paymentConfirmed) await continueToDashboardIfActivated();
    } catch (failure) {
      setPaymentOutcome((current) => ({
        ...current,
        statusCheckError: failure.message || "Unable to confirm the payment status.",
      }));
    } finally {
      setCheckingPaymentStatus(false);
    }
  };
  const resumeExistingPayment = async (options = {}) => {
    if (!purchaseId || resumingPayment || checkingPaymentStatus) return;
    setResumingPayment(true);
    setSubmitError("");
    try {
      const resumed = await resumeSubscriptionPayment(purchaseId, {
        restart: options?.restart === true,
      });
      let latest = resumed;
      try {
        const status = await fetchSubscriptionPaymentStatus(purchaseId, { refresh: true });
        if (getPaymentOutcome(status) !== "unknown") latest = status;
      } catch { /* Preserve the verified resume response if status refresh is unavailable. */ }
      setReconciliationState(null);
      const outcome = { status: getPaymentOutcome(latest), message: getPaymentMessage(latest, "Payment status refreshed.") };
      setPaymentOutcome(outcome);
      if (outcome.status === "approved") await continueToDashboardIfActivated();
    } catch (failure) {
      let latestStatus = failure?.payload || null;
      try {
        latestStatus = await fetchLatestPurchaseReconciliation(purchaseId);
      } catch { /* Keep error payload if status lookup is also unavailable. */ }
      const needsReconcile = Boolean(
        latestStatus?.requiresReconciliation ||
        latestStatus?.hasPendingTransaction ||
        latestStatus?.isTerminationPending ||
        (failure?.status === 409 && !latestStatus?.canResumePayment && !latestStatus?.canRestartPayment)
      );
      setReconciliationState({
        requiresReconciliation: needsReconcile,
        canResumePayment: latestStatus?.canResumePayment ?? !needsReconcile,
        canRestartPayment: latestStatus?.canRestartPayment ?? !needsReconcile,
      });
      if (latestStatus?.paymentConfirmed || getPaymentOutcome(latestStatus) === "approved") {
        setPaymentOutcome({ status: "approved", message: getPaymentMessage(latestStatus, "Payment confirmed.") });
        await continueToDashboardIfActivated();
      } else {
        setSubmitError(
          needsReconcile
            ? "We are verifying your previous payment with Cashfree. Click Check payment status to confirm."
            : (latestStatus?.message || failure.message || "Unable to resume this subscription payment.")
        );
      }
    } finally {
      setResumingPayment(false);
    }
  };
  const continueAfterApproval = async () => {
    if (await continueToDashboardIfActivated()) return;
    sessionStorage.removeItem(SUBSCRIPTION_RETURN_PATH_KEY);
    navigate("/subscription");
  };

  return (
    <main className="subscription-page">
      <header className="subscription-page-nav">
        <Link to="/" className="subscription-page-brand">
          <HeartPulse size={24} />
          <span>
            <b>CMS</b>
            <small>Clinical Intelligence System</small>
          </span>
        </Link>
        <Link to="/plans" className="subscription-back">
          <ArrowLeft size={16} /> Change plan
        </Link>
      </header>

      {loading ? (
        <div className="landing-plan-state">Loading selected plan...</div>
      ) : !plan ? (
        <div className="subscription-missing">
          <h2>{paymentMethodsError ? "Unable to load checkout" : "Plan not found"}</h2>
          {paymentMethodsError ? <p role="alert">{paymentMethodsError}</p> : null}
          <Link to="/plans">View available plans</Link>
        </div>
      ) : (
        <section className="subscription-form-page">
          {accountLoading ? <div className="landing-plan-state" role="status">Checking your Admin account...</div> : null}
          {!accountLoading && !account && !hasVerifiedAdminSession() ? <AdminRegistration returnTo={`/subscribe/${plan.id}`} /> : null}
          {!accountLoading && !account ? (
            <div className="landing-payment-error" role="status">
              {accountError || "Already registered and verified? Sign in to purchase this plan using your saved account details."}{" "}
              <Link to="/login" state={{ from: `/subscribe/${plan.id}` }}>Sign in to purchase this plan</Link>
            </div>
          ) : null}
          <div className="landing-checkout">
            <aside className="landing-checkout-summary">
              <span>Selected subscription</span>
              <h3>
                {plan.planType} - {plan.durationMonths}{" "}
                {plan.durationMonths === 1 ? "month" : "months"}
              </h3>
              <strong>{formatIndianCurrency(plan.price)}</strong>
              <p>{plan.name}</p><p>Branches: {plan.maxBranches ?? "Not specified"} · Appointments/day: {plan.dailyAppointmentLimit ?? "Not specified"}</p><ul>{plan.benefits.map(benefit => <li key={benefit}>{benefit}</li>)}</ul>
              <p className="landing-lab-summary">
                {plan.includesLab ? "With Lab" : "Without Lab"}
              </p>
            </aside>

            {paymentOutcome ? (
              <section
                className={`landing-payment-result is-${paymentOutcome.status}`}
                role={paymentOutcome.status === "rejected" ? "alert" : "status"}
                aria-live="polite"
              >
                {paymentOutcome.status === "approved" ? <CheckCircle2 size={42} /> : null}
                {paymentOutcome.status === "rejected" ? <XCircle size={42} /> : null}
                {paymentOutcome.status === "pending" || paymentOutcome.status === "unknown" ? <Clock3 size={42} /> : null}
                <h2>
                  {paymentOutcome.status === "approved"
                    ? "Payment Approved"
                    : paymentOutcome.status === "rejected"
                      ? "Payment Rejected"
                      : paymentOutcome.status === "pending"
                        ? "Payment Pending"
                        : "Payment Status Unconfirmed"}
                </h2>
                <p>{paymentOutcome.message}</p>
                {submitError ? <p className="landing-payment-error" role="alert">{submitError}</p> : null}
                {paymentOutcome.statusCheckError ? <p className="landing-payment-error" role="alert">Payment initiation was recorded, but the payment status could not be confirmed: {paymentOutcome.statusCheckError}</p> : null}
                {paymentOutcome.status === "approved" ? (
                  <>
                    <p className="landing-payment-result-note">Purchase ID: {purchaseId}. Payment is confirmed for your Admin account. Subscription activation is being checked before dashboard access.</p>
                    <button type="button" onClick={continueAfterApproval}>
                      View my subscription <ArrowRight size={17} />
                    </button>
                  </>
                ) : paymentOutcome.status === "rejected" ? (
                  <button type="button" onClick={() => setPaymentOutcome(null)}>
                    Try payment again
                  </button>
                ) : (
                  <>
                    <p className="landing-payment-result-note">Purchase ID: {purchaseId}. Do not create another checkout; check this purchase status before retrying.</p>
                    <button type="button" onClick={resumeExistingPayment} disabled={resumingPayment || checkingPaymentStatus || (reconciliationState?.requiresReconciliation && !reconciliationState?.canResumePayment)}>
                      {resumingPayment ? "Resuming payment..." : "Resume payment"}
                    </button>
                    <button type="button" onClick={() => resumeExistingPayment({ restart: true })} disabled={resumingPayment || checkingPaymentStatus || (reconciliationState?.requiresReconciliation && !reconciliationState?.canRestartPayment)}>
                      Restart payment session
                    </button>
                    <button type="button" onClick={checkPaymentStatus} disabled={checkingPaymentStatus || resumingPayment}>
                      {checkingPaymentStatus ? "Checking status..." : "Check payment status"}
                    </button>
                  </>
                )}
              </section>
            ) : account ? (
            <form className="landing-checkout-form" onSubmit={submit}>
              <fieldset className="landing-lab-options" disabled={submitting || Boolean(purchaseId)}>
                <legend>
                  <span>Choose {accessModule === "lab" ? "lab" : "pharmacy"} access</span>
                  <label className="landing-access-module-select">
                    <span>Choose module</span>
                    <select value={accessModule} onChange={(event) => setAccessModule(event.target.value)}>
                      <option value="lab">Lab</option>
                      <option value="pharmacy">Pharmacy</option>
                    </select>
                  </label>
                </legend>
                {[
                  {
                    label: accessModule === "lab" ? "Without Lab" : "Without Pharmacy",
                    includesAccess: false,
                    variant: accessVariants.without,
                  },
                  {
                    label: accessModule === "lab" ? "With Lab" : "With Pharmacy",
                    includesAccess: true,
                    variant: accessVariants.with,
                  },
                ].map((option) => (
                  <label
                    key={option.label}
                    className={
                      option.variant &&
                      String(option.variant.id) === String(plan.id)
                        ? "is-selected"
                        : ""
                    }
                  >
                    <input
                      type="radio"
                      name="subscriptionAccess"
                      checked={Boolean(option.variant && String(option.variant.id) === String(plan.id))}
                      disabled={!option.variant}
                      onChange={() => selectAccessOption(option.includesAccess)}
                    />
                    <span>
                      <b>{option.label}</b>
                      <small>
                        {option.variant
                          ? formatIndianCurrency(option.variant.price)
                          : "Not configured"}
                      </small>
                    </span>
                  </label>
                ))}
              </fieldset>

              <section className="landing-checkout-account" aria-label="Purchasing Admin account">
                <h3>Purchasing with your Admin account</h3>
                <p>Your registered account details are used automatically.</p>
                <dl>
                  {account.name && <><dt>Name</dt><dd>{account.name}</dd></>}
                  <dt>Email</dt><dd>{account.email}</dd>
                  {account.mobileNumber && <><dt>Mobile number</dt><dd>{account.mobileNumber}</dd></>}
                </dl>
              </section>

              <fieldset className="landing-payment-methods" disabled={!gatewayConfigured || !paymentMethods.length || submitting || Boolean(purchaseId)}>
                <legend>Payment option</legend>
                {paymentMethods.map((method) => (
                  <label key={method.code}>
                    <input
                      type="radio"
                      name="paymentMethod"
                      value={method.code}
                      checked={paymentMethod === method.code}
                      onChange={(event) =>
                        setPaymentMethod(event.target.value)
                      }
                    />
                    <span>{method.name}</span>
                  </label>
                ))}
              </fieldset>
              {!gatewayConfigured || !paymentMethods.length ? <p className="landing-payment-error" role="status">Online payment is currently unavailable. Please contact the platform administrator to enable subscription payments.</p> : null}
              {paymentMethodsError ? <div className="landing-payment-error" role="alert">{paymentMethodsError}</div> : null}

              <label className="landing-payment-confirm">
                <input
                  required
                  type="checkbox"
                  checked={confirmed}
                  onChange={(event) => setConfirmed(event.target.checked)}
                />
                <span>
                  <CheckCircle2 size={18} /> I confirm the selected plan,
                  price, and payment option.
                </span>
              </label>

              {submitError && (
                <div className="landing-payment-error" role="alert">
                  {submitError}
                </div>
              )}

              <button
                className="landing-pay-button"
                type="submit"
                disabled={!account || !confirmed || submitting || !gatewayConfigured || !paymentMethod || !paymentMethods.length}
              >
                {submitting
                  ? "Initiating payment..."
                  : "Initiate Payment"}{" "}
                <ArrowRight size={17} />
              </button>
              <small className="landing-payment-note">
                <ShieldCheck size={14} /> Your subscription will be linked to your signed-in Admin account.
              </small>
            </form>
            ) : <section className="landing-checkout-form"><h3>{accountLoading ? "Checking your account" : "Sign in to continue"}</h3><p>Your selected plan will be ready after sign-in. Your registered account details will be used automatically.</p></section>}
          </div>
        </section>
      )}
    </main>
  );
}
