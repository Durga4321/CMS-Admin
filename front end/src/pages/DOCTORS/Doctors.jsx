import React, { useEffect, useMemo, useRef, useState } from "react";
import { formatUtcDateIST } from "../../utils/dateTimeFormat";
import "./Doctors.css";
import {
  Eye,
  Search,
  SlidersHorizontal,
  Plus,
  Pencil,
  Trash2,
  X,
  Camera,
  Phone,
  Mail,
} from "lucide-react";
import { useNavigate } from "react-router-dom";
import AuthImage, {
  resolveApiImageUrl,
} from "../../utils/AuthImage";
import { apiUrl } from "../../config/api";
import {
  getApiHeaders,
  getJsonHeaders,
  fetchBranchesForHospital,
  buildBranchOptions,
  getStoredHospitalId,
  recordBelongsToClinicScope,
} from "../../utils/branchApi";
import { useToast } from "../../components/ToastProvider";
import { useAdminModulePermissions } from "../../utils/rolePermissions";
import {
  onlyAlpha,
  onlyIndianMobileValue,
  onlyNumberValue,
  validateAlpha,
  validateGmail,
  validateImageFile,
  validateMobile,
  validateNumeric,
  validateSelected,
  validateText,
} from "../../utils/validation";
import { validateUniqueMobileNumber } from "../../utils/mobileUniqueness";
import { getClinicDisplayName } from "../../utils/clinicDisplay";
import { formatIndianCurrency, formatTitleCase } from "../../utils/format";
import {
  SPECIALIZATION_OPTIONS,
  getExpertiseOptionsForSpecialization,
  getSpecializationDisplayName,
} from "./doctorExpertiseOptions";

const DOCTORS_API_URL =
  apiUrl("Doctor");

const DOCTOR_DELETE_CONFLICT_MESSAGE =
  "This doctor has linked appointments and cannot be deleted. Set the doctor to Inactive instead.";

const getSafeApiErrorMessage = (message, fallbackMessage) => {
  const text = String(message || "").trim();
  if (!text) return fallbackMessage;

  const isAppointmentConstraint =
    /FK_Appointments_Doctors_DoctorId/i.test(text) ||
    (
      /DELETE statement conflicted with the REFERENCE constraint/i.test(text) &&
      /Appointments/i.test(text) &&
      /DoctorId/i.test(text)
    );

  if (isAppointmentConstraint) {
    return DOCTOR_DELETE_CONFLICT_MESSAGE;
  }

  const containsServerInternals =
    /Microsoft\.EntityFrameworkCore|Microsoft\.Data\.SqlClient|SqlException|DbUpdateException|HEADERS\s*=+|stack trace/i.test(
      text
    );

  if (containsServerInternals || text.length > 500) {
    return fallbackMessage;
  }

  return text;
};

const parseDoctorsResponse = (data) => {
  if (Array.isArray(data)) return data;
  if (Array.isArray(data?.data)) return data.data;
  return [];
};

const getDoctorIsActive = (doctor) => {
  if (typeof doctor?.isActive === "boolean") return doctor.isActive;
  if (typeof doctor?.IsActive === "boolean") return doctor.IsActive;
  if (typeof doctor?.isActive === "string") {
    return !["false", "inactive", "0"].includes(doctor.isActive.trim().toLowerCase());
  }
  if (typeof doctor?.IsActive === "string") {
    return !["false", "inactive", "0"].includes(doctor.IsActive.trim().toLowerCase());
  }

  const status = String(doctor?.status || "").trim().toLowerCase();
  if (!status) return true;
  return !["inactive", "disabled", "false", "0"].includes(status);
};

const cleanFormValue = (value) => {
  const text = String(value ?? "").trim();
  return text.toLowerCase() === "string" ? "" : text;
};

const cleanDisplayText = (value) => {
  const text = String(value ?? "").trim();
  return text && text.toLowerCase() !== "string" ? text : "-";
};

const getImageUrl = (entity = {}) => {
  const imageKeys = [
    "imageBase64",
    "ImageBase64",
    "profileImagePath",
    "ProfileImagePath",
    "imageUrl",
    "ImageUrl",
    "image",
    "Image",
    "profileImage",
    "ProfileImage",
    "profileImageUrl",
    "ProfileImageUrl",
    "profilePicture",
    "ProfilePicture",
    "profilePictureUrl",
    "ProfilePictureUrl",
    "profilePhoto",
    "ProfilePhoto",
    "profilePhotoUrl",
    "ProfilePhotoUrl",
    "doctorImage",
    "DoctorImage",
    "doctorImageUrl",
    "DoctorImageUrl",
    "doctorImagePath",
    "DoctorImagePath",
    "doctorPhoto",
    "DoctorPhoto",
    "doctorPhotoUrl",
    "DoctorPhotoUrl",
    "photo",
    "Photo",
    "photoUrl",
    "PhotoUrl",
    "imagePath",
    "ImagePath",
    "filePath",
    "FilePath",
    "path",
    "Path",
    "url",
    "Url",
  ];

  const sources = [entity, entity?.doctor, entity?.Doctor, entity?.data, entity?.Data];
  const candidates = sources.flatMap((source) =>
    source && typeof source === "object"
      ? imageKeys.map((key) => source[key])
      : []
  );

  for (const candidate of candidates) {
    const text = String(candidate ?? "").trim();
    if (!text || text.toLowerCase() === "string") continue;

    if (/^[a-z0-9+/=\r\n]+$/i.test(text) && text.length > 120) {
      return `data:image/jpeg;base64,${text.replace(/\s/g, "")}`;
    }

    return text;
  }

  return "";
};

const getDoctorDateAddedValue = (doctor = {}) =>
  doctor.dateAdded ??
  doctor.createdAt ??
  doctor.createdOn ??
  doctor.createdDate ??
  doctor.addedOn ??
  "";

const formatDateAdded = (value) => {
  if (!value) return "-";
  return formatUtcDateIST(value, cleanDisplayText(value));
};

const getDoctorAvailabilityDateValue = (doctor = {}) =>
  doctor.dateAvailability ??
  doctor.availableDate ??
  doctor.availabilityDate ??
  doctor.dateAvailable ??
  getDoctorDateAddedValue(doctor);

const getDoctorWorkingHours = (doctor = {}) =>
  doctor.workingHours ?? doctor.availableTime ?? doctor.available_time ?? "";

const getDoctorFee = (doctor = {}) =>
  doctor.consultationFee ??
  doctor.ConsultationFee ??
  doctor.fees ??
  doctor.Fees ??
  "";

const formatFeeValue = (value) => {
  const text = String(value ?? "").trim();
  if (!text) return "";

  const numberValue = Number(text);
  return Number.isNaN(numberValue) ? text : numberValue.toFixed(2);
};

const formatPhoneValue = (value) => {
  const digits = String(value ?? "").replace(/\D/g, "");
  if (digits.length === 10) {
    return `${digits.slice(0, 5)} ${digits.slice(5)}`;
  }
  return cleanDisplayText(value);
};

const getDoctorPhone = (doctor = {}) =>
  doctor.phoneNumber ?? doctor.PhoneNumber ?? doctor.phone ?? doctor.Phone ?? "";

const getDoctorAreaOfExpertise = (doctor = {}) =>
  doctor.areaofExpertise ??
  doctor.areaOfExpertise ??
  doctor.AreaofExpertise ??
  doctor.AreaOfExpertise ??
  doctor.area_of_expertise ??
  "";

const getDoctorBranchId = (doctor = {}) =>
  doctor.branchId ?? doctor.BranchId ?? doctor.branchID ?? doctor.BranchID ?? "";

const getBranchAssignmentId = (branch = {}) => {
  if (branch === null || branch === undefined) return 0;
  if (typeof branch !== "object") return Number(branch) || 0;
  return Number(
    branch.id ??
      branch.Id ??
      branch.branchId ??
      branch.BranchId ??
      branch.branchID ??
      branch.BranchID ??
      branch.clinicBranchId ??
      branch.ClinicBranchId ??
      0
  ) || 0;
};

const readBranchAssignmentIds = (data) => {
  if (Array.isArray(data)) {
    return data.map(getBranchAssignmentId).filter((id) => id > 0);
  }

  if (Array.isArray(data?.branchIds)) {
    return data.branchIds.map(getBranchAssignmentId).filter((id) => id > 0);
  }

  if (Array.isArray(data?.Branches)) {
    return data.Branches.map(getBranchAssignmentId).filter((id) => id > 0);
  }

  if (Array.isArray(data?.branches)) {
    return data.branches.map(getBranchAssignmentId).filter((id) => id > 0);
  }

  return [];
};

const readBranchAssignmentObjects = (data) => {
  if (Array.isArray(data)) return data;
  if (Array.isArray(data?.branches)) return data.branches;
  if (Array.isArray(data?.Branches)) return data.Branches;
  if (Array.isArray(data?.data)) return data.data;
  if (Array.isArray(data?.result)) return data.result;
  if (Array.isArray(data?.records)) return data.records;
  return [];
};

const getBranchAssignmentName = (branch = {}) => {
  if (branch === null || branch === undefined) return "";
  if (typeof branch !== "object") return "";
  return String(
    branch.name ??
      branch.Name ??
      branch.branchName ??
      branch.BranchName ??
      branch.branch ??
      branch.Branch ??
      ""
  ).trim();
};

const mergeDoctorBranchAssignments = (doctor = {}, branches = []) => {
  const assignedBranchIds = branches
    .map(getBranchAssignmentId)
    .filter((id) => id > 0);
  const fallbackBranchId = Number(getDoctorBranchId(doctor)) || 0;
  const branchIds = Array.from(
    new Set([
      ...assignedBranchIds,
      ...(assignedBranchIds.length ? [] : fallbackBranchId ? [fallbackBranchId] : []),
    ])
  );
  const branchObjects = branches
    .map((branch) => ({
      id: getBranchAssignmentId(branch),
      branchId: getBranchAssignmentId(branch),
      name: getBranchAssignmentName(branch),
      branchName: getBranchAssignmentName(branch),
    }))
    .filter((branch) => branch.id || branch.name);

  return {
    ...doctor,
    branchIds: branchIds.map(String),
    BranchIds: branchIds,
    branches: branchObjects.length ? branchObjects : doctor.branches,
    Branches: branchObjects.length ? branchObjects : doctor.Branches,
  };
};

const getDoctorBranchName = (doctor = {}, branchNameById = {}) => {
  const branchIds = Array.isArray(doctor.branchIds)
    ? doctor.branchIds.map((id) => String(id || "")).filter(Boolean)
    : [];

  if (branchIds.length > 0) {
    const names = branchIds
      .map((branchId) => branchNameById[String(branchId)] || String(branchId))
      .filter((name) => String(name || "").trim() !== "");
    if (names.length > 0) {
      return names.join(", ");
    }
  }

  // If the API returned full branch objects, prefer those
  const branchObjects = Array.isArray(doctor.branches)
    ? doctor.branches
    : Array.isArray(doctor.Branches)
    ? doctor.Branches
    : [];

  if (branchObjects.length > 0) {
    const names = branchObjects
      .map((b) => {
        if (!b) return "";
        return (
          b.name ?? b.Name ?? b.branchName ?? b.BranchName ??
          (typeof b === "string" ? b : "")
        );
      })
      .filter((n) => String(n || "").trim() !== "");

    if (names.length > 0) return names.join(", ");
  }

  return (
    doctor.branchName ??
    doctor.BranchName ??
    doctor.branch?.name ??
    doctor.branch?.branchName ??
    branchNameById[String(getDoctorBranchId(doctor) || "")] ??
    ""
  );
};

const getInitialEditForm = (doctor = {}) => ({
  branchIds: Array.isArray(doctor.branchIds)
    ? doctor.branchIds.map((id) => String(id || "")).filter(Boolean)
    : doctor.branchId || doctor.BranchId || doctor.branchID || doctor.BranchID
      ? [String(doctor.branchId ?? doctor.BranchId ?? doctor.branchID ?? doctor.BranchID)]
      : [],
  name: formatTitleCase(cleanFormValue(doctor.name)),
  specialization: cleanFormValue(doctor.specialization),
  areaofExpertise: cleanFormValue(getDoctorAreaOfExpertise(doctor)),
  experience:
    doctor.experience !== undefined && doctor.experience !== null
      ? String(doctor.experience)
      : "",
  fees:
    getDoctorFee(doctor) !== undefined && getDoctorFee(doctor) !== null
      ? String(getDoctorFee(doctor))
      : "",
  email: cleanFormValue(doctor.email),
  phone: cleanFormValue(getDoctorPhone(doctor)),
  isActive: getDoctorIsActive(doctor),
});

const getEmptyEditErrors = () => ({});

const formatValidationMessage = (message) => {
  return String(message || "")
    .replace(/^The\s+/i, "")
    .replace(/\s+field\s+is\s+required\.?$/i, " is required.")
    .trim();
};

const getErrorKey = (key) => {
  const normalized = String(key || "")
    .split(".")
    .pop()
    .toLowerCase();

  const map = {
    branchid: "branchIds",
    branchids: "branchIds",
    name: "name",
    specialization: "specialization",
    experience: "experience",
    fees: "fees",
    email: "email",
    phone: "phone",
    password: "password",
    isactive: "isActive",
    image: "image",
  };

  return map[normalized] || "form";
};

const getValidationMessages = (data) => {
  if (!data?.errors || typeof data.errors !== "object") {
    return [];
  }

  return Object.entries(data.errors)
    .flatMap(([key, messages]) => {
      const values = Array.isArray(messages) ? messages : [messages];
      return values
        .filter(Boolean)
        .map((message) => `${key}: ${formatValidationMessage(message)}`);
    })
    .filter(Boolean);
};

const validateEditForm = (form) => {
  const errors = getEmptyEditErrors();
  errors.branchIds = Array.isArray(form.branchIds) && form.branchIds.length > 0
    ? ""
    : "Select at least one branch.";
  errors.name = validateAlpha(form.name, "Name");
  errors.specialization = validateText(form.specialization, "Specialization");
  errors.areaofExpertise = validateText(form.areaofExpertise, "Area of expertise");
  errors.experience = validateNumeric(form.experience, "Experience", {
    integer: true,
    max: 99,
  });
  errors.fees = validateNumeric(form.fees, "Consultation fee");
  errors.email = validateGmail(form.email, 'Email', { strict: false });
  errors.phone = validateMobile(form.phone, "Phone");
  errors.isActive = validateSelected(String(form.isActive), "a status");

  Object.keys(errors).forEach((key) => {
    if (!errors[key]) delete errors[key];
  });

  return errors;
};



const buildDoctorUpdateBody = ({
  doctor = {},
  form = {},
  isActive,
}) => {
  const nextIsActive =
    typeof isActive === "boolean"
      ? isActive
      : typeof form.isActive === "boolean"
        ? form.isActive
        : getDoctorIsActive(doctor);

  const branchIds = Array.isArray(form.branchIds)
    ? form.branchIds.map((id) => String(id || "")).filter(Boolean)
    : form.branchId || doctor.branchId || doctor.BranchId || doctor.branchID || doctor.BranchID
      ? [String(form.branchIds || form.branchId || doctor.branchId || doctor.BranchId || doctor.branchID || doctor.BranchID)]
      : [];

  const body = {
    name: formatTitleCase(cleanFormValue(form.name ?? doctor.name)),
    specialization: cleanFormValue(form.specialization ?? doctor.specialization),
    areaofExpertise: cleanFormValue(
      form.areaofExpertise ?? getDoctorAreaOfExpertise(doctor)
    ),
    experience: String(Number(form.experience ?? doctor.experience ?? 0) || 0),
    qualification: cleanFormValue(form.qualification ?? doctor.qualification),
    consultationFee: Number(form.fees ?? getDoctorFee(doctor) ?? 0) || 0,
    email: cleanFormValue(form.email ?? doctor.email),
    phoneNumber: cleanFormValue(form.phone ?? getDoctorPhone(doctor)),
    branchIds,
    branchId: branchIds[0] || getDoctorBranchId(doctor),
    isActive: nextIsActive,
  };

  const hospitalId = localStorage.getItem("hospitalId") || "";
  const clinicName = getClinicDisplayName({ ...doctor, hospitalId }, "");
  if (hospitalId) {
    body.hospitalId = Number(hospitalId) || hospitalId;
    body.clinicId = Number(hospitalId) || hospitalId;
  }
  if (clinicName) {
    body.hospitalName = clinicName;
    body.clinicName = clinicName;
  }

  return body;
};

const formatDirectorySchedule = (doctor) => {
  const schedule = doctor.directorySchedule;
  if (!schedule || schedule.exists === false) return getDoctorWorkingHours(doctor) || 'No recurring schedule set';
  const week = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
  const rawDays = Array.isArray(schedule.days) ? schedule.days : String(schedule.days || '').split(',');
  const days = week.filter(day => rawDays.some(value => String(value).trim().toLowerCase() === day.toLowerCase()));
  const groups = [];
  for (const day of days) {
    const last = groups[groups.length - 1];
    if (last && week.indexOf(day) === week.indexOf(last[last.length - 1]) + 1) last.push(day);
    else groups.push([day]);
  }
  const dash = ' \u2013 ';
  const dayLabel = groups.map(group => group.length > 1 ? group[0] + dash + group[group.length - 1] : group[0]).join(', ');
  const formatTime = value => {
    const match = String(value || '').trim().match(/^(\d{1,2}):(\d{2})(?::\d{2})?\s*(AM|PM)?$/i);
    if (!match) return String(value || '');
    let hour = Number(match[1]);
    if (match[3]) hour = hour % 12 + (match[3].toUpperCase() === 'PM' ? 12 : 0);
    return String(hour).padStart(2, '0') + ':' + match[2];
  };
  const start = formatTime(schedule.workStart);
  const end = formatTime(schedule.workEnd);
  const hours = start && end ? '(' + start + dash + end + ')' : start || end;
  return [dayLabel, hours].filter(Boolean).join(' ') || 'No working hours set';
};

function Doctors() {
  const navigate = useNavigate();
  const toast = useToast();
  const { canCreate, canEdit, canDelete } = useAdminModulePermissions("Doctors");
  const hospitalId = getStoredHospitalId();
  const clinicName = getClinicDisplayName({
    hospitalName: localStorage.getItem("hospitalName"),
    clinicName: localStorage.getItem("clinicName"),
    hospitalId,
  }, "Clinic");
  const editImageInputRef = useRef(null);
  const [searchText, setSearchText] = useState("");
  const [specializationFilter, setSpecializationFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [experienceFilter, setExperienceFilter] = useState("");
  const [sortConfig] = useState({
    key: "dateAdded",
    direction: "desc",
  });
  const [doctors, setDoctors] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  const [editingDoctor, setEditingDoctor] = useState(null);
  const [editForm, setEditForm] = useState(getInitialEditForm());
  const [editImageFile, setEditImageFile] = useState(null);
  const [editImagePreview, setEditImagePreview] = useState("");
  const [removeEditImage, setRemoveEditImage] = useState(false);
  const [savingEdit, setSavingEdit] = useState(false);
  const [editError, setEditError] = useState("");
  const [editFieldErrors, setEditFieldErrors] =
    useState(getEmptyEditErrors());

  const [toggleLoadingId, setToggleLoadingId] = useState(null);
  const [deleteLoadingId, setDeleteLoadingId] = useState(null);
  const [branchOptions, setBranchOptions] = useState([]);
  const [, setLoadingBranches] = useState(true);

  const branchNameById = useMemo(
    () =>
      branchOptions.reduce((lookup, branch) => {
        lookup[String(branch.id)] = branch.name;
        return lookup;
      }, {}),
    [branchOptions]
  );
  const scopedBranchIds = useMemo(
    () => branchOptions.map((branch) => branch.id),
    [branchOptions]
  );

  const editExpertiseOptions = useMemo(
    () => getExpertiseOptionsForSpecialization(editForm.specialization),
    [editForm.specialization]
  );

  const openAddDoctor = () => {
    if (!canCreate) {
      toast.error("You do not have permission to create doctors.");
      return;
    }
    navigate("/doctors/add");
  };

  const fetchDoctorBranchAssignments = async (doctorId) => {
    if (!doctorId) return [];
    const response = await fetch(apiUrl(`Doctor/${encodeURIComponent(doctorId)}/branches`), {
      headers: getApiHeaders(),
    });
    if (!response.ok) return [];
    const data = await response.json().catch(() => []);
    return readBranchAssignmentObjects(data);
  };

  const fetchDoctors = async () => {
    setLoading(true);
    setError("");

    try {
      const response = await fetch(DOCTORS_API_URL, {
        headers: getApiHeaders(),
      });

      if (!response.ok) {
        throw new Error("Unable to load doctors right now.");
      }

      const data = await response.json();
      const doctorRows = parseDoctorsResponse(data);
      const enrichedDoctors = await Promise.all(
        doctorRows.map(async (doctor) => {
          const doctorId = doctor.id ?? doctor.Id ?? doctor.doctorId ?? doctor.DoctorId;
          const branches = await fetchDoctorBranchAssignments(doctorId).catch(() => []);
          let enriched = mergeDoctorBranchAssignments({ ...doctor, id: doctorId }, branches);
          if (!getImageUrl(enriched)) {
            try {
              const detailResponse = await fetch(apiUrl(`Doctor/${encodeURIComponent(doctorId)}`), { headers: getApiHeaders() });
              if (detailResponse.ok) {
                const detail = await detailResponse.json();
                enriched = { ...enriched, ...((detail.data || detail.doctor || detail)), id: doctorId, branches: enriched.branches, branchIds: enriched.branchIds };
              }
            } catch { /* Keep the list record when details are unavailable. */ }
          }
          const branchId = enriched.branchIds?.[0] || getDoctorBranchId(enriched);
          try {
            const query = branchId ? `?branchId=${encodeURIComponent(branchId)}` : "";
            const scheduleResponse = await fetch(apiUrl(`Schedule/doctor/${encodeURIComponent(doctorId)}${query}`), { headers: getApiHeaders() });
            if (scheduleResponse.ok) {
              const data = await scheduleResponse.json();
              enriched.directorySchedule = data.data || data;
            }
            const date = new Date();
            const today = `${date.getFullYear()}-${String(date.getMonth()+1).padStart(2,'0')}-${String(date.getDate()).padStart(2,'0')}`;
            const slotsResponse = await fetch(apiUrl(`Schedule/day-slots?doctorId=${encodeURIComponent(doctorId)}&date=${today}${branchId ? '&branchId=' + encodeURIComponent(branchId) : ''}`), { headers: getApiHeaders() });
            if (slotsResponse.ok) {
              const data = await slotsResponse.json();
              const slots = Array.isArray(data) ? data : data.slots || data.data;
              if (Array.isArray(slots)) enriched.directoryAvailable = slots.some(slot => slot.isBooked !== true && slot.IsBooked !== true && slot.isAvailable !== false && slot.available !== false);
            } else if (slotsResponse.status === 404) enriched.directoryAvailable = false;
          } catch { /* Availability remains unknown if scheduling is unreachable. */ }
          return enriched;
        })
      );
      setDoctors(enrichedDoctors);

    } catch (fetchError) {
      setError(fetchError.message || "Unable to load doctors right now.");
    } finally {
      setLoading(false);
    }
  };

  const parseErrorMessage = async (response, fallbackMessage) => {
    try {
      const text = await response.text();
      if (!text) return fallbackMessage;

      try {
        const errorBody = JSON.parse(text);
        const validationMessages = getValidationMessages(errorBody);
        return getSafeApiErrorMessage(
          errorBody?.message ||
          validationMessages.join(" ") ||
          errorBody?.title ||
          text,
          fallbackMessage
        );
      } catch {
        return getSafeApiErrorMessage(text, fallbackMessage);
      }
    } catch {
      return fallbackMessage;
    }
  };

  const parseEditError = async (response) => {
    const fallbackMessage = "Unable to update doctor right now.";

    try {
      const text = await response.text();
      if (!text) {
        return {
          message: fallbackMessage,
          fieldErrors: getEmptyEditErrors(),
        };
      }

      let data = null;
      try {
        data = JSON.parse(text);
      } catch {
        return {
          message: text,
          fieldErrors: getEmptyEditErrors(),
        };
      }

      const fieldErrors = getEmptyEditErrors();

      if (data?.errors && typeof data.errors === "object") {
        Object.entries(data.errors).forEach(([key, messages]) => {
          const errorKey = getErrorKey(key);
          const value = Array.isArray(messages)
            ? messages[0]
            : messages;

          fieldErrors[errorKey] = formatValidationMessage(value);
        });
      }

      return {
        message:
          data?.message ||
          getValidationMessages(data).join(" ") ||
          data?.title ||
          fallbackMessage,
        fieldErrors,
      };
    } catch {
      return {
        message: fallbackMessage,
        fieldErrors: getEmptyEditErrors(),
      };
    }
  };

  const buildDoctorUpdateFormData = (requestBody, { removeImage = false } = {}) => {
    const formData = new FormData();

    const fieldMap = {
      BranchId: requestBody.branchId,
      Name: requestBody.name,
      Specialization: requestBody.specialization,
      Experience: requestBody.experience,
      Qualification: requestBody.qualification,
      ConsultationFee: requestBody.consultationFee,
      Fees: requestBody.consultationFee,
      AreaofExpertise: requestBody.areaofExpertise,
      AreaOfExpertise: requestBody.areaofExpertise,
      Email: requestBody.email,
      PhoneNumber: requestBody.phoneNumber,
      Phone: requestBody.phoneNumber,
      IsActive: requestBody.isActive,
    };

    Object.entries(fieldMap).forEach(([key, value]) => {
      if (value !== undefined && value !== null && value !== "") {
        formData.append(key, String(value));
      }
    });

    if (removeImage) {
      formData.append("RemoveImage", "true");
      formData.append("RemoveProfileImage", "true");
      formData.append("ImageUrl", "");
    }

    return formData;
  };

  const updateDoctorStatus = async (doctor, nextIsActive) => {
    const requestBody = buildDoctorUpdateBody({
      doctor,
      isActive: nextIsActive,
    });

    const response = await fetch(`${DOCTORS_API_URL}/${doctor.id}`, {
      method: "PUT",
      headers: getApiHeaders(),
      body: buildDoctorUpdateFormData(requestBody),
    });

    if (response.ok) return;

    const firstError = await parseErrorMessage(
      response,
      "Unable to toggle doctor status right now."
    );

    const params = new URLSearchParams();
    const paramMap = {
      BranchId: requestBody.branchId,
      Name: requestBody.name,
      Specialization: requestBody.specialization,
      Experience: requestBody.experience,
      Qualification: requestBody.qualification,
      ConsultationFee: requestBody.consultationFee,
      Fees: requestBody.consultationFee,
      AreaofExpertise: requestBody.areaofExpertise,
      AreaOfExpertise: requestBody.areaofExpertise,
      IsActive: String(requestBody.isActive),
      PhoneNumber: requestBody.phoneNumber,
      Phone: requestBody.phoneNumber,
      Email: requestBody.email,
    };

    Object.entries(paramMap).forEach(([key, value]) => {
      if (value !== undefined && value !== null && value !== "") {
        params.set(key, String(value));
      }
    });

    const fallbackResponse = await fetch(`${DOCTORS_API_URL}/${doctor.id}?${params.toString()}`, {
      method: "PUT",
      headers: getApiHeaders(),
      body: buildDoctorUpdateFormData(requestBody),
    });

    if (!fallbackResponse.ok) {
      throw new Error(
        await parseErrorMessage(fallbackResponse, firstError)
      );
    }
  };

  useEffect(() => {
    fetchDoctors();
  }, []);

  useEffect(() => {
    let active = true;

    const loadBranches = async () => {
      setLoadingBranches(true);

      try {
        const branches = await fetchBranchesForHospital(hospitalId, clinicName);
        if (!active) return;

        const options = buildBranchOptions(branches);
        setBranchOptions(options);
      } catch {
        if (active) {
          setBranchOptions([]);
        }
      } finally {
        if (active) setLoadingBranches(false);
      }
    };

    loadBranches();

    return () => {
      active = false;
    };
  }, [hospitalId, clinicName]);

  useEffect(() => {
    return () => {
      if (editImagePreview.startsWith("blob:")) {
        URL.revokeObjectURL(editImagePreview);
      }
    };
  }, [editImagePreview]);

  const filteredDoctors = useMemo(() => {
    const value = searchText.trim().toLowerCase();
    const scopedDoctors = doctors.filter((doctor) =>
      recordBelongsToClinicScope(doctor, {
        hospitalId,
        clinicName,
        branchIds: scopedBranchIds,
      })
    );
    const filtered = scopedDoctors.filter((doctor) => {
      const matchesSearch =
        !value ||
        [
          doctor.name,
          doctor.specialization,
          getDoctorAreaOfExpertise(doctor),
          doctor.email,
        ]
          .filter(Boolean)
          .some((field) => String(field).toLowerCase().includes(value));

      const matchesSpecialization =
        !specializationFilter ||
        String(doctor.specialization || "") === specializationFilter;
      const matchesStatus =
        !statusFilter ||
        (statusFilter === "active"
          ? getDoctorIsActive(doctor)
          : !getDoctorIsActive(doctor));
      const experience = Number(doctor.experience ?? 0);
      const matchesExperience =
        !experienceFilter ||
        (experienceFilter === "0-5" && experience <= 5) ||
        (experienceFilter === "6-10" && experience >= 6 && experience <= 10) ||
        (experienceFilter === "11+" && experience >= 11);

      return (
        matchesSearch &&
        matchesSpecialization &&
        matchesStatus &&
        matchesExperience
      );
    });

    const directionFactor = sortConfig.direction === "asc" ? 1 : -1;
    return [...filtered].sort((a, b) => {
      let first = "";
      let second = "";

      if (sortConfig.key === "dateAdded") {
        first = new Date(getDoctorDateAddedValue(a)).getTime() || 0;
        second = new Date(getDoctorDateAddedValue(b)).getTime() || 0;
      } else if (sortConfig.key === "experience") {
        first = Number(a.experience ?? 0);
        second = Number(b.experience ?? 0);
      } else if (sortConfig.key === "fee") {
        first = Number(getDoctorFee(a) ?? 0);
        second = Number(getDoctorFee(b) ?? 0);
      } else if (sortConfig.key === "status") {
        first = getDoctorIsActive(a) ? 1 : 0;
        second = getDoctorIsActive(b) ? 1 : 0;
      } else {
        first = String(a[sortConfig.key] ?? "").toLowerCase();
        second = String(b[sortConfig.key] ?? "").toLowerCase();
      }

      if (first < second) return -1 * directionFactor;
      if (first > second) return 1 * directionFactor;
      return 0;
    });
  }, [
    doctors,
    hospitalId,
    clinicName,
    scopedBranchIds,
    searchText,
    specializationFilter,
    statusFilter,
    experienceFilter,
    sortConfig,
  ]);

  const visibleDoctors = filteredDoctors;

  const specializationOptions = useMemo(
    () =>
      [
        ...new Set(
          doctors
            .map((doctor) => doctor.specialization)
            .filter((specialization) =>
              SPECIALIZATION_OPTIONS.some(
                (option) =>
                  option.toLowerCase() ===
                  String(specialization || "").trim().toLowerCase()
              )
            )
        ),
      ]
        .sort((a, b) => String(a).localeCompare(String(b))),
    [doctors]
  );




  const editInitial = useMemo(() => {
    return (editForm.name.trim()[0] || "D").toUpperCase();
  }, [editForm.name]);

  // const handleDoctorImageError = (doctorId) => {
  //   if (doctorId === undefined || doctorId === null) return;
  //   setBrokenImageIds((previous) => ({
  //     ...previous,
  //     [String(doctorId)]: true,
  //   }));
  // };

  const openEditDoctor = (doctor) => {
    if (!canEdit) {
      toast.error("You do not have permission to edit doctors.");
      return;
    }
    if (!doctor?.id) return;
    if (editImagePreview.startsWith("blob:")) {
      URL.revokeObjectURL(editImagePreview);
    }

    setEditingDoctor(doctor);
    setEditForm(getInitialEditForm(doctor));
    setEditImageFile(null);
    setRemoveEditImage(false);
    setEditImagePreview(
      resolveApiImageUrl(
        getImageUrl(doctor)
      )
    );
    setEditError("");
    setEditFieldErrors(getEmptyEditErrors());
  };

  const closeEditDoctor = () => {
    if (editImagePreview.startsWith("blob:")) {
      URL.revokeObjectURL(editImagePreview);
    }

    setEditingDoctor(null);
    setEditForm(getInitialEditForm());
    setEditImageFile(null);
    setRemoveEditImage(false);
    setEditImagePreview("");
    setEditError("");
    setEditFieldErrors(getEmptyEditErrors());
    setSavingEdit(false);
  };

  const handleEditFieldChange = (event) => {
    const { name } = event.target;
    let nextValue = event.target.value;

    if (name === "name") {
      nextValue = formatTitleCase(onlyAlpha(nextValue));
    }

    if (name === "phone") {
      nextValue = onlyIndianMobileValue(nextValue);
    }

    if (["experience", "fees"].includes(name)) {
      nextValue = onlyNumberValue(nextValue);
      if (name === "experience") {
        nextValue = nextValue.slice(0, 2);
      }
    }

    setEditForm((previous) => {
      const nextForm = {
        ...previous,
        [name]: name === "isActive" ? nextValue === "true" : nextValue,
      };

      if (name === "specialization") {
        const nextExpertiseOptions = getExpertiseOptionsForSpecialization(nextValue);
        nextForm.areaofExpertise = nextExpertiseOptions.includes(previous.areaofExpertise)
          ? previous.areaofExpertise
          : "";
      }

      return nextForm;
    });

    setEditFieldErrors((previous) => ({
      ...previous,
      [name]: "",
      form: "",
    }));
    setEditError("");
  };

  const handleEditFeeBlur = () => {
    setEditForm((previous) => ({
      ...previous,
      fees: formatFeeValue(previous.fees),
    }));
  };

  const handleEditImageChange = (event) => {
    const nextFile = event.target.files?.[0];
    if (!nextFile) return;

    const imageError = validateImageFile(nextFile);
    if (imageError) {
      setEditFieldErrors((previous) => ({
        ...previous,
        image: imageError,
        form: "",
      }));
      setEditError("");
      toast.error(imageError);
      return;
    }

    if (editImagePreview.startsWith("blob:")) {
      URL.revokeObjectURL(editImagePreview);
    }

    setEditImageFile(nextFile);
    setRemoveEditImage(false);
    setEditImagePreview(URL.createObjectURL(nextFile));
    setEditFieldErrors((previous) => ({
      ...previous,
      image: "",
      form: "",
    }));
  };

  const handleRemoveEditImage = () => {
    if (editImagePreview.startsWith("blob:")) {
      URL.revokeObjectURL(editImagePreview);
    }

    setEditImageFile(null);
    setEditImagePreview("");
    setRemoveEditImage(true);
    if (editImageInputRef.current) {
      editImageInputRef.current.value = "";
    }
    setEditFieldErrors((previous) => ({
      ...previous,
      image: "",
      form: "",
    }));
  };

  const handleEditBranchCheckboxChange = (event) => {
    const branchId = String(event.target.value);
    setEditForm((previous) => {
      const nextBranchIds = previous.branchIds.includes(branchId)
        ? previous.branchIds.filter((id) => id !== branchId)
        : [...previous.branchIds, branchId];

      return {
        ...previous,
        branchIds: nextBranchIds,
      };
    });
    setEditFieldErrors((previous) => ({ ...previous, branchIds: "" }));
  };

  const handleSaveEditDoctor = async (event) => {
    event.preventDefault();

    if (!canEdit) {
      toast.error("You do not have permission to edit doctors.");
      return;
    }
    if (!editingDoctor?.id) return;
    const validationErrors = {
      ...validateEditForm(editForm),
      image: validateImageFile(editImageFile),
    };
    Object.keys(validationErrors).forEach((key) => {
      if (!validationErrors[key]) delete validationErrors[key];
    });
    if (Object.keys(validationErrors).length > 0) {
      setEditFieldErrors(validationErrors);
      setEditError("Please fix the highlighted fields.");
      toast.error("Please fix the highlighted fields.");
      return;
    }

    setSavingEdit(true);
    setEditError("");
    setEditFieldErrors(getEmptyEditErrors());

    const requestBody = buildDoctorUpdateBody({
      doctor: editingDoctor,
      form: editForm,
    });
    const duplicateMobileMessage = await validateUniqueMobileNumber(requestBody.phoneNumber, {
      current: { id: editingDoctor.id, source: "Doctor" },
      originalMobileNumber: getDoctorPhone(editingDoctor),
      localRecords: doctors,
      localSource: "Doctor",
    });
    if (duplicateMobileMessage) {
      setEditFieldErrors((current) => ({ ...current, phone: duplicateMobileMessage }));
      setEditError(duplicateMobileMessage);
      toast.error(duplicateMobileMessage);
      setSavingEdit(false);
      return;
    }

    // Always use multipart/form-data + query params (per PUT /api/Doctor/{id} spec)
    const params = new URLSearchParams();
    const paramMap = {
      BranchId: requestBody.branchId,
      Name: requestBody.name,
      Specialization: requestBody.specialization,
      Experience: requestBody.experience,
      Qualification: requestBody.qualification,
      ConsultationFee: requestBody.consultationFee,
      Fees: requestBody.consultationFee,
      AreaofExpertise: requestBody.areaofExpertise,
      AreaOfExpertise: requestBody.areaofExpertise,
      IsActive: String(requestBody.isActive),
      PhoneNumber: requestBody.phoneNumber,
      Phone: requestBody.phoneNumber,
      Email: requestBody.email,
    };
    Object.entries(paramMap).forEach(([key, value]) => {
      if (value !== undefined && value !== null && value !== "") {
        params.set(key, String(value));
      }
    });
    const formData = buildDoctorUpdateFormData(requestBody, {
      removeImage: removeEditImage,
    });
    if (editImageFile) {
      // Backends in use expose different DTO property names; submit the same
      // selected image under each supported name so it is retained on update.
      formData.append("Image", editImageFile, editImageFile.name);
      formData.append("ProfileImage", editImageFile, editImageFile.name);
      formData.append("ProfilePicture", editImageFile, editImageFile.name);
    }
    if (removeEditImage) {
      params.set("RemoveImage", "true");
      params.set("RemoveProfileImage", "true");
    }

    try {
      const url = `${DOCTORS_API_URL}/${editingDoctor.id}?${params.toString()}`;
      const response = await fetch(url, {
        method: "PUT",
        headers: getApiHeaders(),
        body: formData,
      });

      if (!response.ok) {
        const apiError = await parseEditError(response);
        setEditFieldErrors(apiError.fieldErrors);
        throw new Error(apiError.message);
      }

      if (Array.isArray(requestBody.branchIds) && requestBody.branchIds.length > 0) {
        const payloadBranchIds = requestBody.branchIds
          .map((id) => Number(id) || 0)
          .filter((id) => id > 0);

        const assignResponse = await fetch(
          apiUrl(`Doctor/${encodeURIComponent(editingDoctor.id)}/branches`),
          {
            method: "PUT",
            headers: getJsonHeaders(),
            body: JSON.stringify({ branchIds: payloadBranchIds }),
          }
        );

        if (!assignResponse.ok) {
          throw new Error(await parseErrorMessage(assignResponse));
        }

        const assignResult = await assignResponse.clone().json().catch(() => null);
        const assignedBranches = readBranchAssignmentObjects(assignResult);
        const assignedBranchIds =
          readBranchAssignmentIds(assignResult).length > 0
            ? readBranchAssignmentIds(assignResult)
            : payloadBranchIds;
        const branchObjects =
          assignedBranches.length > 0
            ? assignedBranches
            : assignedBranchIds.map((id) => ({
                branchId: id,
                branchName: branchNameById[String(id)] || String(id),
              }));
        const nextBranchDoctor = mergeDoctorBranchAssignments(
          { ...editingDoctor, branchIds: assignedBranchIds.map(String) },
          branchObjects
        );
        setEditingDoctor(nextBranchDoctor);
        setEditForm((previous) => ({
          ...previous,
          branchIds: assignedBranchIds.map(String),
        }));
        setDoctors((previous) =>
          previous.map((doctor) =>
            String(doctor.id ?? doctor.Id ?? doctor.doctorId ?? doctor.DoctorId) === String(editingDoctor.id)
              ? mergeDoctorBranchAssignments({ ...doctor, branchIds: assignedBranchIds.map(String) }, branchObjects)
              : doctor
          )
        );

        // Verify server persisted the branch assignments
        try {
          const verifyResp = await fetch(
            apiUrl(`Doctor/${encodeURIComponent(editingDoctor.id)}/branches`),
            {
            headers: getApiHeaders(),
            }
          );
          if (verifyResp.ok) {
            const serverBranches = await verifyResp.json().catch(() => null);
            const serverBranchIds = readBranchAssignmentIds(serverBranches);

            const missing = payloadBranchIds.filter((id) => !serverBranchIds.includes(id));
            if (missing.length > 0) {
              throw new Error(
                `Branch assignment incomplete. Server saved branches: ${serverBranchIds.join(", ")}`
              );
            }
          }
        } catch (verifyError) {
          throw new Error(verifyError.message || "Branch verification failed after update.");
        }
      }

      await fetchDoctors();
      toast.success("Doctor updated successfully");
      closeEditDoctor();
    } catch (updateError) {
      const message = updateError.message || "Unable to update doctor right now.";
      setEditError(message);
      toast.error(message);
    } finally {
      setSavingEdit(false);
    }
  };

  const handleToggleDoctorStatus = async (doctor) => {
    if (!canEdit) {
      toast.error("You do not have permission to edit doctors.");
      return;
    }
    if (!doctor?.id) return;
    const nextIsActive = !getDoctorIsActive(doctor);

    setToggleLoadingId(doctor.id);
    setError("");

    try {
      await updateDoctorStatus(doctor, nextIsActive);

      setDoctors((previousDoctors) =>
        previousDoctors.map((item) =>
          String(item.id) === String(doctor.id)
            ? {
              ...item,
              isActive: nextIsActive,
              IsActive: nextIsActive,
              status: nextIsActive ? "Active" : "Inactive",
            }
            : item
        )
      );
      fetchDoctors();
      toast.success(nextIsActive ? "Doctor activated successfully" : "Doctor disabled successfully");
    } catch (toggleError) {
      const message =
        toggleError.message || "Unable to toggle doctor status right now.";
      setError(message);
      toast.error(message);
    } finally {
      setToggleLoadingId(null);
    }
  };

  const handleDeleteDoctor = async (doctorId) => {
    if (!canDelete) {
      toast.error("You do not have permission to delete doctors.");
      return;
    }
    if (!doctorId) return;
    const shouldDelete = window.confirm("Are you sure you want to delete this doctor?");
    if (!shouldDelete) return;

    setDeleteLoadingId(doctorId);
    setError("");

    try {
      const response = await fetch(`${DOCTORS_API_URL}/${doctorId}`, {
        method: "DELETE",
        headers: {
          "ngrok-skip-browser-warning": "true",
        },
      });

      if (!response.ok) {
        const message = await parseErrorMessage(
          response,
          "Unable to delete doctor right now."
        );
        throw new Error(message);
      }

      setDoctors((previousDoctors) =>
        previousDoctors.filter((doctor) => doctor.id !== doctorId)
      );
      toast.success("Doctor deleted successfully");
    } catch (deleteError) {
      const message = deleteError.message || "Unable to delete doctor right now.";
      setError(message);
      toast.error(message);
    } finally {
      setDeleteLoadingId(null);
    }
  };

  return (
    <div className="doctors-page">
      <div className="doctors-page-header" data-page-header>
        <div>
          <h2>Doctors</h2>
          <p>
            {loading
              ? "Loading doctors..."
              : `Total Doctors: ${filteredDoctors.length}`}
          </p>
        </div>
        <div className="admin-heading-search doctors-search-bar">
          <Search size={16} />
          <input
            aria-label="Search doctors"
            value={searchText}
            onChange={(event) => setSearchText(event.target.value)}
            placeholder="Search by name, specialty, email..."
          />
        </div>

      <div className="doctors-toolbar">
        

        <select
          value={statusFilter}
          onChange={(event) => setStatusFilter(event.target.value)}
          aria-label="Filter by status"
        >
          <option value="">All Status</option>
          <option value="active">Active</option>
          <option value="inactive">Inactive</option>
        </select>
        <details className="doctor-extra-filters">
          <summary aria-label="More doctor filters" title="Filter by experience"><SlidersHorizontal size={16} /></summary>
          <div><label>Experience        <select
          value={experienceFilter}
          onChange={(event) => setExperienceFilter(event.target.value)}
          aria-label="Filter by experience"
        >
          <option value="">All Experience</option>
          <option value="0-5">0-5 years</option>
          <option value="6-10">6-10 years</option>
          <option value="11+">11+ years</option>
        </select></label></div>
        </details>
        <button type="button" className="doctors-btn doctors-btn-primary doctor-add-button" onClick={openAddDoctor} disabled={!canCreate}><Plus size={15} /> Add New Doctor</button>
      </div>
      </div>

      {/* <div className="doctors-clinic-card">
        <div>
          <span>Clinic</span>
          <strong>{clinicName}</strong>
        </div>
        <p>{doctors.length} Doctors Registered</p>
      </div> */}

      <div className="doctor-directory-controls">
      

      <div className="doctor-specialty-tabs" aria-label="Doctor specialties">
        {["", ...specializationOptions].map((specialty) => (
          <button type="button" key={specialty} aria-pressed={specializationFilter === specialty} className={specializationFilter === specialty ? "is-selected" : ""} onClick={() => setSpecializationFilter(specialty)}>
            {specialty ? getSpecializationDisplayName(specialty) : "All"}
          </button>
        ))}
      </div>
      </div>
      {error ? <div className="doctors-error">{error}</div> : null}

      {/* <div className="doctors-sortbar">
        <span>Sort by</span>
        <button type="button" onClick={() => handleSort("name")}>
          Name <ArrowUpDown size={13} />
        </button>
        <button type="button" onClick={() => handleSort("specialization")}>
          Specialization <ArrowUpDown size={13} />
        </button>
        <button type="button" onClick={() => handleSort("experience")}>
          Experience <ArrowUpDown size={13} />
        </button>
        <button type="button" onClick={() => handleSort("fee")}>
          Consultation Fee <ArrowUpDown size={13} />
        </button>
        <button type="button" onClick={() => handleSort("dateAdded")}>
          Date Added <ArrowUpDown size={13} />
        </button>
      </div> */}

      {!loading && filteredDoctors.length === 0 ? (
        <div className="doctors-empty doctors-empty-card">
          <strong>No doctor records found</strong>
          <span>Add a doctor or adjust the search and filters to see results.</span>
        </div>
      ) : null}

      <div className="doctors-card-grid">
        {visibleDoctors.map((doc) => {
          const initials =
            (doc.name || "D")
              .split(" ")
              .filter(Boolean)
              .map((part) => part[0])
              .join("")
              .slice(0, 2)
              .toUpperCase() || "D";
          const isActive = getDoctorIsActive(doc);
          const isAvailable = isActive && doc.directoryAvailable === true;
          const isStatusUpdating = toggleLoadingId === doc.id;
          const isDeleting = deleteLoadingId === doc.id;
          const doctorKey = doc.id ?? `${doc.name}-${doc.email}`;

          return (
            <article className="doctor-directory-card" key={doctorKey}>
              <div className="doctor-directory-heading">
                <h3>{doc.name || "Doctor"}</h3>
                <details className="doctor-directory-menu">
                  <summary aria-label={`Actions for ${doc.name}`}>...</summary>
                  <div>
                    <button onClick={() => openEditDoctor(doc)} disabled={!canEdit}>Edit doctor</button>
                    <button onClick={() => handleToggleDoctorStatus(doc)} disabled={!canEdit || isStatusUpdating || isDeleting}>Set {isActive ? "inactive" : "active"}</button>
                    <button onClick={() => handleDeleteDoctor(doc.id)} disabled={!canDelete || isDeleting || isStatusUpdating}>Delete doctor</button>
                  </div>
                </details>
              </div>
              <span className={`doctor-directory-status ${isAvailable ? "is-available" : "is-inactive"}`} title={!isActive ? "Doctor is inactive" : doc.directoryAvailable == null ? "Availability could not be confirmed" : isAvailable ? "Appointment slots are available today" : "No appointment slots available today"}>{isAvailable ? "Available" : "Unavailable"}</span>
              <div className="doctor-directory-portrait">
                <AuthImage src={getImageUrl(doc)} authenticatedFallback alt={doc.name || "Doctor"} fallback={<span>{initials}</span>} className="doctor-directory-photo" />
              </div>
              <div className="doctor-directory-info">
                <h4>{getSpecializationDisplayName(doc.specialization) || "Specialty not specified"}</h4>
                <p className="doctor-directory-schedule">{formatDirectorySchedule(doc)}</p>
                <p>{getDoctorFee(doc) !== "" ? formatIndianCurrency(getDoctorFee(doc)) : "Fee not provided"}</p>
                <p>{getDoctorBranchName(doc, branchNameById) || "Branch not specified"}</p>
                <div className="doctor-directory-footer">
                  {getDoctorPhone(doc) ? <a href={`tel:${getDoctorPhone(doc)}`} aria-label={`Call ${doc.name}`}><Phone size={16} /></a> : null}
                  {doc.email ? <a href={`mailto:${doc.email}`} aria-label={`Email ${doc.name}`}><Mail size={16} /></a> : null}
                  <button onClick={() => navigate("/doctors/schedule", { state: { doctorId: doc.id, branchId: doc.branchIds?.[0] || getDoctorBranchId(doc) } })}>Manage Schedule</button>
                </div>
              </div>
            </article>
          );
        })}
      </div>

      {editingDoctor ? (
        <div className="doctor-edit-overlay" onClick={closeEditDoctor}>
          <div
            className="doctor-edit-modal"
            onClick={(event) => event.stopPropagation()}
          >
            <div className="doctor-edit-header">
              <h3>Edit Doctor</h3>
              <button
                type="button"
                className="doctor-edit-close"
                onClick={closeEditDoctor}
                aria-label="Close edit doctor form"
              >
                <X size={22} />
              </button>
            </div>

            <form onSubmit={handleSaveEditDoctor} noValidate>
              <div className="doctor-edit-image-wrap">
                <div className="doctor-edit-image-circle">
                  <AuthImage
                    src={editImagePreview}
                    alt="Doctor preview"
                    className="doctor-edit-image-preview"
                    fallback={<span>{editInitial}</span>}
                    style={{
                      width: "100%",
                      height: "100%",
                      borderRadius: "50%",
                      objectFit: "cover",
                      display: "flex",
                    }}
                  />
                </div>
                <div className="doctor-edit-image-actions">
                  <button
                    type="button"
                    className="doctor-edit-image-btn"
                    onClick={() => editImageInputRef.current?.click()}
                  >
                    <Camera size={17} /> Choose File
                  </button>
                  {editImagePreview ? (
                    <button
                      type="button"
                      className="doctor-edit-image-remove-btn"
                      onClick={handleRemoveEditImage}
                    >
                      <X size={15} /> Remove
                    </button>
                  ) : null}
                </div>
                <span className="doctor-edit-image-file-name">
                  {editImageFile ? editImageFile.name : "No new file selected"}
                </span>
                <input
                  ref={editImageInputRef}
                  type="file"
                  className="doctor-edit-image-input"
                  accept="image/*"
                  onChange={handleEditImageChange}
                />
              </div>

              <div className="doctor-edit-grid">
                <div className="doctor-edit-field">
                  <label htmlFor="edit-name">Name</label>
                  <input
                    id="edit-name"
                    name="name"
                    value={editForm.name}
                    onChange={handleEditFieldChange}
                    className={editFieldErrors.name ? "is-invalid" : ""}
                    aria-invalid={Boolean(editFieldErrors.name)}
                  />
                  {editFieldErrors.name ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.name}
                    </span>
                  ) : null}
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-specialization">Specialization</label>
                  <select
                    id="edit-specialization"
                    name="specialization"
                    value={editForm.specialization}
                    onChange={handleEditFieldChange}
                    className={editFieldErrors.specialization ? "is-invalid" : ""}
                    aria-invalid={Boolean(editFieldErrors.specialization)}
                  >
                    <option value="">Select specialization</option>
                    {editForm.specialization &&
                    !SPECIALIZATION_OPTIONS.includes(editForm.specialization) ? (
                      <option value={editForm.specialization}>
                        {getSpecializationDisplayName(editForm.specialization)}
                      </option>
                    ) : null}
                    {SPECIALIZATION_OPTIONS.map((specialization) => (
                      <option key={specialization} value={specialization}>
                        {getSpecializationDisplayName(specialization)}
                      </option>
                    ))}
                  </select>
                  {editFieldErrors.specialization ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.specialization}
                    </span>
                  ) : null}
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-branchIds">Branches (select multiple)</label>
                  <div className="branch-checkbox-grid">
                    {branchOptions.map((branch) => (
                      <label key={branch.id} className="branch-checkbox-item">
                        <input
                          type="checkbox"
                          name="branchIds"
                          value={String(branch.id)}
                          checked={editForm.branchIds.includes(String(branch.id))}
                          onChange={handleEditBranchCheckboxChange}
                          disabled={branchOptions.length === 0}
                        />
                        {branch.name}
                      </label>
                    ))}
                  </div>
                  {editFieldErrors.branchIds ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.branchIds}
                    </span>
                  ) : null}
                  <small>{editForm.branchIds.length} branch(es) selected.</small>
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-areaofExpertise">Area of Expertise</label>
                  <select
                    id="edit-areaofExpertise"
                    name="areaofExpertise"
                    value={editForm.areaofExpertise}
                    onChange={handleEditFieldChange}
                    className={editFieldErrors.areaofExpertise ? "is-invalid" : ""}
                    aria-invalid={Boolean(editFieldErrors.areaofExpertise)}
                    disabled={!editExpertiseOptions.length}
                  >
                    <option value="">
                      {editForm.specialization
                        ? "Select area of expertise"
                        : "Select specialization first"}
                    </option>
                    {editForm.areaofExpertise &&
                    !editExpertiseOptions.includes(editForm.areaofExpertise) ? (
                      <option value={editForm.areaofExpertise}>
                        {editForm.areaofExpertise}
                      </option>
                    ) : null}
                    {editExpertiseOptions.map((expertise) => (
                      <option key={expertise} value={expertise}>
                        {expertise}
                      </option>
                    ))}
                  </select>
                  {editFieldErrors.areaofExpertise ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.areaofExpertise}
                    </span>
                  ) : null}
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-experience">Experience</label>
                  <input
                    id="edit-experience"
                    name="experience"
                    type="number"
                    min="0"
                    max="99"
                    value={editForm.experience}
                    onChange={handleEditFieldChange}
                    className={editFieldErrors.experience ? "is-invalid" : ""}
                    aria-invalid={Boolean(editFieldErrors.experience)}
                  />
                  {editFieldErrors.experience ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.experience}
                    </span>
                  ) : null}
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-fees">Consultation Fee</label>
                  <input
                    id="edit-fees"
                    name="fees"
                    type="text"
                    inputMode="decimal"
                    value={editForm.fees}
                    onChange={handleEditFieldChange}
                    onBlur={handleEditFeeBlur}
                    className={`doctor-edit-fee-input${editFieldErrors.fees ? " is-invalid" : ""}`}
                    aria-invalid={Boolean(editFieldErrors.fees)}
                  />
                  {editFieldErrors.fees ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.fees}
                    </span>
                  ) : null}
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-phone">Phone</label>
                  <input
                    id="edit-phone"
                    name="phone"
                    type="tel"
                    value={editForm.phone}
                    onChange={handleEditFieldChange}
                    inputMode="numeric"
                    pattern="^(?!([0-9])\\1{9})[6-9][0-9]{9}$"
                    maxLength={10}
                    placeholder="10-digit Indian mobile number"
                    title="Enter a 10-digit Indian mobile number starting with 6-9 and not all identical digits"
                    className={editFieldErrors.phone ? "is-invalid" : ""}
                    aria-invalid={Boolean(editFieldErrors.phone)}
                  />
                  {editFieldErrors.phone ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.phone}
                    </span>
                  ) : null}
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-email">Email</label>
                  <input
                    id="edit-email"
                    name="email"
                    type="email"
                    value={editForm.email}
                    onChange={handleEditFieldChange}
                    className={editFieldErrors.email ? "is-invalid" : ""}
                    aria-invalid={Boolean(editFieldErrors.email)}
                  />
                  {editFieldErrors.email ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.email}
                    </span>
                  ) : null}
                </div>

                <div className="doctor-edit-field">
                  <label htmlFor="edit-status">Status</label>
                  <select
                    id="edit-status"
                    name="isActive"
                    value={String(editForm.isActive)}
                    onChange={handleEditFieldChange}
                    className={editFieldErrors.isActive ? "is-invalid" : ""}
                    aria-invalid={Boolean(editFieldErrors.isActive)}
                  >
                    <option value="true">Active</option>
                    <option value="false">Inactive</option>
                  </select>
                  {editFieldErrors.isActive ? (
                    <span className="doctor-edit-field-error">
                      {editFieldErrors.isActive}
                    </span>
                  ) : null}
                </div>
              </div>

              {editFieldErrors.image ? (
                <p className="doctor-edit-error">{editFieldErrors.image}</p>
              ) : null}

              {editError ? <p className="doctor-edit-error">{editError}</p> : null}

              <div className="doctor-edit-actions">
                <button
                  type="button"
                  className="doctor-edit-cancel"
                  onClick={closeEditDoctor}
                  disabled={savingEdit}
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  className="doctor-edit-save"
                  disabled={savingEdit || !canEdit}
                >
                  {savingEdit ? "Updating..." : "Update Doctor"}
                </button>
              </div>
            </form>
          </div>
        </div>
      ) : null}
    </div>
  );
}

export default Doctors;
