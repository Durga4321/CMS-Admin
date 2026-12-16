import React from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import Consultation from './Consultation';
import { clearRoleModulePermissions, hasModulePermission, seedRolePermissionsFromLogin } from '../../utils/rolePermissions';

const makeToken = (claims) => {
  const encode = (obj) => btoa(JSON.stringify(obj)).replace(/=/g, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(claims)}.sig`;
};

const jsonResponse = (body, status = 200) => ({
  ok: status >= 200 && status < 300,
  status,
  json: async () => body,
  text: async () => (typeof body === 'string' ? body : JSON.stringify(body)),
});

describe('Consultation', () => {
  const originalFetch = global.fetch;
  const originalOpen = window.open;
  const originalPrint = window.print;

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    localStorage.setItem(
      'doctorToken',
      makeToken({
        HospitalId: '1',
        BranchId: '1',
        DoctorId: '1',
        role: 'Doctor',
        name: 'Doctor',
      })
    );
    localStorage.setItem('doctorId', '1');
    localStorage.setItem('doctorBranchId', '1');
    localStorage.setItem('doctorName', 'Doctor');
    window.open = jest.fn(() => null);
    window.print = jest.fn();
  });

  afterEach(() => {
    global.fetch = originalFetch;
    window.open = originalOpen;
    window.print = originalPrint;
    jest.restoreAllMocks();
  });

  test('ignores 404 medical history and submits multiple diagnostic tests using canonical PrescriptionAdded status', async () => {
    const fetchSpy = jest.fn(async (input, init = {}) => {
      const url = String(input);
      const method = String(init.method || 'GET').toUpperCase();

      if (url.includes('/api/Consultation/diagnosis-dropdown')) {
        return jsonResponse(['COVID-19', 'Fever']);
      }
      if (url.includes('/api/Lab/master')) {
        return jsonResponse([
          { id: 193, testCode: 'CDG001', testName: 'ECG', price: 400, isActive: true },
          { id: 81, testCode: 'CAR003', testName: 'CK-MB', price: 700, isActive: true },
          { id: 195, testCode: 'CDG003', testName: 'Treadmill Test (TMT)', price: 2500, isActive: true },
          { id: 196, testCode: 'CDG004', testName: 'Holter Monitoring', price: 3500, isActive: true },
        ]);
      }
      if (url.includes('/api/Appointment/10/status')) {
        return jsonResponse({ message: 'Appointment status updated' });
      }
      if (url.includes('/api/Appointment')) {
        return jsonResponse([
          {
            id: 10,
            appointmentId: 10,
            patientId: 10,
            doctorId: 1,
            branchId: 1,
            patientName: 'Priya',
            patientCode: 'P-76956',
            age: 28,
            gender: 'Female',
            date: '2026-12-09',
            time: '04:30 PM',
            chiefComplaints: 'Fever',
            status: 'Waiting',
          },
        ]);
      }
      if (url.includes('/api/Consultation/appointment/10/vitals')) {
        return jsonResponse({ pulseRate: '71 bpm', respiratoryRate: '99 %' });
      }
      if (url.includes('/api/MedicalHistory/10')) {
        return jsonResponse({ message: 'No medical history found.' }, 404);
      }
      if (url.includes('/api/Consultation') && method === 'GET') {
        return jsonResponse([]);
      }
      if (url.includes('/api/Consultation') && method === 'POST') {
        return jsonResponse({
          message: 'Consultation updated successfully',
          appointmentStatus: 'InProgress',
          consultationId: 1,
          labOrdersCreated: 4,
        });
      }
      if (url.includes('user-permissions')) {
        return jsonResponse([]);
      }
      return jsonResponse({});
    });
    global.fetch = fetchSpy;

    render(
      <MemoryRouter initialEntries={[{ pathname: '/doctor/consultation', state: { appointmentId: 10, patientId: 10 } }]}>
        <Consultation />
      </MemoryRouter>
    );

    expect(await screen.findByText('Priya')).toBeInTheDocument();
    expect(screen.queryByText(/Unable to load patient medical history/i)).not.toBeInTheDocument();

    fireEvent.change(screen.getByPlaceholderText('Select or type diagnosis'), {
      target: { value: 'COVID-19' },
    });

    const holterOption = await screen.findByRole('option', { name: 'Holter Monitoring' });
    const testSelect = holterOption.closest('select');
    for (const testName of ['ECG', 'CK-MB', 'Treadmill Test (TMT)', 'Holter Monitoring']) {
      fireEvent.change(testSelect, { target: { value: testName } });
    }

    fireEvent.click(screen.getByRole('button', { name: 'Submit' }));

    await waitFor(() => {
      expect(screen.getByText('Consultation updated successfully')).toBeInTheDocument();
    });

    const postCall = fetchSpy.mock.calls.find(
      ([url, init]) => String(url).includes('/api/Consultation') && String(init?.method || '').toUpperCase() === 'POST'
    );
    expect(postCall).toBeTruthy();
    expect(JSON.parse(postCall[1].body)).toEqual(expect.objectContaining({
      appointmentId: 10,
      patientId: 10,
      diagnosis: 'COVID-19',
      diagnosisTests: ['ECG', 'CK-MB', 'Treadmill Test (TMT)', 'Holter Monitoring'],
    }));

    const statusCall = fetchSpy.mock.calls.find(([url]) => String(url).includes('/api/Appointment/10/status'));
    expect(statusCall).toBeTruthy();
    expect(String(statusCall[0])).toContain('status=PrescriptionAdded');
  });

  test('falls back to lightweight Lab/master/names endpoint when Lab/master fails and seeds doctor login permissions', async () => {
    const profile = { id: '6', userId: '6', doctorId: '1', email: 'thathasaideepika06@gmail.com', role: 'Doctor' };
    clearRoleModulePermissions(profile);
    seedRolePermissionsFromLogin(profile, {
      role: 'Doctor',
      permissions: [
        { module: 'Dashboard', canView: true, canCreate: true, canEdit: true, canDelete: true },
        { module: 'Consultation', canView: true, canCreate: true, canEdit: true, canDelete: true },
      ],
    });
    expect(hasModulePermission(profile, 'Consultation', 'View')).toBe(true);

    const fetchSpy = jest.fn(async (input, init = {}) => {
      const url = String(input);
      const method = String(init.method || 'GET').toUpperCase();

      if (url.includes('/api/Consultation/diagnosis-dropdown')) return jsonResponse(['Fever']);
      if (url.includes('/api/Lab/master/names')) {
        return jsonResponse([{ id: 193, testCode: 'CDG001', testName: 'ECG', category: 'Cardiology', price: 400 }]);
      }
      if (url.includes('/api/Lab/master')) {
        return jsonResponse({ message: 'Master timeout' }, 504);
      }
      if (url.includes('/api/Appointment') && !url.includes('/vitals')) {
        return jsonResponse([
          { id: 12, appointmentId: 12, patientId: 11, doctorId: 1, branchId: 1, patientName: 'Asha', date: '2026-12-10', time: '11:30 AM', status: 'Waiting' },
        ]);
      }
      if (url.includes('/api/Consultation/appointment/12/vitals')) return jsonResponse({});
      if (url.includes('/api/Consultation/appointment/12') && method === 'GET') return jsonResponse({ message: 'Consultation not found' }, 404);
      if (url.includes('/api/MedicalHistory/11')) return jsonResponse({ message: 'Not found' }, 404);
      if (url.includes('user-permissions')) return jsonResponse([]);
      return jsonResponse({});
    });
    global.fetch = fetchSpy;

    render(
      <MemoryRouter initialEntries={[{ pathname: '/doctor/consultation', state: { appointmentId: 12, patientId: 11 } }]}>
        <Consultation />
      </MemoryRouter>
    );

    expect(await screen.findByText('Asha')).toBeInTheDocument();
    expect(await screen.findByRole('option', { name: 'ECG' })).toBeInTheDocument();
    expect(fetchSpy.mock.calls.some(([url]) => String(url).includes('/api/Lab/master/names'))).toBe(true);
  });
});
