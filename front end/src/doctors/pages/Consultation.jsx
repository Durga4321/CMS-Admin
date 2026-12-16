import React, { useEffect, useMemo, useState } from "react";
import { Check, Plus, Printer } from "lucide-react";
import { useLocation, useNavigate } from "react-router-dom";
import "./Consultation.css";
import { apiUrl } from "../../config/api";
import {
  filterByLoggedInDoctor,
  getAuthToken,
  getLoggedInDoctor,
} from "../utils/doctorSession";
import {
  DEFAULT_DIAGNOSIS_OPTIONS,
  fetchDiagnosisOptions,
  filterDiagnosisOptionsBySpecialization,
  mergeDiagnosisOption,
} from "../utils/diagnosisOptions";
import { formatDateMMDDYYYY } from "../../utils/dateFormat";
import { formatUtcDateTimeIST } from "../../utils/dateTimeFormat";
import { fetchConsultationVitals, mergeStoredAppointmentVitals } from "../../utils/appointmentVitals";
import { getClinicDisplayName } from "../../utils/clinicDisplay";
import { getClinicInvoiceBranding } from "../../utils/clinicBranding";
import { fetchLabMasterTests, filterLabTestsBySpecialization, normalizeLabTest } from "../../utils/labMaster";
import { savePendingDiagnosticRequest } from "../../utils/diagnosticRequests";
import { canUseModulePermission, useRolePermissionsSync } from "../../utils/rolePermissions";

const STEPS = [
  "Waiting",
  "Consultation Started",
  "Prescription Added",
  "Completed",
];

const APPOINTMENTS_API = apiUrl("Appointment");
const CONSULTATION_API = apiUrl("Consultation");

const emptyValue = "-";
const escapePrintHtml = (value) =>
  String(value ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#039;");

const formatPrintDateTime = (value = new Date()) => {
  const date = new Date(value || Date.now());
  if (Number.isNaN(date.getTime())) return String(value || "");
  return date.toLocaleString("en-IN", {
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    hour12: true,
  });
};

const getInitials = (name) =>
  String(name || "P")
    .split(" ")
    .filter(Boolean)
    .map((part) => part[0])
    .join("")
    .slice(0, 2)
    .toUpperCase() || "P";

const getDisplayDate = (value) => formatDateMMDDYYYY(value, emptyValue);
const splitDiagnosisTests = (value) =>
  String(value || "")
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);

const joinDiagnosisTests = (items = []) =>
  (Array.isArray(items) ? items : String(items || "").split(","))
    .map((item) => String(item || "").trim())
    .filter(Boolean)
    .join(", ");

const pickVital = (item = {}, fallback = {}, key) =>
  item[key] ||
  item.vitals?.[key] ||
  item.Vitals?.[key] ||
  item.appointment?.[key] ||
  item.Appointment?.[key] ||
  fallback[key] ||
  fallback.vitals?.[key] ||
  fallback.Vitals?.[key] ||
  "";

const normalizeAppointment = (item, fallback = {}) => {
  if (!item) return null;

  return {
    ...item,
    appointmentId: item.appointmentId || item.id || fallback.appointmentId,
    patientId: item.patientId || fallback.patientId,
    doctorId: item.doctorId || item.DoctorId || item.doctor?.id || item.Doctor?.Id || fallback.doctorId,
    branchId:
      item.branchId ||
      item.BranchId ||
      item.clinicBranchId ||
      item.ClinicBranchId ||
      item.branch?.id ||
      item.Branch?.Id ||
      fallback.branchId ||
      "",
    branchName:
      item.branchName ||
      item.BranchName ||
      item.branch?.name ||
      item.Branch?.Name ||
      fallback.branchName ||
      "",
    doctorSpecialization:
      item.doctorSpecialization ||
      item.DoctorSpecialization ||
      item.specialization ||
      item.Specialization ||
      item.doctor?.specialization ||
      item.Doctor?.Specialization ||
      fallback.doctorSpecialization ||
      fallback.specialization ||
      "",
    tokenNumber: item.tokenNumber || item.TokenNumber || item.token || fallback.tokenNumber,
    patientName: item.patientName || fallback.patientName || emptyValue,
    patientCode: item.patientCode || fallback.patientCode || emptyValue,
    age: item.age ?? fallback.age ?? emptyValue,
    gender: item.gender || fallback.gender || emptyValue,
    phone: item.phone || fallback.phone || emptyValue,
    date: item.date || fallback.date || "",
    time: item.time || fallback.time || "",
    chiefComplaints:
      item.chiefComplaints ||
      item.symptoms ||
      fallback.chiefComplaints ||
      "",
    bloodPressure: pickVital(item, fallback, "bloodPressure"),
    sugarLevel: pickVital(item, fallback, "sugarLevel"),
    temperature: pickVital(item, fallback, "temperature"),
    weight: pickVital(item, fallback, "weight"),
    pulseRate: pickVital(item, fallback, "pulseRate"),
    respiratoryRate: pickVital(item, fallback, "respiratoryRate"),
    status: item.status || fallback.status || "Waiting",
  };
};

const readHistoryField = (record, ...keys) => {
  const entries = Object.entries(record || {});
  for (const key of keys) {
    const entry = entries.find(([name]) => name.toLowerCase() === key.toLowerCase());
    if (entry?.[1] !== null && entry?.[1] !== undefined && String(entry[1]).trim()) return entry[1];
  }
  return "";
};

const unwrapMedicalHistory = (payload) => {
  if (Array.isArray(payload)) return payload.filter(Boolean);
  if (!payload || typeof payload !== "object") return [];

  for (const key of ["data", "result", "medicalHistory", "history", "records", "items"]) {
    const wrapped = readHistoryField(payload, key);
    if (Array.isArray(wrapped)) return wrapped.filter(Boolean);
    if (wrapped && typeof wrapped === "object" && wrapped !== payload) {
      const nested = unwrapMedicalHistory(wrapped);
      if (nested.length) return nested;
    }
  }

  return [payload];
};

const fetchPatientMedicalHistory = async (patientId, headers) => {
  const id = String(patientId || "").trim();
  if (!id) return null;

  const response = await fetch(apiUrl(`MedicalHistory/${encodeURIComponent(id)}`), {
    headers,
    cache: "no-store",
  });
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new Error(`Unable to load patient medical history (HTTP ${response.status}).`);
  }

  const records = unwrapMedicalHistory(await response.json());
  const timestamp = (record) => {
    const value = readHistoryField(record, "updatedAt", "createdAt", "modifiedAt");
    const parsed = value ? new Date(value).getTime() : 0;
    return Number.isFinite(parsed) ? parsed : 0;
  };
  return records.sort((left, right) => timestamp(right) - timestamp(left))[0] || null;
};

const normalizeOverview = (history, appointment) => ({
  allergies: readHistoryField(history, "allergies", "allergyList") ||
    readHistoryField(appointment, "allergies", "allergyList") || emptyValue,
  chronicDiseases: readHistoryField(history, "chronicDiseases", "chronicConditions", "medicalConditions") ||
    readHistoryField(appointment, "chronicDiseases", "chronicConditions") || emptyValue,
  currentMedications: readHistoryField(history, "currentMedications", "currentMedication", "medications") ||
    readHistoryField(appointment, "currentMedications", "currentMedication", "medications") || emptyValue,
  lastVisit: readHistoryField(history, "lastVisit") ||
    readHistoryField(appointment, "lastVisit") || emptyValue,
  bloodGroup: readHistoryField(history, "bloodGroup") ||
    readHistoryField(appointment, "bloodGroup") || emptyValue,
});

const updateAppointmentStatusAPI = async (appointmentId, newStatus, headers = {}) => {
  if (!appointmentId) return null;

  const defaultHeaders = {
    "Content-Type": "application/json",
    "ngrok-skip-browser-warning": "true",
  };
  const finalHeaders = { ...defaultHeaders, ...headers };

  const response = await fetch(`${APPOINTMENTS_API}/${encodeURIComponent(appointmentId)}/status?status=${encodeURIComponent(newStatus)}`, {
    method: "PATCH", headers: finalHeaders,
  });
  const data = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(data.message || data.title || "Unable to update appointment status.");
  return data;

};

const getStepFromStatus = (status) => {
  const cleanStatus = String(status || "").trim().toLowerCase().replace(/\s+/g, "");

  if (cleanStatus === "completed") return 3;
  if (cleanStatus === "prescriptionadded") return 2;
  return 1;
};

const CONSULTATION_QUEUE_STATUSES = ["waiting"];

const getFallbackAppointment = (appointments) =>
  appointments.find((item) =>
    CONSULTATION_QUEUE_STATUSES.includes(
      String(item.status || "").trim().toLowerCase()
    )
  ) || null;

const parseList = (data) => {
  if (Array.isArray(data)) return data;
  if (Array.isArray(data?.data)) return data.data;
  if (Array.isArray(data?.items)) return data.items;
  if (Array.isArray(data?.results)) return data.results;
  if (Array.isArray(data?.records)) return data.records;
  return [];
};

const getRecordAppointmentId = (record = {}) =>
  String(
    record.appointmentId ||
      record.AppointmentId ||
      record.appointment?.id ||
      record.appointment?.appointmentId ||
      record.Appointment?.Id ||
      record.Appointment?.AppointmentId ||
      ""
  ).trim();

const fetchConsultationForAppointment = async (appointmentId, headers) => {
  const id = String(appointmentId || "").trim();
  if (!id) return null;

  try {
    const response = await fetch(`${CONSULTATION_API}/appointment/${encodeURIComponent(id)}`, { headers });
    if (response.status === 404) return null;
    if (response.ok) {
      const payload = await response.json().catch(() => null);
      if (Array.isArray(payload) || Array.isArray(payload?.data) || Array.isArray(payload?.items)) {
        return parseList(payload).find((item) => getRecordAppointmentId(item) === id) || null;
      }
      return payload && typeof payload === "object" ? payload : null;
    }
  } catch {
    // Fall back to collection endpoint if single-appointment route is unavailable.
  }

  try {
    const response = await fetch(CONSULTATION_API, { headers });
    if (!response.ok) return null;
    return (
      parseList(await response.json().catch(() => []))
        .find((item) => getRecordAppointmentId(item) === id) || null
    );
  } catch {
    return null;
  }
};

function Consultation() {
  const navigate = useNavigate();
  const location = useLocation();
  const routeState = React.useMemo(() => location.state || {}, [location.state]);
  const sessionDoctor = useMemo(() => getLoggedInDoctor(), []);
  useRolePermissionsSync({ ...sessionDoctor, role: "Doctor" });
  const canCreateConsultation = canUseModulePermission(sessionDoctor, "Consultation", "Create");

  const [step, setStep] = useState(1);
  const [appointment, setAppointment] = useState(null);
  const [overview, setOverview] = useState(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [diagnosisOptions, setDiagnosisOptions] = useState([]);
  const [labTests, setLabTests] = useState([]);
  const [labTestsLoading, setLabTestsLoading] = useState(true);
  const [labTestsError, setLabTestsError] = useState("");
  const [form, setForm] = useState({
    complaintsChoice: "",
    diagnosis: "",
    diagnosisTests: "",
    bp: "",
    sugar: "",
    temp: "",
    weight: "",
    pulse: "",
    resp: "",
  });

  useEffect(() => {
    let isActive = true;

    fetchDiagnosisOptions(sessionDoctor.specialization)
      .then((options) => {
        if (isActive) setDiagnosisOptions(options);
      })
      .catch((err) => {
        console.warn("Unable to load diagnosis suggestions.", err);
      });

    return () => {
      isActive = false;
    };
  }, [sessionDoctor.specialization]);

  const loadLabTests = React.useCallback(async (isActiveRef = { current: true }) => {
    setLabTestsLoading(true);
    setLabTestsError("");
    try {
      const tests = await fetchLabMasterTests();
      if (isActiveRef.current) setLabTests(tests);
    } catch (firstErr) {
      await new Promise((resolve) => window.setTimeout(resolve, 350));
      if (!isActiveRef.current) return;
      try {
        const retriedTests = await fetchLabMasterTests();
        if (isActiveRef.current) setLabTests(retriedTests);
      } catch (err) {
        console.warn("Unable to load lab test master.", err || firstErr);
        if (isActiveRef.current) {
          setLabTests([]);
          setLabTestsError(err?.message || firstErr?.message || "Unable to load lab tests.");
        }
      }
    } finally {
      if (isActiveRef.current) setLabTestsLoading(false);
    }
  }, []);

  useEffect(() => {
    const activeRef = { current: true };
    loadLabTests(activeRef);
    return () => {
      activeRef.current = false;
    };
  }, [loadLabTests]);

  useEffect(() => {
    let isActive = true;

    const loadConsultation = async () => {
      try {
        setLoading(true);
        setError("");
        setMessage("");

        const routeAppointment = normalizeAppointment(
          routeState.appointment || routeState.patient,
          {
            appointmentId: routeState.appointmentId,
            patientId: routeState.patientId,
            patientCode: routeState.patient?.patientCode,
            patientName: routeState.patient?.name || routeState.patient?.patientName,
            age: routeState.patient?.age,
            gender: routeState.patient?.gender,
          }
        );

        const token = getAuthToken();
        const headers = {
          "ngrok-skip-browser-warning": "true",
          "Content-Type": "application/json",
        };
        if (token) headers["Authorization"] = `Bearer ${token}`;

        const currentDoctor = getLoggedInDoctor();
        const params = new URLSearchParams();
        if (currentDoctor.id) params.set("doctorId", currentDoctor.id);
        if (currentDoctor.branchId) params.set("branchId", currentDoctor.branchId);
        const appointmentsUrl = params.toString()
          ? `${APPOINTMENTS_API}?${params.toString()}`
          : APPOINTMENTS_API;

        const knownAppointmentId = String(
          routeState.appointmentId || routeAppointment?.appointmentId || ""
        ).trim();
        const knownPatientId = String(
          routeState.patientId || routeAppointment?.patientId || ""
        ).trim();

        const safeMedicalHistoryFetch = (patientId) =>
          patientId
            ? fetchPatientMedicalHistory(patientId, headers).catch((historyError) => {
                console.warn("Unable to load patient medical history for consultation.", historyError);
                if (isActive) {
                  setError(historyError.message || "Unable to load patient medical history.");
                }
                return null;
              })
            : Promise.resolve(null);

        const appointmentsPromise = fetch(appointmentsUrl, { headers }).catch(() => null);
        const consultationPromise = knownAppointmentId
          ? fetchConsultationForAppointment(knownAppointmentId, headers)
          : null;
        const vitalsPromise = knownAppointmentId
          ? fetchConsultationVitals(knownAppointmentId, headers)
          : null;
        const historyPromise =
          knownAppointmentId && knownPatientId ? safeMedicalHistoryFetch(knownPatientId) : null;

        const appointmentsResponse = await appointmentsPromise;
        let apiAppointments = [];
        if (appointmentsResponse?.ok) {
          const data = await appointmentsResponse.json().catch(() => []);
          let rawAppointments = Array.isArray(data) ? data : [];
          rawAppointments = filterByLoggedInDoctor(rawAppointments, currentDoctor);

          apiAppointments = rawAppointments.map((item) =>
            normalizeAppointment(item, {
              patientId: routeState.patientId || routeAppointment?.patientId,
            })
          );
        }

        const selected =
          apiAppointments.find(
            (item) =>
              String(item.appointmentId) ===
              String(routeState.appointmentId || routeAppointment?.appointmentId)
          ) ||
          apiAppointments.find(
            (item) =>
              routeAppointment?.patientCode &&
              String(item.patientCode) === String(routeAppointment.patientCode)
          ) ||
          routeAppointment ||
          getFallbackAppointment(apiAppointments);

        if (!selected?.appointmentId) {
          throw new Error("No appointment found for consultation.");
        }

        const selectedAppointment = normalizeAppointment(selected, {
          patientId: routeState.patientId || routeAppointment?.patientId,
        });
        const detailedAppointment = selectedAppointment;

        const [savedConsultation, backendVitals] = await Promise.all([
          consultationPromise ||
            fetchConsultationForAppointment(detailedAppointment.appointmentId, headers),
          vitalsPromise ||
            fetchConsultationVitals(detailedAppointment.appointmentId, headers),
        ]);

        const hydratedAppointment = mergeStoredAppointmentVitals({
          ...detailedAppointment,
          ...(backendVitals || {}),
          patientId: detailedAppointment.patientId || savedConsultation?.patientId,
        });

        const medicalHistory = historyPromise
          ? await historyPromise
          : await safeMedicalHistoryFetch(hydratedAppointment.patientId);

        if (!isActive) return;

        const appointmentComplaint = hydratedAppointment.chiefComplaints || "";

        setAppointment(hydratedAppointment);
        setOverview(normalizeOverview(medicalHistory, hydratedAppointment));
        setStep(getStepFromStatus(hydratedAppointment.status));

        setForm({
          complaintsChoice: appointmentComplaint,
          diagnosis: savedConsultation?.diagnosis || "",
          diagnosisTests: joinDiagnosisTests(
            savedConsultation?.diagnosisTests ||
              savedConsultation?.diagnosticTests ||
              savedConsultation?.tests ||
              []
          ),
          bp: hydratedAppointment.bloodPressure || "",
          sugar: hydratedAppointment.sugarLevel || "",
          temp: hydratedAppointment.temperature || "",
          weight: hydratedAppointment.weight || "",
          pulse: hydratedAppointment.pulseRate || "",
          resp: hydratedAppointment.respiratoryRate || "",
        });
      } catch (err) {
        if (!isActive) return;
        console.error(err);
        setError(err.message || "Unable to load consultation.");
      } finally {
        if (isActive) setLoading(false);
      }
    };

    loadConsultation();
    return () => {
      isActive = false;
    };
  }, [routeState]);

  useEffect(() => {
    const refreshStoredVitals = () => {
      setAppointment((prev) => (prev ? mergeStoredAppointmentVitals(prev) : prev));
      setForm((prev) => {
        if (!appointment) return prev;
        const hydrated = mergeStoredAppointmentVitals(appointment);
        return {
          ...prev,
          bp: hydrated.bloodPressure || prev.bp,
          sugar: hydrated.sugarLevel || prev.sugar,
          temp: hydrated.temperature || prev.temp,
          weight: hydrated.weight || prev.weight,
          pulse: hydrated.pulseRate || prev.pulse,
          resp: hydrated.respiratoryRate || prev.resp,
        };
      });
    };

    window.addEventListener("focus", refreshStoredVitals);
    window.addEventListener("storage", refreshStoredVitals);

    return () => {
      window.removeEventListener("focus", refreshStoredVitals);
      window.removeEventListener("storage", refreshStoredVitals);
    };
  }, [appointment]);

  const patient = useMemo(() => {
    if (!appointment) return null;

    return {
      initials: getInitials(appointment.patientName),
      name: appointment.patientName,
      pid: appointment.patientCode,
      age: `${appointment.age} Y / ${appointment.gender}`,
      type: "OPD",
      allergies: overview?.allergies || emptyValue,
      chronic: overview?.chronicDiseases || emptyValue,
      medication: overview?.currentMedications || emptyValue,
      lastVisit: overview?.lastVisit || getDisplayDate(appointment.date),
      blood: overview?.bloodGroup || emptyValue,
    };
  }, [appointment, overview]);

  const doctorSpecializationForOptions =
    appointment?.doctorSpecialization ||
    appointment?.specialization ||
    sessionDoctor.specialization;

  const scopedLabTests = useMemo(
    () => filterLabTestsBySpecialization(labTests, doctorSpecializationForOptions),
    [doctorSpecializationForOptions, labTests]
  );

  const diagnosisSelectOptions = useMemo(() => {
    const options = new Set(
      filterDiagnosisOptionsBySpecialization(
        DEFAULT_DIAGNOSIS_OPTIONS,
        doctorSpecializationForOptions
      )
    );

    filterDiagnosisOptionsBySpecialization(diagnosisOptions, doctorSpecializationForOptions).forEach((diagnosis) => {
      if (diagnosis) options.add(diagnosis);
    });

    if (form.diagnosis) options.add(form.diagnosis);
    return Array.from(options).sort((a, b) => a.localeCompare(b));
  }, [diagnosisOptions, doctorSpecializationForOptions, form.diagnosis]);

  const diagnosisTestOptions = useMemo(
    () => labTests.map((test) => normalizeLabTest(test)).filter((test) => test.item && test.isActive !== false),
    [labTests]
  );

  const selectedDiagnosisTests = useMemo(
    () => splitDiagnosisTests(form.diagnosisTests),
    [form.diagnosisTests]
  );

  const selectedDiagnosisTestDetails = useMemo(() => {
    const selected = new Set(selectedDiagnosisTests.map((test) => test.toLowerCase()));
    return diagnosisTestOptions.filter((test) => selected.has(String(test.item || test.testName || "").toLowerCase()));
  }, [diagnosisTestOptions, selectedDiagnosisTests]);
  const hospitalName = getClinicDisplayName(
    {
      hospitalName: appointment?.hospitalName || appointment?.clinicName || localStorage.getItem("hospitalName") || localStorage.getItem("clinicName"),
      clinicName: appointment?.clinicName || localStorage.getItem("clinicName"),
    },
    "Clinic"
  );
  const hospitalId = appointment?.hospitalId || appointment?.clinicId || localStorage.getItem("hospitalId") || localStorage.getItem("clinicId") || "";
  const clinicBranding = getClinicInvoiceBranding({ clinicId: hospitalId, clinicName: hospitalName });
  const doctorName =
    appointment?.doctorName ||
    sessionDoctor.name ||
    localStorage.getItem("doctorName") ||
    "Doctor";
  const doctorSpecialization =
    appointment?.doctorSpecialization ||
    appointment?.specialization ||
    sessionDoctor.specialization ||
    "Consultation";
  const consultId =
    appointment?.appointmentId ||
    appointment?.tokenNumber ||
    `OP${String(Date.now()).slice(-9)}`;
  const vitals = [
    ["BP", form.bp],
    ["PBRM", form.pulse],
    ["Temp", form.temp],
    ["Weight", form.weight],
    ["Sugar", form.sugar],
    ["SpO2", form.resp],
  ];

  const handleChange = (e) => {
    setForm((prev) => ({ ...prev, [e.target.name]: e.target.value }));
  };

  const addDiagnosisTest = (value) => {
    const selected = String(value || "").trim();
    if (!selected) return;
    setForm((prev) => ({
      ...prev,
      diagnosisTests: joinDiagnosisTests([
        ...splitDiagnosisTests(prev.diagnosisTests).filter(
          (test) => test.toLowerCase() !== selected.toLowerCase()
        ),
        selected,
      ]),
    }));
  };

  const removeDiagnosisTest = (value) => {
    const selected = String(value || "").trim().toLowerCase();
    setForm((prev) => ({
      ...prev,
      diagnosisTests: joinDiagnosisTests(
        splitDiagnosisTests(prev.diagnosisTests).filter(
          (test) => test.toLowerCase() !== selected
        )
      ),
    }));
  };

  const saveConsultation = async () => {
    if (saving) return null;
    if (!canCreateConsultation) {
      setError("You do not have permission to create consultations.");
      return null;
    }

    if (!appointment?.appointmentId || !appointment?.patientId) {
      setError("Appointment id or patient id is missing.");
      return null;
    }

    if (!form.diagnosis.trim()) {
      setError("Diagnosis is required.");
      return null;
    }

    try {
      setSaving(true);
      setError("");
      setMessage("");

      const token = getAuthToken();
      if (!token) throw new Error("Your doctor session is missing. Sign in again before saving the consultation.");
      const headers = {
        "Content-Type": "application/json",
        "ngrok-skip-browser-warning": "true",
      };
      if (token) headers["Authorization"] = `Bearer ${token}`;

      const appointmentId = Number(appointment.appointmentId);
      const patientId = Number(appointment.patientId);
      if (!Number.isInteger(appointmentId) || appointmentId <= 0 || !Number.isInteger(patientId) || patientId <= 0) {
        throw new Error("The selected appointment has an invalid appointment or patient ID. Reload it from Appointments before saving.");
      }
      const chiefComplaints = String(form.complaintsChoice || "").trim();
      const diagnosis = String(form.diagnosis || "").trim();
      const diagnosisTests = joinDiagnosisTests(form.diagnosisTests);
      const diagnosisTestList = splitDiagnosisTests(diagnosisTests);
      const clinicalNotes = [
        chiefComplaints ? `Chief Complaints: ${chiefComplaints}` : "",
        String(form.bp || "").trim() ? `BP: ${String(form.bp || "").trim()}` : "",
        String(form.sugar || "").trim() ? `Sugar Level: ${String(form.sugar || "").trim()}` : "",
        String(form.temp || "").trim() ? `Temperature: ${String(form.temp || "").trim()}` : "",
        String(form.weight || "").trim() ? `Weight: ${String(form.weight || "").trim()}` : "",
        String(form.pulse || "").trim() ? `PBRM: ${String(form.pulse || "").trim()}` : "",
        String(form.resp || "").trim() ? `SpO2: ${String(form.resp || "").trim()}` : "",
        diagnosisTests ? `Diagnosis Tests: ${diagnosisTests}` : "",
      ].filter(Boolean).join("\n");

      const requestBody = {
        appointmentId,
        patientId,
        diagnosis,
        // Backend CreateConsultationDto expects List<string>.
        diagnosisTests: diagnosisTestList,
        clinicalNotes,
      };

      const response = await fetch(CONSULTATION_API, {
        method: "POST",
        headers,
        body: JSON.stringify(requestBody),
      });

      const responseText = await response.text();
      let payload = null;
      try { payload = responseText ? JSON.parse(responseText) : null; } catch { payload = responseText; }
      const data = payload && typeof payload === "object" ? payload.data || payload : {};
      if (!response.ok) {
        const validationMessage = data.errors && typeof data.errors === "object"
          ? Object.values(data.errors).flat().filter(Boolean).join(" ") : "";
        const plainMessage = typeof payload === "string" && !/^\s*</.test(payload) ? payload.trim().slice(0, 600) : "";
        const fallback = response.status === 401 ? "Your doctor session expired. Sign in again."
          : response.status === 403 ? "Your doctor account is not permitted to save this consultation."
          : response.status === 404 ? "The consultation endpoint or selected appointment was not found for this doctor."
          : response.status === 502 ? "Unable to reach the backend server (HTTP 502). Ensure the backend service is running and try again."
          : response.status >= 500 ? "The backend failed while saving the consultation. Check the backend logs for this request."
          : "The backend rejected the consultation. Check the appointment and required fields.";
        throw new Error(`Consultation save failed (HTTP ${response.status}): ${data.message || data.Message || validationMessage || data.detail || data.title || plainMessage || fallback}`);
      }

      const updatedStatus = "PrescriptionAdded";
      await updateAppointmentStatusAPI(appointment.appointmentId, updatedStatus, headers);

      setAppointment((prev) => ({
        ...prev,
        status: updatedStatus,
      }));
      setStep(2);
      setDiagnosisOptions((prev) =>
        mergeDiagnosisOption(prev, form.diagnosis)
      );
      setMessage(data.message || "Consultation saved. Continue with prescription.");

      if (diagnosisTests) {
        savePendingDiagnosticRequest({
          appointmentId,
          patientId,
          patientName: appointment.patientName,
          patientPhone: appointment.phone || appointment.patientPhone,
          doctorName,
          diagnosis,
          tests: diagnosisTests,
          testDetails: selectedDiagnosisTestDetails,
          clinicId: hospitalId,
          clinicName: hospitalName,
          branchId: appointment.branchId,
          branchName: appointment.branchName,
        });
      }

      window.dispatchEvent(new CustomEvent("appointmentStatusUpdated", {
        detail: { appointmentId: appointment.appointmentId, status: updatedStatus },
      }));

      return data;
    } catch (err) {
      console.error(err);
      setError(err.message || "Unable to save consultation.");
      return null;
    } finally {
      setSaving(false);
    }
  };

  const handleAddPrescription = async () => {
    const result = await saveConsultation();
    if (!result) return;

    navigate("/doctor/prescription", {
      state: {
        appointmentId: appointment.appointmentId,
        patientId: appointment.patientId,
        appointment: { ...appointment, status: "PrescriptionAdded" },
        patient: { ...appointment, status: "PrescriptionAdded" },
        consultation: {
          ...result,
          diagnosis: result.diagnosis || form.diagnosis,
          diagnosisTests:
            result.diagnosisTests ||
            result.diagnosticTests ||
            form.diagnosisTests,
        },
      },
    });
  };

  const handleSubmitConsultation = async () => {
    const result = await saveConsultation();
    if (result) printConsultation();
  };

  const buildConsultationHtml = () => {
    const printedAt = formatUtcDateTimeIST(new Date());
    const consultDate = formatPrintDateTime(appointment?.date || new Date());
    const logoUrl = clinicBranding.logoUrl;
    const watermarkUrl = clinicBranding.watermarkUrl;
    const headerTitle = clinicBranding.headerTitle || hospitalName;
    const headerSubtitle = clinicBranding.headerSubtitle || "Out Patient Department";
    const diagnosisBlock = [
      form.diagnosis.trim(),
      selectedDiagnosisTests.length
        ? `Tests: ${selectedDiagnosisTests.join(", ")}`
        : "",
    ]
      .filter(Boolean)
      .join("\n");

    return `
      <!doctype html>
      <html>
        <head>
          <title>Consultation - ${escapePrintHtml(appointment?.patientName || "Patient")}</title>
          <style>
            @page { size: A4; margin: 12mm; }
            body { font-family: Arial, Helvetica, sans-serif; color: #1f2937; margin: 0; background: #fff; font-size: 12px; }
            .sheet { max-width: 900px; margin: 0 auto; padding: 18px 20px; min-height: 1050px; position: relative; overflow: hidden; }
            .watermark { position: absolute; inset: 0; display: grid; place-items: center; pointer-events: none; z-index: 0; }
            .watermark img { width: 420px; height: 420px; object-fit: contain; opacity: .08; }
            .sheet > *:not(.watermark) { position: relative; z-index: 1; }
            .print-row { display: flex; justify-content: space-between; font-size: 11px; color: #111827; margin-bottom: 18px; }
            .letterhead { text-align: center; padding-bottom: 12px; border-bottom: 1px solid #222; position: relative; }
            .brand-logo { width: 72px; height: 72px; object-fit: contain; display: block; margin: 0 auto 6px; }
            .brand-left { position: absolute; left: 0; top: 48px; display: flex; align-items: center; gap: 8px; font-size: 16px; font-weight: 900; letter-spacing: .4px; text-align: left; }
            .brand-left img { width: 42px; height: 42px; object-fit: contain; }
            h1 { margin: 0 0 10px; font-size: 13px; font-weight: 700; }
            .hospital { margin: 4px 0; font-size: 16px; font-weight: 900; }
            .muted { margin: 3px 0; color: #475569; }
            .title { margin-top: 28px; font-size: 19px; font-weight: 900; letter-spacing: .4px; }
            .details { display: grid; grid-template-columns: 1fr 1fr 1fr; border-bottom: 1px solid #222; }
            .details > div { min-height: 120px; padding: 10px 12px; border-right: 1px solid #222; }
            .details > div:last-child { border-right: 0; }
            .patient-name, .doctor-name { font-size: 14px; font-weight: 900; margin-bottom: 10px; }
            p { margin: 7px 0; }
            .line { display: grid; grid-template-columns: 116px 10px 1fr; gap: 4px; margin: 7px 0; }
            .line b { font-weight: 900; }
            .vitals { padding: 18px 8px 14px; border-bottom: 1px solid #222; }
            h3 { margin: 0 0 9px; font-size: 15px; font-weight: 900; letter-spacing: .2px; }
            .vital-list { display: flex; flex-wrap: wrap; gap: 14px; font-weight: 900; }
            .vital-list span { font-weight: 500; }
            .two-col { display: grid; grid-template-columns: 1fr 1fr; gap: 28px; padding: 18px 8px 48px; border-bottom: 1px solid #999; }
            .two-col > div:nth-child(even) { border-left: 2px solid #333; padding-left: 22px; }
            .section-block { min-height: 82px; white-space: pre-wrap; font-size: 14px; line-height: 1.45; }
            .footer { display: flex; justify-content: space-between; gap: 28px; padding-top: 18px; }
            .signature { text-align: right; min-width: 220px; padding-top: 10px; }
            @media print { .sheet { padding: 0; min-height: 0; } }
          </style>
        </head>
        <body>
          <main class="sheet">
            <div class="watermark"><img src="${escapePrintHtml(watermarkUrl)}" alt="" /></div>
            <div class="print-row">
              <span>${escapePrintHtml(printedAt)}</span>
              <span>Consultation - ${escapePrintHtml(appointment?.patientName || "Patient")}</span>
            </div>
            <div class="letterhead">
              <div class="brand-left"><img src="${escapePrintHtml(logoUrl)}" alt="Clinic logo" /><span>${escapePrintHtml(headerTitle)}</span></div>
              <img class="brand-logo" src="${escapePrintHtml(logoUrl)}" alt="Clinic logo" />
              <h1>${escapePrintHtml(headerTitle)} EHR</h1>
              <p class="hospital">${escapePrintHtml(headerTitle)}</p>
              <p class="muted">${escapePrintHtml(headerSubtitle)}</p>
              <p class="muted">Phone/Fax: ${escapePrintHtml(localStorage.getItem("hospitalPhone") || localStorage.getItem("clinicPhone") || "-")}</p>
              <p class="muted">Email: ${escapePrintHtml(localStorage.getItem("hospitalEmail") || localStorage.getItem("clinicEmail") || "-")}</p>
              <div class="title">DEPARTMENT OF ${escapePrintHtml(String(doctorSpecialization).toUpperCase())}</div>
              <div class="title" style="margin-top:6px;">OUT PATIENT ASSESSMENT RECORD</div>
            </div>
            <section class="details">
              <div>
                <div class="patient-name">${escapePrintHtml(appointment?.patientName || emptyValue)}</div>
                <p>${escapePrintHtml(`${appointment?.age || emptyValue}Y / ${appointment?.gender || emptyValue}`)}</p>
                <p>${escapePrintHtml(appointment?.patientCode || emptyValue)}</p>
                <p>${escapePrintHtml(appointment?.phone || appointment?.patientPhone || emptyValue)}</p>
              </div>
              <div>
                <div class="line"><b>CONSULT DATE</b><span>:</span><span>${escapePrintHtml(consultDate)}</span></div>
                <div class="line"><b>CONSULT ID</b><span>:</span><span>${escapePrintHtml(consultId)}</span></div>
                <div class="line"><b>CONSULT TYPE</b><span>:</span><span>WALKIN</span></div>
                <div class="line"><b>VISIT TYPE</b><span>:</span><span>NORMAL</span></div>
                <div class="line"><b>TRANSACTION TYPE</b><span>:</span><span>${escapePrintHtml(appointment?.paymentMode || "UPI")}</span></div>
              </div>
              <div>
                <div class="doctor-name">DR. ${escapePrintHtml(doctorName)}</div>
                <p>${escapePrintHtml(appointment?.doctorId || "")}</p>
                <p>${escapePrintHtml(doctorSpecialization)}</p>
                <div class="line"><b>DEPT</b><span>:</span><span>${escapePrintHtml(doctorSpecialization)}</span></div>
              </div>
            </section>
            <section class="vitals">
              <h3>VITALS</h3>
              <div class="vital-list">
                ${vitals.map(([label, value]) => `<b>${escapePrintHtml(label)} :</b> <span>${escapePrintHtml(value || emptyValue)}</span>`).join("")}
              </div>
            </section>
            <section class="two-col">
              <div>
                <h3>CHIEF COMPLAINTS</h3>
                <div class="section-block">${escapePrintHtml(form.complaintsChoice || appointment?.chiefComplaints || emptyValue)}</div>
              </div>
              <div>
                <h3>DIAGNOSIS / TESTS</h3>
                <div class="section-block">${escapePrintHtml(diagnosisBlock || emptyValue)}</div>
              </div>
            </section>
            <section class="footer">
              <div>
                <p><b>Instructions:</b> Take medicines after food and complete the full course.</p>
                <p><b>Follow-Up Date:</b> Select date</p>
              </div>
              <div class="signature">
                <p><b>Dr. ${escapePrintHtml(doctorName)}</b></p>
                <p>${escapePrintHtml(doctorSpecialization)}</p>
              </div>
            </section>
          </main>
        </body>
      </html>
    `;
  };

  const printConsultation = () => {
    const printWindow = window.open("", "_blank", "width=820,height=960");
    if (!printWindow) {
      window.print();
      return;
    }

    printWindow.document.write(buildConsultationHtml());
    printWindow.document.write("<script>window.onload = () => { window.print(); window.onafterprint = () => window.close(); };</script>");
    printWindow.document.close();
  };

  if (loading) {
    return <div className="cn-state-card">Loading consultation...</div>;
  }

  if (error && !appointment) {
    return <div className="cn-state-card cn-state-card--error">{error}</div>;
  }

  return (
    <div className="cn-page">
      <div className="cn-stepper">
        {STEPS.map((label, i) => (
          <React.Fragment key={label}>
            <div className="cn-step">
              <div
                className={`cn-step-circle ${i < step ? "done" : i === step ? "active" : ""
                  }`}
              >
                {i < step ? <Check size={20} strokeWidth={3} aria-hidden="true" /> : i + 1}
              </div>
              <span className={`cn-step-label ${i === step ? "active" : ""}`}>
                {label}
              </span>
            </div>
            {i < STEPS.length - 1 && (
              <div className={`cn-step-line ${i < step ? "done" : ""}`} />
            )}
          </React.Fragment>
        ))}
      </div>

      {error ? <div className="cn-inline-error">{error}</div> : null}
      {message ? <div className="cn-inline-success">{message}</div> : null}

      <div className="cn-body">
        <aside className="cn-patient-panel">
          <div className="cn-patient-card">
            <div className="cn-pat-avatar">{patient.initials}</div>
            <div>
              <p className="cn-pat-name">{patient.name}</p>
              <p className="cn-pat-sub">
                PID: {patient.pid} · {patient.age}
              </p>
              <span className="cn-pat-badge">{patient.type}</span>
            </div>
          </div>

          <div className="cn-panel-section">
            <p className="cn-panel-heading">History Summary</p>
            {[
              ["Allergies", patient.allergies],
              ["Chronic Diseases", patient.chronic],
              ["Current Medication", patient.medication],
              ["Last Visit", patient.lastVisit],
              ["Blood Group", patient.blood],
            ].map(([key, value]) => (
              <div className="cn-history-row" key={key}>
                <span className="cn-history-key">{key}</span>
                <span className="cn-history-val">{value}</span>
              </div>
            ))}
          </div>

          <div className="cn-panel-section">
            <p className="cn-panel-heading">Vitals</p>
            {[
              ["BP", form.bp || emptyValue],
              ["PBRM", form.pulse || emptyValue],
              ["Temperature", form.temp || emptyValue],
              ["Weight", form.weight || emptyValue],
              ["Sugar (R)", form.sugar || emptyValue],
              ["SpO2", form.resp || emptyValue],
            ].map(([key, value]) => (
              <div className="cn-history-row" key={key}>
                <span className="cn-history-key">{key}</span>
                <span className="cn-history-val cn-vitals-val">{value}</span>
              </div>
            ))}
          </div>
        </aside>

        <section className="cn-form-panel">
          <div className="cn-field">
            <label className="cn-label">Chief Complaints / Symptoms *</label>
            <input
              className="cn-input"
              name="complaintsChoice"
              value={form.complaintsChoice}
              onChange={handleChange}
              placeholder="Enter chief complaints or symptoms"
            />
          </div>

          <div className="cn-vitals-grid">
            {[
              ["BP", "bp", form.bp],
              ["Sugar Level", "sugar", form.sugar],
              ["Temperature", "temp", form.temp],
              ["Weight", "weight", form.weight],
              ["PBRM", "pulse", form.pulse],
              ["SpO2", "resp", form.resp],
            ].map(([label, name, value]) => (
              <div className="cn-field" key={name}>
                <label className="cn-label">{label}</label>
                <input
                  className="cn-input"
                  name={name}
                  value={value}
                  onChange={handleChange}
                />
              </div>
            ))}
          </div>

          <div className="cn-field">
            <label className="cn-label">Diagnosis *</label>
            <input
              className="cn-input"
              name="diagnosis"
              list="consultation-diagnosis-options"
              value={form.diagnosis}
              onChange={handleChange}
              placeholder="Select or type diagnosis"
              autoComplete="off"
            />
            <datalist id="consultation-diagnosis-options">
              {diagnosisSelectOptions.map((diagnosis) => (
                <option value={diagnosis} key={diagnosis} />
              ))}
            </datalist>
          </div>

          <div className="cn-field">
            <label className="cn-label">Diagnosis Tests</label>
            <select
              className="cn-input"
              value=""
              onChange={(event) => addDiagnosisTest(event.target.value)}
            >
              <option value="">
                {diagnosisTestOptions.length
                  ? "Select diagnosis test"
                  : labTestsLoading
                  ? "Loading lab tests..."
                  : "No lab file tests available"}
              </option>
              {diagnosisTestOptions.map((test) => {
                const testName = test.item || test.testName;
                return (
                  <option value={testName} key={test.id || testName}>
                    {testName}
                  </option>
                );
              })}
            </select>
            {!labTestsLoading && !diagnosisTestOptions.length && labTestsError ? (
              <button
                type="button"
                className="cn-retry-lab-tests"
                onClick={() => loadLabTests()}
                style={{ marginTop: "6px", fontSize: "12px" }}
              >
                Retry loading lab tests
              </button>
            ) : null}
            <div className="cn-test-chips">
              {selectedDiagnosisTests.length ? (
                selectedDiagnosisTests.map((test) => (
                  <button type="button" key={test} onClick={() => removeDiagnosisTest(test)}>
                    {test} <span>x</span>
                  </button>
                ))
              ) : (
                <small>Select one or more diagnosis tests</small>
              )}
            </div>
          </div>

          <div className="cn-form-actions">
            <button
              className="cn-btn-submit"
              type="button"
              onClick={handleSubmitConsultation}
              disabled={saving || !canCreateConsultation}
              title="Submit Consultation"
            >
              <Check size={16} />
              <span>{saving ? "Saving..." : "Submit"}</span>
            </button>

            <button
              className="cn-btn-print"
              type="button"
              onClick={printConsultation}
              disabled={saving || !canCreateConsultation}
              title="Print Consultation"
            >
              <Printer size={16} />
              <span>Print</span>
            </button>

            <button
              className="cn-btn-primary"
              type="button"
              onClick={handleAddPrescription}
              disabled={saving || !canCreateConsultation}
              title="Add Prescription"
            >
              <Plus size={16} />
              <span>{saving ? "Saving..." : "Add Prescription"}</span>
            </button>
          </div>
        </section>
      </div>
    </div>
  );
}

export default Consultation;
