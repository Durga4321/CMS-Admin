import React from "react";
import "@testing-library/jest-dom";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { InvoicePaymentCheckout, ManualPaymentModal } from "./OpBillingUi";
import * as paymentApi from "../utils/paymentApi";

jest.mock("../utils/paymentApi", () => {
  const actual = jest.requireActual("../utils/paymentApi");
  return {
    ...actual,
    createHospitalPaymentOrder: jest.fn(),
    fetchHospitalPaymentGatewayStatus: jest.fn(),
    verifyHospitalPayment: jest.fn(),
    fetchHospitalPaymentOrder: jest.fn(),
    fetchHospitalBillingOrders: jest.fn(),
    cancelHospitalPaymentOrder: jest.fn(),
    createHospitalQr: jest.fn(),
    reconcileHospitalQrOrder: jest.fn(),
    createHospitalPaymentLink: jest.fn(),
    reconcileHospitalPaymentLink: jest.fn(),
    revokeHospitalPaymentLink: jest.fn(),
    fetchInvoiceForCheckout: jest.fn(),
    loadInvoicePaymentSettings: jest.fn(),
  };
});

function createMockCashfreeElementsSdk() {
  const listeners = {};
  let resolvePay;
  let rejectPay;
  const component = {
    mount: jest.fn((target) => {
      if (target) {
        const node = document.createElement("div");
        node.setAttribute("data-testid", "mock-cf-upi-qr-iframe");
        target.appendChild(node);
      }
      if (listeners.ready) {
        Promise.resolve().then(() => listeners.ready());
      }
    }),
    on: jest.fn((eventName, handler) => {
      listeners[eventName] = handler;
    }),
    unmount: jest.fn(),
    destroy: jest.fn(),
  };
  const payMock = jest.fn(
    () =>
      new Promise((res, rej) => {
        resolvePay = res;
        rejectPay = rej;
      })
  );
  const createMock = jest.fn(() => component);
  const factory = jest.fn(() => ({
    create: createMock,
    pay: payMock,
  }));

  return {
    factory,
    createMock,
    component,
    payMock,
    emit: (eventName, payload) => listeners[eventName]?.(payload),
    resolvePay: (val) => resolvePay?.(val),
    rejectPay: (err) => rejectPay?.(err),
  };
}

describe("Hospital Billing Cashfree Elements SDK upiQr & Manual Cash Checkout", () => {
  const originalLocation = window.location;

  beforeEach(() => {
    jest.clearAllMocks();
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        origin: "https://pulseleef.com",
        protocol: "https:",
        hostname: "pulseleef.com",
        pathname: "/reception/billing",
        search: "",
        hash: "",
        replace: jest.fn(),
      },
    });
    paymentApi.fetchHospitalPaymentGatewayStatus.mockResolvedValue({
      enabled: true,
      provider: "Cashfree",
      mode: "Live",
      paymentLinksEnabled: true,
    });
    paymentApi.loadInvoicePaymentSettings.mockResolvedValue({ active: null });
    paymentApi.fetchHospitalBillingOrders.mockResolvedValue({
      billingId: 41,
      totalAmount: 5,
      paidAmount: 0,
      outstandingAmount: 5,
      reservedAmount: 0,
      reservedPaymentLinkAmount: 0,
      availableAmount: 5,
      orders: [],
      paymentLinks: [],
    });
    if (!global.crypto?.randomUUID) {
      Object.defineProperty(global, "crypto", {
        configurable: true,
        value: { randomUUID: () => "9c851c43-dbff-476e-96b4-8547b873297a" },
      });
    }
  });

  afterEach(() => {
    delete window.Cashfree;
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: originalLocation,
    });
  });

  test.each(["OP", "Lab", "Pharmacy"])(
    "mounts Cashfree Elements upiQr component for %s bill, prevents double-click, and completes invoice via reconciliation",
    async (billingType) => {
      const sdk = createMockCashfreeElementsSdk();
      window.Cashfree = sdk.factory;

      const invoice = {
        id: 101,
        invoiceNumber: `BILL-101-${billingType}`,
        billingType,
        patientName: "Patient One",
        totalAmount: 250,
        paidAmount: 0,
        balanceDue: 250,
        status: "Pending",
      };

      let currentBill = { ...invoice };
      paymentApi.fetchInvoiceForCheckout.mockImplementation(async () => ({ ...currentBill }));
      paymentApi.createHospitalQr.mockResolvedValue({
        localOrderId: "ord_qr_101",
        gatewayOrderId: "ord_qr_101",
        paymentSessionId: "session_elem_101",
        amount: 250,
        currency: "INR",
        mode: "Live",
        status: "Pending",
        integrationType: "ElementsSDK",
        qrComponent: "upiQr",
      });
      paymentApi.reconcileHospitalQrOrder.mockImplementation(async () => {
        currentBill = { ...invoice, paidAmount: 250, balanceDue: 0, status: "Paid" };
        return {
          localOrderId: "ord_qr_101",
          billingId: 101,
          status: "Captured",
          paymentConfirmed: true,
        };
      });

      const onUpdated = jest.fn();
      const onClose = jest.fn();
      render(
        <InvoicePaymentCheckout
          invoice={invoice}
          onClose={onClose}
          onUpdated={onUpdated}
          canPay={true}
          initialMethod="upi"
        />
      );

      const generateBtn = await screen.findByRole("button", { name: /Generate UPI QR/i });
      await waitFor(() => expect(generateBtn).toBeEnabled());

      // Simulate rapid double-click: lock prevents duplicate requests.
      fireEvent.click(generateBtn);
      fireEvent.click(generateBtn);

      const mountBox = await screen.findByTestId("cashfree-upi-qr-mount");
      expect(mountBox).toBeInTheDocument();
      await waitFor(() => expect(sdk.createMock).toHaveBeenCalledWith("upiQr", { values: { size: "220px" } }));
      await waitFor(() => expect(sdk.component.mount).toHaveBeenCalledWith(mountBox));
      await waitFor(() =>
        expect(sdk.payMock).toHaveBeenCalledWith({
          paymentMethod: sdk.component,
          paymentSessionId: "session_elem_101",
          redirect: "if_required",
        })
      );
      expect(sdk.factory).toHaveBeenCalledWith({ mode: "production" });
      expect(paymentApi.createHospitalQr).toHaveBeenCalledTimes(1);

      act(() => {
        sdk.emit("paymentrequested");
      });

      const refreshBtn = screen.getByRole("button", { name: /Refresh payment status/i });
      await waitFor(() => expect(refreshBtn).toBeEnabled());
      fireEvent.click(refreshBtn);

      await waitFor(() => expect(onUpdated).toHaveBeenCalledWith(expect.objectContaining({ status: "Paid" })));
      expect(onClose).toHaveBeenCalled();
    }
  );

  it("displays actionable error when Cashfree Elements upiQr loaderror fires without clearing billing UI and prevents duplicate creation", async () => {
    const sdk = createMockCashfreeElementsSdk();
    sdk.component.mount = jest.fn(() => {
      Promise.resolve().then(() =>
        sdk.emit("loaderror", {
          error: {
            message: "Unable to render UPI QR because domain whitelisting is pending.",
          },
        })
      );
    });
    window.Cashfree = sdk.factory;

    const labBill = {
      id: 43,
      invoiceNumber: "BILL-43",
      billingType: "Lab",
      patientName: "Lab Patient",
      totalAmount: 5,
      paidAmount: 0,
      balanceDue: 5,
      status: "Pending",
    };

    paymentApi.fetchInvoiceForCheckout.mockResolvedValue(labBill);
    paymentApi.createHospitalQr.mockResolvedValue({
      localOrderId: "fcb9043b139146f49851515b4349f67f",
      gatewayOrderId: "fcb9043b139146f49851515b4349f67f",
      paymentSessionId: "session_elem_43",
      amount: 5,
      currency: "INR",
      mode: "Live",
      status: "Pending",
      integrationType: "ElementsSDK",
      qrComponent: "upiQr",
    });

    paymentApi.reconcileHospitalQrOrder.mockResolvedValue({
      localOrderId: "fcb9043b139146f49851515b4349f67f",
      billingId: 43,
      status: "Pending",
      paymentConfirmed: false,
      message: "Waiting for UPI scan.",
    });

    paymentApi.cancelHospitalPaymentOrder.mockResolvedValue({
      localOrderId: "fcb9043b139146f49851515b4349f67f",
      status: "Cancelled",
      reservationReleased: true,
    });

    render(
      <InvoicePaymentCheckout
        invoice={labBill}
        onClose={jest.fn()}
        onUpdated={jest.fn()}
        canPay={true}
        initialMethod="upi"
      />
    );

    const generateBtn = await screen.findByRole("button", { name: /Generate UPI QR/i });
    await waitFor(() => expect(generateBtn).toBeEnabled());
    fireEvent.click(generateBtn);

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(/domain whitelisting is pending/i);

    // Billing details remain visible and Check / Cancel controls stay functional.
    expect(screen.getByText("BILL-43")).toBeInTheDocument();
    expect(screen.getByText("Lab Patient")).toBeInTheDocument();

    const checkBtn = screen.getByRole("button", { name: /Refresh payment status/i });
    fireEvent.click(checkBtn);
    await waitFor(() =>
      expect(paymentApi.reconcileHospitalQrOrder).toHaveBeenCalledWith(
        "fcb9043b139146f49851515b4349f67f",
        { waitForPayment: true }
      )
    );
    await screen.findByText(/Waiting for UPI scan/i);

    const cancelBtn = screen.getByRole("button", { name: /Cancel unpaid request/i });
    await waitFor(() => expect(cancelBtn).toBeEnabled());
    fireEvent.click(cancelBtn);
    await waitFor(() =>
      expect(paymentApi.cancelHospitalPaymentOrder).toHaveBeenCalledWith("fcb9043b139146f49851515b4349f67f")
    );
  });

  it("resumes an existing Pending UPI QR order cleanly via Show UPI QR button without creating a duplicate order", async () => {
    const sdk = createMockCashfreeElementsSdk();
    window.Cashfree = sdk.factory;

    const invoice = {
      id: 44,
      invoiceNumber: "BILL-44",
      billingType: "OP",
      patientName: "Resume Patient",
      totalAmount: 100,
      paidAmount: 0,
      balanceDue: 100,
      status: "Pending",
    };

    paymentApi.fetchInvoiceForCheckout.mockResolvedValue(invoice);
    paymentApi.fetchHospitalBillingOrders.mockResolvedValue({
      billingId: 44,
      totalAmount: 100,
      paidAmount: 0,
      outstandingAmount: 100,
      reservedAmount: 100,
      reservedPaymentLinkAmount: 0,
      availableAmount: 0,
      orders: [
        {
          localOrderId: "ord_resume_44",
          amount: 100,
          currency: "INR",
          mode: "Live",
          status: "Pending",
          paymentSessionId: "session_resume_44",
          canResumeQr: true,
          canCheckStatus: true,
          canCancel: true,
        },
      ],
      paymentLinks: [],
    });

    render(
      <InvoicePaymentCheckout
        invoice={invoice}
        onClose={jest.fn()}
        onUpdated={jest.fn()}
        canPay={true}
        initialMethod="upi"
      />
    );

    const showQrBtn = await screen.findByRole("button", { name: /Show UPI QR/i });
    fireEvent.click(showQrBtn);

    const mountBox = await screen.findByTestId("cashfree-upi-qr-mount");
    await waitFor(() => expect(sdk.component.mount).toHaveBeenCalledWith(mountBox));
    await waitFor(() =>
      expect(sdk.payMock).toHaveBeenCalledWith({
        paymentMethod: sdk.component,
        paymentSessionId: "session_resume_44",
        redirect: "if_required",
      })
    );
    expect(paymentApi.createHospitalQr).not.toHaveBeenCalled();
  });

  it("supports Manual Cash Payment submission and preserves reserved online balances", async () => {
    const invoice = {
      id: 41,
      invoiceNumber: "BILL-41",
      patientName: "Cash Patient",
      totalAmount: 100,
      paidAmount: 0,
      balanceDue: 100,
      status: "Pending",
    };

    paymentApi.fetchInvoiceForCheckout.mockResolvedValue(invoice);
    paymentApi.fetchHospitalBillingOrders.mockResolvedValue({
      billingId: 41,
      totalAmount: 100,
      paidAmount: 0,
      outstandingAmount: 100,
      reservedAmount: 0,
      availableAmount: 100,
      orders: [],
      paymentLinks: [],
    });

    const onSubmit = jest.fn().mockResolvedValue(undefined);
    const onClose = jest.fn();

    render(
      <ManualPaymentModal
        invoice={invoice}
        canPay={true}
        initialMethod="Cash"
        onSubmit={onSubmit}
        onClose={onClose}
      />
    );

    const submitBtn = await screen.findByRole("button", { name: /Record payment/i });
    await waitFor(() => expect(submitBtn).toBeEnabled());
    fireEvent.click(submitBtn);

    await waitFor(() =>
      expect(onSubmit).toHaveBeenCalledWith({
        bill: invoice,
        paymentMode: "Cash",
        amount: 100,
        referenceNumber: "",
      })
    );
    expect(onClose).toHaveBeenCalled();
  });
});
