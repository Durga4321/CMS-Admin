import React from "react";
import "@testing-library/jest-dom";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import PatientRegister from "./PatientRegister";
import { createApiFetch } from "../../config/api";
import { validateUniqueMobileNumber } from "../../utils/mobileUniqueness";

const mockNavigate = jest.fn();

jest.mock("react-router-dom", () => ({
  Link: ({ to, children, ...rest }) => (
    <a href={typeof to === "string" ? to : "#"} {...rest}>
      {children}
    </a>
  ),
  useNavigate: () => mockNavigate,
}));

const mockToast = {
  success: jest.fn(),
  error: jest.fn(),
  info: jest.fn(),
  warning: jest.fn(),
};

jest.mock("../../components/ToastProvider", () => ({
  useToast: () => mockToast,
}));

const PROTECTED_DISCOVERY_PATHS = [
  "/api/doctor",
  "/api/receptionist",
  "/api/patient",
  "/api/clinics",
  "/api/branch",
  "/api/admins",
  "/api/users",
];

function jsonResponse(body, status = 200) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    json: async () => body,
    text: async () => JSON.stringify(body),
  });
}

describe("PatientRegister portal integration", () => {
  beforeEach(() => {
    jest.clearAllMocks();
    localStorage.clear();
    sessionStorage.clear();
  });

  afterEach(() => {
    delete global.fetch;
  });

  async function fillStep1() {
    const clinicSelect = await screen.findByLabelText(/Select Clinic\/Hospital/i);
    await waitFor(() =>
      expect(screen.getByRole("option", { name: "Healthfirst" })).toBeInTheDocument()
    );
    userEvent.selectOptions(clinicSelect, "1");
    userEvent.type(screen.getByLabelText(/First Name/i), "Asha");
    userEvent.type(screen.getByLabelText(/Last Name/i), "Rao");
    userEvent.selectOptions(screen.getByLabelText(/Gender/i), "Female");
    userEvent.selectOptions(screen.getByLabelText(/Blood Group/i), "O+");
    fireEvent.change(screen.getByLabelText(/^DOB$/i), {
      target: { value: "09-05-2001" },
    });
    userEvent.click(screen.getByRole("button", { name: /Next Step/i }));
    await screen.findByLabelText(/^Mobile$/i);
  }

  async function fillStep2({ email = "asha.rao@gmail.com" } = {}) {
    userEvent.type(screen.getByLabelText(/^Mobile$/i), "9876543210");
    userEvent.type(screen.getByLabelText(/^Pincode$/i), "500081");
    await waitFor(() =>
      expect(screen.getByRole("option", { name: "Madhapur" })).toBeInTheDocument()
    );
    userEvent.type(screen.getByLabelText(/Email Address/i), email);
    userEvent.type(screen.getByLabelText(/Street \/ Village/i), "Main Road");
    userEvent.click(screen.getByRole("button", { name: /Next Step/i }));
  }

  it("registers through public clinics, check-availability, and register without calling protected staff endpoints", async () => {
    const fetchMock = jest.fn((url, init = {}) => {
      const normalized = String(url).toLowerCase();
      if (normalized.endsWith("/api/public/clinics")) {
        return jsonResponse([{ id: 1, name: "Healthfirst" }]);
      }
      if (normalized.endsWith("/api/location/pincode/500081")) {
        return jsonResponse({
          pincode: "500081",
          areas: ["Madhapur", "Kondapur"],
          area: "Madhapur",
          city: "Hyderabad",
          district: "Hyderabad",
          state: "Telangana",
          country: "India",
        });
      }
      if (normalized.endsWith("/api/patient-portal/check-availability")) {
        return jsonResponse({ available: true, emailExists: false, mobileExists: false });
      }
      if (normalized.endsWith("/api/patient-portal/register")) {
        const payload = JSON.parse(init.body);
        expect(payload).toMatchObject({
          firstName: "Asha",
          lastName: "Rao",
          gender: "Female",
          bloodGroup: "O+",
          dateOfBirth: "2001-05-09",
          mobileNumber: "9876543210",
          email: "asha.rao@gmail.com",
          hospitalId: 1,
        });
        return jsonResponse({
          message: "Patient registered successfully.",
          patientId: 101,
          patientCode: "P-12345",
        });
      }
      return jsonResponse({ message: `Unexpected URL ${url}` }, 500);
    });
    global.fetch = fetchMock;

    render(<PatientRegister />);

    await fillStep1();
    await fillStep2();

    await screen.findByLabelText(/^Password$/i);
    userEvent.type(screen.getByLabelText(/^Password$/i), "Asha#4321");
    userEvent.type(screen.getByLabelText(/Confirm Password/i), "Asha#4321");
    userEvent.click(screen.getByRole("button", { name: /Complete Registration/i }));

    await waitFor(() =>
      expect(mockNavigate).toHaveBeenCalledWith(
        "/login/patient",
        expect.objectContaining({
          replace: true,
          state: expect.objectContaining({ email: "asha.rao@gmail.com" }),
        })
      )
    );

    const calledUrls = fetchMock.mock.calls.map(([url]) => String(url).toLowerCase());
    for (const protectedPath of PROTECTED_DISCOVERY_PATHS) {
      expect(calledUrls.some((url) => url.endsWith(protectedPath))).toBe(false);
    }
    expect(calledUrls.some((url) => url.endsWith("/api/patient-portal/check-availability"))).toBe(true);
    expect(calledUrls.some((url) => url.endsWith("/api/patient-portal/register"))).toBe(true);
  });

  it("blocks advancing past Step 2 when backend check-availability reports existing mobile or non-Gmail email", async () => {
    global.fetch = jest.fn((url) => {
      const normalized = String(url).toLowerCase();
      if (normalized.endsWith("/api/public/clinics")) {
        return jsonResponse([{ id: 1, name: "Healthfirst" }]);
      }
      if (normalized.endsWith("/api/location/pincode/500081")) {
        return jsonResponse({
          pincode: "500081",
          areas: ["Madhapur"],
          area: "Madhapur",
          city: "Hyderabad",
          state: "Telangana",
          country: "India",
        });
      }
      if (normalized.endsWith("/api/patient-portal/check-availability")) {
        return jsonResponse({
          available: false,
          mobileExists: true,
          emailExists: false,
          field: "mobile",
          message: "Mobile number already exists.",
        });
      }
      return jsonResponse({}, 500);
    });

    render(<PatientRegister />);
    await fillStep1();

    await fillStep2({ email: "asha@yahoo.com" });
    expect(await screen.findByText(/Email must be a valid @gmail\.com address/i)).toBeInTheDocument();
    expect(screen.queryByLabelText(/^Password$/i)).not.toBeInTheDocument();

    const emailInput = screen.getByLabelText(/Email Address/i);
    userEvent.clear(emailInput);
    userEvent.type(emailInput, "asha.rao@gmail.com");
    userEvent.click(screen.getByRole("button", { name: /Next Step/i }));

    expect(await screen.findByText("Mobile number already exists.")).toBeInTheDocument();
    expect(screen.queryByLabelText(/^Password$/i)).not.toBeInTheDocument();
  });

  it("routes backend duplicate field errors on submit back to the corresponding step", async () => {
    global.fetch = jest.fn((url) => {
      const normalized = String(url).toLowerCase();
      if (normalized.endsWith("/api/public/clinics")) {
        return jsonResponse([{ id: 1, name: "Healthfirst" }]);
      }
      if (normalized.endsWith("/api/location/pincode/500081")) {
        return jsonResponse({
          pincode: "500081",
          areas: ["Madhapur"],
          area: "Madhapur",
          city: "Hyderabad",
          state: "Telangana",
          country: "India",
        });
      }
      if (normalized.endsWith("/api/patient-portal/check-availability")) {
        return jsonResponse({ available: true, emailExists: false, mobileExists: false });
      }
      if (normalized.endsWith("/api/patient-portal/register")) {
        return jsonResponse(
          { message: "Email or mobile number already exists.", field: "email" },
          400
        );
      }
      return jsonResponse({}, 500);
    });

    render(<PatientRegister />);
    await fillStep1();
    await fillStep2();

    await screen.findByLabelText(/^Password$/i);
    userEvent.type(screen.getByLabelText(/^Password$/i), "Asha#4321");
    userEvent.type(screen.getByLabelText(/Confirm Password/i), "Asha#4321");
    userEvent.click(screen.getByRole("button", { name: /Complete Registration/i }));

    expect(await screen.findByText("Email or mobile number already exists.")).toBeInTheDocument();
    expect(screen.getByLabelText(/Email Address/i)).toBeInTheDocument();
  });

  it("does not probe protected staff endpoints from mobileUniqueness when unauthenticated", async () => {
    const fetchMock = jest.fn();
    global.fetch = fetchMock;

    const message = await validateUniqueMobileNumber("9876543210");
    expect(message).toBe("");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("strips Authorization headers for public patient registration and pincode endpoints", async () => {
    localStorage.setItem("token", "stale-admin-token");
    const rawFetch = jest.fn(() => jsonResponse({ ok: true }));
    const apiFetch = createApiFetch(rawFetch, {
      location: { origin: "https://pulseleef.com" },
      setTimeout: global.setTimeout.bind(global),
      clearTimeout: global.clearTimeout.bind(global),
    });

    await apiFetch("/api/patient-portal/check-availability", { method: "POST" });
    await apiFetch("/api/patient-portal/register", { method: "POST" });
    await apiFetch("/api/Location/pincode/500081", { method: "GET" });

    expect(rawFetch).toHaveBeenCalledTimes(3);
    for (const [, init] of rawFetch.mock.calls) {
      expect(init.headers.has("Authorization")).toBe(false);
    }
  });
});
