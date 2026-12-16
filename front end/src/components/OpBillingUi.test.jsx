import React from 'react';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { InvoicePaymentCheckout, ManualPaymentModal } from './OpBillingUi';
import { PaymentStatusBadge } from './PaymentStatus';
import * as api from '../utils/paymentApi';

const mockDesktopNavigator = () => {
  jest.spyOn(window.navigator, 'userAgent', 'get').mockReturnValue(
    'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36'
  );
  jest.spyOn(window.navigator, 'platform', 'get').mockReturnValue('Win32');
};

const captureQrPollInterval = () => {
  const realSetInterval = global.setInterval;
  const realClearInterval = global.clearInterval;
  const state = { callback: null };
  jest.spyOn(global, 'setInterval').mockImplementation((fn, ms, ...args) => {
    if (ms === 3000) {
      state.callback = fn;
      return 9999;
    }
    return realSetInterval(fn, ms, ...args);
  });
  jest.spyOn(global, 'clearInterval').mockImplementation((id) => {
    if (id === 9999) {
      state.callback = null;
      return undefined;
    }
    return realClearInterval(id);
  });
  return () => state.callback;
};

describe('OpBillingUi InvoicePaymentCheckout', () => {
  beforeEach(() => {
    if (!globalThis.crypto) globalThis.crypto = {};
    if (!globalThis.crypto.randomUUID) {
      globalThis.crypto.randomUUID = () => '11111111-1111-4111-8111-111111111111';
    }
  });

  afterEach(() => {
    jest.restoreAllMocks();
  });

  test('desktopQrClientContext normalizes browser and OS for Cashfree QR API', () => {
    expect(api.desktopQrClientContext({
      userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36',
      platform: 'Win32',
    })).toEqual({ desktopBrowser: 'chrome', desktopOs: 'windows' });

    expect(api.desktopQrClientContext({
      userAgent: 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0',
      platform: 'MacIntel',
    })).toEqual({ desktopBrowser: 'edge', desktopOs: 'macos' });

    expect(api.desktopQrClientContext({
      userAgent: 'Mozilla/5.0 (X11; Linux x86_64; rv:132.0) Gecko/20100101 Firefox/132.0',
      platform: 'Linux x86_64',
    })).toEqual({ desktopBrowser: 'firefox', desktopOs: 'linux' });
  });

  test('suppresses Admin-only 403 instruction error and uses invoice clinic template fallback', async () => {
    const forbidden = Object.assign(new Error('Forbidden'), { status: 403 });
    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(forbidden);
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValueOnce({
      billingId: 8,
      reservedAmount: 0,
      availableAmount: 500,
      orders: [],
    });
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValueOnce({
      id: 8,
      invoiceNumber: 'BILL-8',
      patientName: 'Durga',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
      clinic: {
        invoiceTemplate: JSON.stringify({
          paymentInstructions: { upiId: 'clinic@upi', footerText: 'Clinic receipt footer' },
        }),
      },
    });

    render(<InvoicePaymentCheckout invoice={{ id: 8, invoiceNumber: 'BILL-8', totalAmount: 500, paidAmount: 0 }} />);

    expect(await screen.findByText('Merchant UPI reference: clinic@upi')).toBeInTheDocument();
    expect(screen.getByText('Clinic receipt footer')).toBeInTheDocument();
    expect(screen.queryByText(/Saved payment instructions could not be loaded/i)).not.toBeInTheDocument();
  });

  test('shows pending Cashfree order reservation, allows cancelling unpaid order, and then generates UPI QR', async () => {
    mockDesktopNavigator();
    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(Object.assign(new Error('Forbidden'), { status: 403 }));
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValue({
      id: 8,
      invoiceNumber: 'BILL-8',
      patientName: 'Durga',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
    });
    const ordersSpy = jest.spyOn(api, 'fetchHospitalBillingOrders')
      .mockResolvedValueOnce({
        billingId: 8,
        reservedAmount: 500,
        availableAmount: 0,
        orders: [{
          localOrderId: '1b5b855167da495999148893947f4d48',
          gatewayOrderId: '1b5b855167da495999148893947f4d48',
          amount: 500,
          currency: 'INR',
          mode: 'Test',
          status: 'Pending',
          isExpired: false,
          isQrOrder: false,
          canResumeCheckout: true,
          paymentSessionId: 'session_abc',
          canVerify: true,
          canCancel: true,
        }],
      })
      .mockResolvedValue({
        billingId: 8,
        reservedAmount: 0,
        availableAmount: 500,
        orders: [],
      });
    const cancelSpy = jest.spyOn(api, 'cancelHospitalPaymentOrder').mockResolvedValueOnce({
      localOrderId: '1b5b855167da495999148893947f4d48',
      status: 'Cancelled',
      reservationReleased: true,
    });
    const qrSpy = jest.spyOn(api, 'createHospitalQr').mockResolvedValueOnce({
      localOrderId: '2c6c855167da495999148893947f4d49',
      mode: 'Test',
      amount: 500,
      action: 'custom',
      data: { url: null, payload: { qrcode: 'iVBORw0KGgoAAAANSUhEUg==' } },
    });

    render(<InvoicePaymentCheckout invoice={{ id: 8, invoiceNumber: 'BILL-8', totalAmount: 500, paidAmount: 0 }} />);

    expect(await screen.findByText(/Existing payment request reserving/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Cancel unpaid request' }));

    await waitFor(() => {
      expect(cancelSpy).toHaveBeenCalledWith('1b5b855167da495999148893947f4d48');
    });
    expect(await screen.findByText(/Unpaid payment request cancelled/i)).toBeInTheDocument();
    expect(ordersSpy).toHaveBeenCalledTimes(2);

    fireEvent.click(screen.getByRole('button', { name: 'Generate UPI QR' }));

    await waitFor(() => {
      expect(qrSpy).toHaveBeenCalledWith(expect.objectContaining({
        billingId: 8,
        amount: 500,
        idempotencyKey: expect.any(String),
        desktopBrowser: expect.stringMatching(/^(chrome|edge|firefox|safari|others)$/),
        desktopOs: expect.stringMatching(/^(windows|macos|linux|others)$/),
      }));
    });
    expect(await screen.findByAltText(/Cashfree UPI QR/i)).toBeInTheDocument();
  });

  test('handles 409 AwaitingPayment gracefully when checking existing pending order status', async () => {
    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(Object.assign(new Error('Forbidden'), { status: 403 }));
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValue({
      id: 8,
      invoiceNumber: 'BILL-8',
      patientName: 'Durga',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
    });
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValue({
      billingId: 8,
      reservedAmount: 500,
      availableAmount: 0,
      orders: [{
        localOrderId: '1b5b855167da495999148893947f4d48',
        gatewayOrderId: '1b5b855167da495999148893947f4d48',
        amount: 500,
        currency: 'INR',
        mode: 'Test',
        status: 'Pending',
        isExpired: false,
        isQrOrder: false,
        canResumeCheckout: true,
        paymentSessionId: 'session_abc',
        canVerify: true,
        canCancel: true,
      }],
    });
    jest.spyOn(api, 'verifyHospitalPayment').mockRejectedValueOnce(
      Object.assign(new Error('No successful gateway payment found yet.'), {
        status: 409,
        payload: { status: 'AwaitingPayment' },
      })
    );

    render(<InvoicePaymentCheckout invoice={{ id: 8, invoiceNumber: 'BILL-8', totalAmount: 500, paidAmount: 0 }} />);

    fireEvent.click(await screen.findByRole('button', { name: 'Check payment status' }));
    expect(await screen.findByText(/No completed payment found at Cashfree yet/i)).toBeInTheDocument();
  });

  test('auto-reconciles active UPI QR payment, updates invoice status, and closes modal without manual refresh', async () => {
    mockDesktopNavigator();
    const getPollCallback = captureQrPollInterval();

    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(Object.assign(new Error('Forbidden'), { status: 403 }));
    jest.spyOn(api, 'fetchInvoiceForCheckout')
      .mockResolvedValueOnce({
        id: 9,
        invoiceNumber: 'BILL-9',
        patientName: 'Asha',
        totalAmount: 500,
        paidAmount: 0,
        outstandingAmount: 500,
        status: 'Pending',
      })
      .mockResolvedValueOnce({
        id: 9,
        invoiceNumber: 'BILL-9',
        patientName: 'Asha',
        totalAmount: 500,
        paidAmount: 0,
        outstandingAmount: 500,
        status: 'Pending',
      })
      .mockResolvedValue({
        id: 9,
        invoiceNumber: 'BILL-9',
        patientName: 'Asha',
        totalAmount: 500,
        paidAmount: 500,
        outstandingAmount: 0,
        status: 'Paid',
      });

    jest.spyOn(api, 'fetchHospitalBillingOrders')
      .mockResolvedValueOnce({ billingId: 9, reservedAmount: 0, availableAmount: 500, orders: [] })
      .mockResolvedValueOnce({ billingId: 9, reservedAmount: 0, availableAmount: 500, orders: [] })
      .mockResolvedValueOnce({
        billingId: 9,
        reservedAmount: 500,
        availableAmount: 0,
        orders: [{ localOrderId: 'order-bill-9', amount: 500, status: 'QrIssued', isQrOrder: true }],
      })
      .mockResolvedValue({ billingId: 9, reservedAmount: 0, availableAmount: 0, orders: [] });

    jest.spyOn(api, 'createHospitalQr').mockResolvedValueOnce({
      localOrderId: 'order-bill-9',
      mode: 'Test',
      amount: 500,
      status: 'QrIssued',
      action: 'custom',
      data: { url: null, payload: { qrcode: 'iVBORw0KGgoAAAANSUhEUg==' } },
    });

    const reconcileSpy = jest.spyOn(api, 'reconcileHospitalQrOrder')
      .mockResolvedValueOnce({
        localOrderId: 'order-bill-9',
        status: 'QrIssued',
        awaitingPayment: true,
        paymentConfirmed: false,
      })
      .mockResolvedValueOnce({
        localOrderId: 'order-bill-9',
        status: 'Captured',
        paymentConfirmed: true,
        billingStatus: 'Paid',
      });

    const onUpdated = jest.fn();
    const onClose = jest.fn();

    render(
      <InvoicePaymentCheckout
        invoice={{ id: 9, invoiceNumber: 'BILL-9', totalAmount: 500, paidAmount: 0, status: 'Pending' }}
        onUpdated={onUpdated}
        onClose={onClose}
      />
    );

    const generateBtn = screen.getByRole('button', { name: 'Generate UPI QR' });
    await waitFor(() => expect(generateBtn).toBeEnabled());
    fireEvent.click(generateBtn);
    expect(await screen.findByAltText(/Cashfree UPI QR/i)).toBeInTheDocument();
    await waitFor(() => expect(getPollCallback()).toEqual(expect.any(Function)));

    await act(async () => { await getPollCallback()(); });
    expect(reconcileSpy).toHaveBeenNthCalledWith(1, 'order-bill-9', { waitForPayment: true });
    expect(onClose).not.toHaveBeenCalled();

    await act(async () => { await getPollCallback()(); });
    await waitFor(() => {
      expect(onUpdated).toHaveBeenCalledWith(expect.objectContaining({ id: 9, status: 'Paid', paidAmount: 500, outstandingAmount: 0 }));
      expect(onClose).toHaveBeenCalledTimes(1);
    });
  });

  test('clears expired UPI QR attempt on poll so staff can regenerate a QR cleanly', async () => {
    mockDesktopNavigator();
    const getPollCallback = captureQrPollInterval();

    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(Object.assign(new Error('Forbidden'), { status: 403 }));
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValue({
      id: 10,
      invoiceNumber: 'BILL-10',
      patientName: 'Ravi',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
      status: 'Pending',
    });
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValue({
      billingId: 10,
      reservedAmount: 500,
      availableAmount: 0,
      orders: [{ localOrderId: 'order-bill-10', amount: 500, status: 'QrIssued', isQrOrder: true }],
    });
    jest.spyOn(api, 'createHospitalQr').mockResolvedValueOnce({
      localOrderId: 'order-bill-10',
      mode: 'Test',
      amount: 500,
      status: 'QrIssued',
      action: 'custom',
      data: { url: null, payload: { qrcode: 'iVBORw0KGgoAAAANSUhEUg==' } },
    });
    jest.spyOn(api, 'reconcileHospitalQrOrder').mockResolvedValueOnce({
      localOrderId: 'order-bill-10',
      status: 'Failed',
      qrAttemptExpired: true,
      paymentConfirmed: false,
    });

    render(<InvoicePaymentCheckout invoice={{ id: 10, invoiceNumber: 'BILL-10', totalAmount: 500, paidAmount: 0, status: 'Pending' }} />);

    const generateBtn = screen.getByRole('button', { name: 'Generate UPI QR' });
    await waitFor(() => expect(generateBtn).toBeEnabled());
    fireEvent.click(generateBtn);
    expect(await screen.findByAltText(/Cashfree UPI QR/i)).toBeInTheDocument();
    await waitFor(() => expect(getPollCallback()).toEqual(expect.any(Function)));

    await act(async () => { await getPollCallback()(); });
    expect(await screen.findByText(/The UPI QR request expired or was not completed/i)).toBeInTheDocument();
    expect(screen.queryByAltText(/Cashfree UPI QR/i)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Generate UPI QR' })).toBeEnabled();
  });

  test('displays active payment link reservation notice alongside shared available balance', async () => {
    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(Object.assign(new Error('Forbidden'), { status: 403 }));
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValueOnce({
      id: 11,
      invoiceNumber: 'BILL-11',
      patientName: 'Meera',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
      status: 'Pending',
    });
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValueOnce({
      billingId: 11,
      reservedAmount: 300,
      reservedPaymentLinkAmount: 300,
      availableAmount: 200,
      orders: [],
    });

    render(<InvoicePaymentCheckout invoice={{ id: 11, invoiceNumber: 'BILL-11', totalAmount: 500, paidAmount: 0, status: 'Pending' }} />);

    expect(await screen.findByRole('region', { name: 'Pending payment links' })).toBeInTheDocument();
    expect(screen.getByText(/Existing payment link reserving ₹300\.00/i)).toBeInTheDocument();
    expect(screen.getByLabelText('Amount to pay')).toHaveValue(200);
  });

  test('creates dynamic Cashfree Payment Link and closes checkout when link reconciliation confirms payment', async () => {
    const onUpdated = jest.fn();
    const onClose = jest.fn();

    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(Object.assign(new Error('Forbidden'), { status: 403 }));
    jest.spyOn(api, 'fetchHospitalPaymentGatewayStatus').mockResolvedValueOnce({
      enabled: true,
      mode: 'Test',
      paymentLinksEnabled: true,
    });
    jest.spyOn(api, 'fetchInvoiceForCheckout')
      .mockResolvedValueOnce({
        id: 15,
        invoiceNumber: 'BILL-15',
        billingType: 'Pharmacy',
        patientName: 'Rajini',
        totalAmount: 2079.62,
        paidAmount: 0,
        outstandingAmount: 2079.62,
        status: 'Pending',
      })
      .mockResolvedValueOnce({
        id: 15,
        invoiceNumber: 'BILL-15',
        billingType: 'Pharmacy',
        patientName: 'Rajini',
        totalAmount: 2079.62,
        paidAmount: 0,
        outstandingAmount: 2079.62,
        status: 'Pending',
      })
      .mockResolvedValueOnce({
        id: 15,
        invoiceNumber: 'BILL-15',
        billingType: 'Pharmacy',
        patientName: 'Rajini',
        totalAmount: 2079.62,
        paidAmount: 2079.62,
        outstandingAmount: 0,
        status: 'Paid',
      });
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValue({
      billingId: 15,
      reservedAmount: 0,
      availableAmount: 2079.62,
      orders: [],
      paymentLinks: [],
    });
    const createLinkSpy = jest.spyOn(api, 'createHospitalPaymentLink').mockResolvedValueOnce({
      paymentLinkId: 91,
      linkUrl: 'https://payments-test.cashfree.com/links/rx-91',
      amount: 2079.62,
      status: 'Active',
    });
    const reconcileLinkSpy = jest.spyOn(api, 'reconcileHospitalPaymentLink').mockResolvedValueOnce({
      paymentLinkId: 91,
      paymentConfirmed: true,
      status: 'Paid',
    });

    render(
      <InvoicePaymentCheckout
        invoice={{ id: 15, invoiceNumber: 'BILL-15', billingType: 'Pharmacy', totalAmount: 2079.62, status: 'Pending' }}
        initialMethod="link"
        onUpdated={onUpdated}
        onClose={onClose}
      />
    );

    expect(await screen.findByText(/CASHFREE TEST/i)).toBeInTheDocument();
    const linkTab = screen.getByRole('tab', { name: 'Payment Link' });
    expect(linkTab).toHaveAttribute('aria-selected', 'true');

    const generateLinkBtn = screen.getByRole('button', { name: 'Generate Payment Link' });
    await waitFor(() => expect(generateLinkBtn).toBeEnabled());
    fireEvent.click(generateLinkBtn);

    expect(await screen.findByText('https://payments-test.cashfree.com/links/rx-91')).toBeInTheDocument();
    expect(createLinkSpy).toHaveBeenCalledWith(expect.objectContaining({ billingId: 15, amount: 2079.62 }));

    fireEvent.click(screen.getByRole('button', { name: /Refresh payment status/i }));

    await waitFor(() => {
      expect(reconcileLinkSpy).toHaveBeenCalledWith(91);
      expect(onUpdated).toHaveBeenCalledWith(expect.objectContaining({ id: 15, status: 'Paid', paidAmount: 2079.62, outstandingAmount: 0 }));
      expect(onClose).toHaveBeenCalledTimes(1);
    });
  });

  test('disables Cashfree actions dynamically when gateway status reports disabled', async () => {
    jest.spyOn(api, 'loadInvoicePaymentSettings').mockRejectedValueOnce(Object.assign(new Error('Forbidden'), { status: 403 }));
    jest.spyOn(api, 'fetchHospitalPaymentGatewayStatus').mockResolvedValueOnce({
      enabled: false,
      reason: 'Cashfree merchant credentials missing.',
    });
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValueOnce({
      id: 16,
      invoiceNumber: 'BILL-16',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
      status: 'Pending',
    });
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValueOnce({
      billingId: 16,
      reservedAmount: 0,
      availableAmount: 500,
      orders: [],
      paymentLinks: [],
    });

    render(<InvoicePaymentCheckout invoice={{ id: 16, invoiceNumber: 'BILL-16', totalAmount: 500, status: 'Pending' }} />);

    expect(await screen.findByText(/Cashfree gateway is currently disabled or unverified/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Generate UPI QR' })).toBeDisabled();
  });
});

describe('OpBillingUi ManualPaymentModal', () => {
  afterEach(() => {
    jest.restoreAllMocks();
  });

  test('submits partial Cash payment with optional counter notes and closes modal', async () => {
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValueOnce({
      id: 4017,
      invoiceNumber: 'BILL-4017',
      patientName: 'Swathi',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
      status: 'Pending',
    });
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValueOnce({
      billingId: 4017,
      reservedAmount: 0,
      availableAmount: 500,
      orders: [],
      paymentLinks: [],
    });
    const onSubmit = jest.fn().mockResolvedValueOnce({});
    const onClose = jest.fn();

    render(
      <ManualPaymentModal
        invoice={{ id: 4017, invoiceNumber: 'BILL-4017', patientName: 'Swathi', totalAmount: 500, paymentMode: 'Cashfree' }}
        onSubmit={onSubmit}
        onClose={onClose}
      />
    );

    const amountInput = await screen.findByLabelText('Amount received');
    await waitFor(() => expect(amountInput).toHaveValue(500));
    expect(screen.getByLabelText('Payment method')).toHaveValue('Cash');

    fireEvent.change(amountInput, { target: { value: '200.00' } });
    fireEvent.change(screen.getByLabelText('Payment notes (optional)'), {
      target: { value: 'Cash received at counter' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Record payment' }));

    await waitFor(() => {
      expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({
        paymentMode: 'Cash',
        amount: 200,
        referenceNumber: 'Cash received at counter',
      }));
      expect(onClose).toHaveBeenCalledTimes(1);
    });
  });

  test('requires transaction reference for UPI/Card and respects reserved Cashfree balance', async () => {
    jest.spyOn(api, 'fetchInvoiceForCheckout').mockResolvedValueOnce({
      id: 4018,
      invoiceNumber: 'BILL-4018',
      patientName: 'Anu',
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
      status: 'Pending',
    });
    jest.spyOn(api, 'fetchHospitalBillingOrders').mockResolvedValueOnce({
      billingId: 4018,
      reservedAmount: 300,
      availableAmount: 200,
      orders: [],
      paymentLinks: [],
    });
    const onSubmit = jest.fn();

    render(
      <ManualPaymentModal
        invoice={{ id: 4018, invoiceNumber: 'BILL-4018', patientName: 'Anu', totalAmount: 500 }}
        onSubmit={onSubmit}
        onClose={jest.fn()}
      />
    );

    expect(await screen.findByRole('region', { name: 'Reserved online balance' })).toBeInTheDocument();
    const amountInput = screen.getByLabelText('Amount received');
    expect(amountInput).toHaveValue(200);

    fireEvent.change(amountInput, { target: { value: '250' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record payment' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(/unreserved balance/i);
    expect(onSubmit).not.toHaveBeenCalled();

    fireEvent.change(amountInput, { target: { value: '200' } });
    fireEvent.change(screen.getByLabelText('Payment method'), { target: { value: 'UPI' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record payment' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(/Transaction reference is required for UPI/i);
    expect(onSubmit).not.toHaveBeenCalled();
  });

  test('PaymentStatusBadge renders PARTIALLY PAID without falling back to PAID', () => {
    const { rerender } = render(<PaymentStatusBadge status="PartiallyPaid" />);
    let badge = screen.getByText('PARTIALLY PAID');
    expect(badge).toHaveClass('rc-status-badge-partial');
    expect(badge).not.toHaveClass('rc-status-badge-paid');

    rerender(<PaymentStatusBadge status="Partially Paid" />);
    badge = screen.getByText('PARTIALLY PAID');
    expect(badge).toHaveClass('rc-status-badge-partial');

    rerender(<PaymentStatusBadge status="Pending" />);
    badge = screen.getByText('PENDING');
    expect(badge).toHaveClass('rc-status-badge-pending');

    rerender(<PaymentStatusBadge status="AwaitingVerification" />);
    badge = screen.getByText('AWAITINGVERIFICATION');
    expect(badge).not.toHaveClass('rc-status-badge-paid');
    expect(badge).toHaveClass('rc-status-badge-pending');

    rerender(<PaymentStatusBadge status="Paid" />);
    expect(screen.getByText('PAID')).toHaveClass('rc-status-badge-paid');
  });
});
