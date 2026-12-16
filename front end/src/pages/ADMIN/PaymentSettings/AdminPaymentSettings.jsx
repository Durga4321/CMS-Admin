import React, { useEffect, useRef, useState } from 'react';
import { Link, Navigate, useParams } from 'react-router-dom';
import { Wallet, Smartphone, Landmark, CreditCard, Upload, Eye, X, CheckCircle2 } from 'lucide-react';
import { getRoleProfile } from '../../../profile/sessionProfile';
import { canUseModulePermission } from '../../../utils/rolePermissions';
import { loadInvoicePaymentSettings, saveInvoicePaymentSettings } from '../../../utils/paymentApi';
import PaymentAdministration from '../../../components/payments/PaymentAdministration';
import './AdminPaymentSettings.css';

const defaults = {
  upiId: '', upiQr: null, bankProof: null, netBankingEnabled: true, netBankingGateway: 'Cashfree', netBankingBanks: '',
  netBankingInstructions: 'Select your bank at checkout and authorise the payment through your bank.',
  accountHolderName: '', bankName: '', accountNumber: '', ifscCode: '', branch: '', cardGateway: 'Cashfree', cardInstructions: '',
  terms: '1. Payment should be made against this invoice as per the agreed payment terms.\n2. Please mention the invoice number in all payment references.\n3. Any billing discrepancy should be reported within 7 days from the invoice date.\n4. Services are subject to the agreed scope and commercial terms.',
  footerText: 'Thank you for choosing us! This is a system-generated invoice and does not require a physical signature.',
};
const Input = ({ title, name, form, change, ...props }) => <label className="payment-instruction-field"><span>{title}</span><input name={name} value={form[name] || ''} onChange={change} {...props} /></label>;
const Notes = ({ title, name, form, change }) => <label className="payment-instruction-field"><span>{title}</span><textarea rows={3} name={name} value={form[name] || ''} onChange={change} /></label>;

export default function AdminPaymentSettings() {
  const { method } = useParams();
  const canEdit = canUseModulePermission(getRoleProfile('admin'), 'Settings', 'Edit');
  const [form, setForm] = useState(defaults);
  const [loading, setLoading] = useState(true), [busy, setBusy] = useState(false), [ready, setReady] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [error, setError] = useState(''), [message, setMessage] = useState(''), [preview, setPreview] = useState(false), [active, setActive] = useState(false);
  const lock = useRef(false);
  const load = async () => {
    setLoading(true); setReady(false); setError('');
    try { const data = await loadInvoicePaymentSettings(); setForm({ ...defaults, ...(data.draft || {}), cardGateway: 'Cashfree', netBankingGateway: 'Cashfree' }); setActive(Boolean(data.active)); setReady(true); }
    catch (failure) { setError(failure.message || 'Unable to load payment settings.'); }
    finally { setLoading(false); }
  };
  useEffect(() => { load(); }, []);
  useEffect(() => { if (['upi','bank','cards'].includes(method) && !loading) document.getElementById('payment-instructions-' + method)?.scrollIntoView({ block: 'start', behavior: 'smooth' }); }, [method, loading]);
  const change = event => { const { name, value, type, checked } = event.target; setForm(current => ({ ...current, [name]: type === 'checkbox' ? checked : name === 'ifscCode' ? value.toUpperCase() : value })); setMessage(''); };
  const upload = async (event, key) => {
    const file = event.target.files?.[0]; if (!file) return;
    setError(''); setMessage('');
    const allowed = key === 'upiQr' ? ['image/png','image/jpeg','image/webp'] : ['application/pdf','image/png','image/jpeg'];
    if (!allowed.includes(file.type)) { setError('Choose ' + (key === 'upiQr' ? 'a PNG, JPG or WebP QR image.' : 'a PDF, PNG or JPG bank document.')); event.target.value = ''; return; }
    if (file.size > (key === 'upiQr' ? 1 : 2) * 1024 * 1024) { setError('Choose a file smaller than ' + (key === 'upiQr' ? '1' : '2') + ' MB.'); event.target.value = ''; return; }
    setUploading(true);
    try { const dataUrl = await new Promise((resolve, reject) => { const reader = new FileReader(); reader.onload = () => resolve(reader.result); reader.onerror = () => reject(new Error('The file could not be read.')); reader.readAsDataURL(file); }); setForm(current => ({ ...current, [key]: { name: file.name, type: file.type, size: file.size, dataUrl } })); }
    catch (failure) { setError(failure.message); }
    finally { setUploading(false); }
  };
  const save = async activate => {
    if (!canEdit || !ready || lock.current) return;
    lock.current = true; setBusy(true); setError(''); setMessage('');
    try {
      const body = { ...form, upiId: form.upiId.trim(), ifscCode: form.ifscCode.trim().toUpperCase(), accountNumber: form.accountNumber.trim(), cardGateway: 'Cashfree', netBankingGateway: 'Cashfree' };
      if (body.upiId && !/^[a-zA-Z0-9._-]+@[a-zA-Z0-9.-]+$/.test(body.upiId)) throw new Error('Enter a valid UPI ID such as merchant@bank.');
      const hasBank = [body.accountHolderName, body.bankName, body.accountNumber, body.ifscCode].some(Boolean);
      if (activate && hasBank && (!body.accountHolderName.trim() || !body.bankName.trim() || !/^\d{6,24}$/.test(body.accountNumber) || !/^[A-Z]{4}0[A-Z0-9]{6}$/.test(body.ifscCode))) throw new Error('Complete the account holder, bank name, account number and valid IFSC code before activation.');
      const saved = await saveInvoicePaymentSettings(body, activate);
      setForm({ ...defaults, ...saved.draft }); setActive(Boolean(saved.active));
      setMessage(activate ? 'Payment instructions and uploads saved and activated.' : 'Draft saved. Active payment instructions remain unchanged.');
    } catch (failure) { setError(failure.message); }
    finally { setBusy(false); lock.current = false; }
  };
  if (method && !['upi','bank','cards','gateway','operations'].includes(method)) return <Navigate to="/payment-settings" replace />;
  const gatewayPage = ['gateway','operations'].includes(method);
  return <main className="payment-settings-page payment-instructions-page">
    <header className="payment-settings-heading"><div className="payment-settings-title-icon"><Wallet size={26} /></div><div><h1>Payment Settings</h1><p>Manage invoice payment details, documents and your Cashfree merchant account.</p></div><span className={'payment-instructions-badge ' + (active ? 'is-active' : '')}>{active ? 'Instructions active' : 'Not activated'}</span></header>
    <nav className="payment-settings-tabs" aria-label="Payment settings sections"><Link to="/payment-settings" aria-current={!gatewayPage ? 'page' : undefined}>Payment methods &amp; uploads</Link><Link to="/payment-settings/gateway" aria-current={method === 'gateway' ? 'page' : undefined}>Cashfree gateway</Link><Link to="/payment-settings/operations" aria-current={method === 'operations' ? 'page' : undefined}>Payments &amp; reports</Link></nav>
    {gatewayPage ? <PaymentAdministration key={method} scope="hospital" canEdit={canEdit} initialSection={method === 'operations' ? 'reports' : 'merchant'} /> : <>
      {loading && <p role="status">Loading saved payment instructions...</p>}
      {error && <div role="alert" className="payment-instructions-alert">{error} {!ready && <button type="button" onClick={load}>Retry</button>}</div>}
      {message && <div role="status" className="payment-instructions-success"><CheckCircle2 size={18} />{message}</div>}
      {!canEdit && <p>You have view-only access to payment settings.</p>}
      <form onSubmit={event => { event.preventDefault(); save(true); }}>
        <fieldset disabled={!canEdit || loading || busy || uploading || !ready} className="payment-instructions-fieldset">
          <section className="payment-instructions-card"><h2>Payment Methods &amp; Instructions</h2><p>Add your UPI ID, internet banking options, settlement bank details and card payment instructions for invoices and receipts.</p>
            <section id="payment-instructions-upi" className="payment-instructions-section"><h3><Smartphone size={20} />UPI Payment (PhonePe / GPay / Paytm)</h3><p>Dynamic invoice QR payments are verified through your hospital Cashfree account.</p><Input title="UPI ID (VPA)" name="upiId" placeholder="merchant@bank" form={form} change={change} /><small>Enter your PhonePe, Google Pay or BHIM UPI ID.</small><label className="payment-instructions-upload"><Upload size={20} /><span>Upload merchant UPI QR image<small>PNG, JPG or WebP, up to 1 MB</small></span><input type="file" accept="image/png,image/jpeg,image/webp" onChange={event => upload(event, 'upiQr')} /></label>{form.upiQr && <div className="payment-upload-preview"><img src={form.upiQr.dataUrl} alt="Uploaded merchant UPI QR" /><span>{form.upiQr.name}</span><button type="button" onClick={() => setForm(current => ({ ...current, upiQr: null }))}>Remove image</button></div>}</section>
            <section className="payment-instructions-section"><h3><Landmark size={20} />Internet Banking (NetBanking) Configuration</h3><p>Configure payment instructions for the internet banking checkout tab.</p><label className="payment-instructions-check"><input type="checkbox" name="netBankingEnabled" checked={form.netBankingEnabled} onChange={change} />Enable internet banking on invoice checkout</label><label className="payment-instruction-field"><span>Internet Banking Gateway</span><select value="Cashfree" disabled><option>Cashfree NetBanking</option></select></label><Input title="NetBanking Banks (optional)" name="netBankingBanks" placeholder="Leave blank for all supported banks" form={form} change={change} /><small>Available banks are selected within Cashfree checkout.</small><Notes title="Internet Banking Instructions" name="netBankingInstructions" form={form} change={change} /></section>
            <section id="payment-instructions-bank" className="payment-instructions-section"><h3><Landmark size={20} />Settlement / Receiving Bank Account</h3><p>Optional account information for invoice presentation and receipts. Cashfree settlement routing is managed in your merchant account.</p><Input title="Account Holder Name" name="accountHolderName" form={form} change={change} autoComplete="off" /><Input title="Bank Name" name="bankName" form={form} change={change} /><Input title="Account Number" name="accountNumber" form={form} change={change} inputMode="numeric" autoComplete="off" /><Input title="IFSC Code" name="ifscCode" form={form} change={change} maxLength={11} /><Input title="Branch" name="branch" form={form} change={change} /><label className="payment-instructions-upload"><Upload size={20} /><span>Upload bank proof<small>Cancelled cheque or passbook: PDF, PNG or JPG, up to 2 MB</small></span><input type="file" accept="application/pdf,image/png,image/jpeg" onChange={event => upload(event, 'bankProof')} /></label>{form.bankProof && <div className="payment-upload-preview"><span>{form.bankProof.name}</span><a href={form.bankProof.dataUrl} download={form.bankProof.name}>Download saved document</a><button type="button" onClick={() => setForm(current => ({ ...current, bankProof: null }))}>Remove document</button></div>}</section>
            <section id="payment-instructions-cards" className="payment-instructions-section"><h3><CreditCard size={20} />Credit / Debit Cards &amp; Cashfree</h3><p>Use the Cashfree gateway tab to configure Test / Live credentials.</p><label className="payment-instruction-field"><span>Payment Gateway</span><select value="Cashfree" disabled><option>Cashfree</option></select></label><Notes title="Card Payment Instructions" name="cardInstructions" form={form} change={change} /></section>
          </section>
          <Notes title="Terms and conditions" name="terms" form={form} change={change} /><Notes title="Footer text" name="footerText" form={form} change={change} />
          <div className="payment-instructions-actions"><Link to="/dashboard">Back</Link><button type="button" onClick={() => save(false)}>{busy ? 'Saving...' : 'Save as Draft'}</button><button type="button" onClick={() => setPreview(true)}><Eye size={17} />Preview</button><button type="submit" className="payment-instructions-activate">{busy ? 'Saving...' : 'Save & Activate'}</button></div>
        </fieldset>
      </form>
      {preview && <div className="payment-instructions-modal" role="dialog" aria-modal="true" aria-label="Payment instruction preview"><section><button className="payment-preview-close" type="button" onClick={() => setPreview(false)} aria-label="Close preview"><X /></button><h2>Invoice payment instructions</h2><h3>UPI</h3><p>{form.upiId || 'Pay using the invoice Cashfree QR.'}</p>{form.upiQr && <img className="payment-preview-qr" src={form.upiQr.dataUrl} alt="Merchant QR preview" />}<h3>Internet banking</h3><p>{form.netBankingEnabled ? form.netBankingInstructions : 'Not enabled'}</p>{form.bankName && <><h3>Receiving account</h3><p>{form.accountHolderName} / {form.bankName}</p><p>Account: {form.accountNumber} / IFSC: {form.ifscCode}</p></>}<h3>Cards</h3><p>{form.cardInstructions || 'Pay securely through Cashfree checkout.'}</p><h3>Terms</h3><p style={{ whiteSpace: 'pre-line' }}>{form.terms}</p><p>{form.footerText}</p></section></div>}
    </>}
  </main>;
}
