import React from "react";
import { MemoryRouter } from "react-router-dom";
import { render, screen } from "@testing-library/react";
import AdminSubscription from "./AdminSubscription";
import { ToastProvider } from "../../../components/ToastProvider";
import * as subscriptionFlow from "../../../utils/subscriptionFlow";

describe("AdminSubscription", () => {
  afterEach(() => jest.restoreAllMocks());

  test("renders Scheduled Renewal details, shows Activated status in history, and explains checkout restriction", async () => {
    const myResponse = {
      active: true,
      hasSubscriptionHistory: true,
      hospitalId: 1,
      clinicId: 1,
      clinicName: "Default Clinic",
      adminName: "Admin",
      email: "saideepika0606@gmail.com",
      mobileNumber: "9000000001",
      subscriptionStatus: "Active",
      currentSubscription: {
        subscriptionId: 1,
        planId: 1,
        planName: "Premium Monthly",
        planType: "Premium",
        status: "Active",
        startDate: "2026-12-02T09:57:42Z",
        endDate: "2027-12-03T09:57:42Z",
        amount: 9999,
        includesCms: true,
        includesLab: true,
        includesPharmacy: true,
        maxBranches: 10,
        dailyAppointmentLimit: 500,
      },
      scheduledSubscription: {
        subscriptionId: 2,
        planId: 1,
        planName: "Premium Monthly",
        planType: "Premium",
        durationMonths: 1,
        status: "Active",
        startDate: "2027-12-03T09:57:42Z",
        endDate: "2028-01-03T09:57:42Z",
        amount: 9999,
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
      allowedActions: {
        purchase: false,
        renew: false,
        upgrade: false,
        resumePayment: false,
        checkPaymentStatus: false,
      },
    };

    jest.spyOn(subscriptionFlow, "fetchMySubscription").mockResolvedValue(
      subscriptionFlow.normalizeClinicSubscription(myResponse, [{ id: 1, name: "Premium Monthly", durationMonths: 1, price: 9999, includesLab: true, includesPharmacy: true, raw: {} }])
    );
    jest.spyOn(subscriptionFlow, "fetchSubscriptionHistory").mockResolvedValue([
      {
        purchaseId: 1,
        purchaseType: "Renewal",
        subscriptionPlanId: 1,
        planName: "Premium Monthly",
        amount: 9999,
        paymentMethod: "UPI",
        paymentStatus: "Paid",
        createdAt: "2026-12-08T05:45:38Z",
        paidAt: "2026-12-08T05:47:09Z",
        activatedAt: "2026-12-08T05:47:48Z",
      },
    ]);
    jest.spyOn(subscriptionFlow, "fetchSubscriptionPlans").mockResolvedValue([
      { id: 1, name: "Premium Monthly", planType: "Premium", durationMonths: 1, price: 9999, isActive: true, includesLab: true, includesPharmacy: true, raw: {} },
    ]);
    jest.spyOn(subscriptionFlow, "fetchSubscriptionPaymentMethods").mockResolvedValue({
      gatewayConfigured: true,
      methods: [{ code: "UPI", name: "UPI", enabled: true }],
    });
    jest.spyOn(subscriptionFlow, "fetchRenewalHistory").mockResolvedValue([
      {
        purchaseId: 1,
        subscriptionPlanId: 1,
        planName: "Premium Monthly",
        amount: 9999,
        paymentMethod: "UPI",
        paymentStatus: "Paid",
        transactionReference: "1483702989609357824",
        createdAt: "2026-12-08T05:45:38Z",
        paidAt: "2026-12-08T05:47:09Z",
        activatedAt: "2026-12-08T05:47:48Z",
      },
    ]);

    render(
      <MemoryRouter>
        <ToastProvider>
          <AdminSubscription />
        </ToastProvider>
      </MemoryRouter>
    );

    const scheduledRegion = await screen.findByRole("region", { name: "Scheduled renewal" });
    expect(scheduledRegion).toBeInTheDocument();
    expect(screen.getByText(/This active subscription term was provisioned without an online purchase record/i)).toBeInTheDocument();
    expect(screen.getByText(/A renewal is already scheduled/i)).toBeInTheDocument();
    expect(await screen.findByRole("button", { name: "Create checkout" })).toBeDisabled();
    expect(screen.getAllByText("Activated").length).toBeGreaterThanOrEqual(2);
    expect(screen.queryByRole("button", { name: "Activate" })).not.toBeInTheDocument();
    expect(screen.getAllByDisplayValue("1483702989609357824").length).toBe(1);
    expect(screen.getByText("1483702989609357824")).toBeInTheDocument();
  });
});
