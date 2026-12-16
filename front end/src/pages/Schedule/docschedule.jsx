// import React, {
//   useEffect,
//   useState,
// } from "react";


// import "./docschedule.css";

// import {
//   Trash2,
//   Plus,
//   Save,
// } from "lucide-react";

// /* ================= API ================= */

// const API =
//   "/api/ScheduleSettings";

// /* ================= COMPONENT ================= */

// function ScheduleSettingsPage() {

//   /* SETTINGS */

//   const [slotDuration, setSlotDuration] =
//     useState(30);

//   const [clinicOpen, setClinicOpen] =
//     useState("09:00");

//   const [clinicClose, setClinicClose] =
//     useState("18:00");

//   /* HOLIDAYS */

//   const [holidays, setHolidays] =
//     useState([]);

//   const [loading, setLoading] =
//     useState(false);

//   const [newHoliday, setNewHoliday] =
//     useState({
//       name: "",
//       date: "",
//     });

//   /* ================= LOAD ================= */

//   useEffect(() => {

//     fetchSettings();

//     fetchHolidays();

//   }, []);

//   /* ================= GET SETTINGS ================= */

//   const fetchSettings = async () => {

//     try {

//       const response =
//         await fetch(API, {
//           headers: {
//             "ngrok-skip-browser-warning":
//               "true",
//           },
//         });

//       if (!response.ok) return;

//       const data =
//         await response.json();

//       console.log(
//         "SETTINGS:",
//         data
//       );

//       setSlotDuration(
//         data.slotDuration || 30
//       );

//       setClinicOpen(
//         data.clinicOpen?.slice(0, 5) ||
//         "09:00"
//       );

//       setClinicClose(
//         data.clinicClose?.slice(0, 5) ||
//         "18:00"
//       );

//     } catch (error) {

//       console.log(error);

//     }
//   };

//   /* ================= GET HOLIDAYS ================= */

//   const fetchHolidays = async () => {

//     try {

//       setLoading(true);

//       const response =
//         await fetch(
//           `${API}/holidays`,
//           {
//             headers: {
//               "ngrok-skip-browser-warning":
//                 "true",
//             },
//           }
//         );

//       const data =
//         await response.json();

//       console.log(
//         "HOLIDAYS:",
//         data
//       );

//       setHolidays(
//         Array.isArray(data)
//           ? data
//           : []
//       );

//     } catch (error) {

//       console.log(
//         "HOLIDAY ERROR:",
//         error
//       );

//     } finally {

//       setLoading(false);

//     }
//   };

//   /* ================= SAVE SETTINGS ================= */

//   const saveSettings = async () => {

//     try {

//       await fetch(API, {
//         method: "POST",

//         headers: {
//           "Content-Type":
//             "application/json",

//           "ngrok-skip-browser-warning":
//             "true",
//         },

//         body: JSON.stringify({
//           slotDuration:
//             Number(slotDuration),

//           clinicOpen:
//             `${clinicOpen}:00`,

//           clinicClose:
//             `${clinicClose}:00`,
//         }),
//       });

//       alert(
//         "Settings saved successfully"
//       );

//     } catch (error) {

//       console.log(error);

//     }
//   };

//   /* ================= ADD HOLIDAY ================= */

//   const addHoliday = async () => {

//     if (
//       !newHoliday.name ||
//       !newHoliday.date
//     ) {
//       return;
//     }

//     try {

//       await fetch(
//         `${API}/holidays`,
//         {
//           method: "POST",

//           headers: {
//             "Content-Type":
//               "application/json",

//             "ngrok-skip-browser-warning":
//               "true",
//           },

//           body: JSON.stringify({
//             name:
//               newHoliday.name,

//             date:
//               newHoliday.date,
//           }),
//         }
//       );

//       setNewHoliday({
//         name: "",
//         date: "",
//       });

//       fetchHolidays();

//     } catch (error) {

//       console.log(error);

//     }
//   };

//   /* ================= DELETE ================= */

//   const removeHoliday =
//     async (id) => {

//       try {

//         await fetch(
//           `${API}/holidays/${id}`,
//           {
//             method: "DELETE",

//             headers: {
//               "ngrok-skip-browser-warning":
//                 "true",
//             },
//           }
//         );

//         fetchHolidays();

//       } catch (error) {

//         console.log(error);

//       }
//     };

//   return (

//     <div className="schedule-page">

//       {/* HEADER */}

//       <div className="page-header" data-page-header>

//         <h2>
//           Schedule Settings
//         </h2>

//         <p>
//           Global clinic-wide
//           scheduling configuration
//         </p>

//       </div>

//       <div className="schedule-grid">

//         {/* LEFT CARD */}

//         <div className="card">

//           <h3>General</h3>

//           {/* SLOT */}

//           <label>
//             Default Slot Duration
//           </label>

//           <select
//             className="input"
//             value={slotDuration}
//             onChange={(e) =>
//               setSlotDuration(
//                 e.target.value
//               )
//             }
//           >

//             <option value={15}>
//               15 minutes
//             </option>

//             <option value={20}>
//               20 minutes
//             </option>

//             <option value={30}>
//               30 minutes
//             </option>

//             <option value={45}>
//               45 minutes
//             </option>

//             <option value={60}>
//               60 minutes
//             </option>

//           </select>

//           {/* TIME */}

//           <div className="time-row">

//             <div>

//               <label>
//                 Clinic Opens
//               </label>

//               <input
//                 type="time"
//                 className="input"
//                 value={clinicOpen}
//                 onChange={(e) =>
//                   setClinicOpen(
//                     e.target.value
//                   )
//                 }
//               />

//             </div>

//             <div>

//               <label>
//                 Clinic Closes
//               </label>

//               <input
//                 type="time"
//                 className="input"
//                 value={clinicClose}
//                 onChange={(e) =>
//                   setClinicClose(
//                     e.target.value
//                   )
//                 }
//               />

//             </div>

//           </div>

//           {/* SAVE */}

//           <button
//             className="btn save"
//             onClick={
//               saveSettings
//             }
//           >

//             <Save size={16} />

//             Save Settings

//           </button>

//         </div>

//         {/* RIGHT CARD */}

//         <div className="card">

//           <div className="holiday-header">

//             <h3>
//               Holidays
//             </h3>

//             <span>
//               {
//                 holidays.length
//               }{" "}
//               configured
//             </span>

//           </div>

//           {/* HOLIDAY LIST */}

//           {loading ? (

//             <p
//               style={{
//                 marginTop: "15px",
//               }}
//             >
//               Loading...
//             </p>

//           ) : holidays.length >
//             0 ? (

//             holidays.map(
//               (holiday) => (

//                 <div
//                   className="holiday-item"
//                   key={holiday.id}
//                 >

//                   <div>

//                     <p className="holiday-name">
//                       {
//                         holiday.name
//                       }
//                     </p>

//                     <span className="holiday-date">
//                       {
//                         holiday.date
//                       }
//                     </span>

//                   </div>

//                   <Trash2
//                     size={18}
//                     className="delete"
//                     onClick={() =>
//                       removeHoliday(
//                         holiday.id
//                       )
//                     }
//                   />

//                 </div>
//               )
//             )
//           ) : (

//             <p
//               style={{
//                 marginTop: "15px",
//                 color: "#6b7280",
//               }}
//             >
//               No holidays found
//             </p>

//           )}

//           {/* ADD HOLIDAY */}

//           <div className="holiday-form">

//             <input
//               type="date"
//               value={
//                 newHoliday.date
//               }
//               onChange={(e) =>
//                 setNewHoliday({
//                   ...newHoliday,
//                   date:
//                     e.target
//                       .value,
//                 })
//               }
//             />

//             <input
//               placeholder="Holiday name"
//               value={
//                 newHoliday.name
//               }
//               onChange={(e) =>
//                 setNewHoliday({
//                   ...newHoliday,
//                   name:
//                     e.target
//                       .value,
//                 })
//               }
//             />

//             <button
//               onClick={
//                 addHoliday
//               }
//             >

//               <Plus size={18} />

//             </button>

//           </div>

//         </div>

//       </div>

//     </div>
//   );
// }

// export default ScheduleSettingsPage;



import React, {
  useEffect,
  useState,
} from "react";
import DatePickerField from "../../components/DatePickerField";

import "./docschedule.css";

import {
  Trash2,
  Save,
  Pencil,
  CalendarDays,
  Clock,
  Sliders,
  CalendarOff,
} from "lucide-react";
import { apiUrl } from "../../config/api";
import { cacheScheduleSettings, toTimeInputValue } from "../../utils/scheduleSettings";
import { useToast } from "../../components/ToastProvider";
import { getRoleProfile } from "../../profile/sessionProfile";
import {
  canUseModulePermission,
  useRolePermissionsSync,
} from "../../utils/rolePermissions";

/* ================= API ================= */

const API =
  apiUrl("ScheduleSettings");

const getTodayInputValue = () => {
  const today = new Date();
  today.setMinutes(today.getMinutes() - today.getTimezoneOffset());
  return today.toISOString().slice(0, 10);
};

const isPastInputDate = (value) =>
  Boolean(value) && value < getTodayInputValue();

/* ================= COMPONENT ================= */

function ScheduleSettingsPage() {
  const toast = useToast();
  const permissionProfile = getRoleProfile("admin");
  useRolePermissionsSync(permissionProfile);
  const canCreateScheduleSettings = canUseModulePermission(permissionProfile, "Schedule Settings", "Create");
  const canEditScheduleSettings = canUseModulePermission(permissionProfile, "Schedule Settings", "Edit");
  const canDeleteScheduleSettings = canUseModulePermission(permissionProfile, "Schedule Settings", "Delete");

  /* SETTINGS */

  const [slotDuration, setSlotDuration] =
    useState(30);

  const [clinicOpen, setClinicOpen] =
    useState("09:00");

  const [clinicClose, setClinicClose] =
    useState("18:00");

  /* HOLIDAYS */

  const [holidays, setHolidays] =
    useState([]);

  const [loading, setLoading] =
    useState(false);

  const [editingId, setEditingId] =
    useState(null);

  const [newHoliday, setNewHoliday] =
    useState({
      name: "",
      date: "",
    });

  /* ================= LOAD ================= */

  useEffect(() => {

    fetchSettings();

    fetchHolidays();

  }, []);

  /* ================= GET SETTINGS ================= */

  const fetchSettings = async () => {

    try {

      const response =
        await fetch(API, {
          headers: {
            "ngrok-skip-browser-warning":
              "true",
          },
        });

      if (!response.ok) return;

      const data =
        await response.json();

      console.log(
        "SETTINGS:",
        data
      );

      cacheScheduleSettings(data);

      setSlotDuration(
        data.slotDuration || data.SlotDuration || 30
      );

      setClinicOpen(
        toTimeInputValue(data.clinicOpen ?? data.ClinicOpen) ||
        "09:00"
      );

      setClinicClose(
        toTimeInputValue(data.clinicClose ?? data.ClinicClose) ||
        "18:00"
      );

    } catch (error) {

      console.log(error);

    }
  };

  /* ================= GET HOLIDAYS ================= */

  const fetchHolidays = async () => {

    try {

      setLoading(true);

      const response =
        await fetch(
          `${API}/holidays`,
          {
            headers: {
              "ngrok-skip-browser-warning":
                "true",
            },
          }
        );

      const data =
        await response.json();

      console.log(
        "HOLIDAYS:",
        data
      );

      setHolidays(
        Array.isArray(data)
          ? data
          : []
      );

    } catch (error) {

      console.log(
        "HOLIDAY ERROR:",
        error
      );

    } finally {

      setLoading(false);

    }
  };

  /* ================= SAVE SETTINGS ================= */

  const saveSettings = async () => {
    if (!canEditScheduleSettings) {
      toast.error("You do not have permission to edit schedule settings.");
      return;
    }

    try {

      await fetch(API, {
        method: "POST",

        headers: {
          "Content-Type":
            "application/json",

          "ngrok-skip-browser-warning":
            "true",
        },

        body: JSON.stringify({
          slotDuration:
            Number(slotDuration),

          clinicOpen:
            `${clinicOpen}:00`,

          clinicClose:
            `${clinicClose}:00`,
        }),
      });
      cacheScheduleSettings({
        slotDuration: Number(slotDuration),
        clinicOpen: `${clinicOpen}:00`,
        clinicClose: `${clinicClose}:00`,
      });
      window.dispatchEvent(new Event("scheduleSettingsUpdated"));

      toast.success(
        "Schedule settings saved successfully"
      );

    } catch (error) {

      console.log(error);
      toast.error(
        "Unable to save schedule settings."
      );

    }
  };

  /* ================= ADD HOLIDAY ================= */

  const addHoliday = async () => {
    if (!canCreateScheduleSettings) {
      toast.error("You do not have permission to create holidays.");
      return;
    }

    if (
      !newHoliday.name ||
      !newHoliday.date
    ) {
      toast.error(
        "Enter holiday date and name."
      );
      return;
    }

    if (
      isPastInputDate(newHoliday.date)
    ) {
      toast.error(
        "Holiday date cannot be a past date."
      );
      return;
    }

    try {

      await fetch(
        `${API}/holidays`,
        {
          method: "POST",

          headers: {
            "Content-Type":
              "application/json",

            "ngrok-skip-browser-warning":
              "true",
          },

          body: JSON.stringify({
            name:
              newHoliday.name,

            date:
              newHoliday.date,
          }),
        }
      );

      setNewHoliday({
        name: "",
        date: "",
      });

      fetchHolidays();
      toast.success(
        "Holiday added successfully."
      );

    } catch (error) {

      console.log(error);
      toast.error(
        "Unable to add holiday."
      );

    }
  };

  /* ================= EDIT ================= */

  const editHoliday = (
    holiday
  ) => {
    if (!canEditScheduleSettings) {
      toast.error("You do not have permission to edit holidays.");
      return;
    }

    setEditingId(
      holiday.id
    );

    setNewHoliday({
      name: holiday.name,
      date: holiday.date,
    });
  };

  /* ================= UPDATE ================= */

  const updateHoliday =
    async () => {
      if (!canEditScheduleSettings) {
        toast.error("You do not have permission to edit holidays.");
        return;
      }

      if (
        !newHoliday.name ||
        !newHoliday.date
      ) {
        toast.error(
          "Enter holiday date and name."
        );
        return;
      }

      if (
        isPastInputDate(newHoliday.date)
      ) {
        toast.error(
          "Holiday date cannot be a past date."
        );
        return;
      }

      try {

        await fetch(
          `${API}/holidays/${editingId}`,
          {
            method: "PUT",

            headers: {
              "Content-Type":
                "application/json",

              "ngrok-skip-browser-warning":
                "true",
            },

            body: JSON.stringify({
              name:
                newHoliday.name,

              date:
                `${newHoliday.date}T00:00:00`,
            }),
          }
        );

        setEditingId(null);

        setNewHoliday({
          name: "",
          date: "",
        });

        fetchHolidays();
        toast.success(
          "Holiday updated successfully."
        );

      } catch (error) {

        console.log(error);
        toast.error(
          "Unable to update holiday."
        );

      }
    };

  /* ================= DELETE ================= */

  const removeHoliday =
    async (id) => {
      if (!canDeleteScheduleSettings) {
        toast.error("You do not have permission to delete holidays.");
        return;
      }

      try {

        await fetch(
          `${API}/holidays/${id}`,
          {
            method: "DELETE",

            headers: {
              "ngrok-skip-browser-warning":
                "true",
            },
          }
        );

        fetchHolidays();

      } catch (error) {

        console.log(error);

      }
    };

  return (
    <div className="schedule-page">
      <div className="schedule-bg-overlay" />

      {/* 3D Floating Schedule & Time Planning Particles */}
      <div className="schedule-particle sched-part-1" title="Calendar Planning">
        <CalendarDays size={28} />
      </div>
      <div className="schedule-particle sched-part-2" title="Slot Timings">
        <Clock size={26} />
      </div>
      <div className="schedule-particle sched-part-3" title="Clinic Configuration">
        <Sliders size={26} />
      </div>
      <div className="schedule-particle sched-part-4" title="Holidays & Days Off">
        <CalendarOff size={26} />
      </div>

      {/* HEADER */}

      <div className="page-header" data-page-header>

        <h2>
          Schedule Settings
        </h2>

        <p>
          Global slot duration and clinic holiday settings. Doctor working hours,
          leave and branch shifts are managed from Doctor Schedule.
        </p>

      </div>

      <div className="schedule-grid">

        {/* LEFT CARD */}

        <div className="card">

          <h3>General</h3>

          {/* SLOT */}

          <label>
            Default Slot Duration
          </label>

          <select
            className="input"
            value={slotDuration}
            disabled={!canEditScheduleSettings}
            onChange={(e) =>
              setSlotDuration(
                e.target.value
              )
            }
          >

            <option value="">Select Slot Duration</option>

            <option value={5}>
              5 minutes
            </option>

            <option value={10}>
              10 minutes
            </option>

            <option value={15}>
              15 minutes
            </option>

            <option value={20}>
              20 minutes
            </option>

            <option value={30}>
              30 minutes
            </option>

          </select>

          {/* TIME */}

          <div className="time-row">

            <div>

              <label>
                Clinic Opens
              </label>

              <input
                type="time"
                className="input"
                value={clinicOpen}
                disabled={!canEditScheduleSettings}
                onChange={(e) =>
                  setClinicOpen(
                    e.target.value
                  )
                }
              />

            </div>

            <div>

              <label>
                Clinic Closes
              </label>

              <input
                type="time"
                className="input"
                value={clinicClose}
                disabled={!canEditScheduleSettings}
                onChange={(e) =>
                  setClinicClose(
                    e.target.value
                  )
                }
              />

            </div>

          </div>

          {/* SAVE */}

          <button
            className="btn save"
            disabled={!canEditScheduleSettings}
            onClick={
              saveSettings
            }
          >

            <Save size={16} />

            Save Settings

          </button>

        </div>

        {/* RIGHT CARD */}

        <div className="card">

          <div className="holiday-header">

            <h3>
              Holidays
            </h3>

            <span>
              {
                holidays.length
              }{" "}
              configured
            </span>

          </div>

          {/* HOLIDAY LIST */}

          {loading ? (

            <p
              style={{
                marginTop: "15px",
              }}
            >
              Loading...
            </p>

          ) : holidays.length >
            0 ? (

            holidays.map(
              (holiday) => (

                <div
                  className="holiday-item"
                  key={holiday.id}
                >

                  <div>

                    <p className="holiday-name">
                      {
                        holiday.name
                      }
                    </p>

                    <span className="holiday-date">
                      {
                        holiday.date
                      }
                    </span>

                  </div>

                  {/* ACTIONS */}

                  {(canEditScheduleSettings || canDeleteScheduleSettings) ? (
                    <div
                      style={{
                        display: "flex",
                        alignItems:
                          "center",
                        gap: "12px",
                      }}
                    >

                    {/* EDIT */}

                    {canEditScheduleSettings ? (
                      <Pencil
                        size={18}
                        style={{
                          cursor:
                            "pointer",
                          color:
                            "var(--theme-primary-dark)",
                        }}
                        onClick={() =>
                          editHoliday(
                            holiday
                          )
                        }
                      />
                    ) : null}

                    {/* DELETE */}

                    {canDeleteScheduleSettings ? (
                      <Trash2
                        size={18}
                        className="delete"
                        onClick={() =>
                          removeHoliday(
                            holiday.id
                          )
                        }
                      />
                    ) : null}

                    </div>
                  ) : null}

                </div>
              )
            )
          ) : (

            <p
              style={{
                marginTop: "15px",
                color:
                  "#6b7280",
              }}
            >
              No holidays found
            </p>

          )}

          {/* ADD / UPDATE HOLIDAY */}

          <div className="holiday-form">

            <DatePickerField
              min={getTodayInputValue()}
              disabled={editingId ? !canEditScheduleSettings : !canCreateScheduleSettings}
              value={newHoliday.date}
              onChange={(nextValue) =>
                setNewHoliday({
                  ...newHoliday,
                  date: nextValue,
                })
              }
            />

            <input
              placeholder="Holiday name"
              disabled={editingId ? !canEditScheduleSettings : !canCreateScheduleSettings}
              value={
                newHoliday.name
              }
              onChange={(e) =>
                setNewHoliday({
                  ...newHoliday,
                  name:
                    e.target
                      .value,
                })
              }
            />

            <button
              type="button"
              className="holiday-ok-button"
              disabled={editingId ? !canEditScheduleSettings : !canCreateScheduleSettings}
              onClick={
                editingId
                  ? updateHoliday
                  : addHoliday
              }
            >
              OK

            </button>

          </div>

        </div>

      </div>

    </div>
  );
}

export default ScheduleSettingsPage;





