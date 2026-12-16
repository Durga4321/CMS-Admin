import React, { useState, useRef } from 'react';
import { PAYMENT_API_CONTRACTS } from '../../config/api';
import { paymentApi } from '../../utils/paymentApi';
import { publicPaymentData, unwrapPaymentData, paymentRecordList } from '../../utils/paymentApi';

const human = value => value.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/[-_]/g, ' ').replace(/^./, c => c.toUpperCase());
const operationTitle = ([key, contract]) => {
  const segments = contract.path.split('/').filter(part => !part.startsWith('{'));
  const final = segments[segments.length - 1];
  const noun = segments.includes('disputes') ? 'dispute' : segments.includes('settlements') ? 'settlement' : segments.includes('links') ? 'payment link' : segments.includes('qrs') ? 'QR payment' : 'payment';
  const titles = { 'verify-payment': 'Verify original payment', 'validate-action': 'Check dispute action eligibility', 'action-status': 'Latest dispute action status', 'financial-exposure': 'View financial exposure', 'test-connection': 'Test merchant credentials', 'hospital-chargebacks': 'Hospital chargeback overview', 'payment-context': 'Appointment invoice details', 'documents': 'Upload dispute evidence', 'contest': 'Contest dispute', 'accept': 'Accept dispute', 'recover': 'Recover webhook event', 'import': 'Import chargeback candidates', 'adjustments': 'Chargeback adjustment history', 'inbox': 'Webhook inbox', 'paged': 'Browse disputes', 'reconcile': 'Reconcile ' + noun, 'sync': 'Sync settlement summaries', 'revoke': 'Cancel payment link', 'actions': 'Dispute action history', 'discover': 'Discover payment disputes' };
  return titles[final] || (contract.method === 'GET' ? 'View ' : contract.method === 'POST' ? 'Create ' : 'Update ') + human(final);
};
const category = path => /disput|chargeback/.test(path) ? 'Disputes & chargebacks' : /settlement/.test(path) ? 'Settlements' : /qrs|links/.test(path) ? 'Payment requests' : /setting|onboarding/.test(path) ? 'Merchant configuration' : 'Reports & accounts';
const fieldTitle = name => ({ mode: 'Payment environment', billingId: 'Invoice ID', localOrderId: 'Local order ID', credentialId: 'Saved credential ID', gatewayPaymentId: 'Cashfree payment ID', qrId: 'QR ID', from: 'From date', to: 'To date', pageSize: 'Records per page', providerMerchantAccountId: 'Cashfree merchant account ID' }[name] || human(name));
const formatValue = value => value == null ? '—' : typeof value === 'boolean' ? value ? 'Yes' : 'No' : typeof value === 'object' ? JSON.stringify(value) : String(value);

export default function PaymentOperations({ cms, canEdit }) {
  const operations = Object.entries(PAYMENT_API_CONTRACTS).filter(([key, c]) => !c.disabled && (cms
    ? c.auth === 'superadmin' && /payment|onboarding|resend-credentials/.test(key)
    : c.auth === 'hospital' && /disput|chargeback|qrs|links|test-connection|settlements|revenue\/branches|payment-context|refunds\/reconcile/.test(key)));
  const groups = [...new Set(operations.map(([, c]) => category(c.path)))];
  const [group, setGroup] = useState(groups[0]);
  const selectedOperations = operations.filter(([, c]) => category(c.path) === group);
  const [selected, setSelected] = useState('');
  const operation = selectedOperations.some(([key]) => key === selected) ? selected : selectedOperations[0]?.[0];
  const [values, setValues] = useState({}); const [file, setFile] = useState(null);
  const [result, setResult] = useState(null); const [error, setError] = useState(''); const [busy, setBusy] = useState(false);
  const lock = useRef(false); const attempt = useRef(null);
  const contract = PAYMENT_API_CONTRACTS[operation];
  if (!contract) return null;
  const params = [...contract.path.matchAll(/\{([^}]+)\}/g)].map(m => m[1]);
  const change = (name, value) => { setValues(v => ({ ...v, [name]: value })); attempt.current = null; };
  const reset = () => { setValues({}); setResult(null); setError(''); setFile(null); attempt.current = null; };
  const data = publicPaymentData(unwrapPaymentData(result));
  const records = data == null ? [] : paymentRecordList(data);
  const columns = [...new Set(records.flatMap(record => record && typeof record === 'object' ? Object.keys(record) : []))];
  return <section className="payment-operations-workspace">
    <header className="payment-workspace-heading"><span className="payment-eyebrow">CASHFREE OPERATIONS</span><h3>Financial operations</h3><p>Review payment evidence, recover pending records and manage merchant activity.</p></header>
    <div className="payment-operation-groups" aria-label="Operation categories">{groups.map(item => <button type="button" disabled={busy} key={item} aria-pressed={item === group} onClick={() => { setGroup(item); setSelected(''); reset(); }}>{item}</button>)}</div>
    <label>Choose a task<select value={operation} disabled={busy} onChange={event => { setSelected(event.target.value); reset(); }}>{selectedOperations.map(entry => <option key={entry[0]} value={entry[0]}>{operationTitle(entry)}</option>)}</select></label>
    <form onSubmit={async event => {
      event.preventDefault(); if (lock.current) return; lock.current = true; setBusy(true); setError(''); setResult(null);
      try {
        const pick = names => Object.fromEntries(names.filter(name => values[name] !== undefined && values[name] !== '').map(name => [name, values[name]]));
        const query = pick(contract.query); const body = contract.fields ? pick(contract.fields) : undefined;
        for (const target of [query, body]) if (target) for (const name of ['amount','expiryHours','page','pageSize','limit','minimumAgeMinutes','credentialId','billingId']) if (target[name] != null) {
          const value = Number(target[name]); if (!Number.isFinite(value) || value <= 0 || (name !== 'amount' && !Number.isSafeInteger(value))) throw new Error(fieldTitle(name) + ' must be a positive number.'); target[name] = value;
        }
        for (const name of ['rows','payments','documentIds']) if (body?.[name]) { body[name] = JSON.parse(body[name]); if (!Array.isArray(body[name])) throw new Error(fieldTitle(name) + ' must contain a list.'); }
        if (body?.isEnabled != null) body.isEnabled = body.isEnabled === 'true';
        if (operation === 'POST cms/payments/reports/settlements/sync' && values.mode !== 'Live') throw new Error('CMS settlement sync requires Live mode.');
        if (/\/(accept|contest|revoke|refunds|resend-credentials)$/.test(contract.path) && !window.confirm('Confirm: ' + operationTitle([operation, contract]) + '?')) return;
        if (!attempt.current) attempt.current = crypto.randomUUID();
        if (body && contract.fields.includes('idempotencyKey')) body.idempotencyKey = attempt.current;
        setResult(await paymentApi(operation, { params: pick(params), query, body, file, idempotencyKey: attempt.current }));
      } catch (failure) { setError(failure.message); } finally { setValues(v => ({ ...v, secretKey: '' })); lock.current = false; setBusy(false); }
    }}><fieldset disabled={busy || (contract.method !== 'GET' && !canEdit)}><div className="payment-api-grid">
      {[...new Set([...params, ...contract.query, ...(contract.fields || []).filter(name => name !== 'idempotencyKey')])].map(name => <label key={name}>{fieldTitle(name)}{['mode','action','isEnabled'].includes(name)
        ? <select value={values[name] || ''} required={contract.required?.includes(name)} onChange={event => change(name, event.target.value)}><option value="">Select</option>{(name === 'mode' ? ['Test','Live', ...(contract.method === 'GET' && /disput|report/.test(contract.path) ? ['All'] : [])] : name === 'action' ? ['Contest','Accept'] : ['true','false']).map(value => <option key={value}>{value}</option>)}</select>
        : ['rows','payments','documentIds'].includes(name) ? <textarea value={values[name] || ''} onChange={event => change(name, event.target.value)} placeholder="Enter a JSON list" />
        : <input type={name === 'secretKey' ? 'password' : ['from','to','fromUtc','toUtc'].includes(name) ? 'datetime-local' : ['amount','page','pageSize','expiryHours','limit','minimumAgeMinutes'].includes(name) ? 'number' : 'text'} min={name === 'amount' ? '.01' : '1'} step={name === 'amount' ? '.01' : undefined} value={values[name] || ''} required={params.includes(name) || contract.required?.includes(name)} onChange={event => change(name, event.target.value)} autoComplete="off" />}</label>)}
      {contract.upload && <label>Evidence file<input key={operation} type="file" accept="application/pdf,image/jpeg,image/png" required onChange={event => { setFile(event.target.files[0]); attempt.current = null; }} /></label>}
      </div><button className="payment-primary-action" type="submit">{busy ? 'Processing...' : operationTitle([operation, contract])}</button>
    </fieldset></form>
    {busy && <p role="status">Retrieving verified payment records…</p>}{error && <p role="alert">{error}</p>}
    {result != null && <section aria-label="Operation results"><h3>Results</h3>{!records.length ? <p>No records found.</p> : columns.length ? <div className="payment-api-results"><table><thead><tr>{columns.map(key => <th key={key}>{human(key)}</th>)}</tr></thead><tbody>{records.map((row, index) => <tr key={index}>{columns.map(key => <td key={key}>{formatValue(row?.[key])}</td>)}</tr>)}</tbody></table></div> : <p>{formatValue(data)}</p>}</section>}
  </section>;
}
