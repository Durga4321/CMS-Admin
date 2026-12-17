import React, { useEffect, useState } from 'react';
import { useNavigate, Link, useLocation } from 'react-router-dom';
import { X } from 'lucide-react';
import clinicBg from '../assests/clinic-bg.jpg';
import './styles/Auth.css';
import { apiUrl } from '../config/api';
import { useToast } from '../components/ToastProvider';
import { validateGmail } from '../utils/validation';
import {
  seedRolePermissionsFromLogin,
  syncAdminRoleMatrixFromBackend,
} from '../utils/rolePermissions';
import { getAdminSubscriptionDestination } from '../utils/subscriptionFlow';
import { clearAllSessions } from '../profile/sessionProfile';
import ThemePicker from '../components/ThemePicker';
const EyeIcon = () => (
  <svg xmlns="http://www.w3.org/2000/svg" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <path d="M2 12s3-7 10-7 10 7 10 7-3 7-10 7-10-7-10-7Z" />
    <circle cx="12" cy="12" r="3" />
  </svg>
);

const EyeOffIcon = () => (
  <svg xmlns="http://www.w3.org/2000/svg" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <path d="M9.88 9.88a3 3 0 1 0 4.24 4.24" />
    <path d="M10.73 5.08A10.43 10.43 0 0 1 12 5c7 0 10 7 10 7a13.16 13.16 0 0 1-1.67 2.68" />
    <path d="M6.61 6.61A13.526 13.526 0 0 0 2 12s3 7 10 7a9.74 9.74 0 0 0 5.39-1.61" />
    <line x1="2" x2="22" y1="2" y2="22" />
  </svg>
);

const LogoIcon = () => (
  <svg xmlns="http://www.w3.org/2000/svg" width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round">
    <path d="M19 14c1.49-1.46 3-3.21 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0-3 .5-4.5 2-1.5-1.5-2.74-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.29 1.51 4.04 3 5.5l7 7Z" />
    <path d="M12 8v4M10 10h4" />
  </svg>
);

const LOGIN_API = apiUrl('Auth/login');

const getAuthPayload = (data) => {
  if (!data || typeof data !== 'object') {
    return {};
  }

  const nestedPayloads = [
    data.data,
    data.result,
    data.user,
    data.profile,
    data.data?.user,
    data.result?.user,
  ].filter((value) => value && typeof value === 'object' && !Array.isArray(value));

  return Object.assign({}, data, ...nestedPayloads);
};

const getAuthToken = (data) =>
  data?.token ||
  data?.accessToken ||
  data?.jwtToken ||
  data?.bearerToken ||
  data?.result?.token ||
  '';

const decodeJwtPayload = (token) => {
  try {
    const payload = token.split('.')[1];
    if (!payload || typeof atob !== 'function') {
      return null;
    }

    const normalized = payload.replace(/-/g, '+').replace(/_/g, '/');
    const padding = '='.repeat((4 - (normalized.length % 4)) % 4);
    return JSON.parse(atob(normalized + padding));
  } catch {
    return null;
  }
};

const getClaim = (claims, ...keys) => {
  for (const key of keys) {
    if (claims?.[key] !== undefined && claims?.[key] !== null) {
      return claims[key];
    }
  }

  return '';
};

const getFirstText = (...values) => {
  for (const value of values) {
    const text = String(value || '').trim();
    if (text) return text;
  }

  return '';
};

const getDisplayName = (authData, claims, email, role) => {
  const candidates = [
    authData.name,
    authData.fullName,
    authData.displayName,
    authData.userName,
    authData.adminName,
    authData.doctorName,
    authData.receptionistName,
    authData.labName,
    authData.pharmacistName,
    getClaim(
      claims,
      'name',
      'unique_name',
      'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name'
    ),
  ]
    .map((value) => String(value || '').trim())
    .filter(Boolean);
  const normalizedEmail = String(email || '').trim().toLowerCase();
  const name = candidates.find((value) => value.toLowerCase() !== normalizedEmail);

  if (name) return name;

  const normalizedRole = normalizeRole(role);
  if (normalizedRole === 'doctor') return 'Doctor';
  if (normalizedRole === 'receptionist') return 'Receptionist';
  if (normalizedRole === 'nurse') return 'Nurse';
  if (normalizedRole === 'labtechnician' || normalizedRole === 'lab') return 'Lab Technician';
  if (normalizedRole === 'pharmacist') return 'Pharmacist';
  if (normalizedRole === 'superadmin') return 'Super Admin';
  return 'Admin';
};

const fetchPublicIp = async () => localStorage.getItem('loginIpAddress') || '';

const getLoginIp = async (authData, claims) => {
  const expectedIp = getFirstText(
    authData.ipAddress,
    authData.ip,
    authData.clientIp,
    authData.IPAddress,
    authData.remoteIp,
    authData.RemoteIp,
    getClaim(claims, 'ipAddress', 'ip', 'clientIp', 'IPAddress', 'remoteIp', 'RemoteIp')
  );

  if (expectedIp) return expectedIp;

  return '';
};

const normalizeRole = (role) =>
  String(role || '')
    .trim()
    .toLowerCase()
    .replace(/[\s_-]+/g, '');

const readJson = async (response) =>
  response.json().catch(() => ({}));

const loginRequestBodies = (email, password) => [
  {
    email,
    password,
  },
  {
    Email: email,
    Password: password,
  },
  {
    adminEmail: email,
    adminPassword: password,
  },
  {
    AdminEmail: email,
    AdminPassword: password,
  },
  {
    email,
    password,
    role: 'Doctor',
  },
  {
    Email: email,
    Password: password,
    Role: 'Doctor',
  },
  {
    doctorEmail: email,
    doctorPassword: password,
  },
  {
    DoctorEmail: email,
    DoctorPassword: password,
  },
  {
    userName: email,
    password,
  },
  {
    UserName: email,
    Password: password,
  },
];

const clearStoredSession = () => {
  const registration = sessionStorage.getItem('cmsAdminRegistration');
  clearAllSessions();
  if (registration) sessionStorage.setItem('cmsAdminRegistration', registration);
  [
    'token',
    'adminToken',
    'superAdminToken',
    'doctorToken',
    'receptionistToken',
    'nurseToken',
    'labToken',
    'pharmacistToken',
    'adminRole',
    'superAdminRole',
    'doctorRole',
    'receptionistRole',
    'nurseRole',
    'labRole',
    'pharmacistRole',
    'userRole',
    'adminEmail',
    'adminName',
    'adminMobileNumber',
    'adminId',
    'adminUserId',
    'userId',
    'doctorEmail',
    'receptionistEmail',
    'nurseEmail',
    'labEmail',
    'pharmacistEmail',
    'receptionistName',
    'nurseName',
    'labName',
    'pharmacistName',
    'doctorId',
    'nurseId',
    'labId',
    'pharmacistId',
    'doctorName',
    'hospitalId',
    'hospitalName',
    'branchId',
    'branchName',
    'BranchName',
    'superadmin_role_overrides',
  ].forEach((key) => {
    localStorage.removeItem(key);
    sessionStorage.removeItem(key);
  });
};

const setSessionItem = (key, value) => {
  localStorage.setItem(key, value);
  sessionStorage.setItem(key, value);
};

const removeSessionItem = (key) => {
  localStorage.removeItem(key);
  sessionStorage.removeItem(key);
};

const AdminLogin = () => {
  const toast = useToast();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [passwordVisible, setPasswordVisible] = useState(false);
  const [rememberMe, setRememberMe] = useState(false);
  const [errors, setErrors] = useState({});
  const [isLoading, setIsLoading] = useState(false);
  const [successMessage, setSuccessMessage] = useState('');
  const location = useLocation();
  const navigate = useNavigate();

  useEffect(() => {
    document.body.classList.add('auth-page-no-scroll');
    return () => {
      document.body.classList.remove('auth-page-no-scroll');
    };
  }, []);

  useEffect(() => {
    const rememberedEmail = localStorage.getItem('rememberedEmail') || '';
    const storedRemember = localStorage.getItem('rememberMe') === 'true';
    if (rememberedEmail) {
      setEmail(rememberedEmail);
    }
    setRememberMe(storedRemember);
  }, []);

  useEffect(() => {
    if (location.state?.message) {
      setSuccessMessage(location.state.message);
    }
    if (location.state?.email) {
      setEmail(location.state.email);
    }
  }, [location.state]);

  const clearError = (field) => {
    setErrors((prev) => {
      const next = { ...prev };
      delete next[field];
      delete next.api;
      return next;
    });
  };

  const validate = () => {
    const newErrors = {};
    const emailError = validateGmail(email, 'Email ID', { strict: false });
    if (emailError) newErrors.email = emailError;

    if (!password) {
      newErrors.password = 'Password is required';
    }

    setErrors(newErrors);
    return Object.keys(newErrors).length === 0;
  };

  const handleLogin = async (e) => {
    e.preventDefault();
    if (isLoading) return;
    if (!validate()) {
      toast.error('Please fix the highlighted fields.');
      return;
    }

    setIsLoading(true);
    setErrors({});

    try {
      const trimmedEmail = email.trim();

      let response = null;
      let data = {};

      for (const body of loginRequestBodies(trimmedEmail, password)) {
        response = await fetch(LOGIN_API, {
          method: 'POST',
          headers: {
            'Content-Type': 'application/json',
          },
          body: JSON.stringify(body),
          signal: AbortSignal.timeout(15000),
        });

        data = await readJson(response);

        if (response.ok || ![400, 422].includes(response.status)) {
          break;
        }
      }

      if (!response.ok) {
        const message = [502, 503, 504].includes(response.status)
          ? 'Unable to reach server. Please try again.'
          : response.status >= 500
            ? 'Something went wrong on the server. Please try again.'
            : data.message || data.error || (
              response.status === 401
                ? 'Invalid email or password. Please use the password set for this admin account.'
                : 'Unable to sign in. Please try again.'
            );
        setErrors({ api: message });
        toast.error(message);
        return;
      }

      const authData = getAuthPayload(data);
      const token = getAuthToken(authData);

      if (!token) {
        setErrors({ api: 'Login failed. Token not received from server.' });
        toast.error('Login failed. Token not received from server.');
        return;
      }

      const claims = decodeJwtPayload(token);
      if (!claims || !Number.isFinite(Number(claims.exp)) || Number(claims.exp) <= Date.now() / 1000) {
        const message = 'Server returned an invalid or expired session.';
        setErrors({ api: message });
        toast.error(message);
        return;
      }
      const tokenRoles = [getClaim(claims, 'role', 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role')].flat().filter(Boolean);
      const reportedRole = authData.role || authData.roleName || authData.userRole;
      const role = tokenRoles.find(value => normalizeRole(value) === normalizeRole(reportedRole)) || (tokenRoles.length === 1 ? tokenRoles[0] : '');
      const normalizedRole = normalizeRole(role);

      if (!['superadmin', 'admin', 'clinicadmin', 'doctor', 'receptionist', 'nurse', 'labtechnician', 'lab', 'pharmacist', 'patient'].includes(normalizedRole)) {
        setErrors({
          api: 'Access denied. This account does not have Super Admin, Admin, Doctor, or Receptionist role.',
        });
        toast.error('Access denied. This account does not have an allowed role.');
        return;
      }

      const loginEmail = getFirstText(
        authData.email,
        authData.emailAddress,
        getClaim(
          claims,
          'email',
          'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress'
        ),
        trimmedEmail
      );
      const displayName = getDisplayName(authData, claims, loginEmail, role);
      const adminUserId =
        authData.adminUserId ||
        authData.AdminUserId ||
        authData.adminUserID ||
        authData.AdminUserID ||
        authData.adminId ||
        authData.AdminId ||
        authData.userId ||
        authData.UserId ||
        getClaim(claims, 'AdminUserId', 'adminUserId', 'AdminId', 'adminId', 'UserId', 'userId') ||
        '';
      const accountUserId =
        getClaim(claims, 'UserId', 'userId', 'sub', 'nameid', 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier') ||
        authData.userId || authData.UserId ||
        (['admin', 'clinicadmin', 'superadmin'].includes(normalizedRole) ? adminUserId : '') ||
        '';
      const hospitalId =
        authData.hospitalId ||
        authData.clinicId ||
        getClaim(claims, 'HospitalId', 'hospitalId') ||
        '';
      const branchId =
        authData.branchId ||
        authData.BranchId ||
        authData.branchID ||
        authData.BranchID ||
        authData.branch?.id ||
        authData.branch?.branchId ||
        authData.branch?.BranchId ||
        getClaim(claims, 'BranchId', 'branchId', 'BranchID', 'branchID') ||
        '';
      const clinicName =
        authData.hospitalName ||
        authData.clinicName ||
        authData.assignedClinic ||
        authData.clinic ||
        getClaim(claims, 'HospitalName', 'hospitalName', 'ClinicName', 'clinicName', 'AssignedClinic', 'assignedClinic') ||
        '';
      const branchName =
        authData.branchName ||
        authData.BranchName ||
        authData.branch ||
        authData.Branch ||
        authData.branch?.name ||
        authData.branch?.branchName ||
        authData.branch?.BranchName ||
        authData.assignedBranch ||
        getClaim(claims, 'BranchName', 'branchName', 'Branch', 'branch', 'AssignedBranch', 'assignedBranch') ||
        '';
      const loginIp = await getLoginIp(authData, claims);

      clearStoredSession();
      setSessionItem('token', token);
      setSessionItem('userRole', role);
      if (accountUserId) {
        setSessionItem('userId', String(accountUserId));
      }
      if (adminUserId && ['admin', 'clinicadmin', 'superadmin'].includes(normalizedRole)) {
        setSessionItem('adminUserId', String(adminUserId));
        setSessionItem('adminId', String(adminUserId));
        if (!accountUserId) setSessionItem('userId', String(adminUserId));
      }
      setSessionItem('hospitalId', String(hospitalId));
      setSessionItem('hospitalName', clinicName);
      setSessionItem('clinicName', clinicName);
      if (branchId) {
        setSessionItem('branchId', String(branchId));
      } else {
        removeSessionItem('branchId');
      }
      if (branchName) {
        setSessionItem('branchName', branchName);
      } else {
        removeSessionItem('branchName');
      }
      setSessionItem('loginIpAddress', loginIp || '');
      if (rememberMe) {
        localStorage.setItem('rememberedEmail', loginEmail);
        localStorage.setItem('rememberMe', 'true');
      } else {
        localStorage.removeItem('rememberedEmail');
        localStorage.setItem('rememberMe', 'false');
      }
      // AuthService.LoginAsync already records the authoritative login AuditLog entry on the server.
      if (!loginIp) {
        window.setTimeout(() => {
          fetchPublicIp()
            .then((ipAddress) => {
              if (ipAddress) localStorage.setItem('loginIpAddress', ipAddress);
            })
            .catch(() => {});
        }, 0);
      }

      if (normalizedRole === 'superadmin') {
        setSessionItem('adminToken', token);
        setSessionItem('superAdminToken', token);
        setSessionItem('superAdminRole', 'superadmin');
        setSessionItem('adminRole', 'superadmin');
        setSessionItem('adminEmail', loginEmail);
        setSessionItem('adminName', displayName);
        toast.success({ title: 'Login successful', description: 'Welcome back, Super Admin!' });
        navigate('/superadmin/dashboard', { replace: true });
        return;
      }

      if (normalizedRole === 'doctor') {
        const doctorIdValue = String(authData.doctorId || authData.DoctorId || getClaim(claims, 'DoctorId', 'doctorId') || '');
        setSessionItem('doctorToken', token);
        setSessionItem('doctorRole', role);
        setSessionItem('doctorEmail', loginEmail);
        setSessionItem('doctorName', displayName);
        setSessionItem('doctorId', doctorIdValue);
        if (branchId) setSessionItem('doctorBranchId', String(branchId));
        if (branchName) setSessionItem('doctorBranchName', String(branchName));
        seedRolePermissionsFromLogin(
          {
            id: accountUserId || doctorIdValue,
            userId: accountUserId,
            doctorId: doctorIdValue,
            email: loginEmail,
            name: displayName,
            hospitalId,
            role: 'Doctor',
          },
          authData
        );
        toast.success({ title: 'Login successful', description: 'Welcome back, Doctor!' });
        navigate('/doctor/dashboard', { replace: true });
        return;
      }

      if (normalizedRole === 'receptionist') {
        const receptionistIdValue = String(authData.receptionistId || authData.ReceptionistId || getClaim(claims, 'ReceptionistId', 'receptionistId') || '');
        setSessionItem('receptionistToken', token);
        setSessionItem('receptionistRole', role);
        setSessionItem('receptionistEmail', loginEmail);
        setSessionItem('receptionistName', displayName);
        setSessionItem('receptionistId', receptionistIdValue);
        seedRolePermissionsFromLogin(
          {
            id: accountUserId || receptionistIdValue,
            userId: accountUserId,
            receptionistId: receptionistIdValue,
            email: loginEmail,
            name: displayName,
            hospitalId,
            role: 'Receptionist',
          },
          authData
        );
        toast.success({ title: 'Login successful', description: 'Welcome back, Receptionist!' });
        navigate('/reception/dashboard', { replace: true });
        return;
      }

      if (normalizedRole === 'nurse') {
        const nurseIdValue = String(authData.nurseId || getClaim(claims, 'NurseId') || '');
        setSessionItem('nurseToken', token);
        setSessionItem('nurseRole', role);
        setSessionItem('nurseEmail', loginEmail);
        setSessionItem('nurseName', displayName);
        setSessionItem('nurseId', nurseIdValue);
        seedRolePermissionsFromLogin(
          {
            id: accountUserId || nurseIdValue,
            userId: accountUserId,
            nurseId: nurseIdValue,
            email: loginEmail,
            name: displayName,
            hospitalId,
            role: 'Nurse',
          },
          authData
        );
        toast.success({ title: 'Login successful', description: 'Welcome back, Nurse!' });
        navigate('/nurse/dashboard', { replace: true });
        return;
      }

      if (normalizedRole === 'labtechnician' || normalizedRole === 'lab') {
        setSessionItem('labToken', token);
        setSessionItem('labRole', role);
        setSessionItem('labEmail', loginEmail);
        setSessionItem('labName', displayName);
        const labId = String(authData.labId || authData.labTechnicianId || getClaim(claims, 'LabId', 'LabTechnicianId') || '');
        setSessionItem('labId', labId);
        setSessionItem('labTechnicianId', labId);
        seedRolePermissionsFromLogin({ id: accountUserId, userId: accountUserId, labId, labTechnicianId: labId, hospitalId, email: loginEmail, name: displayName, role: 'LabTechnician' }, authData);
        toast.success({ title: 'Login successful', description: 'Welcome back, Lab Technician!' });
        navigate('/lab/dashboard', { replace: true });
        return;
      }

      if (normalizedRole === 'pharmacist') {
        setSessionItem('pharmacistToken', token);
        setSessionItem('pharmacistRole', role);
        setSessionItem('pharmacistEmail', loginEmail);
        setSessionItem('pharmacistName', displayName);
        setSessionItem('pharmacistId', String(authData.pharmacistId || authData.PharmacistId || getClaim(claims, 'PharmacistId', 'pharmacistId', 'UserId', 'userId') || ''));
        seedRolePermissionsFromLogin({ id: accountUserId, userId: accountUserId, pharmacistId: localStorage.getItem('pharmacistId'), hospitalId, email: loginEmail, name: displayName, role: 'Pharmacist' }, authData);
        toast.success({ title: 'Login successful', description: 'Welcome to the pharmacy!' });
        navigate('/pharmacy/dashboard', { replace: true });
        return;
      }

      if (normalizedRole === 'patient') {
        setSessionItem('patientToken', token);
        setSessionItem('patientRole', role);
        setSessionItem('patientEmail', loginEmail);
        setSessionItem('patientName', displayName);
        setSessionItem('patientId', String(authData.patientId || getClaim(claims, 'PatientId') || ''));
        toast.success({ title: 'Login successful', description: 'Welcome back, Patient!' });
        navigate('/patient/dashboard', { replace: true });
        return;
      }

      setSessionItem('adminToken', token);
      setSessionItem('adminRole', role);
      setSessionItem('adminEmail', loginEmail);
      setSessionItem('adminName', displayName);
      let registration = {};
      try { registration = JSON.parse(sessionStorage.getItem('cmsAdminRegistration') || '{}'); } catch { /* No registration draft. */ }
      const registrationMatches = String(registration.email || '').toLowerCase() === String(loginEmail).toLowerCase();
      const mobileNumber = getFirstText(authData.mobileNumber, authData.phoneNumber, authData.phone,
        getClaim(claims, 'mobileNumber', 'MobileNumber', 'phone_number'), registrationMatches ? registration.mobileNumber : '');
      if (mobileNumber) setSessionItem('adminMobileNumber', mobileNumber);
      sessionStorage.removeItem('cmsAdminRegistration');
      await syncAdminRoleMatrixFromBackend(
        {
          id: adminUserId,
          adminUserId,
          adminId: adminUserId,
          userId: adminUserId,
          hospitalId,
          name: displayName,
          email: loginEmail,
          role: 'Admin',
          roleLabel: 'Admin',
          roleType: 'admin',
        },
        authData
      );
      toast.success({ title: 'Login successful', description: 'Welcome back!' });
      navigate(await getAdminSubscriptionDestination(location.state?.from), { replace: true });
    } catch {
      setErrors({
        api: 'Unable to reach server. Please try again.',
      });
      toast.error('Unable to reach server. Please try again.');
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <div className="auth-container">
      <div
        className="auth-bg"
        style={{ backgroundImage: `url(${clinicBg})` }}
        aria-hidden="true"
      />
      <div className="auth-veil" aria-hidden="true" />

      <div className="auth-card auth-card--login">
        <div className="auth-login-controls">
          <ThemePicker />
          <button
            type="button"
            className="auth-login-close"
            onClick={() => navigate('/')}
            aria-label="Go to landing page"
            title="Go to landing page"
          >
            <X size={20} />
          </button>
        </div>
        <div className="auth-logo" aria-hidden="true">
          <LogoIcon />
        </div>

        <h2>CMS Login</h2>
        <p className="subtitle">Welcome back to the Clinic Management System</p>
        {successMessage ? <p className="success-message">{successMessage}</p> : null}

        <form className="auth-form" onSubmit={handleLogin} noValidate>
          <div className="form-group">
            <label htmlFor="email">Email Address</label>
            <input
              id="email"
              type="email"
              placeholder="admin@gmail.com"
              value={email}
              onChange={(e) => {
                setEmail(e.target.value);
                setSuccessMessage('');
                clearError('email');
              }}
              className={errors.email ? 'input-error' : ''}
              autoComplete="email"
              autoFocus
            />
            {errors.email && <span className="error-message">{errors.email}</span>}
          </div>

          <div className="form-group">
            <label htmlFor="password">Password</label>
            <div className="password-wrapper">
              <input
                id="password"
                type={passwordVisible ? 'text' : 'password'}
                placeholder="Enter your password"
                value={password}
                onChange={(e) => {
                  setPassword(e.target.value);
                  setSuccessMessage('');
                  clearError('password');
                }}
                className={errors.password ? 'input-error' : ''}
                autoComplete="current-password"
              />
              <button
                type="button"
                className="password-toggle"
                onClick={() => setPasswordVisible((prev) => !prev)}
                aria-label={passwordVisible ? 'Hide password' : 'Show password'}
              >
                {passwordVisible ? <EyeIcon /> : <EyeOffIcon />}
              </button>
            </div>
            {errors.password && <span className="error-message">{errors.password}</span>}
          </div>

          {errors.api ? <span className="error-message">{errors.api}</span> : null}

          <div className="auth-inline-actions">
            <label className="remember-me-row">
              <input
                type="checkbox"
                checked={rememberMe}
                onChange={(e) => setRememberMe(e.target.checked)}
              />
              <span>Remember Me</span>
            </label>
            <Link to="/forgot-password" className="forgot-password-link">
              Forgot Password?
            </Link>
          </div>

          <button type="submit" className="submit-btn" disabled={isLoading}>
            {isLoading ? 'Logging in...' : 'Login ->'}
          </button>
        </form>

        <div className="auth-register-row">
          <p className="auth-register">New patient?</p>
          <Link to="/register/patient" className="create-account-btn create-account-btn--outline" role="button">Create Account</Link>
        </div>

        <div className="auth-footer auth-footer--split">
          <span>Your data is secure with us</span>
          <Link to="/forgot-password">Terms & Conditions</Link>
          <Link to="/forgot-password">Privacy Policy</Link>
          <span>Version 1.0.0</span>
        </div>

      </div>
    </div>
  );
};
export default AdminLogin;
