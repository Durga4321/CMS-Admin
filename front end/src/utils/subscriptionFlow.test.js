import { mergeCurrentSubscriptionPayment, normalizeClinicSubscription, normalizeScheduledSubscription } from "./subscriptionFlow";

describe("normalizeClinicSubscription", () => {
  test("preserves root clinic and purchase details alongside nested current plan details", () => {
    const apiResponse = {
      active: true,
      hasSubscriptionHistory: true,
      allowedActions: { purchase: false, renew: true, upgrade: false },
      clinicName: "NRI Clinic",
      clinicId: 7,
      hospitalId: 7,
      adminName: "Preethi",
      email: "preethi@example.com",
      mobileNumber: "9876543210",
      address: "Hyderabad",
      paymentMethod: "Cashfree",
      recordSource: "Upgrade",
      currentSubscription: {
        subscriptionId: 4,
        planId: 23,
        planName: "Premium - With Lab - With Pharmacy - 6 Months",
        status: "Active",
        startDate: "2026-12-01T10:47:32Z",
        endDate: "2027-06-01T10:47:32Z",
        amount: 16001.25,
        durationMonths: 6,
        includesLab: true,
        includesPharmacy: true,
        maxBranches: 1,
        dailyAppointmentLimit: 1000,
      },
    };

    const result = normalizeClinicSubscription(apiResponse);

    expect(result).toMatchObject({
      clinicName: "NRI Clinic",
      clinicId: 7,
      hospitalId: 7,
      adminName: "Preethi",
      adminEmail: "preethi@example.com",
      email: "preethi@example.com",
      phone: "9876543210",
      address: "Hyderabad",
      paymentMethod: "Cashfree",
      source: "Upgrade",
      recordSource: "Upgrade",
      planId: 23,
      planName: "Premium - With Lab - With Pharmacy - 6 Months",
      status: "Active",
      amount: 16001.25,
      durationMonths: 6,
      currentSubscription: apiResponse.currentSubscription,
      allowedActions: apiResponse.allowedActions,
      hasSubscriptionHistory: true,
      raw: apiResponse,
    });
  });

  test("keeps missing display values empty for the existing dash fallback", () => {
    const result = normalizeClinicSubscription({ currentSubscription: { planId: 23, status: "Active" } });

    expect(result).toMatchObject({
      clinicName: "",
      adminName: "",
      adminEmail: "",
      phone: "",
      address: "",
      paymentMethod: "",
      source: "",
    });
  });

  test("reads payment details from nested payment and purchase objects", () => {
    const result = normalizeClinicSubscription({
      currentSubscription: {
        planId: 23,
        status: "Active",
        purchase: {
          paymentStatus: "Paid",
          paymentReference: "cf-order-123",
          paidAmount: 16001.25,
          payment: { paidAt: "2026-12-01T10:47:32Z" },
        },
      },
    });

    expect(result).toMatchObject({
      paidAmount: 16001.25,
      paymentStatus: "Paid",
      paymentReference: "cf-order-123",
      lastPaymentDate: "2026-12-01T10:47:32Z",
    });
  });

  test("uses payment data only from a history purchase linked to the current subscription", () => {
    const subscription = normalizeClinicSubscription({
      currentSubscription: { subscriptionId: 4, planId: 23, status: "Active" },
    });
    const history = [
      { subscriptionId: 3, paidAmount: 1200, paymentStatus: "Paid" },
      { subscriptionId: 4, paidAmount: 16001.25, paymentStatus: "Paid", transactionId: "cf-tx-4", paidAt: "2026-12-01T10:47:32Z" },
    ];

    const result = mergeCurrentSubscriptionPayment(subscription, history);

    expect(result).toMatchObject({
      paidAmount: 16001.25,
      paymentStatus: "Paid",
      paymentReference: "cf-tx-4",
      lastPaymentDate: "2026-12-01T10:47:32Z",
    });
  });

  test("normalizes scheduledSubscription directly from API fields", () => {
    const subscription = normalizeClinicSubscription({
      currentSubscription: { subscriptionId: 1, planId: 1, status: "Active" },
      scheduledSubscription: {
        subscriptionId: 2,
        planId: 1,
        planName: "Premium Monthly",
        planType: "Premium",
        durationMonths: 1,
        amount: 9999,
        startDate: "2027-12-03T09:57:42Z",
        endDate: "2028-01-03T09:57:42Z",
        includesCms: true,
        includesLab: true,
        includesPharmacy: true,
        maxBranches: 10,
        dailyAppointmentLimit: 500,
        purchaseId: 1,
        purchaseType: "Renewal",
        paymentMethod: "UPI",
        paidAmount: 9999,
        paymentStatus: "Paid",
        paymentReference: "1483702989609357824",
        lastPaymentDate: "2026-12-08T05:47:09Z",
      },
    });

    expect(normalizeScheduledSubscription(subscription)).toMatchObject({
      subscriptionId: 2,
      planId: 1,
      planName: "Premium Monthly",
      planType: "Premium",
      durationMonths: 1,
      billingCycle: "Monthly",
      amount: 9999,
      paidAmount: 9999,
      paymentStatus: "Paid",
      paymentReference: "1483702989609357824",
      paymentMethod: "UPI",
      recordSource: "Renewal",
      status: "Scheduled",
    });
  });

  test("falls back to deduplicated renewal/history purchase for scheduledSubscription when API omits payment fields", () => {
    const subscription = normalizeClinicSubscription({
      currentSubscription: { subscriptionId: 1, planId: 1, status: "Active" },
      scheduledSubscription: {
        subscriptionId: 2,
        planId: 1,
        planName: "Premium Monthly",
        planType: "Premium",
        amount: 9999,
        startDate: "2027-12-03T09:57:42Z",
        endDate: "2028-01-03T09:57:42Z",
      },
    });
    const renewals = [{
      id: 1,
      raw: {
        purchaseId: 1,
        subscriptionPlanId: 1,
        amount: 9999,
        paymentMethod: "UPI",
        paymentStatus: "Paid",
        transactionReference: "1483702989609357824",
        paidAt: "2026-12-08T05:47:09Z",
        activatedAt: "2026-12-08T05:47:48Z",
      },
    }];
    const history = [{
      purchaseId: 1,
      purchaseType: "Renewal",
      subscriptionPlanId: 1,
      amount: 9999,
      paymentMethod: "UPI",
      paymentStatus: "Paid",
      paidAt: "2026-12-08T05:47:09Z",
      activatedAt: "2026-12-08T05:47:48Z",
    }];
    const plans = [{ id: 1, name: "Premium Monthly", planType: "Premium", durationMonths: 1, price: 9999, raw: {} }];

    expect(normalizeScheduledSubscription(subscription, history, renewals, plans)).toMatchObject({
      subscriptionId: 2,
      durationMonths: 1,
      billingCycle: "Monthly",
      paidAmount: 9999,
      paymentStatus: "Paid",
      paymentReference: "1483702989609357824",
      paymentMethod: "UPI",
      lastPaymentDate: "2026-12-08T05:47:09Z",
      recordSource: "Renewal",
    });
  });
});
