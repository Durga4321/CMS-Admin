/** @jest-environment jsdom */
import React from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import * as subscriptions from './utils/subscriptionFlow';
import * as payments from './utils/paymentApi';
import { recordAuditLog } from './pages/SUPERADMIN/superAdminApi';
import SubscriptionCheckoutPage from './Landing/SubscriptionCheckoutPage';
import AdminRegistration from './components/payments/AdminRegistration';
﻿import assert from 'assert';
import { apiUrl, createApiFetch, createApiReadCoordinator, getApiSessionToken, replacePathParams } from './config/api';
// Jest 27 omits Node's fetch globals from its sandbox.
Object.assign(global, require('vm').runInThisContext('({ Headers, Request, Response, AbortController, atob })'));
const base = 'https://cms.test';
const deferred = () => { let resolve, reject; const promise = new Promise((a,b) => { resolve=a; reject=b; }); return {promise,resolve,reject}; };

test('concurrent identical reads share transport but have separately readable bodies', async () => {
  let count = 0; const gate = deferred();
  const read = createApiReadCoordinator(() => { count++; return gate.promise; }, base);
  const a = read('/api/Patient', {headers:{Authorization:'Bearer A'}});
  const b = read('/api/Patient', {headers:{authorization:'Bearer A'}});
  await Promise.resolve(); assert.equal(count,1);
  gate.resolve(new Response('{"id":1}'));
  assert.deepEqual(await (await a).json(), {id:1});
  assert.deepEqual(await (await b).json(), {id:1});
  await read('/api/Patient', {headers:{Authorization:'Bearer A'}});
  assert.equal(count,2); // Refresh after completion still goes to the server.
});
test('different authorization, query filters and credentials remain independent', async () => {
  let count=0;
  const read=createApiReadCoordinator(async () => {count++; return new Response('ok');},base);
  await Promise.all([
    read('/api/Patient?branchId=1',{headers:{Authorization:'A'}}),
    read('/api/Patient?branchId=1',{headers:{Authorization:'B'}}),
    read('/api/Patient?branchId=2',{headers:{Authorization:'A'}}),
    read('/api/Patient?branchId=1',{headers:{Authorization:'A'},credentials:'omit'}),
  ]); assert.equal(count,4);
});
test('reads after mutation never share a read started before it', async () => {
  const gate=deferred(); let reads=0; let writes=0;
  const read=createApiReadCoordinator((url,init) => {
    if(init.method==='PATCH'){writes++;return Promise.resolve(new Response('saved'));}
    reads++; return reads===1 ? gate.promise : Promise.resolve(new Response('Paid'));
  },base);
  const old=read('/api/Billing/17'); await Promise.resolve();
  await read('/api/Billing/17/payment',{method:'PATCH',body:'{}'});
  assert.equal(await (await read('/api/Billing/17')).text(),'Paid');
  gate.resolve(new Response('Pending')); await old;
  assert.equal(reads,2); assert.equal(writes,1);
});
test('failures propagate and retries start another request',async()=>{
  let count=0;
  const read=createApiReadCoordinator(async()=>{count++;throw new Error('offline');},base);
  const result=await Promise.allSettled([read('/api/Lab/orders'),read('/api/Lab/orders')]);
  assert.equal(count,1); assert.ok(result.every(x=>x.status==='rejected'));
  await assert.rejects(read('/api/Lab/orders'),/offline/); assert.equal(count,2);
});
test('cancellable reads, explicit reloads and non API resources are independent',async()=>{
  let count=0; const read=createApiReadCoordinator(async()=>{count++;return new Response('ok');},base);
  const controller=new AbortController();
  await Promise.all([
    read('/api/Patient',{signal:controller.signal}),read('/api/Patient',{signal:controller.signal}),
    read('/api/Patient',{cache:'reload'}),read('/api/Patient',{cache:'reload'}),
    read('/logo.png'),read('/logo.png'),
  ]);assert.equal(count,6);
});
test('HTTP failures are delivered unchanged to every consumer',async()=>{
  let count=0; const read=createApiReadCoordinator(async()=>{count++;return new Response('Forbidden',{status:403});},base);
  const responses=await Promise.all([read('/api/Billing'),read('/api/Billing')]);
  assert.equal(count,1); for(const r of responses){assert.equal(r.status,403);assert.equal(await r.text(),'Forbidden');}
});

test('a read started during a save is not reused after the save finishes',async()=>{
  const write=deferred(); const during=deferred(); let reads=0;
  const read=createApiReadCoordinator((url,init)=>{
    if(init.method==='POST')return write.promise;
    reads++; return reads===1 ? during.promise : Promise.resolve(new Response('fresh'));
  },base);
  const save=read('/api/Billing/pharmacy',{method:'POST',body:'{}'});
  const old=read('/api/Billing/pharmacy'); await Promise.resolve();
  write.resolve(new Response('saved')); await save;
  assert.equal(await (await read('/api/Billing/pharmacy')).text(),'fresh');
  during.resolve(new Response('old')); await old; assert.equal(reads,2);
});
test('writes are never deduplicated and preserve their payloads',async()=>{
  const payloads=[];
  const read=createApiReadCoordinator(async(url,init)=>{payloads.push(init.body);return new Response('ok');},base);
  await Promise.all([read('/api/Lab/orders/1/complete',{method:'PATCH',body:'first'}),read('/api/Lab/orders/1/complete',{method:'PATCH',body:'second'})]);
  assert.deepEqual(payloads,['first','second']);
});
import { billingPaymentStatus, unwrapBillingResponse } from './utils/patientBills';
import { createPaymentApiClient, runVerifiedCheckout } from './utils/paymentApi';
test('billing response status belongs to the invoice', () => {
assert.equal(billingPaymentStatus({data:{bill:{Status:'Paid'}}}), 'Paid');
assert.equal(billingPaymentStatus({result:{billing:{paymentStatus:'Pending'}}}), 'Pending');
assert.equal(billingPaymentStatus({message:'Recorded',paymentMethod:'Cash'}), '');
assert.equal(billingPaymentStatus({bill:{status:'Pending'},payment:{status:'Paid'}}), 'Pending');
assert.equal(unwrapBillingResponse({data:{bill:{id:5}}}).id, 5);

});

const contextFor = (pathname = '/patients') => {
  const values = new Map([['adminToken', 'admin'], ['doctorToken', 'doctor'], ['patientToken', 'patient'], ['token', 'generic']]);
  return {
    location: { origin: new URL(apiUrl('')).origin, pathname },
    localStorage: { getItem: key => values.get(key) || null },
    sessionStorage: { getItem: () => null },
    setTimeout, clearTimeout,
  };
};

test('automatic auth is restricted to the configured API origin', async () => {
  const transport = jest.fn(async () => new Response('{}'));
  const read = createApiFetch(transport, contextFor());
  await read('https://external.test/api/Patient');
  expect(transport).toHaveBeenCalledWith('https://external.test/api/Patient', {});
  await read(apiUrl('Patient'));
  expect(transport.mock.calls[1][1].headers.get('Authorization')).toBe('Bearer admin');
});

test.each(['auth/admin/register', 'auth/admin/verify-otp', 'auth/admin/resend-otp', 'patient-portal/register', 'Auth/login'])(
  '%s stays public even when another account is signed in', async path => {
    const transport = jest.fn(async () => new Response('{}'));
    await createApiFetch(transport, contextFor())(apiUrl(path), { method: 'POST', headers: { Authorization: 'Bearer stale' } });
    expect(transport.mock.calls[0][1].headers.has('Authorization')).toBe(false);
  },
);

test('admin list routes do not select doctor or patient tokens', () => {
  expect(getApiSessionToken(contextFor('/doctors'))).toBe('admin');
  expect(getApiSessionToken(contextFor('/patients'))).toBe('admin');
  expect(getApiSessionToken(contextFor('/doctor/patients'))).toBe('doctor');
  expect(getApiSessionToken(contextFor('/patient/appointments'))).toBe('patient');
});

test('fresh status reads propagate failures instead of returning an earlier success', async () => {
  const transport = jest.fn().mockResolvedValueOnce(new Response('{"status":"Pending"}')).mockRejectedValueOnce(new Error('offline'));
  const read = createApiFetch(transport, contextFor());
  await read(apiUrl('subscriptions/payments/1/status'), { cache: 'no-store' });
  await expect(read(apiUrl('subscriptions/payments/1/status'), { cache: 'no-store' })).rejects.toThrow('offline');
  expect(transport).toHaveBeenCalledTimes(2);
});

test('missing path IDs fail before an invalid API request can be sent', () => {
  expect(() => replacePathParams('Patient/{id}')).toThrow('Missing API path parameter');
  expect(replacePathParams('Patient/{id}', { id: 'a/b' })).toBe('Patient/a%2Fb');
});

test('consolidated payment client keeps registration public and sends documented fields', async () => {
  const fetchImpl = jest.fn(async () => new Response('{"success":true}'));
  const getToken = jest.fn(() => 'staff-token');
  const client = createPaymentApiClient({ url: path => '/api/' + path, getToken, fetchImpl });
  const body = { name: 'Clinic Owner', email: 'owner@example.com', mobileNumber: '9876543210', password: 'Example123!' };
  await client('POST auth/admin/register', { body });
  expect(getToken).not.toHaveBeenCalled();
  const [url, options] = fetchImpl.mock.calls[0];
  expect(url).toBe('/api/auth/admin/register');
  expect(options.headers.Authorization).toBeUndefined();
  expect(JSON.parse(options.body)).toEqual(body);
});

test('consolidated payment client checks protected request IDs and authentication', async () => {
  const fetchImpl = jest.fn(async () => new Response('{"status":"Pending"}'));
  const client = createPaymentApiClient({ url: path => '/api/' + path, getToken: () => 'cms-token', fetchImpl });
  await client('GET cms/subscription-payments/{purchaseId}/status', { params: { purchaseId: 12 } });
  expect(fetchImpl.mock.calls[0][0]).toBe('/api/cms/subscription-payments/12/status');
  expect(fetchImpl.mock.calls[0][1].headers.Authorization).toBe('Bearer cms-token');
  await expect(client('GET cms/subscription-payments/{purchaseId}/status')).rejects.toThrow('purchaseId is required');
  const signedOut = createPaymentApiClient({ url: path => path, getToken: () => '', fetchImpl });
  await expect(signedOut('GET cms/subscription-payments/{purchaseId}/status', { params: { purchaseId: 12 } })).rejects.toThrow('Sign in');
  expect(fetchImpl).toHaveBeenCalledTimes(1);
});

test('financial writes preserve server errors and are never automatically retried', async () => {
  const fetchImpl = jest.fn(async () => new Response('{"message":"Payment is still pending"}', { status: 409 }));
  const client = createPaymentApiClient({ url: path => path, getToken: () => 'token', fetchImpl });
  await expect(client('POST cms/subscription-payments/create-order/{purchaseId}', { params: { purchaseId: 12 } }))
    .rejects.toMatchObject({ status: 409, message: 'Payment is still pending' });
  expect(fetchImpl).toHaveBeenCalledTimes(1);
});

test('checkout returns backend verification and does not treat SDK completion as payment proof', async () => {
  const verify = jest.fn(async () => ({ paymentStatus: 'Pending' }));
  const checkout = jest.fn(async () => ({}));
  const response = { paymentSessionId: 'session-123', mode: 'Test' };
  await expect(runVerifiedCheckout({ response, verify, load: async () => () => ({ checkout }) }))
    .resolves.toEqual({ paymentStatus: 'Pending' });
  expect(checkout).toHaveBeenCalledWith({ paymentSessionId: 'session-123', redirectTarget: '_modal' });
  expect(verify).toHaveBeenCalledTimes(1);
  verify.mockClear();
  await expect(runVerifiedCheckout({ response, verify, load: async () => () => ({ checkout: async () => ({ error: { message: 'Cancelled' } }) }) }))
    .rejects.toThrow('Cancelled');
  expect(verify).not.toHaveBeenCalled();
});

const signInAdminForSubscription = (claims = {}) => {
  const payload = { role: 'Admin', email: 'owner@example.com', name: 'Clinic Owner', exp: Math.floor(Date.now() / 1000) + 3600, ...claims };
  const token = 'header.' + Buffer.from(JSON.stringify(payload)).toString('base64url') + '.signature';
  localStorage.setItem('token', token);
  localStorage.setItem('adminName', 'Clinic Owner');
  localStorage.setItem('adminEmail', 'owner@example.com');
  return token;
};

describe('Admin subscription account and sign-in destination', () => {
  const originalFetch = global.fetch;
  beforeEach(() => { localStorage.clear(); sessionStorage.clear(); });
  afterEach(() => { global.fetch = originalFetch; });

  test('recognizes the Admin JWT when older role storage is missing', () => {
    signInAdminForSubscription();
    expect(subscriptions.hasVerifiedAdminSession()).toBe(true);
    expect(subscriptions.getAdminSubscriptionAccount()).toMatchObject({ email: 'owner@example.com', name: 'Clinic Owner' });
  });

  test('rejects expired tokens and non-Admin claims even with a stored Admin label', () => {
    localStorage.setItem('adminRole', 'Admin');
    signInAdminForSubscription({ exp: 1 });
    expect(subscriptions.hasVerifiedAdminSession()).toBe(false);
    signInAdminForSubscription({ role: 'SuperAdmin' });
    expect(subscriptions.hasVerifiedAdminSession()).toBe(false);
  });

  test('returns to the selected plan after sign-in and consumes the pending return path', async () => {
    subscriptions.rememberSubscriptionPlan({ id: 7 });
    expect(await subscriptions.getAdminSubscriptionDestination()).toBe('/subscribe/7');
    expect(sessionStorage.getItem(subscriptions.SUBSCRIPTION_RETURN_PATH_KEY)).toBeNull();
  });

  test('sends an Admin with no subscription to available plans', async () => {
    signInAdminForSubscription();
    global.fetch = jest.fn(async () => new Response('null'));
    expect(await subscriptions.getAdminSubscriptionDestination()).toBe('/plans');
    expect(global.fetch.mock.calls[0][0]).toContain('/api/subscriptions/my');
  });

  test('keeps an active subscriber on the dashboard and rejects external return URLs', async () => {
    signInAdminForSubscription();
    global.fetch = jest.fn(async () => new Response(JSON.stringify({ status: 'Active', plan: { id: 1, name: 'Basic', durationMonths: 1, price: 100, includesLab: false } })));
    expect(await subscriptions.getAdminSubscriptionDestination('https://external.test')).toBe('/dashboard');
  });

  test('checkout uses the authenticated account and does not require re-entering optional identity fields', async () => {
    signInAdminForSubscription();
    global.fetch = jest.fn(async (url) => new Response(JSON.stringify(String(url).endsWith('/Auth/me')
      ? { role: 'Admin', email: 'owner@example.com' }
      : { purchaseId: 9 })));
    await subscriptions.createSubscriptionCheckout({ subscriptionPlanId: 1, paymentMethod: 'UPI', email: 'another@example.com', mobileNumber: '9999999999' });
    const [url, options] = global.fetch.mock.calls.find(([, options]) => options.method === 'POST');
    expect(url).toContain('/subscriptions/checkout');
    expect(JSON.parse(options.body)).toEqual({ name: 'Clinic Owner', email: 'owner@example.com', subscriptionPlanId: 1, paymentMethod: 'UPI' });
  });
});

const subscriptionTestPlan = { id: 1, name: 'Basic monthly', planType: 'Basic', durationMonths: 1, price: 6999, isActive: true, includesLab: false, includesPharmacy: false, benefits: [], maxBranches: 1, dailyAppointmentLimit: 20 };
const SubscriptionLoginDestination = () => { const location = useLocation(); return <p>Return after login: {location.state?.from}</p>; };

describe('Registered Admin subscription screens', () => {
  beforeEach(() => {
    localStorage.clear(); sessionStorage.clear();
    jest.spyOn(subscriptions, 'fetchSubscriptionPlans').mockResolvedValue([subscriptionTestPlan]);
    jest.spyOn(subscriptions, 'fetchSubscriptionPaymentMethods').mockResolvedValue({ methods: [{ code: 'UPI', name: 'UPI' }], gatewayConfigured: true });
  });
  afterEach(() => jest.restoreAllMocks());

  test('signed-in checkout hides registration and editable personal details and purchases the selected plan', async () => {
    signInAdminForSubscription();
    jest.spyOn(subscriptions, 'fetchAdminSubscriptionAccount').mockResolvedValue({ name: 'Clinic Owner', email: 'owner@example.com', mobileNumber: '9876543210' });
    const checkout = jest.spyOn(subscriptions, 'createSubscriptionCheckout').mockResolvedValue({ purchaseId: 9 });
    jest.spyOn(subscriptions, 'initiateSubscriptionPayment').mockResolvedValue({ paymentStatus: 'Paid' });
    jest.spyOn(subscriptions, 'fetchSubscriptionPaymentStatus').mockResolvedValue({ paymentStatus: 'Paid' });
    render(<MemoryRouter initialEntries={['/subscribe/1']}><Routes>
      <Route path="/subscribe/:planId" element={<SubscriptionCheckoutPage />} />
      <Route path="/subscription" element={<h1>My subscription</h1>} />
    </Routes></MemoryRouter>);
    expect(await screen.findByRole('region', { name: 'Purchasing Admin account' })).toBeInTheDocument();
    expect(screen.getByText('owner@example.com')).toBeInTheDocument();
    expect(screen.queryByLabelText('Full name')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Email address')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Phone number')).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Admin registration' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('checkbox', { name: /I confirm the selected plan/i }));
    fireEvent.click(screen.getByRole('button', { name: /Initiate Payment/i }));
    await waitFor(() => expect(checkout).toHaveBeenCalledWith({ subscriptionPlanId: 1, paymentMethod: 'UPI' }));
    expect(await screen.findByText(/Payment Approved/)).toBeInTheDocument();
    expect(screen.queryByText(/awaiting Admin account creation/i)).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /View my subscription/i }));
    expect(screen.getByRole('heading', { name: 'My subscription' })).toBeInTheDocument();
  });

  test('anonymous checkout preserves the selected plan in the sign-in link', async () => {
    render(<MemoryRouter initialEntries={['/subscribe/1']}><Routes>
      <Route path="/subscribe/:planId" element={<SubscriptionCheckoutPage />} />
      <Route path="/login" element={<SubscriptionLoginDestination />} />
    </Routes></MemoryRouter>);
    fireEvent.click(await screen.findByRole('link', { name: 'Sign in to purchase this plan' }));
    expect(screen.getByText('Return after login: /subscribe/1')).toBeInTheDocument();
    expect(sessionStorage.getItem(subscriptions.SUBSCRIPTION_RETURN_PATH_KEY)).toBe('/subscribe/1');
  });

  test('registration and OTP verification keep the selected plan for the next sign-in', async () => {
    jest.spyOn(payments, 'registerAdmin').mockResolvedValue({ success: true });
    jest.spyOn(payments, 'verifyAdminRegistrationOtp').mockResolvedValue({ success: true });
    render(<MemoryRouter><Routes>
      <Route path="/" element={<AdminRegistration standalone returnTo="/subscribe/1" />} />
      <Route path="/login" element={<SubscriptionLoginDestination />} />
    </Routes></MemoryRouter>);
    fireEvent.change(screen.getByLabelText('Admin name'), { target: { value: 'Clinic Owner' } });
    fireEvent.change(screen.getByLabelText('Registration email'), { target: { value: 'owner@example.com' } });
    fireEvent.change(screen.getByLabelText('Mobile number'), { target: { value: '9876543210' } });
    fireEvent.change(screen.getByLabelText('Registration password'), { target: { value: 'Example123!' } });
    fireEvent.click(screen.getByRole('button', { name: 'Register Admin' }));
    fireEvent.change(await screen.findByLabelText('Registration OTP'), { target: { value: '123456' } });
    fireEvent.click(screen.getByRole('button', { name: 'Verify registration OTP' }));
    fireEvent.click(await screen.findByRole('link', { name: 'Sign in and choose your plan' }));
    expect(screen.getByText('Return after login: /subscribe/1')).toBeInTheDocument();
    expect(JSON.parse(sessionStorage.getItem('cmsAdminRegistration'))).toEqual({ name: 'Clinic Owner', email: 'owner@example.com', mobileNumber: '9876543210' });
  });
});

describe('Billing payment instructions and audit log role guards', () => {
  const originalFetch = global.fetch;
  const makeJwt = (claims) =>
    'header.' + Buffer.from(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600, ...claims })).toString('base64url') + '.signature';

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  afterEach(() => {
    global.fetch = originalFetch;
    jest.restoreAllMocks();
  });

  test('loadInvoicePaymentSettings uses Billing/payment-instructions for activeOnly or non-Admin billing tokens and InvoiceSettings for Admin', async () => {
    const fetchMock = jest.fn(async (url) => {
      if (String(url).includes('/api/Billing/payment-instructions')) {
        return new Response(JSON.stringify({ exists: true, paymentInstructions: { upiId: 'clinic@upi' } }), { status: 200 });
      }
      return new Response(JSON.stringify({
        id: 1,
        invoiceTemplate: JSON.stringify({ paymentInstructions: { upiId: 'admin@upi' }, paymentInstructionsDraft: { upiId: 'draft@upi' } }),
      }), { status: 200 });
    });
    global.fetch = fetchMock;

    localStorage.setItem('token', makeJwt({ role: 'Receptionist', HospitalId: '1', BranchId: '1' }));
    const billingSettings = await payments.loadInvoicePaymentSettings({ activeOnly: true });
    expect(fetchMock.mock.calls[0][0]).toContain('/api/Billing/payment-instructions');
    expect(billingSettings.active).toEqual({ upiId: 'clinic@upi' });

    const autoNonAdminSettings = await payments.loadInvoicePaymentSettings();
    expect(fetchMock.mock.calls[1][0]).toContain('/api/Billing/payment-instructions');
    expect(autoNonAdminSettings.active).toEqual({ upiId: 'clinic@upi' });

    localStorage.setItem('adminToken', makeJwt({ role: 'Admin', HospitalId: '1' }));
    const adminSettings = await payments.loadInvoicePaymentSettings();
    expect(fetchMock.mock.calls[2][0]).toContain('/api/InvoiceSettings');
    expect(adminSettings.draft).toEqual({ upiId: 'draft@upi' });
  });

  test('recordAuditLog skips POST /api/AuditLogs for non-Admin or un-onboarded sessions and posts for clinic Admins', async () => {
    const fetchMock = jest.fn(async () => new Response(JSON.stringify({ id: 10 }), { status: 200 }));
    global.fetch = fetchMock;

    localStorage.setItem('token', makeJwt({ role: 'Receptionist', HospitalId: '1', BranchId: '1' }));
    await recordAuditLog({ action: 'Receptionist logged in', ipAddress: '127.0.0.1' });
    expect(fetchMock).not.toHaveBeenCalled();

    localStorage.setItem('adminToken', makeJwt({ role: 'Admin' }));
    await recordAuditLog({ action: 'Onboarding Admin', ipAddress: '127.0.0.1' });
    expect(fetchMock).not.toHaveBeenCalled();

    localStorage.setItem('adminToken', makeJwt({ role: 'Admin', HospitalId: '1' }));
    await recordAuditLog({ action: 'Admin action', ipAddress: '127.0.0.1' });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][0]).toContain('/api/AuditLogs');
  });
});
