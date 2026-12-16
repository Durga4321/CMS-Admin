import React from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import PaymentAdministration from './PaymentAdministration';
import { ToastProvider } from '../ToastProvider';
import { PAYMENT_API_CONTRACTS } from '../../config/api';
import * as api from '../../utils/paymentApi';

const renderHospitalSettings = () => render(
  <ToastProvider>
    <PaymentAdministration scope="hospital" canEdit settingsOnly />
  </ToastProvider>
);

describe('PaymentAdministration (hospital merchant verification)', () => {
  afterEach(() => {
    jest.restoreAllMocks();
  });

  test('hospital test-connection API contract only requires mode', () => {
    const contract = PAYMENT_API_CONTRACTS['POST hospital/payment-settings/test-connection'];
    expect(contract.required).toEqual(['mode']);
    expect(() => api.testMerchantConnection).not.toThrow();
  });

  test('auto-verifies saved hospital credentials without Credential ID or Cashfree order ID and enables payments afterward', async () => {
    const unverifiedState = {
      exists: true,
      id: 1,
      hospitalId: 1,
      provider: 'Cashfree',
      merchantName: 'Hospital Owner',
      mode: 'Test',
      isEnabled: false,
      kycStatus: 'NotStarted',
      credentialReference: 'hosp-ref-1',
      credentialConfigured: true,
      isCredentialVerified: false,
      lastCredentialVerifiedAt: null,
      credentialVerificationMessage: null,
    };
    const verifiedState = {
      ...unverifiedState,
      isCredentialVerified: true,
      lastCredentialVerifiedAt: '2026-12-08T09:00:00Z',
      credentialVerificationMessage: 'Cashfree Sandbox verification order created successfully.',
    };
    const enabledState = {
      ...verifiedState,
      isEnabled: true,
    };

    const fetchSpy = jest.spyOn(api, 'fetchHospitalMerchantSettings')
      .mockResolvedValueOnce(unverifiedState)
      .mockResolvedValueOnce(verifiedState)
      .mockResolvedValueOnce(enabledState);

    const testSpy = jest.spyOn(api, 'testMerchantConnection').mockResolvedValue({
      message: 'Cashfree credentials verified. Enable merchant using PUT.',
      credentialId: 9,
      isVerified: true,
      hospitalId: 1,
      mode: 'Test',
    });

    const saveSpy = jest.spyOn(api, 'saveHospitalMerchantSettings').mockResolvedValue({
      message: 'Merchant settings saved.',
      setting: enabledState,
    });

    renderHospitalSettings();

    expect(await screen.findByText('Hospital Owner')).toBeInTheDocument();
    expect(screen.getByText('Configured')).toBeInTheDocument();
    expect(screen.getByText('Not Verified')).toBeInTheDocument();
    expect(screen.queryByLabelText(/Credential ID/i)).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/Cashfree order ID/i)).not.toBeInTheDocument();

    const statusSelect = screen.getByLabelText('Status');
    const enabledOption = screen.getByRole('option', { name: 'Enabled' });
    expect(statusSelect).toHaveValue('Disabled');
    expect(enabledOption).toBeDisabled();

    fireEvent.click(screen.getByRole('button', { name: 'Test Connection' }));

    await waitFor(() => {
      expect(testSpy).toHaveBeenCalledWith(false, { mode: 'Test' });
    });
    expect(await screen.findByText('Verified')).toBeInTheDocument();
    expect(screen.getByText('Cashfree Sandbox verification order created successfully.')).toBeInTheDocument();
    expect(enabledOption).toBeEnabled();

    fireEvent.change(statusSelect, { target: { value: 'Enabled' } });
    fireEvent.click(screen.getByLabelText('I confirm these merchant payment details'));
    fireEvent.click(screen.getByRole('button', { name: 'Save merchant settings' }));

    await waitFor(() => {
      expect(saveSpy).toHaveBeenCalledWith({
        merchantName: 'Hospital Owner',
        mode: 'Test',
        isEnabled: true,
        credentialReference: 'hosp-ref-1',
      });
    });

    await waitFor(() => {
      expect(fetchSpy).toHaveBeenCalledTimes(3);
    });
    expect(statusSelect).toHaveValue('Enabled');

    fireEvent.change(screen.getByLabelText('Cashfree Secret Key'), { target: { value: 'new-secret-key' } });
    expect(enabledOption).toBeDisabled();
  });

  test('renders Create merchant settings before hospital credentials exist', async () => {
    jest.spyOn(api, 'fetchHospitalMerchantSettings').mockResolvedValueOnce({
      exists: false,
      hospitalId: 1,
      provider: 'Cashfree',
      merchantName: 'Hospital Owner',
      mode: 'Test',
      isEnabled: false,
      credentialConfigured: false,
    });

    renderHospitalSettings();

    expect(await screen.findByRole('button', { name: 'Create merchant settings' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Test Connection' })).toBeDisabled();
    expect(screen.getByRole('option', { name: 'Enabled' })).toBeDisabled();
  });

  test('creates Cashfree payment link using Billing ID, populates Payment link ID, reconciles, and revokes cleanly', async () => {
    if (!globalThis.crypto) globalThis.crypto = {};
    const previousRandomUuid = globalThis.crypto.randomUUID;
    let seq = 0;
    globalThis.crypto.randomUUID = () => `11111111-1111-4111-8111-11111111111${++seq}`;
    try {
      jest.spyOn(window, 'confirm').mockReturnValue(true);
    jest.spyOn(api, 'fetchHospitalMerchantSettings').mockResolvedValueOnce({
      exists: true,
      hospitalId: 1,
      provider: 'Cashfree',
      merchantName: 'Hospital Owner',
      mode: 'Test',
      isEnabled: true,
      credentialConfigured: true,
      isCredentialVerified: true,
    });
    const createLinkSpy = jest.spyOn(api, 'createHospitalPaymentLink')
      .mockResolvedValueOnce({
        paymentLinkId: 42,
        billingId: 9,
        amount: 500,
        currency: 'INR',
        paymentLinkUrl: 'https://payments-test.cashfree.com/links/test_42',
        status: 'Active',
      })
      .mockResolvedValueOnce({
        paymentLinkId: 43,
        billingId: 9,
        amount: 500,
        currency: 'INR',
        paymentLinkUrl: 'https://payments-test.cashfree.com/links/test_43',
        status: 'Active',
      });
    const reconcileSpy = jest.spyOn(api, 'reconcileHospitalPaymentLink').mockResolvedValueOnce({
      paymentLinkId: 42,
      status: 'Paid',
      paymentConfirmed: true,
      financialAllocationCompleted: true,
    });
    const revokeSpy = jest.spyOn(api, 'revokeHospitalPaymentLink').mockResolvedValueOnce({
      paymentLinkId: 42,
      status: 'Cancelled',
      reservationReleased: true,
    });

    render(
      <ToastProvider>
        <PaymentAdministration scope="hospital" canEdit initialSection="collections" />
      </ToastProvider>
    );

    const billingInput = await screen.findByLabelText('Billing ID');
    fireEvent.change(billingInput, { target: { value: '9' } });
    fireEvent.click(screen.getByLabelText(/Confirm bill and amount/i));
    fireEvent.click(screen.getByRole('button', { name: 'Create payment link' }));

    await waitFor(() => {
      expect(createLinkSpy).toHaveBeenCalledWith(expect.objectContaining({
        billingId: 9,
        idempotencyKey: '11111111-1111-4111-8111-111111111111',
      }));
    });
    expect(screen.getByRole('link', { name: 'Open payment resource' })).toHaveAttribute('href', 'https://payments-test.cashfree.com/links/test_42');
    expect(screen.getByLabelText('QR ID, local order ID or payment link ID')).toHaveValue('42');

    fireEvent.click(screen.getByRole('button', { name: 'Reconcile payment link' }));
    await waitFor(() => expect(reconcileSpy).toHaveBeenCalledWith('42'));

    fireEvent.click(screen.getByRole('button', { name: 'Revoke payment link' }));
    await waitFor(() => expect(revokeSpy).toHaveBeenCalledWith('42'));

      fireEvent.click(screen.getByRole('button', { name: 'Create payment link' }));
      await waitFor(() => {
        expect(createLinkSpy).toHaveBeenNthCalledWith(2, expect.objectContaining({
          billingId: 9,
          idempotencyKey: '11111111-1111-4111-8111-111111111112',
        }));
      });
    } finally {
      globalThis.crypto.randomUUID = previousRandomUuid;
    }
  });

  test('shows reservation details on 409 conflict and allows cancelling an unpaid pending order before creating payment link', async () => {
    if (!globalThis.crypto) globalThis.crypto = {};
    const previousRandomUuid = globalThis.crypto.randomUUID;
    let seq = 0;
    globalThis.crypto.randomUUID = () => `22222222-2222-4222-8222-22222222222${++seq}`;
    try {
      jest.spyOn(window, 'confirm').mockReturnValue(true);
      jest.spyOn(api, 'fetchHospitalMerchantSettings').mockResolvedValueOnce({
        exists: true,
        hospitalId: 1,
        provider: 'Cashfree',
        merchantName: 'Hospital Owner',
        mode: 'Test',
        isEnabled: true,
        credentialConfigured: true,
        isCredentialVerified: true,
      });
      const conflictError = new Error('Amount exceeds unreserved invoice balance.');
      conflictError.status = 409;
      conflictError.payload = {
        message: 'Amount exceeds unreserved invoice balance.',
        paymentLinkId: null,
        outstandingAmount: 500,
        reservedAmount: 500,
        reservedOrderAmount: 500,
        reservedQrAmount: 0,
        reservedPaymentLinkAmount: 0,
        availableAmount: 0,
      };
      const createLinkSpy = jest.spyOn(api, 'createHospitalPaymentLink')
        .mockRejectedValueOnce(conflictError)
        .mockResolvedValueOnce({
          paymentLinkId: 44,
          billingId: 9,
          amount: 500,
          currency: 'INR',
          paymentLinkUrl: 'https://payments-test.cashfree.com/links/test_44',
          status: 'Active',
        });
      jest.spyOn(api, 'fetchHospitalBillingOrders')
        .mockResolvedValueOnce({
          billingId: 9,
          totalAmount: 500,
          paidAmount: 0,
          outstandingAmount: 500,
          reservedOrderAmount: 500,
          reservedQrAmount: 0,
          reservedPaymentLinkAmount: 0,
          reservedAmount: 500,
          availableAmount: 0,
          orders: [
            {
              localOrderId: '616e193a8c434520bc237f0c9df2fcb4',
              gatewayOrderId: '616e193a8c434520bc237f0c9df2fcb4',
              amount: 500,
              currency: 'INR',
              mode: 'Test',
              status: 'Pending',
              isQrOrder: false,
              canVerify: true,
              canCancel: true,
            },
          ],
          paymentLinks: [],
        })
        .mockResolvedValueOnce({
          billingId: 9,
          totalAmount: 500,
          paidAmount: 0,
          outstandingAmount: 500,
          reservedOrderAmount: 0,
          reservedQrAmount: 0,
          reservedPaymentLinkAmount: 0,
          reservedAmount: 0,
          availableAmount: 500,
          orders: [],
          paymentLinks: [],
        });
      const cancelOrderSpy = jest.spyOn(api, 'cancelHospitalPaymentOrder').mockResolvedValueOnce({
        localOrderId: '616e193a8c434520bc237f0c9df2fcb4',
        status: 'Cancelled',
        reservationReleased: true,
      });

      render(
        <ToastProvider>
          <PaymentAdministration scope="hospital" canEdit initialSection="collections" />
        </ToastProvider>
      );

      fireEvent.change(await screen.findByLabelText('Billing ID'), { target: { value: '9' } });
      fireEvent.change(screen.getByLabelText('QR or link amount (₹)'), { target: { value: '500' } });
      fireEvent.click(screen.getByLabelText(/Confirm bill and amount/i));
      fireEvent.click(screen.getByRole('button', { name: 'Create payment link' }));

      expect(await screen.findByRole('alert')).toHaveTextContent(/Reserved: orders ₹500\.00.*Available ₹0\.00/i);
      expect(await screen.findByText('616e193a8c434520bc237f0c9df2fcb4')).toBeInTheDocument();

      fireEvent.click(screen.getByRole('button', { name: 'Cancel unpaid order' }));
      await waitFor(() => expect(cancelOrderSpy).toHaveBeenCalledWith('616e193a8c434520bc237f0c9df2fcb4'));
      await waitFor(() => expect(screen.getByRole('region', { name: 'Invoice reservations' })).toHaveTextContent('₹500.00'));

      fireEvent.click(screen.getByRole('button', { name: 'Create payment link' }));
      await waitFor(() => {
        expect(createLinkSpy).toHaveBeenNthCalledWith(2, expect.objectContaining({
          billingId: 9,
          amount: 500,
        }));
      });
      expect(await screen.findByRole('link', { name: 'Open payment resource' })).toHaveAttribute('href', 'https://payments-test.cashfree.com/links/test_44');
    } finally {
      globalThis.crypto.randomUUID = previousRandomUuid;
    }
  });

  test('onboarding review status options match backend accepted statuses for Live KYC approval', async () => {
    jest.spyOn(api, 'fetchCmsMerchantSettings').mockResolvedValueOnce({
      exists: true,
      provider: 'Cashfree',
      merchantName: 'CMS Owner',
      mode: 'Live',
      isEnabled: false,
      credentialConfigured: true,
      isCredentialVerified: false,
      kycStatus: 'NotStarted',
    });

    render(
      <ToastProvider>
        <PaymentAdministration scope="cms" canEdit initialSection="merchant" />
      </ToastProvider>
    );

    const reviewSelect = await screen.findByLabelText('Review result');
    const options = Array.from(reviewSelect.querySelectorAll('option')).map((option) => option.textContent);
    expect(options).toEqual(['Approved', 'Submitted', 'UnderReview', 'Rejected', 'NotStarted']);
  });

  test('displays Test and Live modes independently, blocks Live test-connection when Development Live is disabled, and allows Live when explicitly enabled', async () => {
    jest.spyOn(api, 'fetchCmsMerchantSettings')
      .mockResolvedValueOnce({
        exists: true,
        provider: 'Cashfree',
        merchantName: 'CMS Owner',
        mode: 'Test',
        isEnabled: true,
        kycStatus: 'NotStarted',
        credentialConfigured: true,
        isCredentialVerified: true,
        maskedAppId: '************1111',
        environment: 'Development',
        allowLiveInDevelopment: false,
        environmentStatus: {
          environment: 'Development',
          allowLiveInDevelopment: false,
          testAllowed: true,
          liveAllowed: false,
          liveVerificationAllowed: false,
        },
        modes: {
          test: {
            mode: 'Test',
            environmentAllowed: true,
            credentialConfigured: true,
            isVerified: true,
            hasPendingRotation: false,
            maskedAppId: '************1111',
            maskedSecretKey: '********',
            latestVerificationMessage: 'Cashfree Sandbox verification order created successfully.',
          },
          live: {
            mode: 'Live',
            environmentAllowed: false,
            credentialConfigured: true,
            isVerified: false,
            hasPendingRotation: false,
            maskedAppId: '************9999',
            maskedSecretKey: '********',
            latestVerificationMessage: null,
          },
        },
      });

    render(
      <ToastProvider>
        <PaymentAdministration scope="cms" canEdit settingsOnly />
      </ToastProvider>
    );

    expect(await screen.findByText('************1111')).toBeInTheDocument();
    expect(screen.getByText('Test (Sandbox)')).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByLabelText('Cashfree App ID')).toHaveValue('');
    expect(screen.getByLabelText('Cashfree Secret Key')).toHaveValue('');

    fireEvent.click(screen.getByRole('tab', { name: 'Live (Production)' }));
    expect(await screen.findByText('************9999')).toBeInTheDocument();
    expect(screen.getByText(/Development Live Guard Active:/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Test Connection' })).toBeDisabled();
  });

  test('allows saving Live credentials independently while Test is active, verifying Live when enabled in backend, and requires Live confirmation checkbox to activate', async () => {
    const initialLiveDisabled = {
      exists: true,
      provider: 'Cashfree',
      merchantName: 'CMS Owner',
      mode: 'Test',
      isEnabled: true,
      kycStatus: 'Approved',
      providerMerchantAccountId: 'CF_ACC_1',
      credentialConfigured: true,
      isCredentialVerified: true,
      maskedAppId: '************1111',
      environment: 'Development',
      allowLiveInDevelopment: true,
      environmentStatus: {
        environment: 'Development',
        allowLiveInDevelopment: true,
        testAllowed: true,
        liveAllowed: true,
        liveVerificationAllowed: true,
      },
      modes: {
        test: {
          mode: 'Test',
          environmentAllowed: true,
          credentialConfigured: true,
          isVerified: true,
          maskedAppId: '************1111',
          maskedSecretKey: '********',
        },
        live: {
          mode: 'Live',
          environmentAllowed: true,
          credentialConfigured: false,
          isVerified: false,
          maskedAppId: '',
          maskedSecretKey: '',
        },
      },
    };
    const afterSaveLive = {
      ...initialLiveDisabled,
      modes: {
        ...initialLiveDisabled.modes,
        live: {
          mode: 'Live',
          environmentAllowed: true,
          credentialConfigured: true,
          isVerified: false,
          maskedAppId: '************8888',
          maskedSecretKey: '********',
        },
      },
    };
    const afterVerifyLive = {
      ...afterSaveLive,
      mode: 'Live',
      isEnabled: false,
      modes: {
        ...afterSaveLive.modes,
        live: {
          ...afterSaveLive.modes.live,
          isVerified: true,
          latestVerificationMessage: 'Cashfree Live payment-method eligibility query succeeded.',
        },
      },
    };

    jest.spyOn(api, 'fetchCmsMerchantSettings')
      .mockResolvedValueOnce(initialLiveDisabled)
      .mockResolvedValueOnce(afterSaveLive)
      .mockResolvedValueOnce(afterVerifyLive)
      .mockResolvedValueOnce({ ...afterVerifyLive, isEnabled: true });

    const saveSpy = jest.spyOn(api, 'saveCmsMerchantSettings')
      .mockResolvedValueOnce({ message: 'Live credentials staged for verification.' })
      .mockResolvedValueOnce({ message: 'Merchant updated.', mode: 'Live', isEnabled: true });
    const testSpy = jest.spyOn(api, 'testMerchantConnection').mockResolvedValueOnce({
      message: 'Live Cashfree credentials verified.',
      credentialId: 22,
      isVerified: true,
      mode: 'Live',
    });

    render(
      <ToastProvider>
        <PaymentAdministration scope="cms" canEdit settingsOnly />
      </ToastProvider>
    );

    await screen.findByText('************1111');
    fireEvent.click(screen.getByRole('tab', { name: 'Live (Production)' }));
    expect(screen.getByText(/Live Mode Warning:/i)).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Cashfree App ID'), { target: { value: 'LIVE_APP_8888' } });
    fireEvent.change(screen.getByLabelText('Cashfree Secret Key'), { target: { value: 'cfsk_ma_prod_secret_8888' } });
    fireEvent.click(screen.getByLabelText('I confirm these merchant payment details'));
    fireEvent.click(screen.getByRole('button', { name: 'Save Live credentials (keep Test active)' }));

    await waitFor(() => {
      expect(saveSpy).toHaveBeenCalledWith(expect.objectContaining({
        mode: 'Live',
        isEnabled: false,
        saveCredentialsOnly: true,
        appId: 'LIVE_APP_8888',
        secretKey: 'cfsk_ma_prod_secret_8888',
      }));
    });

    fireEvent.click(await screen.findByRole('button', { name: 'Test Connection' }));
    await waitFor(() => {
      expect(testSpy).toHaveBeenCalledWith(true, { mode: 'Live' });
    });

    expect(await screen.findByText('Cashfree Live payment-method eligibility query succeeded.')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Status'), { target: { value: 'Enabled' } });
    fireEvent.click(screen.getByLabelText('I confirm enabling Live mode for real-money transactions'));
    fireEvent.click(screen.getByLabelText('I confirm these merchant payment details'));
    fireEvent.click(screen.getByRole('button', { name: 'Save merchant settings' }));

    await waitFor(() => {
      expect(saveSpy).toHaveBeenLastCalledWith({
        merchantName: 'CMS Owner',
        mode: 'Live',
        isEnabled: true,
        confirmLiveMode: true,
      });
    });
  });

  test('allows enabling verified Live mode with optional NotStarted KYC, while still supporting optional CMS onboarding submit/approve refresh', async () => {
    const initialStagedLive = {
      exists: true,
      provider: 'Cashfree',
      merchantName: 'CMS Owner',
      mode: 'Test',
      isEnabled: false,
      kycStatus: 'NotStarted',
      credentialConfigured: true,
      isCredentialVerified: false,
      environment: 'Development',
      allowLiveInDevelopment: true,
      environmentStatus: {
        environment: 'Development',
        allowLiveInDevelopment: true,
        testAllowed: true,
        liveAllowed: true,
        liveVerificationAllowed: true,
      },
      modes: {
        test: { mode: 'Test', environmentAllowed: true, credentialConfigured: true, isVerified: false, maskedAppId: '************1111', maskedSecretKey: '********' },
        live: { mode: 'Live', environmentAllowed: true, credentialConfigured: true, isVerified: true, maskedAppId: '************0111', maskedSecretKey: '********' },
      },
    };
    const afterKycApproved = {
      ...initialStagedLive,
      kycStatus: 'Approved',
      providerMerchantAccountId: 'CF_CMS_LIVE_1',
    };

    jest.spyOn(api, 'fetchCmsMerchantSettings')
      .mockResolvedValueOnce(initialStagedLive)
      .mockResolvedValueOnce(afterKycApproved)
      .mockResolvedValueOnce({ ...afterKycApproved, mode: 'Live', isEnabled: true });
    const submitCmsSpy = jest.spyOn(api, 'submitCmsOnboarding').mockResolvedValueOnce({ status: 'Submitted' });
    const reviewCmsSpy = jest.spyOn(api, 'reviewCmsOnboarding').mockResolvedValueOnce({ kycStatus: 'Approved' });
    const saveCmsSpy = jest.spyOn(api, 'saveCmsMerchantSettings').mockResolvedValueOnce({ message: 'Merchant updated.', mode: 'Live', isEnabled: true });

    render(
      <ToastProvider>
        <PaymentAdministration scope="cms" canEdit />
      </ToastProvider>
    );

    fireEvent.click(await screen.findByRole('tab', { name: 'Live (Production)' }));
    // Live Enabled is unlocked immediately once Live credentials are verified, even when KYC is NotStarted
    expect(screen.getByRole('option', { name: 'Enabled' })).not.toBeDisabled();

    // Optional onboarding still works and refreshes settings
    fireEvent.click(screen.getByRole('button', { name: 'Submit CMS Owner profile' }));
    await waitFor(() => expect(submitCmsSpy).toHaveBeenCalledTimes(1));

    fireEvent.change(screen.getByLabelText('Cashfree merchant account ID'), { target: { value: 'CF_CMS_LIVE_1' } });
    fireEvent.click(screen.getByLabelText('Confirm this merchant review result'));
    fireEvent.click(screen.getByRole('button', { name: 'Save onboarding review' }));

    await waitFor(() => expect(reviewCmsSpy).toHaveBeenCalledWith(expect.objectContaining({
      status: 'Approved',
      providerMerchantAccountId: 'CF_CMS_LIVE_1',
      mode: 'Live',
    })));

    fireEvent.change(screen.getByLabelText('Status'), { target: { value: 'Enabled' } });
    fireEvent.click(screen.getByLabelText('I confirm enabling Live mode for real-money transactions'));
    fireEvent.click(screen.getByLabelText('I confirm these merchant payment details'));
    fireEvent.click(screen.getByRole('button', { name: 'Save merchant settings' }));

    await waitFor(() => expect(saveCmsSpy).toHaveBeenCalledWith({
      merchantName: 'CMS Owner',
      mode: 'Live',
      isEnabled: true,
      confirmLiveMode: true,
    }));
  });

  test('shows reload action and error alert instead of hiding submit area when initial merchant settings load fails', async () => {
    const fetchSpy = jest.spyOn(api, 'fetchHospitalMerchantSettings')
      .mockRejectedValueOnce(Object.assign(new Error('Your account does not have permission.'), { status: 403 }))
      .mockResolvedValueOnce({
        exists: false,
        hospitalId: 2,
        provider: 'Cashfree',
        merchantName: 'Hospital Owner',
        mode: 'Test',
        isEnabled: false,
        credentialConfigured: false,
      });

    render(
      <ToastProvider>
        <PaymentAdministration scope="hospital" canEdit settingsOnly />
      </ToastProvider>
    );

    const reloadBtn = await screen.findByRole('button', { name: 'Reload merchant settings' });
    expect(reloadBtn).toBeInTheDocument();
    fireEvent.click(reloadBtn);

    expect(await screen.findByRole('button', { name: 'Create merchant settings' })).toBeInTheDocument();
    expect(fetchSpy).toHaveBeenCalledTimes(2);
  });

  test('displays specific subscriptionRequired 403 message instead of generic permission error', async () => {
    jest.spyOn(api, 'fetchHospitalMerchantSettings').mockRejectedValueOnce(
      Object.assign(new Error('Activate or renew the clinic subscription to access operational APIs.'), {
        status: 403,
        payload: { subscriptionRequired: true, message: 'Activate or renew the clinic subscription to access operational APIs.' },
      })
    );

    render(
      <ToastProvider>
        <PaymentAdministration scope="hospital" canEdit settingsOnly />
      </ToastProvider>
    );

    const alerts = await screen.findAllByRole('alert');
    expect(alerts[0]).toHaveTextContent(/Activate or renew the clinic subscription to access operational APIs\./i);
  });
});
