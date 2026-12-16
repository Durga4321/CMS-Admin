import React from "react";
import { render, screen, waitFor } from "@testing-library/react";
import AdminSettings from "./AdminSettings";
import { useClinicInvoiceBranding } from "../../../utils/clinicBranding";

function SidebarBrandingConsumer() {
  const branding = useClinicInvoiceBranding({ clinicId: "1", clinicName: "City Clinic" });
  return <div data-testid="sidebar-branding">{branding.headerTitle}</div>;
}

describe("AdminSettings branding cache sync", () => {
  const originalFetch = global.fetch;

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    localStorage.setItem("adminToken", "admin-token");
    localStorage.setItem("adminRole", "Admin");
    localStorage.setItem("hospitalId", "1");
    localStorage.setItem("clinicName", "City Clinic");
  });

  afterEach(() => {
    global.fetch = originalFetch;
    jest.restoreAllMocks();
  });

  test("does not update external branding subscribers while rendering AdminSettings", async () => {
    const consoleErrorSpy = jest.spyOn(console, "error").mockImplementation(() => {});
    global.fetch = jest.fn(async (url) => {
      if (String(url).includes("/api/InvoiceSettings")) {
        return {
          ok: true,
          status: 200,
          headers: { get: () => "application/json" },
          text: async () =>
            JSON.stringify({
              id: 5,
              headerTitle: "Updated City Clinic",
              headerSubtitle: "Care Centre",
              accentColor: "#0f9d9d",
            }),
        };
      }
      return {
        ok: false,
        status: 404,
        headers: { get: () => "application/json" },
        text: async () => "",
      };
    });

    render(
      <React.StrictMode>
        <SidebarBrandingConsumer />
        <AdminSettings />
      </React.StrictMode>
    );

    await waitFor(() => {
      expect(screen.getByTestId("sidebar-branding")).toHaveTextContent("Updated City Clinic");
    });

    const renderUpdateErrors = consoleErrorSpy.mock.calls.filter((args) =>
      String(args[0] || "").includes("Cannot update a component")
    );
    expect(renderUpdateErrors).toHaveLength(0);
  });
});
