import React from "react";
import { MemoryRouter } from "react-router-dom";
import { render, screen, waitFor } from "@testing-library/react";
import Subscriptions from "./Subscriptions";
import { ToastProvider } from "../../../components/ToastProvider";
import * as superAdminApi from "../superAdminApi";
import * as subscriptionFlow from "../../../utils/subscriptionFlow";
import * as paymentApi from "../../../utils/paymentApi";

describe("SuperAdmin Subscriptions", () => {
  afterEach(() => jest.restoreAllMocks());

  test("does not call GET /api/users or plans endpoints when opened on ?tab=payments", async () => {
    const usersSpy = jest.spyOn(superAdminApi, "fetchUsers").mockResolvedValue([]);
    const adminsSpy = jest.spyOn(superAdminApi, "fetchAdmins").mockResolvedValue([]);
    const plansSpy = jest.spyOn(subscriptionFlow, "fetchAdminSubscriptionPlans").mockResolvedValue([]);
    const subsSpy = jest.spyOn(subscriptionFlow, "fetchAdminSubscriptions").mockResolvedValue([]);
    jest.spyOn(paymentApi, "fetchCmsMerchantSettings").mockResolvedValue({
      exists: true,
      provider: "Cashfree",
      merchantName: "CMS Owner",
      mode: "Test",
      isEnabled: true,
      credentialConfigured: true,
      isCredentialVerified: true,
    });

    render(
      <MemoryRouter initialEntries={["/superadmin/subscriptions?tab=payments"]}>
        <ToastProvider>
          <Subscriptions />
        </ToastProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Saved merchant payment settings")).toBeInTheDocument();
    expect(usersSpy).not.toHaveBeenCalled();
    expect(adminsSpy).not.toHaveBeenCalled();
    expect(plansSpy).not.toHaveBeenCalled();
    expect(subsSpy).not.toHaveBeenCalled();
  });

  test("loads admins without calling /api/users on the Plans & subscriptions tab", async () => {
    const usersSpy = jest.spyOn(superAdminApi, "fetchUsers").mockResolvedValue([]);
    const adminsSpy = jest.spyOn(superAdminApi, "fetchAdmins").mockResolvedValue([
      { id: 2, name: "Admin", email: "saideepika0606@gmail.com", assignedClinic: "Default Clinic", hospitalId: 1, role: "Admin" },
    ]);
    jest.spyOn(subscriptionFlow, "fetchAdminSubscriptionPlans").mockResolvedValue([]);
    jest.spyOn(subscriptionFlow, "fetchAdminSubscriptions").mockResolvedValue([]);
    jest.spyOn(subscriptionFlow, "fetchSubscriptionRequests").mockResolvedValue([]);
    jest.spyOn(subscriptionFlow, "fetchPendingSubscriptionPayments").mockResolvedValue([]);
    jest.spyOn(subscriptionFlow, "fetchAdminDemoPurchases").mockRejectedValue(new Error("disabled"));

    render(
      <MemoryRouter initialEntries={["/superadmin/subscriptions"]}>
        <ToastProvider>
          <Subscriptions />
        </ToastProvider>
      </MemoryRouter>
    );

    await waitFor(() => expect(adminsSpy).toHaveBeenCalled());
    expect(usersSpy).not.toHaveBeenCalled();
  });
});
