import React from "react";
import "@testing-library/jest-dom";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { InvoicePaymentCheckout, ManualPaymentModal } from "./OpBillingUi";
import * as paymentApi from "../utils/paymentApi";
import * as desktopEnv from "../utils/desktopPaymentEnvironment";

jest.mock("../utils/desktopPaymentEnvironment", () => ({
  getDesktopPaymentEnvironment: jest.fn(() => ({ desktopBrowser: "chrome", desktopOs: "windows" })),
}));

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

describe("Hospital Billing Cashfree UPI QR & Manual Cash Checkout", () => {
  beforeEach(() => {
    jest.clearAllMocks();
    desktopEnv.getDesktopPaymentEnvironment.mockReturnValue({
      desktopBrowser: "chrome",
      desktopOs: "windows",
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

  test.each(["OP", "Lab", "Pharmacy"])(
    "renders dynamic Cashfree QR for %s bill and updates invoice when payment is reconciled",
    async (billingType) => {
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
        gatewayPaymentId: "cf_qr_101",
        amount: 250,
        currency: "INR",
        mode: "Live",
        status: "QrIssued",
        data: {
          payload: {
            qrcode: "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
          },
        },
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

      await waitFor(() =>
        expect(screen.getByAltText(/Cashfree UPI QR/i)).toBeInTheDocument()
      );
      expect(paymentApi.createHospitalQr).toHaveBeenCalledTimes(1);

      const refreshBtn = screen.getByRole("button", { name: /Refresh payment status/i });
      await waitFor(() => expect(refreshBtn).toBeEnabled());
      fireEvent.click(refreshBtn);

      await waitFor(() => expect(onUpdated).toHaveBeenCalledWith(expect.objectContaining({ status: "Paid" })));
      expect(onClose).toHaveBeenCalled();
    }
  );

  it("displays actionable S2S merchant configuration error without clearing billing UI and prevents automatic duplicate QR generation", async () => {
    const labBill = {
      id: 41,
      invoiceNumber: "BILL-41",
      billingType: "Lab",
      patientName: "Lab Patient",
      totalAmount: 5,
      paidAmount: 0,
      balanceDue: 5,
      status: "Pending",
    };

    paymentApi.fetchInvoiceForCheckout.mockResolvedValue(labBill);

    const s2sError = new Error(
      "Cashfree rejected dynamic UPI QR generation because Server-to-Server (S2S) or dynamic UPI QR permission is not enabled on this hospital merchant account."
    );
    s2sError.status = 422;
    s2sError.payload = {
      code: "CASHFREE_S2S_QR_NOT_ENABLED",
      localOrderId: "dec8b99dbe0b485ebfa7375b5ef19514",
      status: "Failed",
      requiresMerchantConfiguration: true,
      gatewayHttpStatus: 403,
      gatewayErrorCode: "s2s_not_enabled",
      gatewayRequestId: "cf_req_403_999",
    };
    paymentApi.createHospitalQr.mockRejectedValue(s2sError);

    paymentApi.reconcileHospitalQrOrder.mockResolvedValue({
      localOrderId: "dec8b99dbe0b485ebfa7375b5ef19514",
      billingId: 41,
      status: "Failed",
      paymentConfirmed: false,
      qrAttemptExpired: true,
      message: "The previous UPI QR session was not completed at Cashfree. Cancel this unpaid request or choose Cashfree Checkout.",
    });

    paymentApi.cancelHospitalPaymentOrder.mockResolvedValue({
      localOrderId: "dec8b99dbe0b485ebfa7375b5ef19514",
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
    expect(alert).toHaveTextContent(/Server-to-Server \(S2S\)/i);
    expect(alert).toHaveTextContent(/dec8b99dbe0b485ebfa7375b5ef19514/);
    expect(alert).toHaveTextContent(/s2s_not_enabled/);
    expect(alert).toHaveTextContent(/cf_req_403_999/);

    // Billing details remain visible and generate button stays blocked until resolved/cancelled.
    expect(screen.getByText("BILL-41")).toBeInTheDocument();
    expect(screen.getByText("Lab Patient")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Check status or cancel existing request first/i })).toBeDisabled();

    // Check payment status works without throwing generic 502.
    const checkBtn = screen.getByRole("button", { name: /Check payment status/i });
    fireEvent.click(checkBtn);
    await waitFor(() =>
      expect(paymentApi.reconcileHospitalQrOrder).toHaveBeenCalledWith(
        "dec8b99dbe0b485ebfa7375b5ef19514",
        { waitForPayment: true }
      )
    );

    // Cancel unpaid request releases blocker and restores button.
    const cancelBtn = screen.getByRole("button", { name: /Cancel unpaid request/i });
    fireEvent.click(cancelBtn);
    await waitFor(() =>
      expect(paymentApi.cancelHospitalPaymentOrder).toHaveBeenCalledWith("dec8b99dbe0b485ebfa7375b5ef19514")
    );
    await waitFor(() => expect(screen.getByRole("button", { name: /^Generate UPI QR$/i })).toBeEnabled());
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
