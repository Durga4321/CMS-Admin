import React from 'react';
import { MemoryRouter } from 'react-router-dom';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import ReceptionAppointments from './ReceptionAppointments';
import { ToastProvider } from '../../components/ToastProvider';
import * as paymentApi from '../../utils/paymentApi';
import * as scheduleSettings from '../../utils/scheduleSettings';
import * as rolePermissions from '../../utils/rolePermissions';
import { formatDisplayDate } from '../../components/DatePickerField';

describe('ReceptionAppointments Cashfree checkout flow', () => {
  const patients = [
    { id: 2, name: 'Sujitha', phone: '7434236423', hospitalId: 1, branchId: 1 },
  ];
  const doctors = [
    { id: 1, name: 'Doctor', fees: 500, hospitalId: 1, branchId: 1, isActive: true },
  ];

  const buildApiRequest = (onBookAppointment) => jest.fn(async (path, options = {}) => {
    const method = (options.method || 'GET').toUpperCase();
    if (path === 'Appointment' && method === 'POST') {
      return onBookAppointment(JSON.parse(options.body));
    }
    if (path === 'Patient') return patients;
    if (path.startsWith('Doctor/branch/')) return doctors;
    if (path === 'Doctor') return doctors;
    if (path.startsWith('Schedule/day-slots')) {
      return {
        slots: [
          { start: '00:05 AM', end: '00:10 AM', status: 'Available', branchId: 1 },
          { start: '11:55 PM', end: '11:59 PM', status: 'Available', branchId: 1 },
        ],
      };
    }
    if (path.startsWith('Appointment')) return [];
    throw new Error(`Unexpected path: ${method} ${path}`);
  });

  const renderPage = (apiRequest) => render(
    <MemoryRouter>
      <ToastProvider>
        <ReceptionAppointments apiRequest={apiRequest} scopeRecords={(rows) => rows} />
      </ToastProvider>
    </MemoryRouter>
  );

  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem('hospitalId', '1');
    localStorage.setItem('branchId', '1');
    localStorage.setItem('branchName', 'Main Branch');
    localStorage.setItem('receptionistRole', 'Receptionist');
    if (!globalThis.crypto) globalThis.crypto = {};
    if (!globalThis.crypto.randomUUID) {
      globalThis.crypto.randomUUID = () => '11111111-1111-4111-8111-111111111111';
    }
    jest.spyOn(scheduleSettings, 'fetchScheduleSettings').mockResolvedValue({ slotDuration: 5 });
    jest.spyOn(rolePermissions, 'useRolePermissionsSync').mockImplementation(() => {});
    jest.spyOn(rolePermissions, 'canUseModulePermission').mockReturnValue(true);
  });

  afterEach(() => {
    jest.restoreAllMocks();
  });

  test('UPI/Cashfree booking reserves unpaid appointment, opens Cashfree checkout, verifies payment, and uses verified gatewayPaymentId', async () => {
    const bookingBodies = [];
    const apiRequest = buildApiRequest((body) => {
      bookingBodies.push(body);
      return {
        message: 'Appointment reserved. Complete Cashfree payment to confirm.',
        appointmentId: 41,
        billingId: 88,
        branchId: 1,
        tokenNumber: 'TKN002',
        consultationFee: 500,
        paymentMode: 'Cashfree',
        paymentStatus: 'Pending',
      };
    });

    const createOrderSpy = jest.spyOn(paymentApi, 'createHospitalPaymentOrder').mockResolvedValue({
      localOrderId: 'loc-order-41',
      gatewayOrderId: 'loc-order-41',
      paymentSessionId: 'session_cf_test_41',
      amount: 500,
      currency: 'INR',
      mode: 'Test',
    });

    const checkoutSpy = jest.spyOn(paymentApi, 'runVerifiedCheckout').mockImplementation(async ({ response, verify }) => {
      expect(response.paymentSessionId).toBe('session_cf_test_41');
      return verify({ cashfreePaymentId: 'cf_pay_987654' });
    });

    const verifySpy = jest.spyOn(paymentApi, 'verifyHospitalPayment').mockResolvedValue({
      status: 'Reconciled',
      paymentStatus: 'Captured',
      localOrderId: 'loc-order-41',
      gatewayPaymentId: 'cf_pay_987654',
      mode: 'Test',
      paymentConfirmed: true,
      financialAllocationCompleted: true,
    });

    renderPage(apiRequest);

    const patientInput = await screen.findByLabelText('Search patient by name');
    fireEvent.focus(patientInput);
    fireEvent.click(await screen.findByRole('option', { name: /Sujitha/i }));

    const tomorrow = new Date(Date.now() + 86400000).toISOString().slice(0, 10);
    const dateInput = screen.getByPlaceholderText('DD-MM-YYYY');
    fireEvent.change(dateInput, { target: { value: formatDisplayDate(tomorrow) } });
    fireEvent.change(screen.getByPlaceholderText('Select or type complaint'), {
      target: { value: 'Fever' },
    });

    const futureSlotBtn = await screen.findByRole('button', { name: /11:55 PM - 11:59 PM/i });
    fireEvent.click(futureSlotBtn);

    fireEvent.click(screen.getByRole('button', { name: /Confirm Consultation Booking/i }));

    const modeSelect = await screen.findByLabelText('Payment Mode');
    expect(modeSelect).toHaveValue('Cashfree');
    fireEvent.change(modeSelect, { target: { value: 'UPI' } });

    fireEvent.click(screen.getByRole('button', { name: /Pay Now/i }));

    await waitFor(() => {
      expect(bookingBodies).toHaveLength(1);
    });
    expect(bookingBodies[0].paymentMode).toBe('Cashfree');
    expect(bookingBodies[0].paymentStatus).toBe('Pending');
    expect(bookingBodies[0].transactionId).toBeNull();
    expect(String(bookingBodies[0].transactionId || '')).not.toMatch(/^CONS-/);

    await waitFor(() => {
      expect(createOrderSpy).toHaveBeenCalledWith({
        billingId: 88,
        amount: 500,
        idempotencyKey: expect.any(String),
      });
    });
    expect(checkoutSpy).toHaveBeenCalledTimes(1);
    expect(verifySpy).toHaveBeenCalledWith({
      localOrderId: 'loc-order-41',
      cashfreePaymentId: 'cf_pay_987654',
    });

    expect(await screen.findByText(/Booking confirmed/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Preview/i }));
    expect(await screen.findByText('cf_pay_987654')).toBeInTheDocument();
  });

  test('Cash payment sends Paid without locally fabricated CONS transactionId and disables past today slots', async () => {
    const bookingBodies = [];
    const apiRequest = buildApiRequest((body) => {
      bookingBodies.push(body);
      return {
        message: 'Appointment booked successfully',
        appointmentId: 42,
        billingId: 89,
        tokenNumber: 'TKN003',
        consultationFee: 500,
        paymentMode: 'Cash',
        paymentStatus: 'Paid',
      };
    });

    const createOrderSpy = jest.spyOn(paymentApi, 'createHospitalPaymentOrder');
    renderPage(apiRequest);

    const patientInput = await screen.findByLabelText('Search patient by name');
    fireEvent.focus(patientInput);
    fireEvent.click(await screen.findByRole('option', { name: /Sujitha/i }));

    const pastTodaySlot = await screen.findByRole('button', { name: /00:05 AM - 00:10 AM/i });
    expect(pastTodaySlot).toBeDisabled();

    const futureTodaySlot = screen.getByRole('button', { name: /11:55 PM - 11:59 PM/i });
    expect(futureTodaySlot).toBeEnabled();
    fireEvent.click(futureTodaySlot);
    fireEvent.change(screen.getByPlaceholderText('Select or type complaint'), {
      target: { value: 'Fever' },
    });

    fireEvent.click(screen.getByRole('button', { name: /Confirm Consultation Booking/i }));
    fireEvent.change(await screen.findByLabelText('Payment Mode'), { target: { value: 'Cash' } });
    fireEvent.click(screen.getByRole('button', { name: /Pay Now/i }));

    await waitFor(() => {
      expect(bookingBodies).toHaveLength(1);
    });
    expect(bookingBodies[0].paymentMode).toBe('Cash');
    expect(bookingBodies[0].paymentStatus).toBe('Paid');
    expect(bookingBodies[0].transactionId).toBeNull();
    expect(createOrderSpy).not.toHaveBeenCalled();
    expect(await screen.findByText(/Booking confirmed/i)).toBeInTheDocument();
  });

  test('reuses pending appointment and order when Cashfree verification is retried via Refresh Payment Status', async () => {
    const bookingBodies = [];
    const apiRequest = buildApiRequest((body) => {
      bookingBodies.push(body);
      return {
        message: 'Appointment reserved. Complete Cashfree payment to confirm.',
        appointmentId: 43,
        billingId: 90,
        tokenNumber: 'TKN004',
        consultationFee: 500,
        paymentMode: 'Cashfree',
        paymentStatus: 'Pending',
      };
    });

    jest.spyOn(paymentApi, 'createHospitalPaymentOrder').mockResolvedValue({
      localOrderId: 'loc-order-43',
      gatewayOrderId: 'loc-order-43',
      paymentSessionId: 'session_cf_test_43',
      amount: 500,
      currency: 'INR',
      mode: 'Test',
    });

    jest.spyOn(paymentApi, 'runVerifiedCheckout').mockRejectedValueOnce(
      new Error('Payment confirmation pending.')
    );

    const verifySpy = jest.spyOn(paymentApi, 'verifyHospitalPayment').mockResolvedValueOnce({
      status: 'Reconciled',
      paymentStatus: 'Captured',
      localOrderId: 'loc-order-43',
      gatewayPaymentId: 'cf_pay_retry_43',
      mode: 'Test',
      paymentConfirmed: true,
      financialAllocationCompleted: true,
    });

    renderPage(apiRequest);

    const patientInput = await screen.findByLabelText('Search patient by name');
    fireEvent.focus(patientInput);
    fireEvent.click(await screen.findByRole('option', { name: /Sujitha/i }));

    const tomorrow = new Date(Date.now() + 86400000).toISOString().slice(0, 10);
    fireEvent.change(screen.getByPlaceholderText('DD-MM-YYYY'), {
      target: { value: formatDisplayDate(tomorrow) },
    });
    fireEvent.change(screen.getByPlaceholderText('Select or type complaint'), {
      target: { value: 'Fever' },
    });

    fireEvent.click(await screen.findByRole('button', { name: /11:55 PM - 11:59 PM/i }));
    fireEvent.click(screen.getByRole('button', { name: /Confirm Consultation Booking/i }));
    fireEvent.click(await screen.findByRole('button', { name: /Pay Now/i }));

    expect(await screen.findByText(/Appointment #43/i)).toBeInTheDocument();
    expect(bookingBodies).toHaveLength(1);

    fireEvent.click(screen.getByRole('button', { name: /Refresh Payment Status/i }));

    await waitFor(() => {
      expect(verifySpy).toHaveBeenCalledWith({ localOrderId: 'loc-order-43' });
    });
    expect(bookingBodies).toHaveLength(1);
    expect(await screen.findByText(/Booking confirmed/i)).toBeInTheDocument();
  });
});
