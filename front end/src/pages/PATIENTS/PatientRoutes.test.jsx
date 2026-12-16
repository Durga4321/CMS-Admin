import React from "react";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { PATIENT_PORTAL_OP_BILLS_KEY } from "../../utils/billingRevenue";
<<<<<<< Updated upstream
import { ToastProvider } from "../../components/ToastProvider";
import { findPatientBookingConflict, PatientAppointmentPayment, PatientBillsPage, PatientBookingWizardPage } from "./PatientRoutes";
import * as paymentApi from "../../utils/paymentApi";
=======
import { findPatientBookingConflict, PatientBillsPage } from "./PatientRoutes";
import PatientRoutes from "./PatientRoutes";
>>>>>>> Stashed changes

describe("findPatientBookingConflict", () => {
  it("blocks a new booking when the patient already has an active appointment", () => {
    const visits = [
      {
        id: "apt-1",
        status: "Scheduled",
        date: "2026-08-01",
        startTime: "10:00",
      },
    ];

    expect(findPatientBookingConflict(visits, "2026-08-02", "11:00")).toEqual(visits[0]);
  });
});

describe("Patient appointment rescheduling", () => {
  beforeEach(() => {
    localStorage.clear();
    global.fetch = jest.fn(async (url, options = {}) => {
      const requestUrl = new URL(String(url));
      const path = requestUrl.pathname;
      const response = (body) => ({ ok: true, json: async () => body });

      if (path.endsWith("/patient-portal/profile")) {
        return response({ id: 1, patientId: 1, firstName: "Ada" });
      }
      if (path.endsWith("/patient-portal/appointments")) {
        return response([{
          appointmentId: 41,
          appointmentNumber: "APT-41",
          branch: "Central",
          doctor: "Dr Example",
          status: "Scheduled",
          date: "2099-12-30",
          time: "09:00 AM",
        }]);
      }
      if (path.endsWith("/patient-portal/branches")) {
        return response([{ branchId: 5, branchName: "Central" }]);
      }
      if (path.endsWith("/patient-portal/doctors") && requestUrl.searchParams.has("branchId")) {
        return response([{ doctorId: 7, doctorName: "Dr Example" }]);
      }
      if (path.endsWith("/patient-portal/doctors/7/slots")) {
        return response([
          { start: "09:30 AM", status: "Available" },
          { start: "10:00 AM", status: "Booked" },
        ]);
      }
      if (path.endsWith("/patient-portal/appointments/41/reschedule") && options.method === "PUT") {
        return response({ message: "Appointment rescheduled successfully." });
      }
      return response([]);
    });
  });

  it("resolves the appointment IDs, requests branch-specific slots, and submits an available time", async () => {
    render(
      <MemoryRouter initialEntries={["/patient/appointments"]}>
        <Routes>
          <Route path="/patient/*" element={<PatientRoutes />} />
        </Routes>
      </MemoryRouter>
    );

    fireEvent.click(await screen.findByRole("button", { name: "Reschedule" }));
    fireEvent.change(screen.getByLabelText("Select new date"), {
      target: { value: "31-12-2099" },
    });

    const availableSlot = await screen.findByRole("button", { name: "09:30 AM" });
    expect(screen.queryByRole("button", { name: "10:00 AM" })).not.toBeInTheDocument();

    await waitFor(() => {
      const slotRequest = global.fetch.mock.calls.find(([url]) =>
        String(url).includes("/patient-portal/doctors/7/slots")
      );
      expect(slotRequest).toBeDefined();
      expect(new URL(String(slotRequest[0])).searchParams.get("branchId")).toBe("5");
    });

    fireEvent.click(availableSlot);
    fireEvent.click(screen.getByRole("button", { name: "Confirm Reschedule" }));

    await waitFor(() => {
      const rescheduleRequest = global.fetch.mock.calls.find(([url, options]) =>
        String(url).endsWith("/patient-portal/appointments/41/reschedule") &&
        options.method === "PUT"
      );
      expect(rescheduleRequest).toBeDefined();
      expect(JSON.parse(rescheduleRequest[1].body)).toEqual({
        date: "2099-12-31T00:00:00.000Z",
        startTime: "09:30 AM",
      });
    });
  });
});

describe("PatientBillsPage", () => {
  beforeEach(() => {
    localStorage.clear();
    global.fetch = jest.fn(() =>
      Promise.resolve({
        ok: true,
        json: () => Promise.resolve([]),
      })
    );
  });

  it("renders a download invoice action for the latest bill", async () => {
    render(
      <MemoryRouter>
        <PatientBillsPage
          bills={[
            {
              id: "bill-1",
              patientId: "p-1",
              invoiceNumber: "INV-1001",
              patientName: "Ada Lovelace",
              totalAmount: 1200,
              status: "Pending",
            },
          ]}
          patient={{ id: "p-1", patientName: "Ada Lovelace" }}
          visits={[]}
        />
      </MemoryRouter>
    );

    expect(await screen.findByRole("button", { name: /^download$/i })).toBeInTheDocument();
  });

  it("shows diagnostic bills saved from the reception billing flow", async () => {
    localStorage.setItem(
      PATIENT_PORTAL_OP_BILLS_KEY,
      JSON.stringify([
        {
          id: "diag-1",
          invoiceNo: "DT-1101",
          invoiceType: "diagnostic",
          billingType: "Lab",
          serviceType: "Diagnostic Billing",
          patientId: "p-1",
          patientName: "Ada Lovelace",
          totalAmount: 1500,
          status: "Paid",
          createdAt: "2026-08-01T10:00:00.000Z",
        },
      ])
    );

    render(
      <MemoryRouter>
        <PatientBillsPage
          bills={[]}
          patient={{ id: "p-1", patientName: "Ada Lovelace" }}
          visits={[]}
        />
      </MemoryRouter>
    );

    expect(await screen.findByText("DT-1101")).toBeInTheDocument();
  });

  it("shows OP bills only for the authenticated patient", async () => {
    localStorage.setItem("patientId", "p-1");

    render(
      <MemoryRouter>
        <PatientBillsPage
          bills={[
            { id: "op-mine", patientId: "p-1", invoiceNumber: "OP-MINE", totalAmount: 500 },
            { id: "op-other", patientId: "p-2", invoiceNumber: "OP-OTHER", totalAmount: 700 },
          ]}
          patient={{ id: "p-1", patientName: "Ada Lovelace" }}
          visits={[]}
        />
      </MemoryRouter>
    );

    expect(await screen.findByText("OP-MINE")).toBeInTheDocument();
    expect(screen.queryByText("OP-OTHER")).not.toBeInTheDocument();
  });

  it('sends only documented payment fields and keeps an unconfirmed invoice pending', async () => {
    global.fetch.mockImplementation(async (url, options = {}) => {
      if (options.method === 'POST') return { ok: true, json: async () => ({ success: true }) };
      if (String(url).endsWith('/patient-portal/bills/123')) return {
        ok: true, json: async () => ({ id: 123, patientId: 'p-1', paymentStatus: 'Pending', totalAmount: 500 }),
      };
      return { ok: true, json: async () => [] };
    });
    render(<MemoryRouter><PatientBillsPage
      bills={[{ id: 123, patientId: 'p-1', invoiceNumber: 'OP-123', totalAmount: 500, status: 'Pending' }]}
      patient={{ id: 'p-1', patientName: 'Ada Lovelace' }} visits={[]}
    /></MemoryRouter>);
    fireEvent.click(await screen.findByRole('button', { name: /^pay$/i }));
    await waitFor(() => expect(global.fetch.mock.calls.some(([url, options]) =>
      String(url).endsWith('/patient-portal/bills/123') && options?.cache === 'no-store'
    )).toBe(true));
    const [, options] = global.fetch.mock.calls.find(([, options]) => options?.method === 'POST');
    expect(JSON.parse(options.body)).toEqual({ amount: 500, paymentMode: 'UPI' });
    await waitFor(() => expect(screen.getByRole('button', { name: /^pay$/i })).toBeEnabled());
    expect(screen.getByText(/pending.*₹500/i)).toBeInTheDocument();
  });
});

describe("PatientBookingWizardPage", () => {
  beforeEach(() => {
    localStorage.clear();
  });

  it("displays resolved branch address from structured fields or clinicAddress fallback instead of Location details unavailable", async () => {
    global.fetch = jest.fn(async (url) => {
      if (String(url).includes("/patient-portal/branches")) {
        return {
          ok: true,
          json: async () => [
            {
              branchId: 1,
              branchName: "Main Branch",
              address: null,
              city: "Guntur",
              state: "Andhra Pradesh",
              postalCode: "522006",
            },
            {
              branchId: 2,
              branchName: "City Annex",
              address: null,
              clinicAddress: "1-12, Main Road, Vizianagaram",
            },
          ],
        };
      }
      return { ok: true, json: async () => [] };
    });

    render(
      <MemoryRouter>
        <ToastProvider>
          <PatientBookingWizardPage patient={{ id: 3012, name: "Deepika Sai" }} visits={[]} />
        </ToastProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Guntur, Andhra Pradesh, 522006")).toBeInTheDocument();
    expect(screen.getByText("1-12, Main Road, Vizianagaram")).toBeInTheDocument();
    expect(screen.queryByText("Location details unavailable")).not.toBeInTheDocument();
  });
});

describe("PatientBillsPage API endpoints", () => {
  afterEach(() => {
    jest.restoreAllMocks();
  });

  it("loads patient bills using patient-portal endpoints and never calls staff-only Billing/op, Billing/lab, or Billing/pharmacy", async () => {
    localStorage.setItem("patientId", "3012");
    global.fetch = jest.fn(async (url) => {
      const text = String(url);
      if (text.includes("/api/Billing/op") || text.includes("/api/Billing/lab") || text.includes("/api/Billing/pharmacy")) {
        return { ok: false, status: 403, json: async () => ({ message: "Forbidden" }) };
      }
      if (text.includes("/api/patient-portal/bills")) {
        return {
          ok: true,
          json: async () => [
            { billId: 5017, billNumber: "BILL-5017", patientId: 3012, billingType: "OP", totalAmount: 500, status: "Pending" },
          ],
        };
      }
      return { ok: true, json: async () => [] };
    });

    render(
      <MemoryRouter>
        <ToastProvider>
          <PatientBillsPage bills={[]} patient={{ id: 3012, name: "Deepika Sai" }} visits={[]} />
        </ToastProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("BILL-5017")).toBeInTheDocument();
    const calledUrls = global.fetch.mock.calls.map(([url]) => String(url));
    expect(calledUrls.some((url) => url.includes("/api/patient-portal/bills"))).toBe(true);
    expect(calledUrls.some((url) => /\/api\/Billing\/(op|lab|pharmacy)/i.test(url))).toBe(false);
  });
});

describe("PatientAppointmentPayment", () => {
  beforeEach(() => {
    if (!globalThis.crypto) globalThis.crypto = {};
    if (!globalThis.crypto.randomUUID) {
      globalThis.crypto.randomUUID = () => "44444444-4444-4444-8444-444444444444";
    }
  });

  afterEach(() => {
    jest.restoreAllMocks();
    sessionStorage.clear();
  });

  it("shows Pay online without Refresh payment status and auto-updates status after payment completion", async () => {
    let verifiedOnGateway = false;
    const onRefresh = jest.fn().mockResolvedValue(undefined);
    jest.spyOn(paymentApi, "fetchPatientAppointmentPaymentStatus").mockImplementation(async () => {
      if (!verifiedOnGateway) {
        return {
          appointmentId: 4016,
          appointmentStatus: "Pending",
          paymentStatus: "Pending",
          outstandingAmount: 500,
          mode: "Test",
          hasConfirmedCashfreeAllocation: false,
          isAllocated: false,
          allocationStatus: "Pending",
          paymentAttempts: [{ id: 12, status: "Pending", localOrderId: "ord-4016" }],
        };
      }
      return {
        appointmentId: 4016,
        appointmentStatus: "Confirmed",
        paymentStatus: "Paid",
        outstandingAmount: 0,
        mode: "Test",
        hasConfirmedCashfreeAllocation: true,
        isAllocated: true,
        allocationStatus: "Allocated",
        statusSource: "GatewayVerified",
        paymentAttempts: [{ id: 12, status: "Captured", localOrderId: "ord-4016", paymentConfirmed: true }],
      };
    });
    jest.spyOn(paymentApi, "createPatientAppointmentPaymentOrder").mockResolvedValue({
      localOrderId: "ord-4016",
      paymentSessionId: "session_test",
      mode: "Test",
    });
    const verifySpy = jest.spyOn(paymentApi, "verifyPatientAppointmentPayment").mockImplementation(async () => {
      verifiedOnGateway = true;
      return {
        appointmentId: 4016,
        appointmentStatus: "Confirmed",
        paymentStatus: "Paid",
        outstandingAmount: 0,
        mode: "Test",
        hasConfirmedCashfreeAllocation: true,
        isAllocated: true,
        allocationStatus: "Allocated",
        statusSource: "GatewayVerified",
      };
    });
    jest.spyOn(paymentApi, "runVerifiedCheckout").mockImplementation(async ({ verify }) => verify({}));

    render(<PatientAppointmentPayment appointmentId={4016} onRefresh={onRefresh} />);

    const payButton = await screen.findByRole("button", { name: "Pay online" });
    expect(screen.queryByRole("button", { name: /Refresh payment status/i })).not.toBeInTheDocument();

    fireEvent.click(payButton);

    await waitFor(() => {
      expect(verifySpy).toHaveBeenCalledWith(4016, { localOrderId: "ord-4016" });
    });
    expect(await screen.findByText("Payment confirmed")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Paid" })).toBeDisabled();
    await waitFor(() => expect(onRefresh).toHaveBeenCalledTimes(1));
  });

  it("auto-updates payment status on initial mount when gateway payment was already captured and reconciled", async () => {
    const onRefresh = jest.fn().mockResolvedValue(undefined);
    jest.spyOn(paymentApi, "fetchPatientAppointmentPaymentStatus").mockResolvedValue({
      appointmentId: 4016,
      appointmentStatus: "Confirmed",
      paymentStatus: "Paid",
      outstandingAmount: 0,
      mode: "Test",
      hasConfirmedCashfreeAllocation: true,
      isAllocated: true,
      allocationStatus: "Allocated",
      statusSource: "GatewayVerified",
    });

    render(<PatientAppointmentPayment appointmentId={4016} onRefresh={onRefresh} />);

    expect(await screen.findByText("Payment confirmed")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Paid" })).toBeDisabled();
    expect(screen.queryByRole("button", { name: /Refresh payment status/i })).not.toBeInTheDocument();
    await waitFor(() => expect(onRefresh).toHaveBeenCalledTimes(1));
  });
});
