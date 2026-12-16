import React, { useCallback, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { Building2, Eye, IndianRupee, RefreshCw, ShieldCheck, X } from "lucide-react";
import Header from "../../../components/superadmin/Header";
import DataTable from "../../../components/superadmin/DataTable";
import SearchFilter from "../../../components/superadmin/SearchFilter";
import PaymentAdministration from "../../../components/payments/PaymentAdministration";
import { useToast } from "../../../components/ToastProvider";
import { formatIndianCurrency } from "../../../utils/format";
import { fetchAdmins } from "../superAdminApi";
import {
  formatPurchasedModules,
  createAdminSubscriptionPlan,
  updateAdminSubscriptionPlanPrice,
  updateAdminSubscriptionPlan,
  assignSubscriptionToClinic,
  fetchAdminSubscriptions,
  fetchAdminSubscriptionPlans,
  fetchAdminDemoPurchases,
  fetchPendingSubscriptionPayments,
  fetchSubscriptionPaymentStatus,
  fetchSubscriptionRequest,
  fetchSubscriptionRequests,
  BILLING_CYCLES,
  SUBSCRIPTION_PLAN_TYPES,
  getBillingCycle,
} from "../../../utils/subscriptionFlow";

const readAttemptField = (attempt, ...keys) =>
  keys.map((key) => attempt?.[key]).find((value) => value !== undefined && value !== null && value !== "") || "";

const getAdminRows = (admins = [], users = []) => {
  const rows = new Map();
  [...admins, ...users].forEach((row) => {
    const role = String(row.role || row.type || row.raw?.role || row.raw?.type || "").toLowerCase();
    if (role && !role.includes("admin")) return;
    const email = String(row.email || row.raw?.email || "").toLowerCase();
    if (!email) return;
    rows.set(email, {
      id: row.id || row.raw?.id || email,
      name: row.name || row.fullName || row.raw?.name || row.raw?.fullName || "Admin",
      email,
      assignedClinic: row.assignedClinic || row.clinic || row.clinicName || row.raw?.clinicName || row.raw?.hospitalName || "Clinic pending",
      hospitalId: row.hospitalId || row.clinicId || row.assignedClinicId || row.raw?.hospitalId || row.raw?.clinicId || row.raw?.assignedClinicId || "",
      phone: row.phone || row.mobileNumber || row.raw?.phone || row.raw?.mobileNumber || "-",
      status: row.status || "Active",
    });
  });
  return Array.from(rows.values());
};

function Subscriptions() {
  const [searchParams, setSearchParams] = useSearchParams();
  const showPayments = searchParams.get("tab") === "payments";
  const changeSection = (payments) => setSearchParams((current) => {
    const next = new URLSearchParams(current);
    if (payments) next.set("tab", "payments");
    else next.delete("tab");
    return next;
  });
  const toast = useToast();
  const [admins, setAdmins] = useState([]);
  const [plans, setPlans] = useState([]);
  const [subscriptions, setSubscriptions] = useState([]);
  const [demoPurchases, setDemoPurchases] = useState([]);
  const [pendingPayments, setPendingPayments] = useState([]);
  const [subscriptionRequests, setSubscriptionRequests] = useState([]);
  const [selectedRequest, setSelectedRequest] = useState(null);
  const [requestDetails, setRequestDetails] = useState(null);
  const [requestDetailsLoading, setRequestDetailsLoading] = useState(false);
  const [requestDetailsError, setRequestDetailsError] = useState("");
  const [checkingPaymentId, setCheckingPaymentId] = useState("");
  const [selectedEmail, setSelectedEmail] = useState("");
  const [form, setForm] = useState({ planId: "", months: "1", includesLab: "true" });
  const [pricing, setPricing] = useState({ planType: "Basic", includesLab: "false", includesPharmacy: "false", months: "1", price: "", maxBranches: "", dailyAppointmentLimit: "", benefits: "" });
  const [typeLimits, setTypeLimits] = useState({});
  const [savingType, setSavingType] = useState("");
  const [savingPlan, setSavingPlan] = useState(false);
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("All");
  const [loading, setLoading] = useState(true);
  const [requestsLoading, setRequestsLoading] = useState(true);
  const [requestsError, setRequestsError] = useState("");
  const [paymentsLoading, setPaymentsLoading] = useState(true);
  const [paymentsError, setPaymentsError] = useState("");
  const [demoPurchasesLoading, setDemoPurchasesLoading] = useState(true);
  const [demoPurchasesError, setDemoPurchasesError] = useState("");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const notifyError = (value) => { setError(value); toast.error(value); };
  const loadSubscriptionRequests = useCallback(async () => {
    setRequestsLoading(true);
    setRequestsError("");
    try {
      setSubscriptionRequests(await fetchSubscriptionRequests());
    } catch (requestError) {
      setSubscriptionRequests([]);
      setRequestsError(requestError.message || "Unable to load subscription requests.");
    } finally {
      setRequestsLoading(false);
    }
  }, []);
  const loadPendingPayments = useCallback(async () => {
    setPaymentsLoading(true);
    setPaymentsError("");
    try {
      setPendingPayments(await fetchPendingSubscriptionPayments());
    } catch (requestError) {
      setPendingPayments([]);
      setPaymentsError(requestError.message || "Unable to load pending subscription payments.");
    } finally {
      setPaymentsLoading(false);
    }
  }, []);
  const loadDemoPurchases = useCallback(async () => {
    setDemoPurchasesLoading(true);
    setDemoPurchasesError("");
    try {
      setDemoPurchases(await fetchAdminDemoPurchases());
    } catch (requestError) {
      setDemoPurchases([]);
      setDemoPurchasesError(requestError.message || "Unable to load demo purchase records.");
    } finally {
      setDemoPurchasesLoading(false);
    }
  }, []);
  const openRequestDetails = async (request) => {
    setSelectedRequest(request);
    setRequestDetails(null);
    setRequestDetailsError("");
    setRequestDetailsLoading(true);
    try {
      const details = await fetchSubscriptionRequest(request.id);
      setRequestDetails(details);
    } catch (requestError) {
      setRequestDetailsError(requestError.message || "Unable to load subscription request details.");
    } finally {
      setRequestDetailsLoading(false);
    }
  };
  const closeRequestDetails = () => {
    setSelectedRequest(null);
    setRequestDetails(null);
    setRequestDetailsError("");
  };
  const checkPendingPayment = async (payment) => {
    if (!payment.id || checkingPaymentId) return;
    setCheckingPaymentId(String(payment.id));
    setPaymentsError("");
    try {
      const result = await fetchSubscriptionPaymentStatus(payment.id);
      const status = result?.paymentStatus ?? result?.PaymentStatus ?? result?.purchaseStatus ?? result?.PurchaseStatus ?? result?.purchase?.paymentStatus ?? result?.Purchase?.PaymentStatus ?? result?.purchase?.status ?? result?.Purchase?.Status ?? result?.payment?.status ?? result?.Payment?.Status ?? result?.status ?? result?.Status ?? result?.data?.paymentStatus ?? result?.data?.PaymentStatus ?? result?.data?.status ?? result?.data?.Status ?? payment.paymentStatus;
      setPendingPayments((current) => current.map((row) => String(row.id) === String(payment.id) ? { ...row, paymentStatus: status, status, paymentStatusResponse: result } : row));
    } catch (requestError) {
      setPaymentsError(requestError.message || `Unable to check payment status for purchase ${payment.id}.`);
    } finally {
      setCheckingPaymentId("");
    }
  };
  useEffect(() => {
    if (showPayments) return;
    loadSubscriptionRequests();
  }, [showPayments, loadSubscriptionRequests]);
  useEffect(() => {
    if (showPayments) return;
    loadPendingPayments();
  }, [showPayments, loadPendingPayments]);
  useEffect(() => {
    if (showPayments) return;
    loadDemoPurchases();
  }, [showPayments, loadDemoPurchases]);
  useEffect(() => {
    setTypeLimits(Object.fromEntries(SUBSCRIPTION_PLAN_TYPES.map(type => {
      const values = [...new Set(plans.filter(plan => plan.planType === type).map(plan => plan.dailyAppointmentLimit))];
      return [type, values.length === 1 && values[0] != null ? String(values[0]) : ""];
    })));
  }, [plans]);
  const saveTypeLimit = async (event, type) => {
    event.preventDefault();
    if (savingType || savingPlan) return;
    const limit = Number(typeLimits[type]);
    if (!Number.isSafeInteger(limit) || limit < 1) { notifyError("Enter a positive whole number for the appointment limit."); return; }
    const matching = plans.filter(plan => plan.planType === type);
    if (!matching.length) { notifyError("Create a " + type + " pricing plan first, then save its appointment limit."); return; }
    setSavingType(type); setError("");
    try {
      const results = await Promise.allSettled(matching.map(plan => updateAdminSubscriptionPlan(plan.id, { ...plan, dailyAppointmentLimit: limit })));
      const refreshed = await fetchAdminSubscriptionPlans();
      setPlans(refreshed);
      const failed = results.find(result => result.status === "rejected");
      if (failed) throw new Error("Some plan options could not be updated: " + failed.reason.message + ". Review the table and retry.");
      if (refreshed.filter(plan => plan.planType === type).some(plan => plan.dailyAppointmentLimit !== limit)) throw new Error("The backend did not save the appointment limit for every " + type + " option.");
      toast.success(type + " appointment limit saved for all billing cycles and module options.");
    } catch (failure) { notifyError(failure.message || "Unable to save appointment limit."); }
    finally { setSavingType(""); }
  };
  const matchesSelectedCombination = (plan) =>
    plan.planType === pricing.planType &&
    plan.includesCms === true &&
    plan.includesLab === (pricing.includesLab === "true") &&
    plan.includesPharmacy === (pricing.includesPharmacy === "true") &&
    plan.durationMonths === Number(pricing.months);
  const pricingPlan = [...plans].reverse().find(matchesSelectedCombination);
  useEffect(() => {
    setPricing((current) => ({ ...current, price: pricingPlan ? String(pricingPlan.price) : "", maxBranches: pricingPlan?.maxBranches ?? "", dailyAppointmentLimit: pricingPlan?.dailyAppointmentLimit ?? "", benefits: (pricingPlan?.benefits || []).join("\n") }));
  }, [pricingPlan, pricing.planType, pricing.includesLab, pricing.includesPharmacy, pricing.months]);

  useEffect(() => {
    if (showPayments) return;
    let active = true;
    const load = async () => {
      setLoading(true);
      setError("");
      const [adminsResult, plansResult, subscriptionsResult] = await Promise.allSettled([
        fetchAdmins(),
        fetchAdminSubscriptionPlans(),
        fetchAdminSubscriptions(),
      ]);
      if (!active) return;

      const nextAdmins = getAdminRows(adminsResult.value || []);
      const nextPlans = plansResult.status === "fulfilled" && plansResult.value?.length ? plansResult.value : [];
      const nextSubscriptions = subscriptionsResult.status === "fulfilled" ? subscriptionsResult.value : [];
      setAdmins(nextAdmins);
      setPlans(nextPlans);
      setSubscriptions(nextSubscriptions);
      setSelectedEmail(nextAdmins[0]?.email || "");
      setForm((current) => ({
        ...current,
        planId: nextPlans[0]?.id || current.planId,
        months: String(nextPlans[0]?.durationMonths || current.months),
        includesLab: String(nextPlans[0]?.includesLab ?? true),
      }));
      const failure = [plansResult, subscriptionsResult, adminsResult].find((result) => result.status === "rejected");
      if (failure) {
        notifyError(failure.reason?.message || "Unable to load backend subscription data.");
      }
      setLoading(false);
    };
    load();
    return () => {
      active = false;
    };
  }, [showPayments]);

  const selectedAdmin = admins.find((admin) => admin.email === selectedEmail) || admins[0] || {};
  const selectedPlan = plans.find((plan) => plan.isActive && String(plan.id) === String(form.planId)) || {};
  const assignmentPlans = plans.filter((plan) => plan.isActive && plan.includesLab === (form.includesLab === "true") && plan.durationMonths === Number(form.months));
  const selectAssignment = (changes) => {
    const next = { ...form, ...changes };
    const plan = [...plans].reverse().find((item) => item.isActive && item.includesLab === (next.includesLab === "true") && item.durationMonths === Number(next.months));
    setForm({ ...next, planId: plan?.id || "", paidAmount: "", paymentReference: "", paymentDate: "" });
  };
  const amount = Number(selectedPlan.price || 0);
  const savePricing = async (event) => {
    event.preventDefault();
    setSavingPlan(true); setError("");
    try {
      const typePlans = plans.filter(plan => plan.planType === pricing.planType);
      const savedLimits = [...new Set(typePlans.map(plan => plan.dailyAppointmentLimit))];
      const appointmentLimit = typePlans.length ? (savedLimits.length === 1 ? savedLimits[0] : null) : Number(typeLimits[pricing.planType]);
      if (!Number.isSafeInteger(appointmentLimit) || appointmentLimit < 1) throw new Error("Set and save the appointment limit in Plan Type Benefits before editing this type's pricing.");
      const includesLab = pricing.includesLab === "true";
      const durationMonths = Number(pricing.months);
      const cycle = getBillingCycle(durationMonths);
      const labLabel = includesLab ? "With Lab" : "Without Lab";
      const pharmacyLabel = pricing.includesPharmacy === "true" ? "With Pharmacy" : "Without Pharmacy";
      const planName = pricing.planType + " - " + labLabel + " - " + pharmacyLabel + " - " + cycle;
      const plan = { maxBranches: pricing.maxBranches, dailyAppointmentLimit: appointmentLimit, benefits: pricing.benefits, name: planName, planType: pricing.planType, durationMonths, includesLab, includesPharmacy: pricing.includesPharmacy === "true", price: Number(pricing.price), isActive: true };
      let saved;
      let existingPlan = pricingPlan;
      if (existingPlan?.id) {
        saved = await updateAdminSubscriptionPlan(existingPlan.id, { ...plan, isActive: existingPlan.isActive });
      } else {
        saved = await createAdminSubscriptionPlan(plan);
      }
      const refreshed = await fetchAdminSubscriptionPlans();
      setPlans(refreshed);
      const persisted = [...refreshed].reverse().find((item) =>
        item.planType === pricing.planType &&
        item.includesCms === true &&
        item.includesLab === includesLab &&
        item.includesPharmacy === (pricing.includesPharmacy === "true") &&
        item.durationMonths === durationMonths &&
        Number(item.price) === Number(pricing.price) &&
        (!saved?.id || String(item.id) === String(saved.id))
      );
      if (persisted && (persisted.maxBranches !== Number(pricing.maxBranches) || persisted.dailyAppointmentLimit !== Number(plan.dailyAppointmentLimit) || JSON.stringify(persisted.benefits) !== JSON.stringify([...new Set(pricing.benefits.split(/\r?\n/).map(value => value.trim()).filter(Boolean))]))) throw new Error("The backend did not return the saved limits and benefits. Verify that the plan API supports these fields.");
      if (!persisted) throw new Error("The plan was submitted, but the saved price was not returned by the backend.");
      setForm({ planId: persisted.id, months: String(durationMonths), includesLab: String(includesLab) });
      toast.success((existingPlan ? persisted.name || planName : planName) + (existingPlan ? " plan updated." : " plan saved."));
      try { setSubscriptions(await fetchAdminSubscriptions()); }
      catch (failure) { notifyError("Plan saved, but subscriptions could not be refreshed: " + failure.message); }
    } catch (failure) { notifyError(failure.message || "Unable to save plan."); }
    finally { setSavingPlan(false); }
  };

  const filteredRows = useMemo(() => {
    const query = search.trim().toLowerCase();
    return subscriptions.filter((row) => {
      const matchesSearch = [row.adminName, row.adminEmail, row.clinicName, row.planName, row.billingCycle, row.subscriptionType, row.paymentReference]
        .some((value) => String(value || "").toLowerCase().includes(query));
      const matchesStatus = status === "All" || row.status === status;
      return matchesSearch && matchesStatus;
    });
  }, [subscriptions, search, status]);

  const totalRevenue = filteredRows.reduce((sum, row) => sum + Number(row.amount || 0), 0);
  const saveSubscription = async (event) => {
    event.preventDefault();
    setError("");
    if (!selectedAdmin.email) { notifyError("Select an admin."); return; }
    if (!selectedPlan.id) {
      notifyError("Save a plan for the selected subscription type and billing cycle first.");
      return;
    }
    if (!selectedAdmin.hospitalId) {
      notifyError("This Admin has no clinic yet. Admin must create clinic and re-login before subscription assignment.");
      return;
    }
    const paidAmount = Number(form.paidAmount || 0);
    if (!Number.isFinite(paidAmount) || paidAmount < 0 || paidAmount > amount) {
      notifyError("Paid amount must be between zero and the saved plan amount.");
      return;
    }

    setSaving(true);
    try {
      await assignSubscriptionToClinic({
        hospitalId: selectedAdmin.hospitalId,
        subscriptionPlanId: selectedPlan.id,
        startDate: new Date().toISOString().slice(0, 10),
        paidAmount,
        paymentReference: paidAmount > 0 ? form.paymentReference : "",
        paymentDate: paidAmount > 0 ? form.paymentDate : "",
      });
      setSubscriptions(await fetchAdminSubscriptions());
      toast.success(selectedPlan.name + " assigned to " + selectedAdmin.name + ". Amount " + formatIndianCurrency(amount) + ".");
    } catch (requestError) {
      notifyError(requestError.message || "Unable to assign subscription.");
    } finally {
      setSaving(false);
    }
  };

  const columns = [
    { key: "adminName", label: "Admin", width: "minmax(150px, 1fr)" },
    { key: "clinicName", label: "Clinic", width: "minmax(150px, 1fr)", render: (row) => row.clinicName || "Clinic pending" },
    { key: "planName", label: "Plan", width: "105px" },
    { key: "subscriptionType", label: "Type", width: "150px" },
    { key: "billingCycle", label: "Billing Cycle", width: "120px" },
    { key: "amount", label: "Plan Amount", width: "120px", render: (row) => row.amount == null ? "-" : formatIndianCurrency(row.amount) },
    { key: "paidAmount", label: "Paid Amount", width: "120px", render: (row) => row.paidAmount == null ? "-" : formatIndianCurrency(row.paidAmount) },
    { key: "paymentStatus", label: "Payment", width: "110px", render: (row) => row.paymentStatus || "-" },
    { key: "startDate", label: "Start Date", width: "120px" },
    { key: "renewalDate", label: "Renewal", width: "120px" },
    { key: "status", label: "Status", width: "95px", render: (row) => <span className="sa-badge is-active">{row.status}</span> },
  ];

  return (
    <div className="sa-subscriptions-page">
      <Header title="Subscriptions & Renewals" />
      <nav className="payment-workspace-tabs" aria-label="Subscription sections">
        <button type="button" aria-pressed={!showPayments} onClick={() => changeSection(false)}>Plans &amp; subscriptions</button>
        <button type="button" aria-pressed={showPayments} onClick={() => changeSection(true)}>CMS subscription payments</button>
      </nav>
      {showPayments ? <PaymentAdministration scope="cms" canEdit /> : <>
      {error ? <div className="sa-state sa-state--error" role="alert">{error}</div> : null}
      <div className="sa-subscription-kpis">
        <div className="sa-subscription-kpi is-green"><IndianRupee size={20} /><div><b>{formatIndianCurrency(totalRevenue)}</b><span>Subscription value</span></div></div>
        <div className="sa-subscription-kpi is-blue"><ShieldCheck size={20} /><div><b>{subscriptions.length}</b><span>Assigned subscriptions</span></div></div>
        <div className="sa-subscription-kpi is-amber"><RefreshCw size={20} /><div><b>{filteredRows.filter((row) => row.status === "Active").length}</b><span>Active renewals</span></div></div>
      </div>
      <section className="sa-subscription-panel">
        <h3>Plan Type Benefits</h3>
        <p>Set one daily appointment limit for each plan type. Saving updates all its billing cycles and lab/pharmacy options in the backend.</p>
        <table className="sa-table sa-plan-benefits-table" style={{ width: "100%" }}>
          <thead><tr><th scope="col">Plan type</th><th scope="col">Billing Cycle</th><th scope="col">Appointments per day</th><th data-column-kind="center" scope="col">Action</th></tr></thead>
          <tbody>{SUBSCRIPTION_PLAN_TYPES.map(type => {
            const matching = plans.filter(plan => plan.planType === type);
            const limits = [...new Set(matching.map(plan => plan.dailyAppointmentLimit))];
            return <tr key={type}><td>{type}</td><td>{[...new Set(matching.map(plan => plan.billingCycle).filter(Boolean))].join(", ") || "—"}</td><td><form id={"limit-" + type} onSubmit={event => saveTypeLimit(event, type)}><input aria-label={type + " daily appointment limit"} type="number" required min="1" step="1" value={typeLimits[type] ?? ""} disabled={loading || Boolean(savingType) || savingPlan} onChange={event => setTypeLimits(current => ({ ...current, [type]: event.target.value }))} />{limits.length > 1 ? <small> Existing options have different limits. Save to apply one limit.</small> : null}</form></td><td><button type="submit" form={"limit-" + type} className="sa-btn sa-btn-primary" disabled={loading || Boolean(savingType) || savingPlan || !matching.length}>{savingType === type ? "Saving..." : "Save limit"}</button></td></tr>;
          })}</tbody>
        </table>
      </section>
      <form className="sa-subscription-panel" onSubmit={savePricing} onInvalid={() => toast.error("Enter a valid price, branch limit, and daily appointment limit.")}>
        <h3>Plan Pricing</h3><p>Configure prices and module options here. Appointment limits are managed separately in Plan Type Benefits and apply to every option of that type.</p>
        <div className="sa-subscription-form-grid">
          <div className="sa-form-field"><label htmlFor="pricing-type">Plan type</label><select id="pricing-type" disabled={savingPlan} value={pricing.planType} onChange={(event) => setPricing({ ...pricing, planType: event.target.value })}>{SUBSCRIPTION_PLAN_TYPES.map((type) => <option key={type} value={type}>{type}</option>)}</select></div>
          <div className="sa-form-field"><label htmlFor="pricing-lab">Lab access</label><select id="pricing-lab" disabled={savingPlan} value={pricing.includesLab} onChange={(event) => setPricing({ ...pricing, includesLab: event.target.value })}><option value="false">Without Lab</option><option value="true">With Lab</option></select></div>
          <div className="sa-form-field"><label htmlFor="pricing-pharmacy">Pharmacy access</label><select id="pricing-pharmacy" disabled={savingPlan} value={pricing.includesPharmacy} onChange={(event) => setPricing({ ...pricing, includesPharmacy: event.target.value })}><option value="false">Without Pharmacy</option><option value="true">With Pharmacy</option></select></div>
          <div className="sa-form-field"><label htmlFor="pricing-cycle">Billing cycle</label><select id="pricing-cycle" disabled={savingPlan} value={pricing.months} onChange={(event) => setPricing({ ...pricing, months: event.target.value })}>{BILLING_CYCLES.map((cycle) => <option key={cycle.months} value={cycle.months}>{cycle.label}</option>)}</select></div>
          {[["maxBranches", "Maximum branches"]].map(([key, label]) => <div className="sa-form-field" key={key}><label htmlFor={key}>{label}</label><input id={key} type="number" min="1" step="1" required disabled={savingPlan} value={pricing[key]} onChange={(event) => setPricing({ ...pricing, [key]: event.target.value })} /></div>)}
          <div className="sa-form-field"><label htmlFor="plan-benefits">Plan benefits (one per line)</label><textarea id="plan-benefits" rows={5} disabled={savingPlan} value={pricing.benefits} onChange={(event) => setPricing({ ...pricing, benefits: event.target.value })} /></div>
          <div className="sa-form-field"><label htmlFor="pricing-amount">Price</label><input id="pricing-amount" disabled={savingPlan} type="number" required min="0" step="0.01" value={pricing.price} onChange={(event) => setPricing({ ...pricing, price: event.target.value })} /></div>
        </div>
        <div className="sa-subscription-actions"><button className="sa-btn sa-btn-primary" disabled={loading || saving || savingPlan || Boolean(savingType)}>{savingPlan ? "Saving..." : pricingPlan ? "Update Plan" : "Save Plan"}</button></div>
      </form>
      <section className="sa-subscription-table-section">
        <h3>Saved Plans</h3>
        <div className="sa-subscription-table-scroll sa-subscription-table-scroll--plans">
          <DataTable columns={[
            { key: "name", label: "Plan", width: "minmax(220px, 1fr)" },
            { key: "planType", label: "Type", width: "150px" },
            { key: "includesLab", label: "Lab Access", width: "140px", render: (plan) => plan.includesLab ? "With Lab" : "Without Lab" },
            { key: "includesPharmacy", label: "Pharmacy Access", width: "160px", render: (plan) => plan.includesPharmacy ? "With Pharmacy" : "Without Pharmacy" },
            { key: "billingCycle", label: "Billing Cycle", width: "130px" },
            { key: "price", label: "Price", width: "130px", render: (plan) => formatIndianCurrency(plan.price) },
            { key: "maxBranches", label: "Branches", width: "100px", render: plan => plan.maxBranches ?? "Not configured" },
            { key: "benefits", label: "Benefits", width: "minmax(200px, 1fr)", render: plan => plan.benefits.length ? plan.benefits.join("; ") : "None" },
            { key: "isActive", label: "Status", width: "100px", render: (plan) => plan.isActive ? "Active" : "Inactive" },
          ]} rows={plans} loading={loading} emptyMessage="No plans saved." className="sa-table--subscription-plans" />
        </div>
      </section>

      <form className="sa-subscription-designer" onSubmit={saveSubscription} onInvalid={() => toast.error("Enter valid payment details.")}>
        <section className="sa-subscription-panel">
          <div className="sa-subscription-panel-head"><h3>Plan assignment</h3><span>{selectedPlan.id ? formatIndianCurrency(amount) : "-"}</span></div>
          <div className="sa-subscription-form-grid">
            <div className="sa-form-field"><label>Admin</label><select value={selectedEmail} onChange={(event) => setSelectedEmail(event.target.value)}>{admins.map((admin) => <option key={admin.email} value={admin.email}>{admin.name} - {admin.email}</option>)}</select></div>
            <div className="sa-form-field"><label htmlFor="assignment-type">Subscription type</label><select id="assignment-type" disabled={saving} value={form.includesLab} onChange={(event) => selectAssignment({ includesLab: event.target.value })}><option value="true">With Lab</option><option value="false">Without Lab</option></select></div>
            <div className="sa-form-field"><label htmlFor="assignment-cycle">Billing cycle</label><select id="assignment-cycle" disabled={saving} value={form.months} onChange={(event) => selectAssignment({ months: event.target.value })}>{BILLING_CYCLES.map((cycle) => <option key={cycle.months} value={cycle.months}>{cycle.label}</option>)}</select></div>
            <div className="sa-form-field"><label htmlFor="assignment-plan">Plan</label><select id="assignment-plan" disabled={saving} value={form.planId} onChange={(event) => setForm({ ...form, planId: event.target.value })}><option value="">Select saved plan</option>{assignmentPlans.map((plan) => <option key={plan.id} value={plan.id}>{plan.name} - {formatIndianCurrency(plan.price)}</option>)}</select></div>
            <div className="sa-form-field"><label htmlFor="assignment-amount">Subscription amount</label><input id="assignment-amount" value={selectedPlan.id ? formatIndianCurrency(amount) : ""} readOnly /></div>
            <div className="sa-form-field"><label htmlFor="assignment-paid">Paid amount</label><input id="assignment-paid" type="number" min="0" max={amount} step="0.01" disabled={saving || !selectedPlan.id} value={form.paidAmount ?? ""} onChange={(event) => setForm({ ...form, paidAmount: event.target.value })} /></div>
            <div className="sa-form-field"><label htmlFor="assignment-reference">Payment reference</label><input id="assignment-reference" maxLength={200} disabled={saving || !Number(form.paidAmount)} value={form.paymentReference ?? ""} onChange={(event) => setForm({ ...form, paymentReference: event.target.value })} /></div>
            <div className="sa-form-field"><label htmlFor="assignment-payment-date">Payment date</label><input id="assignment-payment-date" type="date" max={new Date().toISOString().slice(0, 10)} disabled={saving || !Number(form.paidAmount)} value={form.paymentDate ?? ""} onChange={(event) => setForm({ ...form, paymentDate: event.target.value })} /></div>
          </div>

          <p>Manual assignment is unavailable. Admins can purchase or renew a plan from their account.</p>
          <div className="sa-subscription-actions"><button className="sa-btn sa-btn-primary" disabled>Assign / Renew Plan</button></div>
        </section>

        <aside className="sa-subscription-summary">
          <h3>Clinic data</h3>
          <div className="sa-subscription-admin-card"><Building2 size={20} /><div><b>{selectedAdmin.assignedClinic || "Clinic pending"}</b><span>{selectedAdmin.name || "Admin"}</span><small>{selectedAdmin.hospitalId ? `HospitalId: ${selectedAdmin.hospitalId}` : "Clinic must be created by Admin"}</small></div></div>
          <div className="sa-subscription-summary-grid">
            <span><b>{selectedPlan.id ? (selectedPlan.includesLab ? "With Lab" : "Without Lab") : "-"}</b><small>Subscription type</small></span>
            <span><b>{selectedPlan.id ? formatIndianCurrency(selectedPlan.price) : "-"}</b><small>Plan amount</small></span>
            <span><b>{selectedPlan.billingCycle || "-"}</b><small>Billing cycle</small></span>
            <span><b>{form.months}</b><small>Months</small></span>
          </div>
        </aside>
      </form>

      </>}
    </div>
  );
}

export default Subscriptions;
