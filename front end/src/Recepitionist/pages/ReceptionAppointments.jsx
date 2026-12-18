import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import DatePickerField from "../../components/DatePickerField";
import { formatUtcDateTimeIST } from "../../utils/dateTimeFormat";
import {
  Activity,
  ArrowLeft,
  Calendar,
  CalendarCheck,
  Check,
  CheckCircle,
  ChevronDown,
  Clock,
  CreditCard,
  Eye,
  Printer,
  RefreshCw,
  Stethoscope,
  Syringe,
  User,
  Users,
} from "lucide-react";
import { useNavigate, useSearchParams } from "react-router-dom";
import { useToast } from "../../components/ToastProvider";
import { formatToday, parseList, requestJson } from "../receptionApi";
import { getReceptionistProfile } from "../receptionSession";
import {
  getRecordBranchId,
  getRecordBranchName,
  getRecordClinicId,
  scopeReceptionistRecords,
} from "../receptionScope";
import { validateText } from "../../utils/validation";
import { formatIndianCurrency } from "../../utils/format";
import { getClinicDisplayName } from "../../utils/clinicDisplay";
import { getClinicInvoiceBranding } from "../../utils/clinicBranding";
import { readDoctorScheduleDrafts } from "../../utils/doctorScheduleDrafts";
import {
  DUPLICATE_APPOINTMENT_MESSAGE,
  hasDuplicateAppointmentForPatientDoctorDate,
} from "../../utils/appointmentDuplicateValidation";
import { getSpecializationDisplayName } from "../../pages/DOCTORS/doctorExpertiseOptions";
import { canUseModulePermission, useRolePermissionsSync } from "../../utils/rolePermissions";
import { getNurseProfile } from "../../Nurse/nurseSession";
import { fetchScheduleSettings, getCachedScheduleSlotDuration } from "../../utils/scheduleSettings";
import {
  createHospitalPaymentOrder,
  fetchAppointmentPaymentContext,
  fetchHospitalBillingOrders,
  readCheckoutOrder,
  runVerifiedCheckout,
  unwrapPaymentData,
  verifyHospitalPayment,
} from "../../utils/paymentApi";

const trimTimePart = (part) =>
  String(part ?? "").trim().replace(/^(\d{1,2}:\d{2}):\d{2}$/, "$1");

const parseSlotLabel = (slot) => {
  if (!slot) return "";
  if (typeof slot === "string") return slot.trim();
  if (typeof slot === "object") {
    if (slot.slotLabel) return String(slot.slotLabel).trim();
    if (slot.timeSlot) return String(slot.timeSlot).trim();
    if (slot.slotTime) return String(slot.slotTime).trim();
    if (slot.label) return String(slot.label).trim();
    if (slot.time && typeof slot.time === "string") return String(slot.time).trim();
    if (slot.start && slot.end)
      return `${trimTimePart(slot.start)} - ${trimTimePart(slot.end)}`;
    if (slot.startTime && slot.endTime)
      return `${trimTimePart(slot.startTime)} - ${trimTimePart(slot.endTime)}`;
    if (slot.start_time && slot.end_time)
      return `${trimTimePart(slot.start_time)} - ${trimTimePart(slot.end_time)}`;
    if (slot.slot) return String(slot.slot).trim();
  }
  return String(slot).trim();
};

const getSlotStart = (slot) => String(parseSlotLabel(slot) || "").split(" - ")[0].trim();

const formatTo12Hour = (time) => {
  if (!time) return "";
  const text = String(time || "").trim();
  if (/\b(am|pm)\b/i.test(text)) return text;
  const match = text.match(/^(\d{1,2}):(\d{2})/);
  if (!match) return text;
  let hours = Number(match[1]);
  const minutes = match[2];
  const meridiem = hours >= 12 ? "PM" : "AM";
  hours = hours % 12 || 12;
  return `${String(hours).padStart(2, "0")}:${minutes} ${meridiem}`;
};

const normalizeAppointmentDate = (value) => {
  const text = String(value || "").trim();
  if (!text) return "";

  const isoMatch = text.match(/^(\d{4})-(\d{2})-(\d{2})/);
  const isoDateTimeMatch = text.match(/^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2}))?/);
  if (isoDateTimeMatch) {
    const [, year, month, day, hour, minute, second = "00"] = isoDateTimeMatch;
    if (hour === "00" && minute === "00" && second === "00") return `${year}-${month}-${day}`;

    const hasTimezone = /(?:z|[+-]\d{2}:?\d{2})$/i.test(text);
    const date = new Date(hasTimezone ? text : `${text}Z`);
    if (!Number.isNaN(date.getTime())) {
      return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
    }
  }

  if (isoMatch) return `${isoMatch[1]}-${isoMatch[2]}-${isoMatch[3]}`;

  const dmyMatch = text.match(/^(\d{1,2})[-/](\d{1,2})[-/](\d{4})/);
  if (dmyMatch) {
    return `${dmyMatch[3]}-${dmyMatch[2].padStart(2, "0")}-${dmyMatch[1].padStart(2, "0")}`;
  }

  return text;
};

const normalizeSlotStart = (value) => {
  const text = String(value || "").trim();
  const start = text.split(" - ")[0].trim();
  const match = start.match(/^(\d{1,2}):(\d{2})(?:\s*(AM|PM))?/i);
  if (!match) return start.toLowerCase();

  let hours = Number(match[1]);
  const minutes = match[2];
  const meridiem = match[3]?.toUpperCase();
  if (meridiem === "PM" && hours < 12) hours += 12;
  if (meridiem === "AM" && hours === 12) hours = 0;

  return `${String(hours).padStart(2, "0")}:${minutes}`;
};

const getSlotStatus = (slot) => String(slot?.status || "").trim().toLowerCase();

const isTimeOutSlot = (slot, dateStr) => {
  if (!dateStr || dateStr !== formatToday()) return false;
  const start = normalizeSlotStart(parseSlotLabel(slot));
  const match = start.match(/^(\d{2}):(\d{2})$/);
  if (!match) return false;
  const now = new Date();
  const slotMinutes = Number(match[1]) * 60 + Number(match[2]);
  const nowMinutes = now.getHours() * 60 + now.getMinutes();
  return slotMinutes <= nowMinutes;
};
const generateDoctorDailySlots = (fetchedSlots = [], doctor = {}, dateStr = "") => {
  const startStr = doctor?.workStart || doctor?.startTime || doctor?.work_start || "09:00 AM";
  const endStr = doctor?.workEnd || doctor?.endTime || doctor?.work_end || "06:00 PM";
  const breakStartStr = doctor?.breakStart || doctor?.break_start || "01:00 PM";
  const breakEndStr = doctor?.breakEnd || doctor?.break_end || "02:00 PM";

  const parseTimeToMinutes = (str) => {
    if (!str) return null;
    const s = String(str).trim();
    if (s.includes(":") && (s.toLowerCase().includes("am") || s.toLowerCase().includes("pm"))) {
      const match = s.match(/(\d+):(\d+)\s*(AM|PM)?/i);
      if (match) {
        let h = parseInt(match[1], 10);
        const m = parseInt(match[2], 10);
        const ampm = match[3] ? match[3].toUpperCase() : null;
        if (ampm === "PM" && h < 12) h += 12;
        if (ampm === "AM" && h === 12) h = 0;
        return h * 60 + m;
      }
    }
    const parts = s.split(":");
    if (parts.length >= 2) {
      const h = parseInt(parts[0], 10);
      const m = parseInt(parts[1], 10);
      if (!isNaN(h) && !isNaN(m)) return h * 60 + m;
    }
    return null;
  };

  const formatMinutesTo12H = (mins) => {
    let h = Math.floor(mins / 60);
    const m = mins % 60;
    const ampm = h >= 12 ? "PM" : "AM";
    h = h % 12;
    if (h === 0) h = 12;
    return `${String(h).padStart(2, "0")}:${String(m).padStart(2, "0")} ${ampm}`;
  };

  let startMins = parseTimeToMinutes(startStr) ?? 540;
  let endMins = parseTimeToMinutes(endStr) ?? 1080;
  const breakStartMins = parseTimeToMinutes(breakStartStr) ?? 780;
  const breakEndMins = parseTimeToMinutes(breakEndStr) ?? 840;

  if (endMins <= startMins) endMins = 1080;

  const fetchedMap = new Map();
  (fetchedSlots || []).forEach((slot) => {
    const label = parseSlotLabel(slot);
    const key = normalizeSlotStart(label);
    if (key && !fetchedMap.has(key)) fetchedMap.set(key, slot);
  });

  const getConfiguredSlotDuration = () => getCachedScheduleSlotDuration();

  const getSlotDurationFromRange = (slot) => {
    const label = parseSlotLabel(slot);
    const [startLabel, endLabel] = String(label || "").split(" - ").map((part) => part.trim());
    const start = parseTimeToMinutes(startLabel);
    const end = parseTimeToMinutes(endLabel);
    if (!Number.isFinite(start) || !Number.isFinite(end) || end <= start) return null;
    return end - start;
  };

  const getSlotDurationFromStarts = () => {
    const starts = (fetchedSlots || [])
      .map((slot) => parseTimeToMinutes(getSlotStart(slot)))
      .filter((minutes) => Number.isFinite(minutes))
      .sort((a, b) => a - b);

    for (let i = 1; i < starts.length; i += 1) {
      const diff = starts[i] - starts[i - 1];
      if (diff > 0) return diff;
    }
    return null;
  };

  const slotDuration = getConfiguredSlotDuration();

  const slotsList = [];

  for (let m = startMins; m + slotDuration <= endMins; m += slotDuration) {
    if (m >= breakStartMins && m < breakEndMins) {
      continue;
    }
    const slotStartFormatted = formatMinutesTo12H(m);
    const slotEndFormatted = formatMinutesTo12H(m + slotDuration);
    const label = `${slotStartFormatted} - ${slotEndFormatted}`;
    const key = normalizeSlotStart(label);

    if (key && fetchedMap.has(key)) {
      slotsList.push(fetchedMap.get(key));
    } else {
      slotsList.push({
        slotLabel: label,
        start: slotStartFormatted,
        end: slotEndFormatted,
        startTime: slotStartFormatted,
        endTime: slotEndFormatted,
        status: "Available",
      });
    }
  }

  return slotsList;
};

const isBookedSlot = (slot) => {
  const status = getSlotStatus(slot);
  return status === "booked" || slot?.isBooked;
};

const getRecordHospitalId = (record = {}) =>
  record.hospitalId ??
  record.HospitalId ??
  record.clinicId ??
  record.ClinicId ??
  record.hospital?.id ??
  record.clinic?.id ??
  "";

const getDoctorId = (doctor = {}) =>
  doctor.doctorId ?? doctor.DoctorId ?? doctor.id ?? doctor.Id ?? "";

const getDoctorName = (doctor = {}) =>
  String(doctor.doctorName || doctor.DoctorName || doctor.name || doctor.Name || "").trim();

const getAppointmentPatientId = (appointment = {}) =>
  appointment.patientId ??
  appointment.PatientId ??
  appointment.pid ??
  appointment.PID ??
  appointment.patient?.id ??
  appointment.patient?.patientId ??
  appointment.patient?.PatientId ??
  appointment.Patient?.Id ??
  appointment.Patient?.PatientId ??
  "";

const normalizePhone = (value) => String(value ?? "").replace(/\D/g, "");

const getAppointmentPatientPhone = (appointment = {}) =>
  normalizePhone(
    appointment.phone ??
      appointment.Phone ??
      appointment.phoneNumber ??
      appointment.PhoneNumber ??
      appointment.mobileNumber ??
      appointment.MobileNumber ??
      appointment.patientPhone ??
      appointment.PatientPhone ??
      appointment.patient?.phone ??
      appointment.patient?.Phone ??
      appointment.patient?.phoneNumber ??
      appointment.patient?.PhoneNumber ??
      appointment.Patient?.phone ??
      appointment.Patient?.Phone ??
      appointment.Patient?.phoneNumber ??
      appointment.Patient?.PhoneNumber ??
      ""
  );

const getPatientRecordId = (patient = {}) =>
  patient.id ?? patient.patientId ?? patient.PatientId ?? patient.PID ?? "";

const getPatientPhone = (patient = {}) => normalizePhone(patient.phone ?? patient.Phone ?? "");

const OFFLINE_PATIENT_SCOPE_KEY = "reception_offline_patient_scope_v2";

const readOfflinePatientScope = () => {
  try {
    const data = JSON.parse(localStorage.getItem(OFFLINE_PATIENT_SCOPE_KEY) || "{}");
    return data && typeof data === "object" ? data : {};
  } catch {
    return {};
  }
};

const getOfflinePatientScopeKeys = (patient = {}) => {
  const id = String(getPatientRecordId(patient) || "").trim();
  const phone = getPatientPhone(patient);
  return [id ? `id:${id}` : "", phone ? `phone:${phone}` : ""].filter(Boolean);
};

const hasRememberedOfflinePatientScope = (patient = {}, scope = {}) => {
  const scopeData = readOfflinePatientScope();
  const clinicId = String(scope.clinicId || "");
  const branchId = String(scope.branchId || "");
  const branchName = String(scope.branchName || "");

  return getOfflinePatientScopeKeys(patient).some((key) => {
    const saved = scopeData[key];
    if (!saved) return false;

    const savedClinicId = String(saved.clinicId || "");
    const savedBranchId = String(saved.branchId || "");
    const savedBranchName = String(saved.branchName || "");

    return (
      (!clinicId || savedClinicId === clinicId) &&
      (!branchId || savedBranchId === branchId || (branchName && savedBranchName === branchName))
    );
  });
};

const patientBelongsToBookingBranch = (
  patient = {},
  branchPatientIds = new Set(),
  branchPatientPhones = new Set(),
  scope = {}
) => {
  if (branchPatientIds.has(String(getPatientRecordId(patient) || "").trim())) return true;
  if (branchPatientPhones.has(getPatientPhone(patient))) return true;

  const clinicId = getRecordClinicId(patient);
  const branchId = getRecordBranchId(patient);
  const branchName = getRecordBranchName(patient);

  if (clinicId || branchId || branchName) {
    return scopeReceptionistRecords([patient], scope).length > 0;
  }

  return hasRememberedOfflinePatientScope(patient, scope);
};

const getDoctorBranchId = (doctor = {}) =>
  doctor.branchId ??
  doctor.BranchId ??
  doctor.branchID ??
  doctor.BranchID ??
  doctor.branch?.id ??
  doctor.branch?.branchId ??
  doctor.Branch?.Id ??
  "";

const getDoctorBranchIds = (doctor = {}) => {
  const ids = [
    getDoctorBranchId(doctor),
    doctor.clinicBranchId,
    doctor.ClinicBranchId,
    ...(Array.isArray(doctor.branchIds) ? doctor.branchIds : []),
    ...(Array.isArray(doctor.BranchIds) ? doctor.BranchIds : []),
    ...(Array.isArray(doctor.branches)
      ? doctor.branches.map((branch) => branch?.id ?? branch?.branchId ?? branch?.BranchId)
      : []),
    ...(Array.isArray(doctor.Branches)
      ? doctor.Branches.map((branch) => branch?.id ?? branch?.branchId ?? branch?.BranchId)
      : []),
  ]
    .map((id) => String(id || "").trim())
    .filter(Boolean);
  return Array.from(new Set(ids));
};

const doctorHasBranchScheduleDraft = (doctorId, branchId) => {
  const targetDoctorId = String(doctorId || "").trim();
  const targetBranchId = String(branchId || "").trim();
  if (!targetDoctorId || !targetBranchId) return false;
  return Object.values(readDoctorScheduleDrafts()).some(
    (draft) =>
      draft &&
      String(draft.doctorId || "").trim() === targetDoctorId &&
      String(draft.branchId || "").trim() === targetBranchId
  );
};

const getDoctorFee = (doctor = {}) =>
  Number(
    doctor.consultationFee ??
      doctor.ConsultationFee ??
      doctor.fees ??
      doctor.Fees ??
      doctor.fee ??
      doctor.Fee ??
      0
  ) || 0;

const isActiveDoctor = (doctor = {}) => {
  if (typeof doctor.isActive === "boolean") return doctor.isActive;
  const status = String(doctor.status || "").trim().toLowerCase();
  return !status || status === "active";
};

const CHIEF_COMPLAINT_OPTIONS = [
  "Fever",
  "Cough",
  "Headache",
  "Cold",
  "Body pain",
  "Stomach pain",
  "Chest pain",
  "Back pain",
  "Vomiting",
  "Dizziness",
  "Other",
];

const validateChiefComplaintsLive = (value) => {
  const text = String(value || "").trim();
  return text ? validateText(text, "Chief complaints") : "";
};

const escapeReceiptHtml = (value) =>
  String(value ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#039;");

const readFirst = (source = {}, keys = [], fallback = "") => {
  for (const key of keys) {
    const value = key.split(".").reduce((record, part) => record?.[part], source);
    if (value !== undefined && value !== null && value !== "") return value;
  }
  return fallback;
};

const formatReceiptDateTime = (value = new Date()) => {
  return formatUtcDateTimeIST(value, String(value || ""));
};

const formatReceiptDate = (value = new Date()) => {
  const date = new Date(value || Date.now());
  if (Number.isNaN(date.getTime())) return String(value || "");
  return date.toLocaleDateString("en-IN", {
    day: "2-digit",
    month: "short",
    year: "numeric",
  });
};

const numberToWordsUnderOneLakh = (value) => {
  const amount = Math.round(Number(value) || 0);
  if (amount === 0) return "Zero";

  const ones = [
    "",
    "One",
    "Two",
    "Three",
    "Four",
    "Five",
    "Six",
    "Seven",
    "Eight",
    "Nine",
    "Ten",
    "Eleven",
    "Twelve",
    "Thirteen",
    "Fourteen",
    "Fifteen",
    "Sixteen",
    "Seventeen",
    "Eighteen",
    "Nineteen",
  ];
  const tens = ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];
  const belowHundred = (num) =>
    num < 20 ? ones[num] : `${tens[Math.floor(num / 10)]}${num % 10 ? ` ${ones[num % 10]}` : ""}`;
  const belowThousand = (num) =>
    num >= 100
      ? `${ones[Math.floor(num / 100)]} Hundred${num % 100 ? ` ${belowHundred(num % 100)}` : ""}`
      : belowHundred(num);

  if (amount >= 1000) {
    return `${belowThousand(Math.floor(amount / 1000))} Thousand${amount % 1000 ? ` ${belowThousand(amount % 1000)}` : ""}`;
  }
  return belowThousand(amount);
};

const buildReceiptReference = (prefix) =>
  `${prefix}${String(Date.now()).slice(-7)}${String(Math.floor(Math.random() * 90) + 10)}`;

const printConsultationReceipt = ({
  appointment = {},
  patient = {},
  doctor = {},
  receptionist = {},
  branchName = "",
  fee = 0,
  paymentMode = "",
  slot = "",
  vitals = {},
  chiefComplaints = "",
}) => {
  const printWindow = window.open("", "_blank", "width=920,height=720");
  if (!printWindow) return false;

  const clinicName = getClinicDisplayName(
    {
      hospitalName: receptionist.hospitalName,
      clinicName: receptionist.hospitalName,
      hospitalId: receptionist.hospitalId,
    },
    "Clinic"
  );
  const clinicId = receptionist.hospitalId || receptionist.clinicId || localStorage.getItem("hospitalId") || localStorage.getItem("clinicId") || "";
  const branding = getClinicInvoiceBranding({ clinicId, clinicName });
  const logoUrl = branding.logoUrl;
  const patientName = readFirst(appointment, ["patientName", "PatientName"], "") || readFirst(patient, ["name", "fullName", "patientName"], "Patient");
  const patientId = readFirst(appointment, ["patientId", "PatientId"], "") || readFirst(patient, ["id", "patientId", "PatientId", "PID"], "-");
  const phone = readFirst(appointment, ["phone", "patientPhone", "PatientPhone"], "") || readFirst(patient, ["phone", "Phone", "phoneNumber", "PhoneNumber"], "-");
  const age = readFirst(patient, ["age", "Age", "patientAge", "PatientAge"], "-");
  const gender = readFirst(patient, ["gender", "Gender", "sex", "Sex"], "-");
  const address = readFirst(patient, ["address", "Address", "location", "Location"], "-");
  const doctorName = readFirst(appointment, ["doctorName", "DoctorName"], "") || getDoctorName(doctor) || "Doctor";
  const specialization = getSpecializationDisplayName(readFirst(doctor, ["specialization", "Specialization"], "")) || "-";
  const bookedAppointmentId = readFirst(appointment, ["appointmentId", "AppointmentId", "id", "Id"], "");
  const receiptNo =
    readFirst(appointment, ["receiptNo", "ReceiptNo", "transactionId", "TransactionId"], "") ||
    (bookedAppointmentId ? `OP-${bookedAppointmentId}` : buildReceiptReference("OP"));
  const umrNo = `UMR${String(patientId || Date.now()).replace(/\D/g, "").padStart(7, "0").slice(-7)}`;
  const amount = Number(fee) || 0;
  const now = new Date();

  printWindow.document.write(`
    <!doctype html>
    <html>
      <head>
        <title>OP Consultation Receipt - ${escapeReceiptHtml(receiptNo)}</title>
        <style>
          @page { size: A4 portrait; margin: 10mm; }
          body { margin: 0; color: #111; font-family: Arial, Helvetica, sans-serif; font-size: 12px; }
          .bill { border: 1px solid #111; padding: 12px 14px; min-height: 128mm; box-sizing: border-box; }
          .top { display: grid; grid-template-columns: 1.35fr 1fr; border-bottom: 1px solid #111; }
          .clinic { text-align: center; padding: 6px 12px 10px; border-right: 1px solid #111; }
          .clinic-logo { width: 58px; height: 58px; object-fit: contain; display: block; margin: 0 auto 5px; }
          .clinic h1 { margin: 0 0 5px; font-size: 18px; text-transform: uppercase; }
          .clinic p { margin: 2px 0; line-height: 1.35; }
          .title { margin-top: 5px; font-weight: 800; text-decoration: underline; font-size: 15px; }
          .patient { padding: 6px 0 8px 12px; }
          .row { display: grid; grid-template-columns: 90px 10px 1fr; gap: 4px; margin: 4px 0; align-items: start; }
          .section { display: grid; grid-template-columns: 1fr 1fr; gap: 22px; padding: 12px 0 6px; }
          .label { color: #333; }
          .value { font-weight: 700; }
          .amounts { width: 42%; margin-left: auto; margin-top: 8px; }
          .amount-row { display: grid; grid-template-columns: 1fr 90px; gap: 12px; margin: 7px 0; }
          .amount-row strong { text-align: right; }
          .validity { margin-top: 10px; line-height: 1.55; }
          .footer { display: grid; grid-template-columns: 1fr 1fr; gap: 20px; margin-top: 14px; align-items: end; }
          .barcode { font-family: "Libre Barcode 39", "Courier New", monospace; letter-spacing: 2px; font-size: 30px; line-height: 1; }
          .barcode-text { font-size: 13px; margin-top: 2px; letter-spacing: 1px; }
          .sign { text-align: right; font-weight: 800; padding-top: 34px; }
          .stamp { border: 2px solid #111; border-radius: 999px; display: inline-flex; min-width: 54px; min-height: 38px; align-items: center; justify-content: center; font-size: 18px; font-weight: 900; margin-left: 10px; }
          @media print {
            button { display: none; }
            body { print-color-adjust: exact; }
            .bill { break-inside: avoid; page-break-inside: avoid; }
            .top, .section, .amounts, .validity, .footer { break-inside: avoid; page-break-inside: avoid; }
          }
        </style>
      </head>
      <body>
        <div class="bill">
          <div class="top">
            <div class="clinic">
              <img class="clinic-logo" src="${escapeReceiptHtml(logoUrl)}" alt="Clinic logo" />
              <h1>${escapeReceiptHtml(branding.headerTitle || clinicName)}</h1>
              <p>${escapeReceiptHtml(branchName || receptionist.branchName || "Branch")}</p>
              <p>Reg. No: ${escapeReceiptHtml(String(receptionist.hospitalId || "-"))}</p>
              <div class="title">Consultation Bill - Cum - Receipt</div>
            </div>
            <div class="patient">
              <div class="row"><span class="label">Pt. Name</span><span>:</span><span class="value">${escapeReceiptHtml(patientName)}</span></div>
              <div class="row"><span class="label">UMR No</span><span>:</span><span class="value">${escapeReceiptHtml(umrNo)}</span></div>
              <div class="row"><span class="label">Cons No</span><span>:</span><span>${escapeReceiptHtml(receiptNo)}</span></div>
              <div class="row"><span class="label">Age/Sex</span><span>:</span><span>${escapeReceiptHtml(age)} / ${escapeReceiptHtml(gender)}</span></div>
              <div class="row"><span class="label">Cons Dt</span><span>:</span><span>${escapeReceiptHtml(formatReceiptDate(appointment.date || appointment.appointmentDate || new Date()))}</span></div>
              <div class="row"><span class="label">Phone</span><span>:</span><span>${escapeReceiptHtml(phone)}</span></div>
            </div>
          </div>

          <div class="section">
            <div>
              <div class="row"><span class="label">Consultant</span><span>:</span><span class="value">Dr. ${escapeReceiptHtml(doctorName)}</span></div>
              <div class="row"><span class="label">Ref By</span><span>:</span><span>WALKIN</span></div>
              <div class="row"><span class="label">Visit Type</span><span>:</span><span>Normal</span></div>
              <div class="row"><span class="label">Pay mode</span><span>:</span><span>${escapeReceiptHtml(paymentMode || "-")}</span></div>
              <div class="row"><span class="label">Slot</span><span>:</span><span>${escapeReceiptHtml(slot || "-")}</span></div>
              <div class="row"><span class="label">Complaint</span><span>:</span><span>${escapeReceiptHtml(chiefComplaints || "-")}</span></div>
            </div>
            <div>
              <div class="row"><span class="label">Address</span><span>:</span><span>${escapeReceiptHtml(address)}</span></div>
              <div class="row"><span class="label">Department</span><span>:</span><span>${escapeReceiptHtml(specialization)}</span></div>
              <div class="row"><span class="label">Cons Fee</span><span>:</span><span class="value">${escapeReceiptHtml(formatIndianCurrency(amount))}</span></div>
            </div>
          </div>

          <div class="amounts">
            <div class="amount-row"><span>Recpt Amt</span><strong>${amount.toFixed(2)}</strong></div>
            <div class="amount-row"><span>Cash Amt</span><strong>${amount.toFixed(2)}</strong></div>
            <div class="amount-row"><span>Due Amt</span><strong>0.00</strong></div>
          </div>

          <div class="validity">
            <div>Validity: &lt; PAY &gt; Validity: consultation before ${escapeReceiptHtml(formatReceiptDate(new Date(Date.now() + 29 * 24 * 60 * 60 * 1000)))}</div>
            <div>Received with thanks from ${escapeReceiptHtml(patientName)}. A sum of ${escapeReceiptHtml(formatIndianCurrency(amount))}/-</div>
            <div>In Words: ${escapeReceiptHtml(numberToWordsUnderOneLakh(amount))} Rupees Only</div>
          </div>

          <div class="footer">
            <div>
              <div class="row"><span class="label">Create By</span><span>:</span><span>${escapeReceiptHtml(receptionist.name || "-")}</span></div>
              <div class="row"><span class="label">Print By</span><span>:</span><span>${escapeReceiptHtml(receptionist.name || "-")}</span></div>
              <div class="row"><span class="label">Create Dt</span><span>:</span><span>${escapeReceiptHtml(formatReceiptDateTime(now))}</span></div>
              <div class="row"><span class="label">Print Dt</span><span>:</span><span>${escapeReceiptHtml(formatReceiptDateTime(now))}</span></div>
            </div>
            <div>
              <div class="barcode">*${escapeReceiptHtml(umrNo)}*</div>
              <div class="barcode-text">${escapeReceiptHtml(umrNo)}</div>
              <div class="barcode">*${escapeReceiptHtml(receiptNo)}*</div>
              <div class="barcode-text">${escapeReceiptHtml(receiptNo)}</div>
              <div class="sign">(Authorised Signatory)<span class="stamp">OP</span></div>
            </div>
          </div>
        </div>
        <script>
          window.onload = () => {
            window.focus();
            window.print();
          };
        </script>
      </body>
    </html>
  `);
  printWindow.document.close();
  return true;
};

function ReceptionAppointments({ hideActions = false, apiRequest = requestJson, scopeRecords = scopeReceptionistRecords }) {
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const toast = useToast();
  const isNursePath = window.location.pathname.startsWith("/nurse");
  const receptionistProfile = isNursePath ? getNurseProfile() : getReceptionistProfile();
  useRolePermissionsSync(receptionistProfile);
  const canCreateBooking = canUseModulePermission(receptionistProfile, ["Book Appointment", "Appointments"], "Create");
  const requestedPatientId = String(searchParams.get("patientId") || "").trim();
  const receptionistHospitalId = String(
    receptionistProfile.hospitalId || ""
  ).trim();
  const receptionistBranchId = String(
    receptionistProfile.branchId || ""
  ).trim();
  const receptionistBranchName = String(
    receptionistProfile.branchName || receptionistProfile.branch || ""
  ).trim();
  const [patients, setPatients] = useState([]);
  const [patientSearch, setPatientSearch] = useState("");
  const [isPatientMenuOpen, setIsPatientMenuOpen] = useState(false);
  const [isDoctorMenuOpen, setIsDoctorMenuOpen] = useState(false);
  const doctorDropdownRef = useRef(null);
  const bookingInFlightRef = useRef(false);
  const [doctors, setDoctors] = useState([]);
  const [doctorLoadMessage, setDoctorLoadMessage] = useState("");
  const [appointments, setAppointments] = useState([]);
  const [availableSlots, setAvailableSlots] = useState([]);
  const [scheduleSettingsVersion, setScheduleSettingsVersion] = useState(0);
  const [slotLoading, setSlotLoading] = useState(false);
  const [selectedSlot, setSelectedSlot] = useState("");
  const [message, setMessage] = useState("");
  const [fieldErrors, setFieldErrors] = useState({});
  const [paymentStep, setPaymentStep] = useState(false);
  const [paymentMode, setPaymentMode] = useState("Cashfree");
  const [pendingPayment, setPendingPayment] = useState(null);
  const [bookingLoading, setBookingLoading] = useState(false);
  const [lastReceipt, setLastReceipt] = useState(null);
  const [showReceiptPreview, setShowReceiptPreview] = useState(false);
  const [form, setForm] = useState({
    patientId: "",
    doctorId: "",
    date: formatToday(),
    chiefComplaints: "",
  });

  useEffect(() => {
    if (message !== "Payment confirmed. Appointment booked successfully.") return undefined;

    const timeoutId = window.setTimeout(() => setMessage(""), 4000);
    return () => window.clearTimeout(timeoutId);
  }, [message]);

  const refresh = useCallback(() => {
    setDoctorLoadMessage("");

    const doctorRequest = receptionistBranchId
      ? apiRequest(`Doctor/branch/${encodeURIComponent(receptionistBranchId)}`)
          .then((data) => ({ data, error: "", source: "branch" }))
          .catch((error) =>
            apiRequest("Doctor")
              .then((data) => ({
                data,
                error:
                  error.message ||
                  "Unable to load branch doctors. Showing matching local records.",
                source: "fallback",
              }))
              .catch((fallbackError) => ({
                data: [],
                error:
                  fallbackError.message ||
                  error.message ||
                  "Unable to load doctors.",
                source: "fallback",
              }))
          )
      : apiRequest("Doctor")
          .then((data) => ({ data, error: "", source: "all" }))
          .catch((error) => ({
            data: [],
            error: error.message || "Unable to load doctors.",
            source: "all",
          }));

    Promise.all([
      apiRequest("Patient").catch(() => []),
      doctorRequest,
      apiRequest("Doctor").catch(() => []),
      apiRequest("Appointment").catch(() => []),
      apiRequest("Appointment/offline").catch(() => []),
      apiRequest("Appointment/online").catch(() => []),
    ]).then(([patientData, doctorResult, allDoctorData, appointmentData, offlineAppointmentData, onlineAppointmentData]) => {
      const scope = {
        clinicId: receptionistHospitalId,
        branchId: receptionistBranchId,
        branchName: receptionistBranchName,
      };
      const appointmentRecords = [
        ...parseList(appointmentData),
        ...parseList(offlineAppointmentData),
        ...parseList(onlineAppointmentData),
      ];
      const scopedAppointments = scopeRecords(appointmentRecords, scope);
      const branchPatientIds = new Set(
        scopedAppointments
          .map(getAppointmentPatientId)
          .map((id) => String(id || "").trim())
          .filter(Boolean)
      );
      const branchPatientPhones = new Set(
        scopedAppointments
          .map(getAppointmentPatientPhone)
          .filter(Boolean)
      );
      const nextPatients = parseList(patientData).filter((patient) =>
        patientBelongsToBookingBranch(patient, branchPatientIds, branchPatientPhones, scope)
      );
      const activeDoctors = parseList(doctorResult.data).filter(isActiveDoctor);
      const allActiveDoctors = parseList(allDoctorData).filter(isActiveDoctor);
      const locallyScheduledBranchDoctors = receptionistBranchId
        ? allActiveDoctors.filter((doctor) =>
            doctorHasBranchScheduleDraft(getDoctorId(doctor), receptionistBranchId)
          )
        : [];
      const branchDoctors =
        receptionistBranchId && doctorResult.source !== "branch"
          ? activeDoctors.filter(
              (doctor) =>
                getDoctorBranchIds(doctor).includes(receptionistBranchId) ||
                doctorHasBranchScheduleDraft(getDoctorId(doctor), receptionistBranchId)
            )
          : activeDoctors;
      const mergedDoctorMap = new Map();
      [...branchDoctors, ...locallyScheduledBranchDoctors].forEach((doctor) => {
        const id = String(getDoctorId(doctor) || "").trim();
        if (id && !mergedDoctorMap.has(id)) mergedDoctorMap.set(id, doctor);
      });
      const nextDoctors = receptionistHospitalId
        ? Array.from(mergedDoctorMap.values()).filter(
            (doctor) =>
              String(getRecordHospitalId(doctor)).trim() ===
                receptionistHospitalId ||
              !String(getRecordHospitalId(doctor)).trim()
          )
        : Array.from(mergedDoctorMap.values());

      if (doctorResult.error) {
        setDoctorLoadMessage(doctorResult.error);
      } else if (nextDoctors.length === 0) {
        setDoctorLoadMessage(
          receptionistHospitalId
            ? `No active doctors are assigned to this branch.`
            : "No active doctors are available for this receptionist."
        );
      } else {
        setDoctorLoadMessage("");
      }

      setPatients(nextPatients);
      setDoctors(nextDoctors);
      setAppointments(scopedAppointments);
      setForm((prev) => ({
        ...prev,
        patientId: nextPatients.some(
          (patient) => String(getPatientId(patient)) === requestedPatientId
        )
          ? requestedPatientId
          : nextPatients.some(
              (patient) => String(getPatientId(patient)) === String(prev.patientId)
            )
            ? prev.patientId
            : "",
        doctorId: nextDoctors.some(
          (doctor) => String(getDoctorId(doctor)) === String(prev.doctorId)
        )
          ? prev.doctorId
          : String(getDoctorId(nextDoctors[0]) || ""),
      }));
    });
  }, [receptionistBranchId, receptionistBranchName, receptionistHospitalId, requestedPatientId, apiRequest, scopeRecords]);

  useEffect(() => {
    refresh();
  }, [refresh]);
  useEffect(() => {
    let active = true;

    const refreshScheduleSettings = () => {
      fetchScheduleSettings()
        .catch(() => null)
        .finally(() => {
          if (active) {
            setScheduleSettingsVersion((value) => value + 1);
          }
        });
    };

    refreshScheduleSettings();
    window.addEventListener("scheduleSettingsUpdated", refreshScheduleSettings);
    window.addEventListener("storage", refreshScheduleSettings);

    return () => {
      active = false;
      window.removeEventListener("scheduleSettingsUpdated", refreshScheduleSettings);
      window.removeEventListener("storage", refreshScheduleSettings);
    };
  }, []);

  useEffect(() => {
    const handleOutsideClick = (e) => {
      if (doctorDropdownRef.current && !doctorDropdownRef.current.contains(e.target)) {
        setIsDoctorMenuOpen(false);
      }
    };
    if (isDoctorMenuOpen) {
      document.addEventListener("mousedown", handleOutsideClick);
    }
    return () => {
      document.removeEventListener("mousedown", handleOutsideClick);
    };
  }, [isDoctorMenuOpen]);

  const getPatientId = (patient = {}) =>
    patient.id ?? patient.patientId ?? patient.PatientId ?? patient.PID ?? "";

  const getPatientName = (patient = {}) =>
    String(patient.name || patient.fullName || patient.patientName || "").trim();

  const selectedDoctor = useMemo(
    () => doctors.find((d) => String(getDoctorId(d)) === String(form.doctorId)),
    [doctors, form.doctorId]
  );

  const selectedPatient = useMemo(
    () => patients.find((patient) => String(getPatientId(patient)) === String(form.patientId)),
    [patients, form.patientId]
  );

  const consultationFee = getDoctorFee(selectedDoctor);

  const patientCount = patients.length;

  const matchingPatients = useMemo(() => {
    const search = patientSearch.trim().toLowerCase();
    if (!search) return patients.slice(0, 8);

    return patients
      .filter((patient) => {
        const name = getPatientName(patient).toLowerCase();
        const id = String(getPatientId(patient) || "").toLowerCase();
        return name.includes(search) || id.includes(search);
      })
      .slice(0, 8);
  }, [patientSearch, patients]);

  const parseSlots = (data) => {
    if (Array.isArray(data)) return data;
    if (Array.isArray(data?.slots)) return data.slots;
    if (Array.isArray(data?.data)) return data.data;
    if (Array.isArray(data?.items)) return data.items;
    if (Array.isArray(data?.result)) return data.result;
    return [];
  };

  const getSlotScopeIds = (slot) =>
    [
      slot?.branchId,
      slot?.BranchId,
      slot?.clinicBranchId,
      slot?.ClinicBranchId,
      slot?.clinicId,
      slot?.ClinicId,
      slot?.hospitalId,
      slot?.HospitalId,
    ]
      .map((value) => String(value ?? "").trim())
      .filter(Boolean);

  const getSlotBranchId = (slot) => String(slot?.branchId ?? slot?.BranchId ?? slot?.clinicBranchId ?? slot?.ClinicBranchId ?? "").trim();

  const bookedSlots = useMemo(() => {
    return new Set(
      appointments
        .filter((item) =>
          normalizeAppointmentDate(
            item.date ||
              item.Date ||
              item.appointmentDate ||
              item.AppointmentDate ||
              item.scheduledDate ||
              item.ScheduledDate ||
              item.slotDate ||
              item.SlotDate ||
              item.bookingDate ||
              item.BookingDate ||
              ""
          ) === form.date
        )
        .filter(
          (item) =>
            String(item.doctorId || item.DoctorId || item.doctor?.doctorId || item.doctor?.id || "") ===
            String(form.doctorId)
        )
        .map((item) =>
          normalizeSlotStart(
            item.slot ||
              item.Slot ||
              item.startTime ||
              item.StartTime ||
              item.time ||
              item.Time ||
              item.appointmentTime ||
              item.AppointmentTime ||
              item.slotTime ||
              item.SlotTime ||
              item.timeSlot ||
              item.TimeSlot ||
              ""
          )
        )
        .filter(Boolean)
    );
  }, [appointments, form.date, form.doctorId]);

  const visibleSlots = useMemo(() => {
    return availableSlots.filter((slot) => {
      const label = parseSlotLabel(slot);
      if (!label) return false;
      return true;
    });
  }, [availableSlots]);

  useEffect(() => {
    if (!form.doctorId || !form.date) {
      setAvailableSlots([]);
      setSelectedSlot("");
      return;
    }

    setSlotLoading(true);
    const query = new URLSearchParams({
      doctorId: String(form.doctorId),
      date: form.date,
    });
    if (receptionistBranchId) query.set("branchId", receptionistBranchId);

    const loadDoctorSlots = async () => {
      const doctorId = encodeURIComponent(String(form.doctorId));
      const slotPaths = [
        `patient-portal/doctors/${doctorId}/slots?${query.toString()}`,
        `Schedule/day-slots?${query.toString()}`,
        `Doctor/${doctorId}/slots?${query.toString()}`,
        `DoctorSchedule/${doctorId}/slots?${query.toString()}`,
      ];

      for (const path of slotPaths) {
        try {
          const data = await apiRequest(path);
          const slots = parseSlots(data).filter((slot) => {
            const slotScopeIds = getSlotScopeIds(slot);
          return !slotScopeIds.length || slotScopeIds.includes(receptionistBranchId) || slotScopeIds.includes(receptionistHospitalId);
          });
          if (slots.length) return slots;
        } catch {
          // Try the next compatible slot endpoint.
        }
      }

      return [];
    };

    loadDoctorSlots()
      .then((slots) => {
        setAvailableSlots(slots);
        setSelectedSlot("");
      })
      .catch(() => {
        setAvailableSlots([]);
        setSelectedSlot("");
      })
      .finally(() => setSlotLoading(false));
  }, [form.doctorId, form.date, receptionistBranchId, selectedDoctor, scheduleSettingsVersion, apiRequest]);

  const validateBookingForm = ({ ignoreDuplicate = false } = {}) => {
    if (!form.patientId || !form.doctorId || !selectedSlot) {
      setMessage("Please select patient, doctor, date, and time slot.");
      toast.error("Please select patient, doctor, date, and time slot.");
      return false;
    }

    if (
      !ignoreDuplicate &&
      hasDuplicateAppointmentForPatientDoctorDate(appointments, {
        patientId: form.patientId,
        patientName: getPatientName(selectedPatient),
        phone: getPatientPhone(selectedPatient),
        doctorId: form.doctorId,
        doctorName: getDoctorName(selectedDoctor),
        date: form.date,
      })
    ) {
      setMessage(DUPLICATE_APPOINTMENT_MESSAGE);
      toast.error(DUPLICATE_APPOINTMENT_MESSAGE);
      return false;
    }

    const nextFieldErrors = {};

    const chiefComplaintsError = validateText(
      form.chiefComplaints,
      "Chief complaints"
    );
    if (chiefComplaintsError) {
      nextFieldErrors.chiefComplaints = chiefComplaintsError;
    }

    if (Object.keys(nextFieldErrors).length) {
      setFieldErrors(nextFieldErrors);
      setMessage("Please fix the highlighted fields.");
      toast.error("Please fix the highlighted fields.");
      return false;
    }

    setFieldErrors({});
    return true;
  };

  const openPaymentStep = (event) => {
    event.preventDefault();
    if (!canCreateBooking) {
      setMessage("You do not have permission to create appointments.");
      toast.error("You do not have permission to create appointments.");
      return;
    }
    if (!validateBookingForm()) return;

    setPaymentStep(true);
    setMessage("");
  };

  const getBookingBranchContext = () => {
    const selectedSlotObject = availableSlots.find(
      (slot) => parseSlotLabel(slot) === selectedSlot
    );
    const selectedSlotStart = getSlotStart(selectedSlot);
    const branchIdForAppointment =
      Number(getSlotBranchId(selectedSlotObject)) ||
      Number(receptionistBranchId) ||
      Number(getDoctorBranchId(selectedDoctor)) ||
      0;
    const branchNameForAppointment =
      getRecordBranchName(selectedSlotObject) ||
      getRecordBranchName(selectedDoctor) ||
      receptionistBranchName ||
      "";
    const bookingKey = `${form.patientId}:${form.doctorId}:${form.date}:${selectedSlotStart}`;
    return {
      selectedSlotStart,
      branchIdForAppointment,
      branchNameForAppointment,
      bookingKey,
    };
  };

  const finalizeConfirmedBooking = ({
    appointmentRecord,
    confirmedMode,
    transactionId = null,
    paidAmount = consultationFee,
    branchNameForAppointment = "",
    vitals = {},
  }) => {
    const receiptData = {
      appointment: {
        ...appointmentRecord,
        paymentMode: confirmedMode,
        paymentStatus: "Paid",
        paidAmount,
        ...(transactionId ? { transactionId } : {}),
      },
      patient: selectedPatient,
      doctor: selectedDoctor,
      receptionist: receptionistProfile,
      branchName: branchNameForAppointment,
      fee: paidAmount,
      paymentMode: confirmedMode,
      slot: selectedSlot,
      vitals,
      chiefComplaints: form.chiefComplaints.trim(),
    };
    setPendingPayment(null);
    setLastReceipt(receiptData);
    setShowReceiptPreview(false);
    setMessage("Payment confirmed. Appointment booked successfully.");
    toast.success("Payment confirmed. Appointment booked successfully");
    setSelectedSlot("");
    setPaymentStep(false);
    try {
      localStorage.setItem("appointments:updatedAt", String(Date.now()));
    } catch (e) {
      // ignore storage errors
    }
    refresh();
  };

  const verifyOrFinalizeCashfreeAttempt = async (attempt, branchNameForAppointment, vitals) => {
    let targetLocalOrderId = String(attempt?.localOrderId || "").trim();

    if (!targetLocalOrderId && attempt?.billingId) {
      try {
        const billingSummary = unwrapPaymentData(
          await fetchHospitalBillingOrders(Number(attempt.billingId))
        );
        const orders = Array.isArray(billingSummary?.orders) ? billingSummary.orders : [];
        const recoverableOrder = orders.find(
          (item) => item?.localOrderId && !item?.isQrOrder && item?.canVerify
        );
        if (recoverableOrder?.localOrderId) {
          targetLocalOrderId = String(recoverableOrder.localOrderId).trim();
          setPendingPayment((prev) =>
            prev && prev.appointmentId === attempt.appointmentId
              ? {
                  ...prev,
                  localOrderId: targetLocalOrderId,
                  order: recoverableOrder.canResumeCheckout ? recoverableOrder : prev.order,
                }
              : prev
          );
        }
      } catch {
        // Fall through to appointment payment context check when billing orders lookup is unavailable.
      }
    }

    if (targetLocalOrderId) {
      const verified = unwrapPaymentData(
        await verifyHospitalPayment({ localOrderId: targetLocalOrderId })
      );
      const gatewayPaymentId = verified?.gatewayPaymentId ?? verified?.GatewayPaymentId ?? "";
      if (verified?.paymentConfirmed === true && gatewayPaymentId) {
        finalizeConfirmedBooking({
          appointmentRecord: attempt.reservationRecord,
          confirmedMode: verified?.mode ? `Cashfree (${verified.mode})` : "Cashfree",
          transactionId: gatewayPaymentId,
          paidAmount: attempt.amount,
          branchNameForAppointment,
          vitals,
        });
        return true;
      }
    }

    const context = unwrapPaymentData(await fetchAppointmentPaymentContext(attempt.appointmentId));
    if (
      String(context?.appointmentPaymentStatus || "").toLowerCase() === "paid" &&
      context?.transactionId
    ) {
      finalizeConfirmedBooking({
        appointmentRecord: {
          ...attempt.reservationRecord,
          tokenNumber: context?.tokenNumber || attempt.tokenNumber,
        },
        confirmedMode: context?.paymentMode || "Cashfree",
        transactionId: context.transactionId,
        paidAmount: Number(context?.totalAmount) || attempt.amount,
        branchNameForAppointment,
        vitals,
      });
      return true;
    }
    return false;
  };

  const refreshCashfreePaymentStatus = async () => {
    if (!pendingPayment?.appointmentId || bookingInFlightRef.current) return;
    bookingInFlightRef.current = true;
    setBookingLoading(true);
    try {
      const { branchNameForAppointment } = getBookingBranchContext();
      const confirmed = await verifyOrFinalizeCashfreeAttempt(
        pendingPayment,
        branchNameForAppointment,
        {}
      );
      if (!confirmed) {
        const text = pendingPayment.localOrderId
          ? "Cashfree payment has not been confirmed yet. Complete checkout or try again."
          : "Cashfree payment order has not been created yet. Click Complete Cashfree Payment to retry.";
        setMessage(text);
        toast.error(text);
      }
    } catch (error) {
      const text = error.message || "Unable to verify Cashfree payment status.";
      setMessage(text);
      toast.error(text);
    } finally {
      bookingInFlightRef.current = false;
      setBookingLoading(false);
    }
  };

  const submit = async () => {
    if (bookingInFlightRef.current) return;
    if (!canCreateBooking) {
      setMessage("You do not have permission to create appointments.");
      toast.error("You do not have permission to create appointments.");
      return;
    }

    const {
      selectedSlotStart,
      branchIdForAppointment,
      branchNameForAppointment,
      bookingKey,
    } = getBookingBranchContext();
    const hasPendingReservation = Boolean(
      pendingPayment?.appointmentId && pendingPayment.bookingKey === bookingKey
    );
    if (!validateBookingForm({ ignoreDuplicate: hasPendingReservation })) return;

    const vitals = {};
    const baseBody = {
      hospitalId: Number(receptionistHospitalId) || 0,
      clinicId: Number(receptionistHospitalId) || 0,
      branchId: branchIdForAppointment,
      BranchId: branchIdForAppointment,
      branchName: branchNameForAppointment,
      BranchName: branchNameForAppointment,
      doctorId: Number(form.doctorId),
      patientId: Number(form.patientId),
      patientName: getPatientName(selectedPatient),
      phone: getPatientPhone(selectedPatient),
      patientPhone: getPatientPhone(selectedPatient),
      doctorName: getDoctorName(selectedDoctor),
      date: form.date,
      appointmentDate: form.date,
      slotDate: form.date,
      startTime: selectedSlotStart ? formatTo12Hour(selectedSlotStart) : "",
      paidAmount: consultationFee,
      chiefComplaints: form.chiefComplaints.trim(),
      vitals,
    };

    const isCashPayment = String(paymentMode || "").trim().toLowerCase() === "cash";

    bookingInFlightRef.current = true;
    try {
      setBookingLoading(true);
      if (isCashPayment && !hasPendingReservation) {
        const cashBody = {
          ...baseBody,
          paymentMode: "Cash",
          transactionId: null,
          paymentStatus: "Paid",
          status: "Scheduled",
        };
        const savedAppointment = await apiRequest("Appointment", {
          method: "POST",
          body: JSON.stringify(cashBody),
        });
        finalizeConfirmedBooking({
          appointmentRecord: { ...cashBody, ...(savedAppointment || {}) },
          confirmedMode: "Cash",
          transactionId: null,
          paidAmount: consultationFee,
          branchNameForAppointment,
          vitals,
        });
        return;
      }

      let attempt = hasPendingReservation ? pendingPayment : null;
      if (!attempt) {
        const reservationBody = {
          ...baseBody,
          paymentMode: "Cashfree",
          transactionId: null,
          paymentStatus: "Pending",
          status: "Pending",
        };
        const created = unwrapPaymentData(
          await apiRequest("Appointment", {
            method: "POST",
            body: JSON.stringify(reservationBody),
          })
        );
        const appointmentId =
          Number(created?.appointmentId ?? created?.AppointmentId ?? created?.id ?? created?.Id) || 0;
        if (!appointmentId) {
          throw new Error("Appointment was reserved, but its ID was not returned for Cashfree checkout.");
        }
        let billingId = Number(created?.billingId ?? created?.BillingId) || 0;
        let amount =
          Number(created?.consultationFee ?? created?.ConsultationFee ?? consultationFee) ||
          consultationFee;
        if (!billingId) {
          const context = unwrapPaymentData(await fetchAppointmentPaymentContext(appointmentId));
          billingId = Number(context?.billingId ?? context?.BillingId) || 0;
          amount = Number(context?.totalAmount ?? context?.TotalAmount ?? amount) || amount;
        }
        if (!billingId) {
          throw new Error("OP consultation invoice could not be found for Cashfree checkout.");
        }
        attempt = {
          bookingKey,
          appointmentId,
          billingId,
          tokenNumber: created?.tokenNumber ?? created?.TokenNumber ?? "",
          amount,
          idempotencyKey: crypto.randomUUID(),
          order: null,
          localOrderId: null,
          reservationRecord: { ...reservationBody, ...(created || {}), id: appointmentId, appointmentId },
        };
        setPendingPayment(attempt);
      }

      if (!attempt.order) {
        const order = await createHospitalPaymentOrder({
          billingId: Number(attempt.billingId),
          amount: Math.round(attempt.amount * 100) / 100,
          idempotencyKey: attempt.idempotencyKey,
        });
        const { localOrderId } = readCheckoutOrder(order);
        if (!localOrderId) {
          throw new Error("Cashfree order was created without a local order ID. Check payment status before retrying.");
        }
        attempt = { ...attempt, order, localOrderId };
        setPendingPayment(attempt);
      }

      const verifyResponse = await runVerifiedCheckout({
        response: attempt.order,
        verify: (verifyBody) =>
          verifyHospitalPayment({ localOrderId: attempt.localOrderId, ...verifyBody }),
      });
      const verified = unwrapPaymentData(verifyResponse);
      const gatewayPaymentId = verified?.gatewayPaymentId ?? verified?.GatewayPaymentId ?? "";
      if (verified?.paymentConfirmed !== true || !gatewayPaymentId) {
        throw new Error(
          verified?.message ||
            "Cashfree payment has not been confirmed yet. Use Refresh Payment Status to check again."
        );
      }

      finalizeConfirmedBooking({
        appointmentRecord: attempt.reservationRecord,
        confirmedMode: verified?.mode ? `Cashfree (${verified.mode})` : "Cashfree",
        transactionId: gatewayPaymentId,
        paidAmount: attempt.amount,
        branchNameForAppointment,
        vitals,
      });
    } catch (error) {
      console.error("Booking failed:", error?.message || error, { error, selectedDoctor, branchIdForAppointment });
      const text = error.message || "Unable to complete appointment payment.";
      setMessage(text);
      toast.error(text);
    } finally {
      bookingInFlightRef.current = false;
      setBookingLoading(false);
    }
  };

  const setField = (name, value) => {
    const nextValue = value;

    setForm((prev) => ({ ...prev, [name]: nextValue }));
    if (["patientId", "doctorId", "date"].includes(name)) {
      setPaymentStep(false);
      setPendingPayment(null);
      setLastReceipt(null);
      setShowReceiptPreview(false);
    }

    if (name === "chiefComplaints") {
      setFieldErrors((prev) => ({
        ...prev,
        chiefComplaints: validateChiefComplaintsLive(nextValue),
      }));
    }
  };

  const selectPatient = (patient) => {
    setField("patientId", String(getPatientId(patient)));
    setPatientSearch("");
    setIsPatientMenuOpen(false);
  };

  const handlePatientSearch = (value) => {
    setPatientSearch(value);
    setIsPatientMenuOpen(true);

    const exactMatch = patients.find((patient) => {
      const nameMatches =
        getPatientName(patient).toLowerCase() === value.trim().toLowerCase();
      const idMatches =
        String(getPatientId(patient)).toLowerCase() === value.trim().toLowerCase();
      return nameMatches || idMatches;
    });

    setField("patientId", exactMatch ? String(getPatientId(exactMatch)) : "");
  };

  const openPatientMenu = () => {
    setPatientSearch("");
    setIsPatientMenuOpen(true);
  };

  const printLastReceipt = () => {
    if (!lastReceipt) return;
    const printed = printConsultationReceipt(lastReceipt);
    if (!printed) {
      toast.error("Unable to open print preview. Please allow pop-ups and try again.");
    }
  };

  const receiptAppointment = lastReceipt?.appointment || {};
  const receiptPatient = lastReceipt?.patient || {};
  const receiptDoctor = lastReceipt?.doctor || {};
  const receiptPatientName =
    readFirst(receiptAppointment, ["patientName", "PatientName"], "") ||
    readFirst(receiptPatient, ["name", "fullName", "patientName"], "Patient");
  const receiptPatientId =
    readFirst(receiptAppointment, ["patientId", "PatientId"], "") ||
    readFirst(receiptPatient, ["id", "patientId", "PatientId", "PID"], "-");
  const receiptPhone =
    readFirst(receiptAppointment, ["phone", "patientPhone", "PatientPhone"], "") ||
    readFirst(receiptPatient, ["phone", "Phone", "phoneNumber", "PhoneNumber"], "-");
  const receiptDoctorName =
    readFirst(receiptAppointment, ["doctorName", "DoctorName"], "") ||
    getDoctorName(receiptDoctor) ||
    "Doctor";
  const receiptDate = receiptAppointment.date || receiptAppointment.appointmentDate || "";

  return (
    <section className="rc-page rc-appointments-page">
      {/* Medical Appointment Theme Background Overlay */}
      <div className="appointments-bg-overlay" />

      {/* Animated Medical ECG Heart Rate Wave across Appointment Background */}
      <div className="appointments-heartrate-wave">
        <svg viewBox="0 0 1400 100" preserveAspectRatio="none" className="appointments-ecg-svg">
          <defs>
            <linearGradient id="apptEcgGrad" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="var(--theme-primary)" stopOpacity="0.2" />
              <stop offset="30%" stopColor="var(--theme-primary)" stopOpacity="0.75" />
              <stop offset="50%" stopColor="var(--theme-primary)" stopOpacity="0.95" />
              <stop offset="70%" stopColor="var(--theme-primary)" stopOpacity="0.75" />
              <stop offset="100%" stopColor="var(--theme-primary)" stopOpacity="0.2" />
            </linearGradient>
            <filter id="apptEcgGlow" x="-20%" y="-20%" width="140%" height="140%">
              <feGaussianBlur stdDeviation="2.5" result="blur" />
              <feMerge>
                <feMergeNode in="blur" />
                <feMergeNode in="SourceGraphic" />
              </feMerge>
            </filter>
          </defs>
          <path
            d="M0 50 L220 50 L235 32 L250 72 L265 10 L285 90 L300 50 L320 50 L560 50 L575 32 L590 72 L605 10 L625 90 L640 50 L660 50 L900 50 L915 32 L930 72 L945 10 L965 90 L980 50 L1000 50 L1400 50"
            fill="none"
            stroke="url(#apptEcgGrad)"
            strokeWidth="3"
            strokeLinecap="round"
            strokeLinejoin="round"
            filter="url(#apptEcgGlow)"
            className="appointments-ecg-path"
          />
        </svg>
      </div>

      {/* PAGE HEADER */}
      <div className="rc-dash-header" data-page-header>
        <div>
          <h1 className="rc-dash-title">
            Appointment Booking
          </h1>
          <p className="rc-dash-subtitle">
            Select patient, doctor, date, lock a consultation slot, and confirm booking.
          </p>
        </div>
        {!hideActions && (
          <div className="rc-dash-head-actions">
            <button
              type="button"
              className="rc-head-action-btn btn-secondary"
              onClick={refresh}
              title="Refresh Appointment Data"
            >
              <RefreshCw size={14} />
              <span>Refresh</span>
            </button>
            <button
              type="button"
              className="rc-head-action-btn btn-secondary"
              onClick={() => navigate("/reception/dashboard")}
              title="Back to Dashboard"
            >
              <ArrowLeft size={14} />
              <span>Dashboard</span>
            </button>
          </div>
        )}
      </div>

      {/* TOP 3 MINI APPOINTMENT TELEMETRY CARDS */}
      <div className="rc-patient-kpi-grid rc-appt-kpi-grid">
        <div className="rc-patient-kpi-card card-blue-theme">
          <div className="rc-pkpi-icon-box box-blue">
            <Users size={18} />
          </div>
          <div className="rc-pkpi-content">
            <span className="rc-pkpi-label">Registered Patients</span>
            <strong className="rc-pkpi-val">{patientCount}</strong>
          </div>
          <span className="rc-pkpi-badge badge-blue">Ready for Care</span>
        </div>

        <div className="rc-patient-kpi-card card-green-theme">
          <div className="rc-pkpi-icon-box box-green">
            <Stethoscope size={18} />
          </div>
          <div className="rc-pkpi-content">
            <span className="rc-pkpi-label">Specialist Doctors</span>
            <strong className="rc-pkpi-val">{doctors.length}</strong>
          </div>
          <span className="rc-pkpi-badge badge-green"><Check size={13} /> Active OPD</span>
        </div>

        <div className="rc-patient-kpi-card card-purple-theme">
          <div className="rc-pkpi-icon-box box-purple">
            <CalendarCheck size={18} />
          </div>
          <div className="rc-pkpi-content">
            <span className="rc-pkpi-label">Available Slots</span>
            <strong className="rc-pkpi-val">
              {visibleSlots.filter((s) => !isBookedSlot(s) && !isTimeOutSlot(s, form.date)).length}
            </strong>
          </div>
          <span className="rc-pkpi-badge badge-purple">Live Booking</span>
        </div>
      </div>

      {message ? <div className="rc-alert">{message}</div> : null}

      <form className="rc-card rc-booking-form glass-panel" onSubmit={openPaymentStep} noValidate>
        <div className="rc-booking-fields">
          <div className="rc-booking-section-title">
            <div className="rc-heading-capsule rc-capsule-cyan">
              <Stethoscope size={16} className="rc-capsule-icon" />
              <span>Consultation Details</span>
            </div>
            <p className="rc-booking-section-subtitle">
              Assign patient, specialist doctor, date and clinical complaints
            </p>
          </div>

          <label>
            <span className="rc-field-label rc-field-label--indigo">
              <User size={13} className="rc-field-icon" />
              <span>Patient</span>
            </span>
            <div className="rc-patient-autocomplete">
              <input
                type="text"
                value={patientSearch || (selectedPatient ? getPatientName(selectedPatient) : "")}
                onChange={(e) => handlePatientSearch(e.target.value)}
                onFocus={openPatientMenu}
                onBlur={() => setTimeout(() => setIsPatientMenuOpen(false), 150)}
                placeholder="Select Patient"
                autoComplete="off"
                role="combobox"
                aria-label="Search patient by name"
                aria-autocomplete="list"
                aria-controls="reception-patient-options"
                aria-expanded={isPatientMenuOpen}
              />
              {isPatientMenuOpen ? (
                <div
                  id="reception-patient-options"
                  className="rc-patient-autocomplete-menu"
                  role="listbox"
                >
                  {matchingPatients.length > 0 ? (
                    matchingPatients.map((patient) => (
                      <button
                        key={getPatientId(patient)}
                        type="button"
                        role="option"
                        aria-selected={String(getPatientId(patient)) === String(form.patientId)}
                        onMouseDown={(event) => event.preventDefault()}
                        onClick={() => selectPatient(patient)}
                      >
                        <strong>{getPatientName(patient) || "Unnamed patient"}</strong>
                        <span>Patient ID: {getPatientId(patient)}</span>
                      </button>
                    ))
                  ) : (
                    <div className="rc-patient-autocomplete-empty">No matching patients found.</div>
                  )}
                </div>
              ) : null}
            </div>
          </label>

          <div className="rc-field-group rc-doctor-field-group">
            <span className="rc-field-label rc-field-label--cyan">
              <Stethoscope size={13} className="rc-field-icon" />
              <span>Doctor</span>
            </span>
            <div className="rc-doctor-selector" ref={doctorDropdownRef}>
              <button
                type="button"
                className={`rc-doc-selector-btn ${isDoctorMenuOpen ? "rc-selector-open" : ""}`}
                onClick={() => setIsDoctorMenuOpen((prev) => !prev)}
                aria-haspopup="listbox"
                aria-expanded={isDoctorMenuOpen}
              >
                {selectedDoctor ? (
                  <div className="rc-doc-selected-content">
                    <div className="rc-doc-preview-avatar">
                      {String(selectedDoctor.name || "DR")
                        .split(" ")
                        .filter(Boolean)
                        .slice(0, 2)
                        .map((p) => p[0])
                        .join("")
                        .toUpperCase() || "DR"}
                    </div>
                    <div className="rc-doc-preview-info">
                      <strong className="rc-doc-name">Dr. {selectedDoctor.name}</strong>
                      <span className="rc-doc-spec">
                        {selectedDoctor.specialization
                          ? getSpecializationDisplayName(selectedDoctor.specialization)
                          : "General Physician"}
                      </span>
                    </div>
                    <span className="rc-doc-preview-fee">
                      Fee: {formatIndianCurrency(consultationFee)}
                    </span>
                  </div>
                ) : (
                  <div className="rc-doc-placeholder">
                    <Stethoscope size={16} className="rc-doc-placeholder-icon" />
                    <span>{doctorLoadMessage || "Select Doctor"}</span>
                  </div>
                )}
                <ChevronDown
                  size={16}
                  className={`rc-doc-dropdown-arrow ${isDoctorMenuOpen ? "is-open" : ""}`}
                />
              </button>

              {/* Hidden native select for form serialization / compatibility */}
              <select
                value={form.doctorId}
                onChange={(e) => setField("doctorId", e.target.value)}
                style={{ display: "none" }}
                tabIndex={-1}
                aria-hidden="true"
              >
                {doctors.length === 0 ? (
                  <option value="">{doctorLoadMessage || "No doctors available"}</option>
                ) : null}
                {doctors.map((d) => (
                  <option key={getDoctorId(d)} value={getDoctorId(d)}>
                    {d.name}
                    {d.specialization ? ` - ${getSpecializationDisplayName(d.specialization)}` : ""}
                  </option>
                ))}
              </select>

              {isDoctorMenuOpen && doctors.length > 0 ? (
                <div className="rc-doctor-dropdown-menu" role="listbox">
                  {doctors.map((doctor) => {
                    const docId = getDoctorId(doctor);
                    const isSelected = String(docId) === String(form.doctorId);
                    const fee = getDoctorFee(doctor);
                    const initials =
                      String(doctor.name || "DR")
                        .split(" ")
                        .filter(Boolean)
                        .slice(0, 2)
                        .map((p) => p[0])
                        .join("")
                        .toUpperCase() || "DR";

                    return (
                      <button
                        key={docId}
                        type="button"
                        role="option"
                        aria-selected={isSelected}
                        className={`rc-doctor-option-item ${isSelected ? "rc-option-selected" : ""}`}
                        onClick={() => {
                          setField("doctorId", docId);
                          setIsDoctorMenuOpen(false);
                        }}
                      >
                        <div className="rc-doctor-option-avatar">{initials}</div>
                        <div className="rc-doctor-option-details">
                          <span className="rc-doctor-option-name">Dr. {doctor.name}</span>
                          <span className="rc-doctor-option-spec">
                            {doctor.specialization
                              ? getSpecializationDisplayName(doctor.specialization)
                              : "General Physician"}
                          </span>
                        </div>
                        <div className="rc-doctor-option-right">
                          <span className="rc-doctor-option-fee">
                            {formatIndianCurrency(fee)}
                          </span>
                          {isSelected ? (
                            <Check size={16} className="rc-doctor-option-check" />
                          ) : null}
                        </div>
                      </button>
                    );
                  })}
                </div>
              ) : null}
            </div>
            {doctorLoadMessage ? (
              <small className="rc-field-message">{doctorLoadMessage}</small>
            ) : null}
          </div>

          <label>
            <span className="rc-field-label rc-field-label--amber">
              <Calendar size={13} className="rc-field-icon" />
              <span>Date</span>
            </span>
            <DatePickerField value={form.date} onChange={(nextValue) => setField("date", nextValue)} />
          </label>

          <label>
            <span className="rc-field-label rc-field-label--purple">
              <Activity size={13} className="rc-field-icon" />
              <span>Chief Complaints</span>
            </span>
            <input
              list="chief-complaint-options"
              value={form.chiefComplaints}
              onChange={(e) => setField("chiefComplaints", e.target.value)}
              placeholder="Select or type complaint"
              autoComplete="off"
              className={fieldErrors.chiefComplaints ? "is-invalid" : ""}
            />
            <datalist id="chief-complaint-options">
              {CHIEF_COMPLAINT_OPTIONS.map((complaint) => (
                <option key={complaint} value={complaint} />
              ))}
            </datalist>
            {fieldErrors.chiefComplaints ? (
              <small className="rc-field-error">
                {fieldErrors.chiefComplaints}
              </small>
            ) : null}
          </label>
        </div>

        <div className="rc-slot-panel">
          <div className="rc-slot-head">
            <div className="rc-slot-head-top">
              <div className="rc-heading-capsule rc-capsule-emerald">
                <CalendarCheck size={16} className="rc-capsule-icon" />
                <span>Consultation Time Slots</span>
              </div>
            </div>
            <div className="rc-slot-legend-group">
              <span className="rc-legend-pill legend-available">Available</span>
              <span className="rc-legend-pill legend-selected"><Check size={13} /> Selected</span>
              <span className="rc-legend-pill legend-booked">Booked</span>
              <span className="rc-legend-pill legend-timeout">Time Out</span>
            </div>
          </div>
          <div className="rc-slots">
            {slotLoading ? (
              <div className="rc-slot-loading">Loading slots...</div>
            ) : visibleSlots.length > 0 ? (
              visibleSlots.map((slot) => {
                const label = parseSlotLabel(slot);
                const slotStart = normalizeSlotStart(label);
                const isBooked = Boolean(isBookedSlot(slot) || bookedSlots.has(slotStart));
                const isSelected = selectedSlot && normalizeSlotStart(selectedSlot) === slotStart;
                const isCompleted = !isBooked && isTimeOutSlot(slot, form.date);
                const buttonClass = [
                  isBooked ? "booked" : isCompleted ? "completed" : "available",
                  isSelected && !isBooked && !isCompleted ? "selected" : "",
                ]
                  .filter(Boolean)
                  .join(" ");

                return (
                  <button
                    type="button"
                    key={`${label}-${slotStart}`}
                    disabled={isBooked || isCompleted}
                    className={`rc-med-slot-btn ${buttonClass}`}
                    aria-pressed={Boolean(isSelected)}
                    onClick={() => {
                      setSelectedSlot(label);
                      setPaymentStep(false);
                      setPendingPayment(null);
                    }}
                  >
                    <div className="rc-slot-time-box">
                      <Clock size={12} className="rc-slot-clock-icon" />
                      <span className="rc-slot-time-text">{label}</span>
                    </div>
                    <span className={`rc-slot-status-pill pill-${isBooked ? "booked" : isSelected ? "selected" : isCompleted ? "timeout" : "available"}`}>
                      {isBooked ? "Booked" : isSelected ? "Locked" : isCompleted ? "Expired" : "Open"}
                    </span>
                  </button>
                );
              })
            ) : (
              <div className="rc-slot-empty">No slots available for this doctor on the selected date.</div>
            )}
          </div>
          <button type="submit" className="rc-confirm rc-booking-submit-btn" disabled={!canCreateBooking}>
            <CheckCircle size={18} /> Confirm Consultation Booking
          </button>
          {paymentStep ? (
            <div className="rc-consult-payment">
              <div className="rc-consult-payment-head">
                <CreditCard size={18} />
                <div>
                  <strong>Consultation Payment</strong>
                  <span>{selectedDoctor?.name || "Doctor"} fee only</span>
                </div>
              </div>
              <div className="rc-payment-row">
                <span>Consultation Fee</span>
                <strong>{formatIndianCurrency(consultationFee)}</strong>
              </div>
              <label>
                <span>Payment Mode</span>
                <select
                  value={paymentMode}
                  disabled={bookingLoading || Boolean(pendingPayment?.appointmentId)}
                  onChange={(e) => setPaymentMode(e.target.value)}
                >
                  <option value="Cashfree">Cashfree (UPI / Card / NetBanking)</option>
                  <option value="UPI">UPI (via Cashfree)</option>
                  <option value="Card">Card (via Cashfree)</option>
                  <option value="Cash">Cash</option>
                </select>
              </label>
              {pendingPayment?.appointmentId ? (
                <div className="rc-payment-row">
                  <span>
                    Appointment #{pendingPayment.appointmentId}
                    {pendingPayment.tokenNumber ? ` (${pendingPayment.tokenNumber})` : ""}
                  </span>
                  <strong>Pending Cashfree Verification</strong>
                </div>
              ) : null}
              <button
                type="button"
                className="rc-confirm"
                onClick={submit}
                disabled={bookingLoading}
              >
                <CreditCard size={16} />{" "}
                {bookingLoading
                  ? "Processing..."
                  : pendingPayment?.appointmentId
                    ? "Complete Cashfree Payment"
                    : "Pay Now"}
              </button>
              {pendingPayment?.appointmentId ? (
                <button
                  type="button"
                  className="rc-receipt-preview-btn"
                  onClick={refreshCashfreePaymentStatus}
                  disabled={bookingLoading}
                >
                  <RefreshCw size={16} /> Refresh Payment Status
                </button>
              ) : null}
            </div>
          ) : null}
          {lastReceipt ? (
            <div className="rc-booking-receipt-actions">
              <div>
                <strong>Booking confirmed</strong>
                <span>{receiptPatientName} with Dr. {receiptDoctorName}</span>
              </div>
              <div className="rc-booking-receipt-buttons">
                <button
                  type="button"
                  className="rc-receipt-preview-btn"
                  onClick={() => setShowReceiptPreview((value) => !value)}
                >
                  <Eye size={16} /> {showReceiptPreview ? "Hide Preview" : "Preview"}
                </button>
                <button type="button" className="rc-receipt-print-btn" onClick={printLastReceipt}>
                  <Printer size={16} /> Print
                </button>
              </div>
            </div>
          ) : null}
          {lastReceipt && showReceiptPreview ? (
            <div className="rc-booking-receipt-preview">
              <div className="rc-receipt-preview-head">
                <strong>Consultation Receipt Preview</strong>
                <span>{formatReceiptDate(receiptDate || new Date())}</span>
              </div>
              <div className="rc-receipt-preview-grid">
                <span>Patient</span>
                <strong>{receiptPatientName}</strong>
                <span>Patient ID</span>
                <strong>{receiptPatientId}</strong>
                <span>Phone</span>
                <strong>{receiptPhone || "-"}</strong>
                <span>Doctor</span>
                <strong>Dr. {receiptDoctorName}</strong>
                <span>Slot</span>
                <strong>{lastReceipt.slot || "-"}</strong>
                <span>Payment</span>
                <strong>{lastReceipt.paymentMode || "-"} - {formatIndianCurrency(lastReceipt.fee)}</strong>
                {lastReceipt.appointment?.transactionId ? (
                  <>
                    <span>Cashfree Payment ID</span>
                    <strong>{lastReceipt.appointment.transactionId}</strong>
                  </>
                ) : null}
                <span>Complaint</span>
                <strong>{lastReceipt.chiefComplaints || "-"}</strong>
              </div>
            </div>
          ) : null}
        </div>
      </form>
    </section>
  );
}

export default ReceptionAppointments;









