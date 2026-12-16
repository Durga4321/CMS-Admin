import React from 'react';
import { MemoryRouter } from 'react-router-dom';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import ReceptionBilling from './ReceptionBilling';
import { ToastProvider } from '../../components/ToastProvider';
import * as rolePermissions from '../../utils/rolePermissions';
import {
  computeServiceTaxBreakdown,
  getBillingTotals,
  getServiceLineBreakdowns,
  hydrateSavedServiceTotals,
} from './serviceBillingTotals';

const makeToken = (claims) => {
  const encode = (obj) => btoa(JSON.stringify(obj)).replace(/=/g, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(claims)}.sig`;
};

const jsonResponse = (body, status = 200) => ({
  ok: status >= 200 && status < 300,
  status,
  headers: { get: () => 'application/json' },
  json: async () => body,
  text: async () => (typeof body === 'string' ? body : JSON.stringify(body)),
});

describe('serviceBillingTotals GST-inclusive lab helpers', () => {
  test('calculates CGST 9% and SGST 9% inside a 5000 lab bill without adding tax on top', () => {
    const totals = computeServiceTaxBreakdown({
      grossAmount: 5000,
      discountPercent: 0,
      taxInclusive: true,
      gstRate: 0.18,
    });

    expect(totals.subtotal).toBe(4237.29);
    expect(totals.taxableAmount).toBe(4237.29);
    expect(totals.cgst).toBe(381.36);
    expect(totals.sgst).toBe(381.35);
    expect(totals.gst).toBe(762.71);
    expect(totals.grossTotal).toBe(5000);
    expect(totals.total).toBe(5000);
    expect(Number((totals.taxableAmount + totals.cgst + totals.sgst).toFixed(2))).toBe(5000);
  });

  test('splits multi-test inclusive bill 700 + 400 + 3500 = 4600 so lines and summary match to the paise', () => {
    const rows = [
      { item: 'CK-MB', unitPrice: 700, quantity: 1 },
      { item: 'ECG', unitPrice: 400, quantity: 1 },
      { item: 'Holter Monitoring', unitPrice: 3500, quantity: 1 },
    ];

    const totals = getBillingTotals(rows, 0, { taxInclusive: true, gstRate: 0.18 });
    const lines = getServiceLineBreakdowns(rows, { taxInclusive: true, gstRate: 0.18 });

    expect(totals.subtotal).toBe(3898.31);
    expect(totals.cgst).toBe(350.85);
    expect(totals.sgst).toBe(350.84);
    expect(totals.total).toBe(4600);

    const sumTaxable = Number(lines.reduce((s, x) => s + x.taxableAmount, 0).toFixed(2));
    const sumCgst = Number(lines.reduce((s, x) => s + x.cgst, 0).toFixed(2));
    const sumSgst = Number(lines.reduce((s, x) => s + x.sgst, 0).toFixed(2));
    const sumNet = Number(lines.reduce((s, x) => s + x.netAmount, 0).toFixed(2));

    expect(sumTaxable).toBe(3898.31);
    expect(sumCgst).toBe(350.85);
    expect(sumSgst).toBe(350.84);
    expect(sumNet).toBe(4600);
    expect(lines.map((x) => x.netAmount)).toEqual([700, 400, 3500]);
  });

  test('handles discount inside inclusive lab billing and keeps exclusive pharmacy billing intact', () => {
    const discountedLab = computeServiceTaxBreakdown({
      grossAmount: 5000,
      discountPercent: 10,
      taxInclusive: true,
      gstRate: 0.18,
    });
    expect(discountedLab.grossTotal).toBe(5000);
    expect(discountedLab.discountAmount).toBe(500);
    expect(discountedLab.total).toBe(4500);
    expect(discountedLab.taxableAmount).toBe(3813.56);
    expect(discountedLab.cgst).toBe(343.22);
    expect(discountedLab.sgst).toBe(343.22);

    const exclusivePharmacy = computeServiceTaxBreakdown({
      grossAmount: 1000,
      discountPercent: 0,
      taxInclusive: false,
      gstRate: 0.18,
    });
    expect(exclusivePharmacy.subtotal).toBe(1000);
    expect(exclusivePharmacy.cgst).toBe(90);
    expect(exclusivePharmacy.sgst).toBe(90);
    expect(exclusivePharmacy.total).toBe(1180);
  });

  test('hydrates saved backend GST totals for inclusive bills and legacy zero-tax bills', () => {
    const inclusiveSaved = hydrateSavedServiceTotals({
      billingType: 'Lab',
      labCharge: 5000,
      subTotal: 4237.29,
      taxableAmount: 4237.29,
      gstPercentage: 18,
      cgstPercentage: 9,
      sgstPercentage: 9,
      cgstAmount: 381.36,
      sgstAmount: 381.35,
      gstAmount: 762.71,
      totalAmount: 5000,
      taxInclusive: true,
    });
    expect(inclusiveSaved.total).toBe(5000);
    expect(inclusiveSaved.subtotal).toBe(4237.29);
    expect(inclusiveSaved.cgst).toBe(381.36);
    expect(inclusiveSaved.sgst).toBe(381.35);
    expect(inclusiveSaved.taxInclusive).toBe(true);

    const legacyBill11 = hydrateSavedServiceTotals({
      billingType: 'Lab',
      labCharge: 4600,
      subTotal: 4600,
      taxableAmount: 4600,
      gstPercentage: 0,
      cgstAmount: 0,
      sgstAmount: 0,
      gstAmount: 0,
      totalAmount: 4600,
    });
    expect(legacyBill11.total).toBe(4600);
    expect(legacyBill11.subtotal).toBe(4600);
    expect(legacyBill11.cgst).toBe(0);
    expect(legacyBill11.sgst).toBe(0);
    expect(legacyBill11.gstPercentage).toBe(0);
    expect(legacyBill11.taxInclusive).toBe(false);
  });
});

describe('ReceptionBilling diagnostic GST-inclusive flow', () => {
  const originalFetch = global.fetch;
  const originalOpen = window.open;
  const originalPrint = window.print;

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    localStorage.setItem(
      'receptionToken',
      makeToken({
        HospitalId: '1',
        BranchId: '1',
        role: 'Receptionist',
        name: 'Receptionist',
      })
    );
    localStorage.setItem('hospitalId', '1');
    localStorage.setItem('branchId', '1');
    localStorage.setItem('branchName', 'Main Branch');
    localStorage.setItem('receptionistRole', 'Receptionist');
    window.open = jest.fn(() => null);
    window.print = jest.fn();
    jest.spyOn(rolePermissions, 'useRolePermissionsSync').mockImplementation(() => {});
    jest.spyOn(rolePermissions, 'canUseModulePermission').mockReturnValue(true);
  });

  afterEach(() => {
    global.fetch = originalFetch;
    window.open = originalOpen;
    window.print = originalPrint;
    jest.restoreAllMocks();
  });

  test('displays inclusive CGST/SGST inside 5000 before submit and keeps 5000 on payment checkout after submit', async () => {
    const today = new Date().toISOString().slice(0, 10);
    let postedLabPayload = null;
    const savedBills = [];

    global.fetch = jest.fn(async (input, init = {}) => {
      const url = String(input);
      const method = String(init.method || 'GET').toUpperCase();

      if (url.includes('/api/Billing/appointments')) {
        return jsonResponse([
          {
            appointmentId: 9,
            id: 9,
            patientId: 8,
            patientName: 'John',
            patientPhone: '9876543210',
            doctorId: 1,
            doctorName: 'Dr. Doctor',
            hospitalId: 1,
            branchId: 1,
            branchName: 'Main Branch',
            appointmentDate: today,
            startTime: '10:00 AM',
            status: 'PrescriptionAdded',
            diagnosis: 'Cardiac check',
            diagnosisTests: 'Holter Monitoring, Stress Echo',
          },
        ]);
      }

      if (url.endsWith('/api/Appointment')) return jsonResponse([]);
      if (url.endsWith('/api/Patient')) {
        return jsonResponse([{ id: 8, name: 'John', phone: '9876543210', hospitalId: 1, branchId: 1 }]);
      }
      if (url.includes('/api/Billing/lab') && method === 'POST') {
        postedLabPayload = JSON.parse(init.body);
        const created = {
          id: 12,
          invoiceNumber: 'BILL-12',
          appointmentId: 9,
          patientId: 8,
          patientName: 'John',
          doctorId: 1,
          doctorName: 'Dr. Doctor',
          hospitalId: 1,
          branchId: 1,
          billingType: 'Lab',
          consultationCharge: 0,
          labCharge: 5000,
          medicineCharge: 0,
          subTotal: 4237.29,
          discountPercentage: 0,
          discountAmount: 0,
          taxableAmount: 4237.29,
          gstPercentage: 18,
          gstAmount: 762.71,
          taxType: 'CGST_SGST',
          cgstPercentage: 9,
          cgstAmount: 381.36,
          sgstPercentage: 9,
          sgstAmount: 381.35,
          igstPercentage: 0,
          igstAmount: 0,
          taxInclusive: true,
          totalAmount: 5000,
          paymentMode: 'UPI',
          status: 'Pending',
          createdAt: new Date().toISOString(),
          labTests: [
            {
              labOrderId: 15,
              testCode: 'CDG004',
              testName: 'Holter Monitoring',
              quantity: 1,
              unitPrice: 3500,
              taxableAmount: 2966.11,
              gstPercentage: 18,
              gstAmount: 533.89,
              cgstAmount: 266.95,
              sgstAmount: 266.94,
              lineTotal: 3500,
              taxInclusive: true,
              status: 'Ordered',
            },
            {
              labOrderId: 16,
              testCode: 'CDG005',
              testName: 'Stress Echo',
              quantity: 1,
              unitPrice: 1500,
              taxableAmount: 1271.18,
              gstPercentage: 18,
              gstAmount: 228.82,
              cgstAmount: 114.41,
              sgstAmount: 114.41,
              lineTotal: 1500,
              taxInclusive: true,
              status: 'Ordered',
            },
          ],
        };
        savedBills.push(created);
        return jsonResponse(created);
      }
      if (url.includes('/api/Billing/lab') && method === 'GET') {
        return jsonResponse(savedBills);
      }
      if (url.includes('/api/Billing/op') || url.includes('/api/Billing/pharmacy')) {
        return jsonResponse([]);
      }
      if (url.includes('/api/Lab/orders')) {
        return jsonResponse([
          {
            labOrderId: 15,
            appointmentId: 9,
            testName: 'Holter Monitoring',
            category: 'Cardiology',
            price: 3500,
            status: 'Ordered',
          },
          {
            labOrderId: 16,
            appointmentId: 9,
            testName: 'Stress Echo',
            category: 'Cardiology',
            price: 1500,
            status: 'Ordered',
          },
        ]);
      }
      if (url.includes('/api/hospital-payments/bills/12/orders')) {
        return jsonResponse({
          billingId: 12,
          outstandingAmount: 5000,
          reservedAmount: 0,
          availableAmount: 5000,
          orders: [],
        });
      }
      if (url.includes('/api/Billing/12')) {
        return jsonResponse({ ...savedBills[0], paidAmount: 0, outstandingAmount: 5000 });
      }
      if (url.includes('/api/InvoiceSettings') || url.includes('/api/Billing/payment-instructions')) {
        return jsonResponse({});
      }
      if (url.includes('/api/Lab/tests') || url.includes('/api/LabTest')) {
        return jsonResponse([]);
      }
      return jsonResponse([]);
    });

    const { container } = render(
      <MemoryRouter initialEntries={['/reception/billing?mode=diagnostic']}>
        <ToastProvider>
          <ReceptionBilling />
        </ToastProvider>
      </MemoryRouter>
    );

    const toggleBtn = await waitFor(() => {
      const btn = container.querySelector('.rc-btn-toggle-bill-form');
      expect(btn).not.toBeNull();
      return btn;
    });
    fireEvent.click(toggleBtn);

    const selectEl = container.querySelector('.rc-billing-form select');
    await waitFor(() => {
      expect(Array.from(selectEl.options).some((opt) => opt.value === '9')).toBe(true);
    });
    fireEvent.change(selectEl, { target: { value: '9' } });

    await waitFor(() => {
      expect(screen.getByText('Holter Monitoring')).toBeInTheDocument();
      expect(screen.getByText('Stress Echo')).toBeInTheDocument();
    });

    const totalRow = container.querySelector('.rc-service-total-row');
    expect(totalRow.textContent).toContain('4,237.29');
    expect(totalRow.textContent).toContain('381.36');
    expect(totalRow.textContent).toContain('381.35');
    expect(totalRow.textContent).toContain('5,000.00');
    expect(totalRow.textContent).not.toContain('5,900.00');

    const submitBtn = screen.getByRole('button', { name: /Submit/i });
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(postedLabPayload).not.toBeNull();
    });
    expect(postedLabPayload.labCharge).toBe(5000);
    expect(postedLabPayload.totalAmount).toBe(5000);

    const dialog = await screen.findByRole('dialog', { name: /Invoice payment/i });
    expect(within(dialog).getByText('BILL-12')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(dialog).getByText(/Pay Full \(₹5,000\.00\)/i)).toBeInTheDocument();
    });
  });

  test('loads dispensed medicines for Pharmacy billing, posts paymentMode, and opens Cashfree checkout without printing unpaid popup', async () => {
    window.history.pushState({}, '', '/reception/billing?mode=pharmacy');
    const today = new Date().toISOString().slice(0, 10);
    let postedPharmacyPayload = null;
    const savedPharmacyBills = [];

    global.fetch = jest.fn(async (input, init = {}) => {
      const url = typeof input === 'string' ? input : input.url;
      const method = (init.method || 'GET').toUpperCase();

      if (url.includes('/api/Billing/appointments') && !url.includes('/prescription') && !url.includes('/dispensed-medicines')) {
        return jsonResponse([
          {
            appointmentId: 12,
            id: 12,
            patientId: 11,
            patientName: 'Rajini',
            patientPhone: '9876543211',
            doctorId: 1,
            doctorName: 'Dr. Doctor',
            hospitalId: 1,
            branchId: 1,
            branchName: 'Main Branch',
            appointmentDate: today,
            startTime: '11:00 AM',
            status: 'Completed',
            diagnosis: 'Infection',
          },
        ]);
      }
      if (url.endsWith('/api/Appointment')) return jsonResponse([]);
      if (url.endsWith('/api/Patient')) {
        return jsonResponse([{ id: 11, name: 'Rajini', phone: '9876543211', hospitalId: 1, branchId: 1 }]);
      }
      if (url.includes('/api/Billing/appointments/12/dispensed-medicines')) {
        return jsonResponse({
          appointmentId: 12,
          dispensedMedicines: [
            {
              prescriptionItemId: 101,
              medicineName: 'Amoxicillin 500mg',
              quantity: 10,
              unitPrice: 45,
              lineTotal: 450,
            },
          ],
        });
      }
      if (url.includes('/api/Billing/appointments/12/prescription')) {
        return jsonResponse({
          appointmentId: 12,
          diagnosis: 'Bacterial Infection',
          medicines: [
            {
              id: 101,
              medicineName: 'Amoxicillin 500mg',
              dosage: '500mg',
              frequency: '1-0-1',
              duration: '5 days',
            },
          ],
        });
      }
      if (url.includes('/api/hospital-payments/gateway-status')) {
        return jsonResponse({ enabled: true, mode: 'Test', paymentLinksEnabled: true });
      }
      if (url.includes('/api/Billing/pharmacy') && method === 'POST') {
        postedPharmacyPayload = JSON.parse(init.body);
        const created = {
          id: 1018,
          invoiceNumber: 'BILL-1018',
          appointmentId: 12,
          patientId: 11,
          patientName: 'Rajini',
          hospitalId: 1,
          branchId: 1,
          billingType: 'Pharmacy',
          medicineCharge: 450,
          subTotal: 450,
          discountAmount: 0,
          taxPercentage: 0,
          gstPercentage: 0,
          totalAmount: 450,
          paidAmount: 0,
          outstandingAmount: 450,
          paymentMode: postedPharmacyPayload.paymentMode || 'Cashfree',
          status: 'Pending',
          createdAt: new Date().toISOString(),
          medicines: [
            {
              medicineName: 'Amoxicillin 500mg',
              quantity: 10,
              unitPrice: 45,
              totalAmount: 450,
            },
          ],
        };
        savedPharmacyBills.push(created);
        return jsonResponse(created);
      }
      if (url.includes('/api/Billing/pharmacy') && method === 'GET') {
        return jsonResponse(savedPharmacyBills);
      }
      if (url.includes('/api/Billing/op') || url.includes('/api/Billing/lab')) {
        return jsonResponse([]);
      }
      if (url.includes('/api/hospital-payments/bills/1018/orders')) {
        return jsonResponse({
          billingId: 1018,
          outstandingAmount: 450,
          reservedAmount: 0,
          availableAmount: 450,
          orders: [],
          paymentLinks: [],
        });
      }
      if (url.includes('/api/Billing/1018')) {
        return jsonResponse({ ...savedPharmacyBills[0], paidAmount: 0, outstandingAmount: 450 });
      }
      if (url.includes('/api/InvoiceSettings') || url.includes('/api/Billing/payment-instructions')) {
        return jsonResponse({});
      }
      return jsonResponse([]);
    });

    const { container } = render(
      <MemoryRouter initialEntries={['/reception/billing?mode=pharmacy']}>
        <ToastProvider>
          <ReceptionBilling />
        </ToastProvider>
      </MemoryRouter>
    );

    const toggleBtn = await waitFor(() => {
      const btn = container.querySelector('.rc-btn-toggle-bill-form');
      expect(btn).not.toBeNull();
      return btn;
    });
    fireEvent.click(toggleBtn);

    const formSelects = container.querySelectorAll('.rc-billing-form select');
    const appointmentSelect = formSelects[0];
    await waitFor(() => {
      expect(Array.from(appointmentSelect.options).some((opt) => opt.value === '12')).toBe(true);
    });
    fireEvent.change(appointmentSelect, { target: { value: '12' } });

    await waitFor(() => {
      expect(screen.getByText('Amoxicillin 500mg')).toBeInTheDocument();
    });
    const serviceTotalRowText = container.querySelector('.rc-service-total-row').textContent;
    expect(serviceTotalRowText).toContain('450.00');
    expect(serviceTotalRowText).toContain('0.00');

    const paymentModeSelect = formSelects[1];
    fireEvent.change(paymentModeSelect, { target: { value: 'Cashfree' } });

    const submitBtn = screen.getByRole('button', { name: /Submit/i });
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(postedPharmacyPayload).not.toBeNull();
    });
    expect(postedPharmacyPayload.paymentMode).toBe('Cashfree');
    expect(postedPharmacyPayload.billingType).toBe('Pharmacy');

    const dialog = await screen.findByRole('dialog', { name: /Invoice payment/i });
    expect(within(dialog).getByText('BILL-1018')).toBeInTheDocument();
    expect(await within(dialog).findByText(/CASHFREE TEST/i)).toBeInTheDocument();
    await waitFor(() => {
      expect(within(dialog).getByText(/Pay Full \(₹450\.00\)/i)).toBeInTheDocument();
    });
    expect(window.open).not.toHaveBeenCalled();
    window.history.pushState({}, '', '/');
  });

  test('Record payment opens Manual Payment screen instead of Pay invoice checkout and completes split Cash + Cashfree flow on OP invoice', async () => {
    jest.spyOn(window.navigator, 'userAgent', 'get').mockReturnValue(
      'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36'
    );
    jest.spyOn(window.navigator, 'platform', 'get').mockReturnValue('Win32');
    if (!globalThis.crypto) globalThis.crypto = {};
    if (!globalThis.crypto.randomUUID) {
      globalThis.crypto.randomUUID = () => '33333333-3333-4333-8333-333333333333';
    }
    window.history.pushState({}, '', '/reception/billing');
    let opBillState = {
      billId: 4017,
      billNumber: 'BILL-4017',
      invoiceNumber: 'BILL-4017',
      billingType: 'OP',
      appointmentId: 91,
      patientId: 2013,
      patientName: 'Swathi',
      doctorId: 1,
      doctorName: 'Dr. Doctor',
      hospitalId: 1,
      branchId: 1,
      consultationCharge: 500,
      totalAmount: 500,
      paidAmount: 0,
      outstandingAmount: 500,
      paymentMode: 'Cashfree',
      status: 'Pending',
      createdAt: new Date().toISOString(),
    };
    let patchBody = null;
    const payments = [];

    global.fetch = jest.fn(async (input, init = {}) => {
      const url = typeof input === 'string' ? input : input.url;
      const method = (init.method || 'GET').toUpperCase();

      if (url.includes('/api/Billing/appointments')) return jsonResponse([]);
      if (url.endsWith('/api/Patient')) return jsonResponse([]);
      if (url.includes('/api/Billing/op') && method === 'GET') return jsonResponse([opBillState]);
      if (url.includes('/api/Billing/lab') || url.includes('/api/Billing/pharmacy')) return jsonResponse([]);
      if (url.includes('/api/Billing/4017/payments') && method === 'GET') {
        return jsonResponse({ billId: 4017, payments });
      }
      if (url.includes('/api/Billing/4017/payment') && method === 'PATCH') {
        patchBody = JSON.parse(init.body);
        opBillState = {
          ...opBillState,
          paidAmount: 200,
          outstandingAmount: 300,
          paymentMode: 'Cash',
          status: 'PartiallyPaid',
        };
        payments.unshift({
          id: 55,
          billingId: 4017,
          amount: 200,
          paymentMethod: 'Cash',
          referenceNumber: patchBody.referenceNumber,
          status: 'Paid',
          paidAt: '2026-12-14T06:36:47Z',
          createdAt: '2026-12-14T06:36:47Z',
        });
        return jsonResponse({
          message: 'Payment recorded successfully.',
          billId: 4017,
          paymentId: 55,
          billingType: 'OP',
          amount: 200,
          totalAmount: 500,
          paidAmount: 200,
          outstandingAmount: 300,
          reservedAmount: 0,
          availableAmount: 300,
          status: 'PartiallyPaid',
          paymentMode: 'Cash',
          referenceNumber: patchBody.referenceNumber,
        });
      }
      if (url.includes('/api/Billing/4017') && method === 'GET') {
        return jsonResponse({
          id: 4017,
          invoiceNumber: 'BILL-4017',
          patientId: 2013,
          patientName: 'Swathi',
          billingType: 'OP',
          consultationCharge: 500,
          totalAmount: 500,
          paidAmount: opBillState.paidAmount,
          outstandingAmount: opBillState.outstandingAmount,
          paymentMode: opBillState.paymentMode,
          status: opBillState.status,
          createdAt: opBillState.createdAt,
        });
      }
      if (url.includes('/api/hospital-payments/bills/4017/orders')) {
        return jsonResponse({
          billingId: 4017,
          outstandingAmount: opBillState.outstandingAmount,
          reservedAmount: 0,
          availableAmount: opBillState.outstandingAmount,
          orders: [],
          paymentLinks: [],
        });
      }
      if (url.includes('/api/hospital-payments/qrs') && !url.includes('/reconcile') && method === 'POST') {
        return jsonResponse({
          localOrderId: 'qr-op-4017',
          mode: 'Test',
          amount: 300,
          status: 'QrIssued',
          action: 'custom',
          data: { url: null, payload: { qrcode: 'iVBORw0KGgoAAAANSUhEUg==' } },
        });
      }
      if (url.includes('/api/hospital-payments/qrs/orders/qr-op-4017/reconcile') && method === 'POST') {
        opBillState = {
          ...opBillState,
          paidAmount: 500,
          outstandingAmount: 0,
          paymentMode: 'Mixed',
          status: 'Paid',
        };
        payments.unshift({
          id: 56,
          billingId: 4017,
          amount: 300,
          paymentMethod: 'Cashfree',
          referenceNumber: 'CF-TXN-300',
          status: 'Paid',
          paidAt: '2026-12-14T06:40:00Z',
          createdAt: '2026-12-14T06:40:00Z',
        });
        return jsonResponse({
          localOrderId: 'qr-op-4017',
          status: 'Paid',
          paymentConfirmed: true,
        });
      }
      if (url.includes('/api/hospital-payments/gateway-status')) {
        return jsonResponse({ enabled: true, mode: 'Test', paymentLinksEnabled: true });
      }
      if (url.includes('/api/InvoiceSettings') || url.includes('/api/Billing/payment-instructions')) {
        return jsonResponse({});
      }
      return jsonResponse([]);
    });

    const { container } = render(
      <MemoryRouter initialEntries={['/reception/billing']}>
        <ToastProvider>
          <ReceptionBilling />
        </ToastProvider>
      </MemoryRouter>
    );

    const recordBtn = await screen.findByRole('button', { name: /Record manual payment/i });
    fireEvent.click(recordBtn);

    const manualDialog = await screen.findByRole('dialog', { name: /Record manual payment/i });
    expect(screen.queryByRole('dialog', { name: /Invoice payment/i })).not.toBeInTheDocument();
    expect(within(manualDialog).getByText(/BILL-4017 — Swathi/i)).toBeInTheDocument();

    const amountInput = within(manualDialog).getByLabelText('Amount received');
    await waitFor(() => expect(amountInput).toHaveValue(500));

    fireEvent.change(amountInput, { target: { value: '200.00' } });
    fireEvent.change(within(manualDialog).getByLabelText('Payment notes (optional)'), {
      target: { value: 'Cash received at counter' },
    });
    fireEvent.click(within(manualDialog).getByRole('button', { name: 'Record payment' }));

    await waitFor(() => {
      expect(patchBody).toEqual({
        paymentMode: 'Cash',
        amount: 200,
        referenceNumber: 'Cash received at counter',
      });
    });

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /Record manual payment/i })).not.toBeInTheDocument();
    });
    const partialBadge = await screen.findByText('PARTIALLY PAID');
    expect(partialBadge).toHaveClass('rc-status-badge-partial');
    expect(container.querySelector('.rc-latest-bill-paid-stamp')).toBeNull();
    expect(screen.getByText(/Paid:\s*₹200\.00/i)).toBeInTheDocument();
    expect(screen.getByText(/Due:\s*₹300\.00/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Record manual payment/i })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Pay invoice/i }));
    const onlineDialog = await screen.findByRole('dialog', { name: /Invoice payment/i });
    await waitFor(() => {
      expect(within(onlineDialog).getByLabelText('Amount to pay')).toHaveValue(300);
    });
    fireEvent.click(within(onlineDialog).getByRole('button', { name: 'Generate UPI QR' }));
    expect(await within(onlineDialog).findByAltText(/Cashfree UPI QR/i)).toBeInTheDocument();
    fireEvent.click(within(onlineDialog).getByRole('button', { name: /Refresh payment status/i }));

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /Invoice payment/i })).not.toBeInTheDocument();
    });
    expect(await screen.findByText('PAID')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Record manual payment/i })).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /View payment history/i }));
    expect(await screen.findByText('Cash received at counter')).toBeInTheDocument();
    expect(screen.getByText('CF-TXN-300')).toBeInTheDocument();
    window.history.pushState({}, '', '/');
  });

  test('Diagnostic module supports split Cash + Cashfree flow with Partially Paid badge and stacked Paid/Due', async () => {
    window.history.pushState({}, '', '/reception/billing?mode=diagnostic');
    let labBill = {
      billId: 5022,
      billNumber: 'BILL-5022',
      invoiceNumber: 'BILL-5022',
      billingType: 'Lab',
      appointmentId: 99,
      patientId: 301,
      patientName: 'Meera',
      doctorId: 2,
      doctorName: 'Dr. Iyer',
      hospitalId: 1,
      branchId: 1,
      labCharge: 1000,
      totalAmount: 1000,
      paidAmount: 0,
      outstandingAmount: 1000,
      paymentMode: 'Cashfree',
      status: 'Pending',
      createdAt: new Date().toISOString(),
      labTests: [{ testName: 'CBC', price: 1000, taxableAmount: 847.46, cgstAmount: 76.27, sgstAmount: 76.27, lineTotal: 1000 }],
    };

    global.fetch = jest.fn(async (input, init = {}) => {
      const url = typeof input === 'string' ? input : input.url;
      const method = (init.method || 'GET').toUpperCase();
      if (url.includes('/api/Billing/appointments')) return jsonResponse([]);
      if (url.endsWith('/api/Patient')) return jsonResponse([]);
      if (url.includes('/api/Billing/lab') && method === 'GET') return jsonResponse([labBill]);
      if (url.includes('/api/Billing/op') || url.includes('/api/Billing/pharmacy')) return jsonResponse([]);
      if (url.includes('/api/Billing/5022/payment') && method === 'PATCH') {
        const body = JSON.parse(init.body);
        labBill = { ...labBill, paidAmount: body.amount, outstandingAmount: 1000 - body.amount, status: 'PartiallyPaid', paymentMode: body.paymentMode };
        return jsonResponse({ ...labBill, billId: 5022, amount: body.amount });
      }
      if (url.includes('/api/Billing/5022') && method === 'GET') return jsonResponse({ id: 5022, ...labBill });
      if (url.includes('/api/hospital-payments/bills/5022/orders')) {
        return jsonResponse({ billingId: 5022, outstandingAmount: labBill.outstandingAmount, reservedAmount: 0, availableAmount: labBill.outstandingAmount, orders: [], paymentLinks: [] });
      }
      if (url.includes('/api/hospital-payments/gateway-status')) return jsonResponse({ enabled: true, mode: 'Test', paymentLinksEnabled: true });
      if (url.includes('/api/InvoiceSettings') || url.includes('/api/Billing/payment-instructions')) return jsonResponse({});
      return jsonResponse([]);
    });

    render(
      <MemoryRouter initialEntries={['/reception/billing?mode=diagnostic']}>
        <ToastProvider>
          <ReceptionBilling />
        </ToastProvider>
      </MemoryRouter>
    );

    fireEvent.click(await screen.findByRole('button', { name: /Record manual payment/i }));
    const manualDialog = await screen.findByRole('dialog', { name: /Record manual payment/i });
    const amountInput = within(manualDialog).getByLabelText('Amount received');
    await waitFor(() => expect(amountInput).toHaveValue(1000));
    fireEvent.change(amountInput, { target: { value: '400' } });
    fireEvent.click(within(manualDialog).getByRole('button', { name: 'Record payment' }));

    expect(await screen.findByText('PARTIALLY PAID')).toBeInTheDocument();
    expect(screen.getByText(/Paid:\s*₹400\.00/i)).toBeInTheDocument();
    expect(screen.getByText(/Due:\s*₹600\.00/i)).toBeInTheDocument();
    window.history.pushState({}, '', '/');
  });

  test('computes mixed 0%/5% Pharmacy GST dynamically (₹234.53 + ₹0.36 = ₹234.89) without hardcoded 18% GST', async () => {
    window.history.pushState({}, '', '/reception/billing?mode=pharmacy');
    const savedBills = [];

    global.fetch = jest.fn(async (input, init = {}) => {
      const url = typeof input === 'string' ? input : input.url;
      const method = (init.method || 'GET').toUpperCase();

      if (url.includes('/api/Billing/appointments') && !url.includes('/prescription') && !url.includes('/dispensed-medicines')) {
        return jsonResponse([
          {
            appointmentId: 3017,
            id: 3017,
            patientId: 2017,
            patientName: 'Haripriya',
            doctorId: 1,
            doctorName: 'Doctor',
            hospitalId: 1,
            branchId: 1,
            appointmentDate: new Date().toISOString().slice(0, 10),
            status: 'Completed',
          },
        ]);
      }
      if (url.endsWith('/api/Appointment') || url.endsWith('/api/Patient')) return jsonResponse([]);
      if (url.includes('/api/Billing/appointments/3017/dispensed-medicines')) {
        return jsonResponse({
          appointmentId: 3017,
          subTotal: 234.53,
          gstAmount: 0.36,
          totalAmount: 234.89,
          taxInclusive: false,
          dispensedMedicines: [
            { prescriptionItemId: 1, stockBatchId: 485, medicineName: 'Tab Zero', quantity: 2, unitPrice: 113.62, gstPercentage: 0, lineTotal: 227.24 },
            { prescriptionItemId: 2, stockBatchId: 502, medicineName: 'Tab Five', quantity: 3, unitPrice: 2.43, gstPercentage: 5, lineTotal: 7.29 },
          ],
        });
      }
      if (url.includes('/api/Billing/appointments/3017/prescription')) {
        return jsonResponse({
          appointmentId: 3017,
          medicines: [
            { id: 1, medicineName: 'Tab Zero', prescribedQuantity: 2 },
            { id: 2, medicineName: 'Tab Five', prescribedQuantity: 3 },
          ],
        });
      }
      if (url.includes('/api/hospital-payments/gateway-status')) {
        return jsonResponse({ enabled: true, mode: 'Test', paymentLinksEnabled: true });
      }
      if (url.includes('/api/Billing/pharmacy') && method === 'POST') {
        const created = {
          id: 4025,
          invoiceNumber: 'BILL-4025',
          appointmentId: 3017,
          patientId: 2017,
          patientName: 'Haripriya',
          billingType: 'Pharmacy',
          subTotal: 234.53,
          gstPercentage: 0.15,
          gstAmount: 0.36,
          cgstAmount: 0.18,
          sgstAmount: 0.18,
          totalAmount: 234.89,
          paidAmount: 0,
          outstandingAmount: 234.89,
          status: 'Pending',
          paymentMode: 'Cashfree',
        };
        savedBills.push(created);
        return jsonResponse(created);
      }
      if (url.includes('/api/Billing/pharmacy') && method === 'GET') return jsonResponse(savedBills);
      if (url.includes('/api/Billing/4025')) return jsonResponse({ id: 4025, ...savedBills[0] });
      if (url.includes('/api/hospital-payments/bills/4025/orders')) {
        return jsonResponse({ billingId: 4025, outstandingAmount: 234.89, reservedAmount: 0, availableAmount: 234.89, orders: [], paymentLinks: [] });
      }
      if (url.includes('/api/InvoiceSettings') || url.includes('/api/Billing/payment-instructions')) return jsonResponse({});
      return jsonResponse([]);
    });

    const { container } = render(
      <MemoryRouter initialEntries={['/reception/billing?mode=pharmacy']}>
        <ToastProvider>
          <ReceptionBilling />
        </ToastProvider>
      </MemoryRouter>
    );

    fireEvent.click(await waitFor(() => container.querySelector('.rc-btn-toggle-bill-form')));
    const formSelects = container.querySelectorAll('.rc-billing-form select');
    await waitFor(() => expect(Array.from(formSelects[0].options).some((o) => o.value === '3017')).toBe(true));
    fireEvent.change(formSelects[0], { target: { value: '3017' } });

    await waitFor(() => expect(screen.getByText('Tab Five')).toBeInTheDocument());
    const totalRowText = container.querySelector('.rc-service-total-row').textContent;
    expect(totalRowText).toContain('234.53');
    expect(totalRowText).toContain('0.18');
    expect(totalRowText).toContain('234.89');

    fireEvent.change(formSelects[1], { target: { value: 'Cashfree' } });
    fireEvent.click(screen.getByRole('button', { name: /Submit/i }));

    const dialog = await screen.findByRole('dialog', { name: /Invoice payment/i });
    await waitFor(() => expect(within(dialog).getByText(/Pay Full \(₹234\.89\)/i)).toBeInTheDocument());
    window.history.pushState({}, '', '/');
  });

  test('reads Diagnostic GST percentage and taxInclusive dynamically from lab-tests endpoint', async () => {
    window.history.pushState({}, '', '/reception/billing?mode=diagnostic');
    global.fetch = jest.fn(async (input) => {
      const url = typeof input === 'string' ? input : input.url;
      if (url.includes('/api/Billing/appointments') && !url.includes('/lab-tests')) {
        return jsonResponse([{ appointmentId: 88, id: 88, patientId: 40, patientName: 'Vikram', doctorId: 1, doctorName: 'Dr. Roy', hospitalId: 1, branchId: 1, branchName: 'Main Branch', appointmentDate: new Date().toISOString().slice(0, 10), startTime: '11:30 AM', status: 'Completed' }]);
      }
      if (url.includes('/api/Billing/appointments/88/lab-tests')) {
        return jsonResponse({ appointmentId: 88, gstPercentage: 12, taxInclusive: false, taxType: 'CGST_SGST', labCharge: 500 });
      }
      if (url.includes('/api/Lab/orders')) {
        return jsonResponse([{ labOrderId: 700, appointmentId: 88, testName: 'X-Ray Chest', category: 'Radiology', price: 500, status: 'Completed' }]);
      }
      if (url.includes('/api/hospital-payments/gateway-status')) return jsonResponse({ enabled: true, mode: 'Test', paymentLinksEnabled: true });
      if (url.includes('/api/InvoiceSettings') || url.includes('/api/Billing/payment-instructions')) return jsonResponse({});
      return jsonResponse([]);
    });

    const { container } = render(
      <MemoryRouter initialEntries={['/reception/billing?mode=diagnostic']}>
        <ToastProvider>
          <ReceptionBilling />
        </ToastProvider>
      </MemoryRouter>
    );

    fireEvent.click(await waitFor(() => container.querySelector('.rc-btn-toggle-bill-form')));
    const formSelects = container.querySelectorAll('.rc-billing-form select');
    await waitFor(() => expect(Array.from(formSelects[0].options).some((o) => o.value === '88')).toBe(true));
    fireEvent.change(formSelects[0], { target: { value: '88' } });

    await waitFor(() => expect(screen.getByText('X-Ray Chest')).toBeInTheDocument());
    const totalRowText = container.querySelector('.rc-service-total-row').textContent;
    expect(totalRowText).toContain('500.00');
    expect(totalRowText).toContain('30.00');
    expect(totalRowText).toContain('560.00');
    window.history.pushState({}, '', '/');
  });
});
