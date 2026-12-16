import React, { useEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import DatePickerField from "../../components/DatePickerField";
import { Check, ChevronDown, Download, Plus, Printer, Search, Syringe, Trash2 } from "lucide-react";
import { useLocation, useNavigate } from "react-router-dom";
import "./Prescription.css";
import { API_ENDPOINTS, apiUrl } from "../../config/api";
import { collection, field } from "../../Pharmacy/pharmacyApi";
import { normalizeMedicine } from "../../Pharmacy/medicineColumns";
import {
  filterByLoggedInDoctor,
  getAuthToken,
  getLoggedInDoctor,
} from "../utils/doctorSession";
import { getClinicDisplayName } from "../../utils/clinicDisplay";
import { getClinicInvoiceBranding } from "../../utils/clinicBranding";
import { useToast } from "../../components/ToastProvider";
import { validateDate } from "../../utils/validation";
import { formatDateMMDDYYYY } from "../../utils/dateFormat";
import { formatUtcDateTimeIST } from "../../utils/dateTimeFormat";
import { fetchConsultationVitals, mergeStoredAppointmentVitals } from "../../utils/appointmentVitals";
import { canUseModulePermission, useRolePermissionsSync } from "../../utils/rolePermissions";

const STEPS = [
  "Waiting",
  "Consultation Started",
  "Prescription Added",
  "Completed",
];

const APPOINTMENTS_API = apiUrl("Appointment");
const CONSULTATION_API = apiUrl("Consultation");
const PRESCRIPTION_API = apiUrl("Prescription");

const normalizeStatusKey = (status) => String(status || "").trim().toLowerCase().replace(/\s+/g, "");
const isPrescriptionQueueStatus = (status) => {
  const key = normalizeStatusKey(status);
  return key && key !== "waiting" && key !== "completed";
};

const emptyValue = "-";
const DOSAGE_OPTIONS = ["1 Tablet", "1/2 Tablet", "2 Tablets", "5 ml", "10 ml", "1 Capsule", "1 Sachet"];
const FREQUENCY_OPTIONS = [
  "1-0-1",
  "1-1-1",
  "0-0-1",
  "0-1-1",
  "1-0-0",
  "0-1-0",
  "1-1-0",
  "0-0-0-1",
  "1-1-1-1",
  "Every 4 hours",
  "Every 6 hours",
  "Every 8 hours",
  "SOS",
];
const NOTE_OPTIONS = [
  "After food",
  "Before food",
  "With water",
  "At bedtime",
  "Morning only",
  "Avoid driving",
  "Complete full course",
];
const INSTRUCTION_OPTIONS = [
  "Take medicines after food and complete the full course.",
  "Drink plenty of water and take adequate rest.",
  "Avoid oily and spicy food.",
  "Return immediately if symptoms worsen.",
  "Continue current diet and medication plan.",
];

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

const RxCustomSelect = ({
  value,
  placeholder,
  options,
  onChange,
  className = "",
  ariaLabel,
  disabled = false,
}) => {
  const [isOpen, setIsOpen] = useState(false);
  const [optionScrollTop, setOptionScrollTop] = useState(0);
  const dropdownRef = useRef(null);
  const optionRowHeight = 34;
  const virtualizeOptions = options.length > 100;
  const firstVisibleOption = virtualizeOptions
    ? Math.max(0, Math.floor(optionScrollTop / optionRowHeight) - 2)
    : 0;
  const visibleOptions = virtualizeOptions
    ? options.slice(firstVisibleOption, firstVisibleOption + 16)
    : options;

  const renderOption = (option) => (
    <button
      type="button"
      key={option}
      className={`rx-custom-dropdown-item ${value === option ? "active" : ""}`}
      onClick={() => {
        onChange(option);
        setIsOpen(false);
      }}
    >
      <span>{option}</span>
      {value === option && <Check size={14} className="rx-dropdown-check" />}
    </button>
  );

  useEffect(() => {
    if (!isOpen) return;

    const handlePointerDown = (event) => {
      if (dropdownRef.current && !dropdownRef.current.contains(event.target)) {
        setIsOpen(false);
      }
    };

    const handleKeyDown = (event) => {
      if (event.key === "Escape") {
        setIsOpen(false);
      }
    };

    document.addEventListener("mousedown", handlePointerDown);
    document.addEventListener("touchstart", handlePointerDown);
    document.addEventListener("keydown", handleKeyDown);

    return () => {
      document.removeEventListener("mousedown", handlePointerDown);
      document.removeEventListener("touchstart", handlePointerDown);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [isOpen]);

  return (
    <div
      ref={dropdownRef}
      className={`rx-custom-select-container ${isOpen ? "rx-dropdown--open" : ""}`}
    >
      <button
        type="button"
        className={`rx-cell-input rx-custom-select-trigger ${className} ${isOpen ? "rx-select-open" : ""}`}
        onClick={() => setIsOpen((prev) => {
          if (!prev) setOptionScrollTop(0);
          return !prev;
        })}
        aria-haspopup="listbox"
        aria-expanded={isOpen}
        aria-label={ariaLabel || placeholder}
        disabled={disabled}
      >
        <span className={`rx-custom-select-text ${!value ? "is-placeholder" : ""}`}>
          {value || placeholder}
        </span>
        <ChevronDown
          size={16}
          className={`rx-dropdown-arrow ${isOpen ? "is-open" : ""}`}
          aria-hidden="true"
        />
      </button>

      {isOpen && (
        <div className="rx-custom-dropdown-menu" role="listbox">
          <button
            type="button"
            className={`rx-custom-dropdown-item is-placeholder ${!value ? "active" : ""}`}
            onClick={() => {
              onChange("");
              setIsOpen(false);
            }}
          >
            <span>{placeholder}</span>
            {!value && <Check size={14} className="rx-dropdown-check" />}
          </button>
          <div
            className="rx-custom-dropdown-options"
            onScroll={(event) => setOptionScrollTop(event.currentTarget.scrollTop)}
          >
            {virtualizeOptions && <div style={{ height: firstVisibleOption * optionRowHeight }} />}
            {visibleOptions.map(renderOption)}
            {virtualizeOptions && <div style={{ height: (options.length - firstVisibleOption - visibleOptions.length) * optionRowHeight }} />}
          </div>
        </div>
      )}
    </div>
  );
};

const createMedicine = () => ({
  id: Date.now() + Math.random(),
  medicineName: "",
  dosage: "",
  quantity: "",
  frequency: "",
  duration: "",
  notes: "",
});

const toDateInput = (value) => {
  if (!value) return "";
  if (/^\d{4}-\d{2}-\d{2}$/.test(value)) return value;

  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";

  return date.toISOString().slice(0, 10);
};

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
    tokenNumber: item.tokenNumber || item.TokenNumber || item.token || fallback.tokenNumber,
    patientName:
      item.patientName ||
      item.name ||
      fallback.patientName ||
      fallback.name ||
      emptyValue,
    patientCode: item.patientCode || fallback.patientCode || emptyValue,
    age: item.age ?? fallback.age ?? emptyValue,
    gender: item.gender || fallback.gender || emptyValue,
    date: item.date || fallback.date || "",
    doctorName:
      item.doctorName ||
      fallback.doctorName ||
      localStorage.getItem("doctorName") ||
      "Doctor",
    doctorSpecialization:
      item.doctorSpecialization ||
      item.DoctorSpecialization ||
      item.specialization ||
      item.Specialization ||
      item.doctor?.specialization ||
      item.Doctor?.Specialization ||
      fallback.doctorSpecialization ||
      fallback.specialization ||
      localStorage.getItem("doctorSpecialization") ||
      "",
    bloodPressure: pickVital(item, fallback, "bloodPressure"),
    sugarLevel: pickVital(item, fallback, "sugarLevel"),
    temperature: pickVital(item, fallback, "temperature"),
    weight: pickVital(item, fallback, "weight"),
    pulseRate: pickVital(item, fallback, "pulseRate"),
    respiratoryRate: pickVital(item, fallback, "respiratoryRate"),
  };
};

const normalizeMedicines = (medicines) =>
  (Array.isArray(medicines) ? medicines : []).map((medicine) => ({
    id: medicine.id || Date.now() + Math.random(),
    medicineId: medicine.medicineId ?? medicine.MedicineId ?? medicine.catalogueMedicineId ?? medicine.CatalogueMedicineId ?? null,
    medicineName: medicine.medicineName || medicine.MedicineName || medicine.name || medicine.Name || medicine.medicine || "",
    brandName: medicine.brandName || medicine.brand || medicine.brand_name || "",
    dosage: medicine.dosage || "",
    quantity: medicine.prescribedQuantity ?? medicine.PrescribedQuantity ?? medicine.quantity ?? medicine.Quantity ?? medicine.qty ?? "",
    frequency: medicine.frequency || "",
    duration: medicine.duration || "",
    notes: medicine.notes || "",
  }));

const parseMedicineCatalogue = (payload) => {
  const rows = collection(payload, ["medicines", "catalogue", "catalog", "options"]);
  if (!rows) throw new Error("The backend medicine catalogue did not return a medicine list.");
  return rows;
};

const getValidationMessages = (data) => {
  if (!data?.errors || typeof data.errors !== "object") return [];

  return Object.entries(data.errors)
    .flatMap(([key, messages]) => {
      const list = Array.isArray(messages) ? messages : [messages];
      return list.filter(Boolean).map((message) => `${key}: ${message}`);
    })
    .filter(Boolean);
};

const parseJsonText = (text) => {
  if (!text) return {};

  try {
    return JSON.parse(text);
  } catch {
    return {};
  }
};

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

const findByAppointmentId = (records = [], appointmentId) => {
  const id = String(appointmentId || "").trim();
  return records.find((item) => getRecordAppointmentId(item) === id) || null;
};

const fetchCollectionForAppointment = async (url, appointmentId, headers) => {
  if (!appointmentId) return { item: null, rows: [] };

  try {
    const response = await fetch(url, { headers });
    if (!response.ok) return { item: null, rows: [] };
    const rows = parseList(await response.json().catch(() => []));
    return { item: findByAppointmentId(rows, appointmentId), rows };
  } catch {
    return { item: null, rows: [] };
  }
};

const getResponseMessage = (data, text, fallback) =>
  data?.message ||
  getValidationMessages(data).join(" ") ||
  data?.title ||
  text ||
  fallback;

const isAlreadyExistsMessage = (value) =>
  /already\s+exi/i.test(String(value || ""));

const toPositiveId = (value) => {
  const id = Number(value);
  return Number.isInteger(id) && id > 0 ? id : null;
};

const updateAppointmentStatus = async (appointmentId, newStatus, headers = {}) => {
  if (!appointmentId) return { status: newStatus };

  const finalHeaders = {
    "Content-Type": "application/json",
    "ngrok-skip-browser-warning": "true",
    ...headers,
  };

  try {
    const response = await fetch(`${APPOINTMENTS_API}/${encodeURIComponent(appointmentId)}/status?status=${encodeURIComponent(newStatus)}`, {
      method: "PATCH",
      headers: finalHeaders,
    });

    if (response.ok) {
      const data = await response.json().catch(() => ({}));
      window.dispatchEvent(new CustomEvent("appointmentStatusUpdated", {
        detail: { appointmentId, status: newStatus },
      }));
      return data || { status: newStatus };
    }

    const responseText = await response.text().catch(() => "");
    const data = parseJsonText(responseText);
    const message = getResponseMessage(data, responseText, "Failed to update status");
    throw new Error(message);
  } catch (error) {
    throw error;
  }

};

function Prescription() {
  const navigate = useNavigate();
  const location = useLocation();
  const toast = useToast();
  const routeState = React.useMemo(() => location.state || {}, [location.state]);
  const permissionProfile = useMemo(() => getLoggedInDoctor(), []);
  useRolePermissionsSync({ ...permissionProfile, role: "Doctor" });
  const canCreatePrescription = canUseModulePermission(permissionProfile, "Prescription", "Create");

  const [appointment, setAppointment] = useState(null);
  const [consultation, setConsultation] = useState(routeState.consultation || null);
  const [diagnosis, setDiagnosis] = useState("");
  const [instructions, setInstructions] = useState("");
  const [dosageOptions, setDosageOptions] = useState(DOSAGE_OPTIONS);
  const [frequencyOptions, setFrequencyOptions] = useState(FREQUENCY_OPTIONS);
  const [instructionOptions, setInstructionOptions] = useState(INSTRUCTION_OPTIONS);
  const [noteOptions, setNoteOptions] = useState(NOTE_OPTIONS);
  const [lookupError, setLookupError] = useState("");
  useEffect(() => {
    let active = true;
    const token = getAuthToken();
    const lookups = [
      [API_ENDPOINTS.prescription.dosages, setDosageOptions, "dosage"],
      [API_ENDPOINTS.prescription.frequencies, setFrequencyOptions, "frequency"],
      [API_ENDPOINTS.prescription.instructions, setInstructionOptions, "instruction"],
      [API_ENDPOINTS.prescription.medicineNotes, setNoteOptions, "note"],
    ];
    Promise.allSettled(lookups.map(async ([path, setter, key]) => {
      const response = await fetch(apiUrl(path), { headers: { Authorization: `Bearer ${token}`, "ngrok-skip-browser-warning": "true" } });
      if (!response.ok) throw new Error(key);
      const payload = await response.json();
      const values = collection(payload, [key + "s", "options", "notes"]) || [];
      const options = values.map((row) => typeof row === "string" ? row : field(row, key, "name", "text", "label", "value", "description")).filter(Boolean).map(String);
      if (active && options.length) setter([...new Set(options)]);
    })).then((results) => {
      if (active && results.some((result) => result.status === "rejected")) setLookupError("Some prescription options could not be loaded. Default options are shown; retry by reloading this page.");
    });
    return () => { active = false; };
  }, []);
  const [followUp, setFollowUp] = useState("");
  const [medicines, setMedicines] = useState([createMedicine()]);
  const [loading, setLoading] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [fieldErrors, setFieldErrors] = useState({});
  const [medicineSearch, setMedicineSearch] = useState("");
  const [catalogueMedicineOptions, setCatalogueMedicineOptions] = useState([]);
  const [medicineCatalogueError, setMedicineCatalogueError] = useState("");
  const [medicineCatalogueLoading, setMedicineCatalogueLoading] = useState(true);
  const [catalogueReload, setCatalogueReload] = useState(0);
  const [isMedicineSearchFocused, setIsMedicineSearchFocused] = useState(false);
  const [isPrescriptionPreviewOpen, setIsPrescriptionPreviewOpen] = useState(false);

  useEffect(() => {
    if (!isPrescriptionPreviewOpen) return undefined;
    const closeOnEscape = (event) => {
      if (event.key === "Escape") setIsPrescriptionPreviewOpen(false);
    };
    document.addEventListener("keydown", closeOnEscape);
    return () => document.removeEventListener("keydown", closeOnEscape);
  }, [isPrescriptionPreviewOpen]);


  useEffect(() => {
    let active = true;
    const token = getAuthToken();
    setMedicineCatalogueLoading(true);
    setMedicineCatalogueError("");
    fetch(apiUrl(API_ENDPOINTS.pharmacy.medicines), {
      headers: {
        Accept: "application/json",
        "ngrok-skip-browser-warning": "true",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      cache: "no-store",
    })
      .then(async (response) => {
        const text = await response.text();
        let payload = null;
        if (text) {
          try {
            payload = JSON.parse(text);
          } catch {
            payload = text;
          }
        }
        if (!response.ok) {
          if (response.status === 403) throw new Error("Your doctor account does not have access to the pharmacy medicine catalogue. An administrator must enable catalogue access.");
          const message = payload?.message || payload?.title || payload?.error;
          throw new Error(message || `Unable to load medicine catalogue (HTTP ${response.status}).`);
        }
        return parseMedicineCatalogue(payload);
      })
      .then((items) => {
        if (!active) return;
        const options = items.map((item) => {
          const catalogueMedicine = normalizeMedicine(item);
          const medicineId = field(item, "medicineId", "catalogueMedicineId", "id");
          const medicineName = String(catalogueMedicine.Name ?? "").trim();
          const brandName = catalogueMedicine.BrandName;
          const strength = catalogueMedicine.Strength;
          const code = catalogueMedicine.MedicineCode;
          return { ...item, medicineId, medicineName, brandName,
            label: [medicineName, strength, brandName ? `(${brandName})` : "", code ? `[${code}]` : ""].filter(Boolean).join(" ") };
        }).filter((item) => item.medicineName && item.medicineId !== "" && item.medicineId != null);
        setCatalogueMedicineOptions(options);
        if (items.length && !options.length) setMedicineCatalogueError("The pharmacy catalogue returned incomplete medicine records. Please contact your administrator.");
      })
      .catch((failure) => {
        if (active) {
          setCatalogueMedicineOptions([]);
          setMedicineCatalogueError(failure.message || "Unable to load medicine catalogue.");
        }
      })
      .finally(() => { if (active) setMedicineCatalogueLoading(false); });
    return () => {
      active = false;
    };
  }, [catalogueReload]);

  useEffect(() => {
    const loadPrescription = async () => {
      try {
        setLoading(true);
        setError("");

        const routeAppointment = normalizeAppointment(
          routeState.appointment || routeState.patient,
          {
            appointmentId: routeState.appointmentId,
            patientId: routeState.patientId,
            patientName: routeState.patient?.name,
            patientCode: routeState.patient?.pid || routeState.patient?.patientCode,
            age: routeState.patient?.age,
            gender: routeState.patient?.gender,
          }
        );

        let selectedAppointment = routeAppointment;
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

        const appointmentsResponse = await fetch(appointmentsUrl, {
          headers,
        });

        if (appointmentsResponse.ok) {
          const appointmentsData = await appointmentsResponse.json();
          let rawAppointments = Array.isArray(appointmentsData) ? appointmentsData : [];
          rawAppointments = filterByLoggedInDoctor(
            rawAppointments,
            currentDoctor
          );

          const appointments = rawAppointments.map((item) =>
            normalizeAppointment(item, {
              patientId: routeState.patientId || routeAppointment?.patientId,
            })
          );

          selectedAppointment =
            appointments.find(
              (item) =>
                String(item.appointmentId) ===
                String(routeState.appointmentId || routeAppointment?.appointmentId)
            ) ||
            appointments.find(
              (item) =>
                routeAppointment?.patientCode &&
                String(item.patientCode) === String(routeAppointment.patientCode)
            ) ||
            selectedAppointment ||
            appointments.find((item) =>
              isPrescriptionQueueStatus(item.status)
            );
        }

        if (!selectedAppointment?.appointmentId) {
          throw new Error("No appointment found for prescription.");
        }

        let normalizedAppointment = normalizeAppointment(selectedAppointment, {
          patientId: routeState.patientId || routeAppointment?.patientId,
        });

        const backendVitals = await fetchConsultationVitals(normalizedAppointment.appointmentId, headers);
        normalizedAppointment = mergeStoredAppointmentVitals({
          ...normalizedAppointment,
          ...(backendVitals || {}),
        });

        const consultationResult = await fetchCollectionForAppointment(
          CONSULTATION_API,
          normalizedAppointment.appointmentId,
          headers
        );
        const prescriptionResult = await fetchCollectionForAppointment(
          PRESCRIPTION_API,
          normalizedAppointment.appointmentId,
          headers
        );

        const savedConsultation = routeState.consultation || consultationResult.item;
        const savedPrescription = prescriptionResult.item;


        setAppointment(
          normalizeAppointment(normalizedAppointment, {
            patientId: savedConsultation?.patientId || routeState.patientId,
          })
        );
        setConsultation(savedConsultation);
        const resolvedDiagnosis =
          savedPrescription?.diagnosis ||
          savedConsultation?.diagnosis ||
          "";

        setDiagnosis(resolvedDiagnosis);
        setInstructions(
          savedPrescription?.instructions ||
          "Take medicines after food and complete the full course."
        );
        setFollowUp(toDateInput(savedPrescription?.followUpDate));

        const existingMedicines = normalizeMedicines(savedPrescription?.medicines);
        setMedicines(existingMedicines.length ? existingMedicines : [createMedicine()]);
      } catch (err) {
        console.error(err);
        setError(err.message || "Unable to load prescription.");
      } finally {
        setLoading(false);
      }
    };

    loadPrescription();
  }, [routeState]);

  useEffect(() => {
    const refreshStoredVitals = () => {
      setAppointment((prev) => (prev ? mergeStoredAppointmentVitals(prev) : prev));
    };

    window.addEventListener("focus", refreshStoredVitals);
    window.addEventListener("storage", refreshStoredVitals);

    return () => {
      window.removeEventListener("focus", refreshStoredVitals);
      window.removeEventListener("storage", refreshStoredVitals);
    };
  }, []);

  const hospitalName = getClinicDisplayName(
    {
      hospitalName: appointment?.hospitalName || appointment?.clinicName || localStorage.getItem("hospitalName") || localStorage.getItem("clinicName"),
      clinicName: appointment?.clinicName || localStorage.getItem("clinicName"),
    },
    "Clinic"
  );
  const hospitalId = appointment?.hospitalId || appointment?.clinicId || localStorage.getItem("hospitalId") || localStorage.getItem("clinicId") || "";
  const clinicBranding = getClinicInvoiceBranding({ clinicId: hospitalId, clinicName: hospitalName });
  const doctorName = localStorage.getItem("doctorName") || appointment?.doctorName || "Doctor";
  const chiefComplaint =
    appointment?.chiefComplaints ||
    appointment?.symptoms ||
    consultation?.chiefComplaints ||
    emptyValue;
  const previewDiagnosis = diagnosis || emptyValue;
  const followUpLabel = followUp ? formatDateMMDDYYYY(followUp, emptyValue) : "Select date";
  const vitals = [
    ["BP", appointment?.bloodPressure],
    ["PBRM", appointment?.pulseRate],
    ["Temp", appointment?.temperature],
    ["Weight", appointment?.weight],
    ["Sugar", appointment?.sugarLevel],
    ["SpO2", appointment?.respiratoryRate],
  ];

  const validMedicines = useMemo(
    () =>
      medicines
        .map((medicine) => ({
          medicineId: medicine.medicineId ?? null,
          medicineName: medicine.medicineName.trim(),
          dosage: medicine.dosage.trim(),
          quantity: Number(medicine.quantity),
          frequency: medicine.frequency.trim(),
          duration: medicine.duration.trim(),
          notes: medicine.notes.trim(),
        }))
        .filter((medicine) => medicine.medicineName),
    [medicines]
  );

  const combinedMedicineOptions = catalogueMedicineOptions;
  const medicineSelectOptions = useMemo(() =>
    [...new Set(catalogueMedicineOptions.map((medicine) => medicine.label))].sort((a, b) => a.localeCompare(b)),
    [catalogueMedicineOptions]
  );

  const updateMedicine = (id, field, value) =>
    setMedicines((prev) =>
      prev.map((medicine) =>
        medicine.id === id ? { ...medicine, [field]: value } : medicine
      )
    );

  const removeMedicine = (id) => {
    setMedicines((prev) =>
      prev.length === 1 ? [createMedicine()] : prev.filter((medicine) => medicine.id !== id)
    );
  };

  const addMedicine = () => {
    setMedicines((prev) => [...prev, createMedicine()]);
  };

  const normalizedMedicineSearch = medicineSearch.trim();
  const lowerMedicineSearch = normalizedMedicineSearch.toLowerCase();

  const filteredMedicineOptions = useMemo(() => {
    const query = lowerMedicineSearch;
    if (!query) return combinedMedicineOptions.slice(0, 8);

    return combinedMedicineOptions
      .filter((medicine) =>
        [
          medicine.label,
          medicine.medicineName,
          medicine.brandName,
          medicine.dosage,
        ]
          .filter(Boolean)
          .some((value) => String(value).toLowerCase().includes(query))
      )
      .slice(0, 8);
  }, [combinedMedicineOptions, lowerMedicineSearch]);

  const showMedicineResults =
    isMedicineSearchFocused &&
    (filteredMedicineOptions.length > 0 || normalizedMedicineSearch.length > 0);

  const handleMedicineSearchKeyDown = (event) => {
    if (event.key !== "Enter") return;
    event.preventDefault();
    const exactMatch = combinedMedicineOptions.find((medicine) =>
      medicine.medicineName.toLowerCase() === lowerMedicineSearch || medicine.label.toLowerCase() === lowerMedicineSearch
    );
    if (exactMatch) selectMedicine(exactMatch);
  };

  const selectMedicine = (medicine) => {
    const nextMedicine = {
      ...createMedicine(),
      medicineId: medicine.medicineId ?? medicine.MedicineId ?? null,
      medicineName: medicine.medicineName || medicine.label || "",
      dosage: medicine.dosage || "",
      quantity: "",
      frequency: medicine.frequency || "",
      duration: medicine.duration || "",
      notes: medicine.notes || "",
    };

    setMedicines((prev) => {
      const emptyIndex = prev.findIndex((item) => !item.medicineName.trim());
      if (emptyIndex === -1) return [...prev, nextMedicine];
      return prev.map((item, index) => (index === emptyIndex ? nextMedicine : item));
    });
    setMedicineSearch("");
  };

  const buildPrescriptionHtml = () => {
    const consultId =
      appointment?.appointmentId || appointment?.tokenNumber || `OP${String(Date.now()).slice(-9)}`;
    const printedAt = formatUtcDateTimeIST(new Date());
    const logoUrl = clinicBranding.logoUrl;
    const watermarkUrl = clinicBranding.watermarkUrl;
    const headerTitle = clinicBranding.headerTitle || hospitalName;
    const headerSubtitle = clinicBranding.headerSubtitle || "Out Patient Department";
    const medicineRows = validMedicines
      .map(
        (medicine, index) => `
          <tr>
            <td class="num">${index + 1}</td>
            <td class="medicine">
              <strong>${escapePrintHtml(medicine.medicineName || emptyValue)}</strong>
              ${medicine.quantity ? `<em>Qty: ${escapePrintHtml(medicine.quantity)}</em>` : ""}
            </td>
            <td>${escapePrintHtml(medicine.route || "Oral")}</td>
            <td>${escapePrintHtml(medicine.dosage || emptyValue)}</td>
            <td>${escapePrintHtml(medicine.frequency || emptyValue)}</td>
            <td>${escapePrintHtml(medicine.notes || emptyValue)}</td>
            <td>${escapePrintHtml(medicine.duration || emptyValue)}</td>
          </tr>
          <tr class="instruction-row">
            <td></td>
            <td colspan="6"><b>Instructions :</b> ${escapePrintHtml(medicine.notes || instructions || "--")}</td>
          </tr>
        `
      )
      .join("");
    const medicinesSection = validMedicines.length
      ? `
        <h3>MEDICATION PRESCRIBED</h3>
        <table>
          <thead>
            <tr><th>#</th><th>Medicine</th><th>Route</th><th>Dose</th><th>Frequency</th><th>When</th><th>Duration</th></tr>
          </thead>
          <tbody>${medicineRows}</tbody>
        </table>
      `
      : "";

    return `
      <!doctype html>
      <html>
        <head>
          <title>Prescription - ${escapePrintHtml(appointment?.patientName || "Patient")}</title>
          <style>
            @page { size: A4; margin: 12mm; }
            body { font-family: Arial, Helvetica, sans-serif; color: #343a40; margin: 0; background: #fff; font-size: 12px; }
            .sheet { max-width: 900px; margin: 0 auto; padding: 18px 20px; position: relative; overflow: hidden; }
            .watermark { position: absolute; inset: 0; display: grid; place-items: center; pointer-events: none; z-index: 0; }
            .watermark img { width: 420px; height: 420px; object-fit: contain; opacity: .08; }
            .sheet > *:not(.watermark) { position: relative; z-index: 1; }
            .print-time { font-size: 11px; margin-bottom: 8px; }
            .letterhead { text-align: center; padding-bottom: 12px; border-bottom: 1px solid #333; position: relative; }
            .brand-logo { width: 72px; height: 72px; object-fit: contain; display: block; margin: 0 auto 6px; }
            .brand { position: absolute; left: 0; top: 42px; display: flex; align-items: center; gap: 8px; font-weight: 800; font-size: 16px; letter-spacing: .5px; text-align: left; }
            .brand img { width: 42px; height: 42px; object-fit: contain; }
            h1 { margin: 0; font-size: 14px; font-weight: 700; }
            .hospital { margin: 10px 0 3px; font-size: 15px; font-weight: 800; }
            .muted { margin: 3px 0; color: #4b5563; }
            .title { margin-top: 28px; font-size: 19px; font-weight: 900; letter-spacing: .4px; }
            .details { display: grid; grid-template-columns: 1fr 1fr 1fr; border-bottom: 1px solid #333; }
            .details > div { padding: 10px 12px; min-height: 118px; border-right: 1px solid #333; }
            .details > div:last-child { border-right: 0; }
            .patient-name, .doctor-name { font-weight: 900; font-size: 14px; margin-bottom: 10px; }
            .line { display: grid; grid-template-columns: 116px 10px 1fr; gap: 4px; margin: 7px 0; }
            .line b { font-weight: 900; }
            .vitals { padding: 18px 8px 14px; border-bottom: 1px solid #333; }
            .vitals h3, .two-col h3, h3 { margin: 0 0 9px; font-size: 15px; letter-spacing: .2px; }
            .vital-list { display: flex; flex-wrap: wrap; gap: 14px; font-weight: 800; }
            .vital-list span { font-weight: 500; }
            .two-col { display: grid; grid-template-columns: 1fr 1fr; gap: 28px; padding: 18px 8px; }
            .two-col > div:nth-child(even) { border-left: 2px solid #333; padding-left: 22px; }
            .section-block { min-height: 78px; white-space: pre-wrap; font-size: 14px; line-height: 1.45; }
            table { width: 100%; border-collapse: collapse; margin-top: 8px; font-size: 12px; }
            th, td { border: 1px solid #444; padding: 8px 7px; vertical-align: middle; }
            th { font-size: 13px; font-weight: 900; background: #f5f5f5; }
            .num { text-align: center; width: 28px; }
            .medicine strong { display: block; font-size: 13px; }
            .medicine em { display: block; margin-top: 8px; font-size: 11px; color: #555; }
            .instruction-row td { font-size: 12px; padding-top: 7px; padding-bottom: 7px; }
            .footer { display: flex; justify-content: space-between; gap: 28px; margin-top: 26px; border-top: 1px solid #999; padding-top: 14px; }
            .signature { text-align: right; min-width: 220px; padding-top: 24px; }
            @media print { .sheet { padding: 0; } }
          </style>
        </head>
        <body>
          <main class="sheet">
            <div class="watermark"><img src="${escapePrintHtml(watermarkUrl)}" alt="" /></div>
            <div class="print-time">${escapePrintHtml(printedAt)}</div>
            <div class="letterhead">
              <div class="brand"><img src="${escapePrintHtml(logoUrl)}" alt="Clinic logo" /><span>${escapePrintHtml(headerTitle)}</span></div>
              <img class="brand-logo" src="${escapePrintHtml(logoUrl)}" alt="Clinic logo" />
              <h1>${escapePrintHtml(headerTitle)} EHR</h1>
              <p class="hospital">${escapePrintHtml(headerTitle)}</p>
              <p class="muted">${escapePrintHtml(headerSubtitle)}</p>
              <p class="muted">Phone/Fax: ${escapePrintHtml(localStorage.getItem("hospitalPhone") || localStorage.getItem("clinicPhone") || "-")}</p>
              <p class="muted">Email: ${escapePrintHtml(localStorage.getItem("hospitalEmail") || localStorage.getItem("clinicEmail") || "-")}</p>
              <div class="title">DEPARTMENT OF ${escapePrintHtml((appointment?.doctorSpecialization || "CONSULTATION").toUpperCase())}</div>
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
                <div class="line"><b>CONSULT DATE</b><span>:</span><span>${escapePrintHtml(formatPrintDateTime(appointment?.date || new Date()))}</span></div>
                <div class="line"><b>CONSULT ID</b><span>:</span><span>${escapePrintHtml(consultId)}</span></div>
                <div class="line"><b>CONSULT TYPE</b><span>:</span><span>WALKIN</span></div>
                <div class="line"><b>VISIT TYPE</b><span>:</span><span>NORMAL</span></div>
                <div class="line"><b>TRANSACTION TYPE</b><span>:</span><span>${escapePrintHtml(appointment?.paymentMode || "CASH")}</span></div>
              </div>
              <div>
                <div class="doctor-name">DR. ${escapePrintHtml(doctorName)}</div>
                <p>${escapePrintHtml(appointment?.doctorId || "")}</p>
                <p>${escapePrintHtml(appointment?.doctorSpecialization || "Consultant")}</p>
                <div class="line"><b>DEPT</b><span>:</span><span>${escapePrintHtml(appointment?.doctorSpecialization || "Consultation")}</span></div>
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
                <div class="section-block">${escapePrintHtml(chiefComplaint)}</div>
              </div>
              <div>
                <h3>DIAGNOSIS / TESTS</h3>
                <div class="section-block">${escapePrintHtml(previewDiagnosis)}</div>
              </div>
            </section>
            ${medicinesSection}
            <section class="footer">
              <div>
                <p><b>Instructions:</b> ${escapePrintHtml(instructions || "No instructions added.")}</p>
                <p><b>Follow-Up Date:</b> ${escapePrintHtml(followUpLabel)}</p>
              </div>
              <div class="signature">
                <p><b>Dr. ${escapePrintHtml(doctorName)}</b></p>
                <p>${escapePrintHtml(appointment?.doctorSpecialization || "Consultant")}</p>
              </div>
            </section>
          </main>
        </body>
      </html>
    `;
  };

  const printPrescription = () => {
    const printWindow = window.open("", "_blank", "width=820,height=960");
    if (!printWindow) {
      window.print();
      return;
    }

    printWindow.document.write(buildPrescriptionHtml());
    printWindow.document.write("<script>window.onload = () => { window.print(); window.onafterprint = () => window.close(); };</script>");
    printWindow.document.close();
  };

  const downloadPrescription = () => {
    printPrescription();
  };

  const goToCompletion = (completedStatus = "Completed", completionMessage = "Prescription submitted.") => {
    navigate("/doctor/completion", {
      state: {
        message: completionMessage,
        appointmentStatus: completedStatus,
        appointmentId: appointment.appointmentId,
        patientName: appointment.patientName,
      },
    });
  };

  const submitPrescription = async () => {
    if (!canCreatePrescription) {
      const text = "You do not have permission to create prescriptions.";
      setError(text);
      toast.error(text);
      return;
    }

    setFieldErrors({});
    const appointmentId = toPositiveId(appointment?.appointmentId);
    const patientId = toPositiveId(appointment?.patientId);

    if (!appointmentId || !patientId) {
      const text = "Appointment id or patient id is missing.";
      setError(text);
      toast.error(text);
      return;
    }

    const nextErrors = {
      followUp: validateDate(followUp, "Follow up date", { allowPast: false }),
    };

    if (nextErrors.diagnosis || nextErrors.followUp) {
      Object.keys(nextErrors).forEach((key) => {
        if (!nextErrors[key]) delete nextErrors[key];
      });
      setFieldErrors(nextErrors);
      const text = "Please fix the highlighted fields.";
      setError(text);
      toast.error(text);
      return;
    }

    if (validMedicines.length === 0) {
      const text = "Add at least one medicine.";
      setError(text);
      toast.error(text);
      return;
    }

    if (validMedicines.some((medicine) => !medicine.medicineId || !Number.isInteger(medicine.quantity) || medicine.quantity <= 0)) {
      const text = "Select each medicine from the backend catalogue and enter a positive whole prescribed quantity.";
      setError(text);
      toast.error(text);
      return;
    }

    const incompleteMedicine = validMedicines.find(
      (medicine) =>
        !medicine.dosage ||
        !medicine.frequency ||
        !medicine.duration
    );

    if (incompleteMedicine) {
      const text = "Dosage, frequency, and duration are required for each medicine.";
      setError(text);
      toast.error(text);
      return;
    }

    try {
      setSubmitting(true);
      setError("");
      setMessage("");

      const token = getAuthToken();
      const headers = {
        "Content-Type": "application/json",
        "ngrok-skip-browser-warning": "true",
      };
      if (token) headers["Authorization"] = `Bearer ${token}`;

      const response = await fetch(PRESCRIPTION_API, {
        method: "POST",
        headers,
        body: JSON.stringify({
          appointmentId,
          patientId,
          doctorId: appointment?.doctorId || routeState.doctorId || undefined,
          patientCode: appointment?.patientCode || routeState.patient?.patientCode || undefined,
          patientName: appointment?.patientName || routeState.patient?.name || undefined,
          appointmentDate: appointment?.date || undefined,
          diagnosis: diagnosis.trim(),
          instructions: instructions.trim(),
          followUpDate: followUp ? new Date(`${followUp}T10:00:00`).toISOString() : null,
          status: "Completed",
          medicines: validMedicines.map((medicine) => ({
            ...medicine,
            prescribedQuantity: medicine.quantity,
          })),
        }),
      });

      const responseText = await response.text().catch(() => "");
      const data = parseJsonText(responseText);

      if (!response.ok) {
        const message = getResponseMessage(
          data,
          responseText,
          "Unable to submit prescription."
        );

        if (isAlreadyExistsMessage(message)) {
          const statusResult = await updateAppointmentStatus(appointmentId, "Completed", headers);
          const completedStatus = statusResult?.status || "Completed";

          setAppointment((prev) => ({ ...prev, status: completedStatus }));
          setError("");
          setMessage("");
          goToCompletion(completedStatus, "Prescription completed.");
          return;
        }

        throw new Error(
          message
        );
      }

      const statusResult = await updateAppointmentStatus(appointmentId, "Completed", headers);
      const completedStatus = statusResult?.status || "Completed";
      const text = data.message || "Prescription submitted.";
      setAppointment((prev) => ({ ...prev, status: completedStatus }));
      setMessage(text);
      toast.success(text);
      goToCompletion(completedStatus, data.message || text);
    } catch (err) {
      console.error(err);
      const text = err.message || "Unable to submit prescription.";
      setError(text);
      toast.error(text);
    } finally {
      setSubmitting(false);
    }
  };

  if (loading) {
    return <div className="rx-state-card">Loading prescription...</div>;
  }

  if (error && !appointment) {
    return <div className="rx-state-card rx-state-card--error">{error}</div>;
  }

  return (
    <div className="rx-page">
      <div className="rx-stepper">
        {STEPS.map((label, i) => (
          <React.Fragment key={label}>
            <div className="rx-step">
              <div
                className={`rx-step-circle ${i < 2 ? "done" : i === 2 ? "active" : ""
                  }`}
              >
                {i < 2 ? <Check size={18} /> : i + 1}
              </div>
              <span className={`rx-step-label ${i === 2 ? "active" : ""}`}>
                {label}
              </span>
            </div>
            {i < STEPS.length - 1 && (
              <div className={`rx-step-line ${i < 2 ? "done" : ""}`} />
            )}
          </React.Fragment>
        ))}
      </div>

      {/* <div className="rx-clinic-banner">
        <span>Clinic Name</span>
        <strong>{hospitalName}</strong>
      </div> */}

      {error ? <div className="rx-inline-error">{error}</div> : null}
      {message ? <div className="rx-inline-success">{message}</div> : null}

      <div className="rx-body">
        <div className="rx-form-panel">
          <div className="rx-field">
            <label className="rx-label">Medicine</label>
            <div className="rx-search-bar rx-search-bar--with-list">
              <Search size={15} className="rx-search-icon" />
              <input
                className="rx-search-input"
                value={medicineSearch}
                onChange={(event) => setMedicineSearch(event.target.value)}
                onKeyDown={handleMedicineSearchKeyDown}
                onFocus={() => setIsMedicineSearchFocused(true)}
                onBlur={() => setTimeout(() => setIsMedicineSearchFocused(false), 200)}
                placeholder="Search medicine or brand..."
                autoComplete="off"
              />
              {showMedicineResults ? (
                <div className="rx-medicine-results">
                  {filteredMedicineOptions.map((medicine) => (
                    <button
                      type="button"
                      key={medicine.label}
                      onMouseDown={(event) => event.preventDefault()}
                      onClick={() => selectMedicine(medicine)}
                    >
                      <strong>{medicine.medicineName || medicine.label}</strong>
                      {medicine.brandName ? <span>{medicine.brandName}</span> : null}
                    </button>
                  ))}
                  {!filteredMedicineOptions.length && <p>No matching catalogue medicines.</p>}
                </div>
              ) : null}
            </div>
          </div>

          {lookupError && <p role="status">{lookupError}</p>}
          <div className="rx-table-wrap">
            <div className="rx-thead">
              <span>Medicine</span>
              <span>Dosage</span>
              <span>Quantity</span>
              <span>Frequency</span>
              <span>Duration</span>
              <span>Notes</span>
              <span className="rx-action-col">Actions</span>
            </div>
            {medicines.map((medicine) => (
              <div className="rx-row" key={medicine.id}>
                <RxCustomSelect
                  className="rx-med-name"
                  value={catalogueMedicineOptions.find((option) => String(option.medicineId) === String(medicine.medicineId))?.label || medicine.medicineName}
                  placeholder={medicineCatalogueLoading ? "Loading medicines..." : "Select medicine"}
                  options={medicineSelectOptions}
                  onChange={(value) => {
                    const selected = catalogueMedicineOptions.find((option) => option.label === value);
                    setMedicines((previous) => previous.map((item) => item.id === medicine.id ? { ...item, medicineId: selected?.medicineId ?? null, medicineName: selected?.medicineName || "" } : item));
                  }}
                  disabled={medicineCatalogueLoading || Boolean(medicineCatalogueError) || !catalogueMedicineOptions.length}
                  ariaLabel="Medicine"
                />
                <RxCustomSelect
                  value={medicine.dosage}
                  placeholder="Dosage"
                  options={dosageOptions}
                  onChange={(value) =>
                    updateMedicine(medicine.id, "dosage", value)
                  }
                  ariaLabel="Dosage"
                />
                <input
                  className="rx-cell-input rx-qty-input"
                  type="number"
                  min="1"
                  inputMode="numeric"
                  value={medicine.quantity}
                  onChange={(event) =>
                    updateMedicine(medicine.id, "quantity", event.target.value)
                  }
                  placeholder="Qty"
                />
                <RxCustomSelect
                  className="rx-freq"
                  value={medicine.frequency}
                  placeholder="Frequency"
                  options={frequencyOptions}
                  onChange={(value) =>
                    updateMedicine(medicine.id, "frequency", value)
                  }
                  ariaLabel="Frequency"
                />
                <input
                  className="rx-cell-input"
                  value={medicine.duration}
                  onChange={(event) =>
                    updateMedicine(medicine.id, "duration", event.target.value)
                  }
                  placeholder="Duration"
                />
                <RxCustomSelect
                  value={medicine.notes}
                  placeholder="Notes"
                  options={noteOptions}
                  onChange={(value) =>
                    updateMedicine(medicine.id, "notes", value)
                  }
                  ariaLabel="Notes"
                />
                <span className="rx-action-col">
                  <button
                    className="rx-del-btn"
                    type="button"
                    onClick={() => removeMedicine(medicine.id)}
                    title="Remove medicine"
                  >
                    <Trash2 size={14} />
                  </button>
                </span>
              </div>
            ))}
          </div>

          {medicineCatalogueError ? (
            <p className="rx-field-error" role="alert">
              {medicineCatalogueError}
            </p>
          ) : null}

          <div className="rx-catalogue-status">
            <span role="status">{medicineCatalogueLoading ? "Loading pharmacy medicine catalogue..." : medicineCatalogueError ? "Medicine catalogue unavailable." : catalogueMedicineOptions.length ? `${catalogueMedicineOptions.length} pharmacy catalogue medicines available.` : "No medicines found in the pharmacy catalogue. Add medicines in Pharmacy first."}</span>
            <button type="button" disabled={medicineCatalogueLoading} onClick={() => setCatalogueReload((value) => value + 1)}>Refresh medicines</button>
          </div>
          <datalist id="prescription-dosage-options">
            {dosageOptions.map((option) => (
              <option value={option} key={option} />
            ))}
          </datalist>

          <button
            className="rx-add-med-btn"
            type="button"
            onClick={addMedicine}
            title="Add Medication"
          >
            <Plus size={16} />
            <span>Add Medication</span>
          </button>

          <div className="rx-field">
            <label className="rx-label">Instructions</label>
            <select
              className="rx-input"
              value={instructions}
              onChange={(event) => setInstructions(event.target.value)}
            >
              <option value="">Select Instructions</option>
              {instructionOptions.map((option) => (
                <option value={option} key={option}>
                  {option}
                </option>
              ))}
              {instructions && !instructionOptions.includes(instructions) ? (
                <option value={instructions}>{instructions}</option>
              ) : null}
            </select>
          </div>

          <div className="rx-field rx-field--half">
            <label className="rx-label">Follow Up Date</label>
            <DatePickerField
              value={followUp}
              onChange={(nextValue) => {
                setFollowUp(nextValue);
                setFieldErrors((prev) => ({ ...prev, followUp: "" }));
                setError("");
              }}
              inputClassName="rx-input"
            />
            {fieldErrors.followUp ? (
              <small className="rx-field-error">{fieldErrors.followUp}</small>
            ) : null}
          </div>

        {isPrescriptionPreviewOpen ? createPortal(
          <div
            className="rx-preview-overlay"
            role="dialog"
            aria-modal="true"
            aria-label="Prescription Preview"
            onClick={() => setIsPrescriptionPreviewOpen(false)}
          >
            <section className="rx-preview-dialog" onClick={(event) => event.stopPropagation()}>
              <button
                type="button"
                className="rx-preview-close"
                onClick={() => setIsPrescriptionPreviewOpen(false)}
              >
                Close Preview
              </button>
        <div className="rx-preview-panel">
          <h4 className="rx-preview-heading">Prescription Preview</h4>
          <div className="rx-preview-slip">
            <div className="rx-slip-header">
              <p className="rx-slip-clinic">{hospitalName}</p>
              <p className="rx-slip-sub">{hospitalName} EHR</p>
              <p className="rx-slip-addr">
                DEPARTMENT OF {(appointment?.doctorSpecialization || "Consultation").toUpperCase()}
              </p>
              <p className="rx-slip-title">OUT PATIENT ASSESSMENT RECORD</p>
            </div>
            <div className="rx-slip-summary">
              <div className="rx-slip-main">
                <div className="rx-slip-patient">
                  <p>
                    <b>Patient Name:</b> {appointment?.patientName || emptyValue}
                  </p>
                  <p>
                    <b>PID:</b> {appointment?.patientCode || emptyValue}
                  </p>
                  <p>
                    <b>Age / Gender:</b> {appointment?.age || emptyValue} Y /{" "}
                    {appointment?.gender || emptyValue}
                  </p>
                  <p>
                    <b>Date:</b> {formatDateMMDDYYYY(appointment?.date || new Date())}
                  </p>
                  <p>
                    <b>Consult ID:</b> {appointment?.appointmentId || appointment?.tokenNumber || emptyValue}
                  </p>
                  <p>
                    <b>Doctor:</b> Dr. {doctorName}
                  </p>
                  <p>
                    <b>Dept:</b> {appointment?.doctorSpecialization || "Consultant"}
                  </p>
                </div>
                <div className="rx-slip-clinical">
                  <p>
                    <b>Chief Complaint</b>
                    <span>{chiefComplaint}</span>
                  </p>
                  <p>
                    <b>Diagnosis</b>
                    <span>{previewDiagnosis}</span>
                  </p>
                </div>
              </div>
              <aside className="rx-slip-vitals">
                <b>Vitals</b>
                {vitals.map(([label, value]) => (
                  <p key={label}>
                    <span>{label}</span>
                    <strong>{value || emptyValue}</strong>
                  </p>
                ))}
              </aside>
            </div>
            {validMedicines.length ? (
              <>
                <div className="rx-slip-rx">Medication Prescribed</div>
                <table className="rx-slip-table">
                  <thead>
                    <tr>
                      <th data-column-kind="center">#</th>
                      <th>Medicine</th>
                      <th>Route</th>
                      <th>Dose</th>
                      <th>Frequency</th>
                      <th>When</th>
                      <th>Duration</th>
                    </tr>
                  </thead>
                  <tbody>
                    {validMedicines.map((medicine, index) => (
                      <React.Fragment key={`${medicine.medicineName}-${index}`}>
                        <tr>
                          <td>{index + 1}</td>
                          <td>{medicine.medicineName || emptyValue}</td>
                          <td>{medicine.route || "Oral"}</td>
                          <td>{medicine.dosage || emptyValue}</td>
                          <td>{medicine.frequency || emptyValue}</td>
                          <td>{medicine.notes || emptyValue}</td>
                          <td>{medicine.duration || emptyValue}</td>
                        </tr>
                        <tr className="rx-slip-instruction-row">
                          <td />
                          <td colSpan={6}>
                            <b>Instructions:</b> {medicine.notes || instructions || "--"}
                          </td>
                        </tr>
                      </React.Fragment>
                    ))}
                  </tbody>
                </table>
              </>
            ) : null}
            <p className="rx-slip-instruction">
              <i>{instructions || "No instructions added."}</i>
            </p>
            <p className="rx-slip-followup">
              Follow-Up Date: {followUpLabel}
            </p>
            <div className="rx-slip-signature">
              <p>
                <b>Dr. {doctorName}</b>
              </p>
              <p>{appointment?.doctorSpecialization || "Consultant"}</p>
            </div>
          </div>
        </div>
            </section>
          </div>,
          document.body
        ) : null}
      </div>


          <div className="rx-actions">
            <div className="rx-actions-right">
              <button
                className="rx-btn-icon rx-btn-icon--print"
                type="button"
                onClick={printPrescription}
                title="Print Slip"
              >
                <Printer size={16} />
                <span>Print Slip</span>
              </button>

              <button
                className="rx-btn-icon rx-btn-icon--print"
                type="button"
                onClick={() => setIsPrescriptionPreviewOpen(true)}
                title="Prescription Preview"
              >
                <span>Prescription Preview</span>
              </button>

              <button
                className="rx-btn-submit"
                type="button"
                onClick={submitPrescription}
                disabled={submitting || !canCreatePrescription}
                title="Submit Prescription"
              >
                <Check size={16} />
                <span>{submitting ? "Submitting..." : "Submit Prescription"}</span>
              </button>

              <button
                className="rx-btn-icon rx-btn-icon--download"
                type="button"
                onClick={downloadPrescription}
                title="Download PDF"
              >
                <Download size={16} />
                <span>Download PDF</span>
              </button>
            </div>
          </div>
        </div>

    </div>
  );
}

export default Prescription;
