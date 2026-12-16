import { logoutAndClearSessions } from './sessionProfile';
import { recordAuditLog } from '../pages/SUPERADMIN/superAdminApi';

jest.mock('../pages/SUPERADMIN/superAdminApi', () => ({
  recordAuditLog: jest.fn(),
}));

describe('logoutAndClearSessions', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    jest.clearAllMocks();
    global.fetch = jest.fn().mockResolvedValue({ ok: true });
    recordAuditLog.mockResolvedValue({});
  });

  it('records a logout and clears auth storage', async () => {
    localStorage.setItem('adminEmail', 'admin@example.com');
    localStorage.setItem('adminName', 'Admin User');
    localStorage.setItem('adminRole', 'Admin');
    localStorage.setItem('adminToken', 'token');
    localStorage.setItem('loginIpAddress', '127.0.0.1');

    await logoutAndClearSessions('admin');

    expect(recordAuditLog).toHaveBeenCalledWith(expect.objectContaining({
      userName: 'Admin User',
      action: 'Admin User logged out',
      systemAction: 'Logout',
      role: 'Admin',
      ipAddress: '127.0.0.1',
    }));

    expect(localStorage.getItem('adminToken')).toBeNull();
    expect(localStorage.getItem('adminEmail')).toBeNull();
    expect(localStorage.getItem('adminName')).toBeNull();
  });

  it('records the audit before clearing credentials and calls the logout API', async () => {
    // simulate no loginIpAddress in storage
    localStorage.setItem('adminEmail', 'admin2@example.com');
    localStorage.setItem('adminName', 'Admin Two');
    localStorage.setItem('adminRole', 'Admin');
    localStorage.setItem('adminToken', 'token');

    recordAuditLog.mockImplementation(async () => {
      expect(localStorage.getItem('adminToken')).toBe('token');
    });

    await logoutAndClearSessions('admin');

    expect(recordAuditLog).toHaveBeenCalledWith(expect.objectContaining({
      userName: 'Admin Two',
      ipAddress: '',
    }));

    expect(global.fetch).toHaveBeenCalledWith(expect.stringContaining('/api/Auth/logout'), { method: 'POST' });
    expect(localStorage.getItem('adminToken')).toBeNull();

    // cleanup
    global.fetch.mockRestore?.();
  });

  it('skips client AuditLogs POST for non-Admin staff roles while calling Auth/logout', async () => {
    localStorage.setItem('receptionistEmail', 'reception@example.com');
    localStorage.setItem('receptionistName', 'Reception User');
    localStorage.setItem('receptionistRole', 'Receptionist');
    localStorage.setItem('receptionistToken', 'reception-token');

    await logoutAndClearSessions('receptionist');

    expect(recordAuditLog).not.toHaveBeenCalled();
    expect(global.fetch).toHaveBeenCalledWith(expect.stringContaining('/api/Auth/logout'), { method: 'POST' });
    expect(localStorage.getItem('receptionistToken')).toBeNull();

    global.fetch.mockRestore?.();
  });
});
