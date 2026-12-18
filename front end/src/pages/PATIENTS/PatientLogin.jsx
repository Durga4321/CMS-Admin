import React, { useEffect, useState, useMemo } from "react";
import { useNavigate, Link, useLocation } from "react-router-dom";
import { useToast } from "../../components/ToastProvider";
import { validateGmail } from "../../utils/validation";
import { formatTitleCase } from "../../utils/format";
import {
  Heart, Eye, EyeOff, Stethoscope, Plus, Pill, Activity,
  Building2, Thermometer, X,
} from "lucide-react";
import { apiUrl } from "../../config/api";
import clinicBg from '../../assests/clinic-bg.jpg';
import "../../Login/styles/Auth.css";

const LOGIN_API = apiUrl("Auth/login");

/* ─── JWT helpers ─── */
const decodeJwtPayload = (token) => {
  try {
    const payload = token.split(".")[1];
    if (!payload || typeof atob !== "function") return null;
    const normalized = payload.replace(/-/g, "+").replace(/_/g, "/");
    const padding = "=".repeat((4 - (normalized.length % 4)) % 4);
    return JSON.parse(atob(normalized + padding));
  } catch {
    return null;
  }
};

const getClaim = (claims, ...keys) => {
  for (const key of keys) {
    if (claims?.[key] !== undefined && claims?.[key] !== null) return claims[key];
  }
  return "";
};

const buildLoginRequestBody = (email, password) => ({
  email,
  password,
});

/* ─── Twinkling stars ─── */
const StarsBackground = () => {
  const stars = useMemo(
    () =>
      Array.from({ length: 50 }).map((_, i) => ({
        id: i,
        top: `${Math.random() * 100}%`,
        left: `${Math.random() * 100}%`,
        size: `${Math.random() * 2 + 1}px`,
        duration: `${Math.random() * 3 + 2}s`,
        delay: `${Math.random() * 5}s`,
      })),
    []
  );
  return (
    <div className="stars-container">
      {stars.map((s) => (
        <div
          key={s.id}
          className="star"
          style={{
            top: s.top, left: s.left,
            width: s.size, height: s.size,
            animationDuration: s.duration, animationDelay: s.delay,
          }}
        />
      ))}
    </div>
  );
};

/* ─── Hospital symbol orbit system ─── */
const INNER_RING = [
  { Icon: Heart,        color: "#f43f5e", label: "Heart" },
  { Icon: Stethoscope,  color: "var(--theme-primary)", label: "Stethoscope" },
  { Icon: Plus,         color: "#34d399", label: "Cross" },
  { Icon: Building2,    color: "var(--theme-primary)", label: "Hospital" },
];

const OUTER_RING = [
  { Icon: Pill,         color: "var(--theme-primary-glow)", label: "Pill" },
  { Icon: Activity,     color: "#fbbf24", label: "Activity" },
  { Icon: Thermometer,  color: "#fb923c", label: "Thermometer" },
  { Icon: Heart,        color: "#f43f5e", label: "Heart2" },
  { Icon: Stethoscope,  color: "var(--theme-primary)", label: "Stethoscope2" },
  { Icon: Plus,         color: "#34d399", label: "Cross2" },
];

const MedicalOrbits = () => (
  <div className="orbit-system" aria-hidden="true">
    {/* ── Inner ring (clockwise, 22s) ── */}
    <div className="orbit-ring orbit-ring--inner">
      {INNER_RING.map(({ Icon, color, label }, i) => (
        <div
          key={label}
          className="orbit-slot orbit-slot--inner"
          style={{ transform: `rotate(${i * 90}deg)` }}
        >
          <div
            className="orbit-icon orbit-icon--counter-cw"
            style={{ "--icon-color": color, "--icon-border": `${color}55` }}
          >
            <Icon size={18} />
          </div>
        </div>
      ))}
    </div>

    {/* ── Outer ring (counter-clockwise, 30s) ── */}
    <div className="orbit-ring orbit-ring--outer">
      {OUTER_RING.map(({ Icon, color, label }, i) => (
        <div
          key={label}
          className="orbit-slot orbit-slot--outer"
          style={{ transform: `rotate(${i * 60}deg)` }}
        >
          <div
            className="orbit-icon orbit-icon--counter-ccw orbit-icon--sm"
            style={{ "--icon-color": color, "--icon-border": `${color}44` }}
          >
            <Icon size={14} />
          </div>
        </div>
      ))}
    </div>
  </div>
);

/* ─── Main component ─── */
function PatientLogin() {
  const toast     = useToast();
  const navigate  = useNavigate();
  const location  = useLocation();

  const [email,            setEmail]            = useState("");
  const [password,         setPassword]         = useState("");
  const [passwordVisible,  setPasswordVisible]  = useState(false);
  const [rememberMe, setRememberMe] = useState(false);
  const [errors,           setErrors]           = useState({});
  const [isLoading,        setIsLoading]        = useState(false);
  const [successMessage,   setSuccessMessage]   = useState("");

  useEffect(() => {
    if (location.state?.message) setSuccessMessage(location.state.message);
    if (location.state?.email)   setEmail(location.state.email);
  }, [location.state]);

  useEffect(() => {
    if (!successMessage) return undefined;

    const timeoutId = window.setTimeout(() => setSuccessMessage(""), 3000);
    return () => window.clearTimeout(timeoutId);
  }, [successMessage]);

  const validate = () => {
    const newErrors = {};
    const emailError = validateGmail(email, "Email ID", { strict: false });
    if (emailError) newErrors.email = emailError;
    if (!password)  newErrors.password = "Password is required";
    setErrors(newErrors);
    return Object.keys(newErrors).length === 0;
  };

  const handleLogin = async (e) => {
    e.preventDefault();
    if (!validate()) {
      toast.error("Please fill in all required fields.");
      return;
    }

    setIsLoading(true);
    setErrors({});
    setSuccessMessage("");

    try {
      const trimmedEmail = email.trim();
      const response = await fetch(LOGIN_API, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(buildLoginRequestBody(trimmedEmail, password)),
      });
      const data = await response.json().catch(() => ({}));

      if (!response.ok) {
        const errorMsg = data.message || data.error || "Invalid email or password.";
        setErrors({ api: errorMsg });
        toast.error(errorMsg);
        return;
      }

      const authData = data.data || data.result || data.user || data;
      const token    = authData.token || authData.accessToken || authData.jwtToken || "";

      if (!token) {
        setErrors({ api: "Token not received from server." });
        toast.error("Token not received from server.");
        return;
      }

      const claims = decodeJwtPayload(token);
      const role   = authData.role ||
        getClaim(claims, "role", "http://schemas.microsoft.com/ws/2008/06/identity/claims/role") ||
        "Patient";
      const normalizedRole = String(role).trim().toLowerCase().replace(/[^a-z]/g, "");

      if (normalizedRole !== "patient") {
        setErrors({ api: "Access denied. This page is dedicated to patients." });
        toast.error("Access denied. Please use the Admin/Staff login page.");
        return;
      }

      const displayName = formatTitleCase(
        authData.name || authData.firstName ||
        getClaim(claims, "name", "unique_name") || "Patient"
      );
      const patientId = authData.patientId ||
        getClaim(claims, "PatientId", "patientId") || "";

      ["token","userRole","patientToken","patientRole","patientEmail","patientName","patientId"]
        .forEach((k) => localStorage.removeItem(k));

      localStorage.setItem("token",        token);
      localStorage.setItem("patientToken", token);
      localStorage.setItem("userRole",     role);
      localStorage.setItem("patientRole",  role);
      localStorage.setItem("patientEmail", trimmedEmail);
      localStorage.setItem("patientName",  displayName);
      localStorage.setItem("patientId",    String(patientId));

      toast.success("Welcome to your Patient Portal!");
      navigate("/patient/dashboard", { replace: true });
    } catch {
      setErrors({ api: "Unable to connect to the server." });
      toast.error("Unable to connect to the server.");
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

      <div className="auth-card auth-card--login-compact">
        <button
          type="button"
          className="auth-login-close"
          onClick={() => navigate('/')}
          aria-label="Go to landing page"
          title="Go to landing page"
        >
          <X size={20} />
        </button>
        <div className="auth-logo" aria-hidden="true">
          <Heart size={20} />
        </div>

        <h2>Patient Login</h2>
        <p className="subtitle">Welcome back! Please login to your account.</p>
        {successMessage ? <p className="success-message">{successMessage}</p> : null}

        <form className="auth-form" onSubmit={handleLogin} noValidate>
          <div className="form-group">
            <label htmlFor="login-email">Email Address</label>
            <input
              id="login-email"
              type="email"
              placeholder="patient@gmail.com"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              className={errors.email ? 'input-error' : ''}
              disabled={isLoading}
              autoComplete="email"
              autoFocus
            />
            {errors.email && <span className="error-message">{errors.email}</span>}
          </div>

          <div className="form-group">
            <label htmlFor="login-password">Password</label>
            <div className="password-wrapper">
              <input
                id="login-password"
                type={passwordVisible ? 'text' : 'password'}
                placeholder="Enter your password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                className={errors.password ? 'input-error' : ''}
                disabled={isLoading}
                autoComplete="current-password"
              />
              <button
                type="button"
                className="password-toggle"
                onClick={() => setPasswordVisible((prev) => !prev)}
                aria-label={passwordVisible ? 'Hide password' : 'Show password'}
              >
                {passwordVisible ? <Eye /> : <EyeOff />}
              </button>
            </div>
            {errors.password && <span className="error-message">{errors.password}</span>}
          </div>

          <div className="auth-inline-actions">
            <label className="remember-me-row">
              <input type="checkbox" checked={rememberMe} onChange={(e) => setRememberMe(e.target.checked)} />
              <span>Remember Me</span>
            </label>
            <Link to="/forgot-password" className="forgot-password-link">Forgot Password?</Link>
          </div>

          {errors.api ? <span className="error-message">{errors.api}</span> : null}

          <button type="submit" className="submit-btn" disabled={isLoading}>
            {isLoading ? 'Signing in...' : 'Login'}
          </button>
        </form>

        <div className="auth-register-row" style={{ marginTop: '0.6rem' }}>
          <p className="auth-register">
            Staff user?
          </p>
          <Link to="/login" className="create-account-btn create-account-btn--outline" role="button">Staff Login</Link>
        </div>

        <div className="auth-footer auth-footer--split">
          <span>Your data is secure with us</span>
          <Link to="/forgot-password">Need help? Contact Support</Link>
        </div>
      </div>
    </div>
  );
}

export default PatientLogin;
