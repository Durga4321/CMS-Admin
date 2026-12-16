import fs from "fs";
import path from "path";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import * as XLSX from "xlsx";
import { ToastProvider } from "../components/ToastProvider";
import PharmacyMedicineImport from "./PharmacyMedicineImport";
import { normalizeMedicineWorkbook } from "./medicineColumns";

const readFileArrayBuffer = (file) =>
  new Promise((resolve, reject) => {
    if (typeof file.arrayBuffer === "function") {
      file.arrayBuffer().then(resolve, reject);
      return;
    }
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result);
    reader.onerror = () => reject(reader.error || new Error("Unable to read file"));
    reader.readAsArrayBuffer(file);
  });

const makeWorkbookFile = (rows, name = "medicines.xlsx") => {
  const sheet = XLSX.utils.aoa_to_sheet(rows);
  if (rows.length > 1) {
    // Format date columns similarly to Excel workbooks uploaded by pharmacists.
    rows[0].forEach((header, c) => {
      if (["manufactureDate", "expiryDate"].includes(String(header))) {
        const addr = XLSX.utils.encode_cell({ r: 1, c });
        if (sheet[addr]) sheet[addr].z = "yyyy-mm-dd";
      }
    });
  }
  const workbook = XLSX.utils.book_new();
  XLSX.utils.book_append_sheet(workbook, sheet, "Medicine Bulk Import");
  const buffer = XLSX.write(workbook, { type: "array", bookType: "xlsx" });
  const bytes = new Uint8Array(buffer);
  const file = new File([bytes], name, {
    type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
  });
  file.arrayBuffer = async () => bytes.buffer;
  return file;
};

describe("PharmacyMedicineImport & medicineColumns", () => {
  const originalFetch = global.fetch;
  const originalAbortTimeout = AbortSignal.timeout;

  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem("pharmacistToken", "test-pharmacist-token");
    localStorage.setItem("branchId", "1");
    localStorage.setItem("hospitalId", "1");
    Element.prototype.scrollIntoView = jest.fn();
    if (!AbortSignal.timeout) {
      AbortSignal.timeout = () => new AbortController().signal;
    }
  });

  afterEach(() => {
    global.fetch = originalFetch;
    AbortSignal.timeout = originalAbortTimeout;
    jest.restoreAllMocks();
  });

  test("normalizeMedicineWorkbook preserves date number format and maps headers", async () => {
    const file = makeWorkbookFile([
      ["medicineCode", "medicineName", "batchNumber", "manufactureDate", "expiryDate", "quantity", "sellingPrice", "batchId"],
      ["MED-00001", "Paracetamol 10 mg", "BATCH-000001", 46023, 46753, 30, 14.16, 1],
    ]);

    const normalized = await normalizeMedicineWorkbook(file);
    expect(normalized.name).toBe("medicines.xlsx");

    const parsed = XLSX.read(new Uint8Array(await readFileArrayBuffer(normalized)), { type: "array", cellNF: true });
    const sheet = parsed.Sheets[parsed.SheetNames[0]];
    const rows = XLSX.utils.sheet_to_json(sheet, { header: 1 });
    expect(rows[0]).toEqual([
      "MedicineCode",
      "medicinename",
      "BatchNumber",
      "ManufactureDate",
      "ExpiryDate",
      "stockquantity",
      "SellingPrice",
      "batchId",
    ]);
    expect(sheet.D2.z).toBe("yyyy-mm-dd");
    expect(sheet.E2.z).toBe("yyyy-mm-dd");
  });

  test("normalizeMedicineWorkbook validates the updated 2000-medicine Excel workbook when present", async () => {
    const updatedPath = path.resolve(
      process.cwd(),
      "../backend/wwwroot/downloads/2000_Medicines_GST_Valid_Expiry_PMS_Updated.xlsx"
    );
    if (!fs.existsSync(updatedPath)) return;

    const raw = fs.readFileSync(updatedPath);
    const bytes = new Uint8Array(raw);
    const file = new File([bytes], "2000_Medicines_GST_Valid_Expiry_PMS_Updated.xlsx", {
      type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    });
    file.arrayBuffer = async () => bytes.buffer;

    const normalized = await normalizeMedicineWorkbook(file);
    const parsed = XLSX.read(new Uint8Array(await readFileArrayBuffer(normalized)), { type: "array", cellNF: true });
    const sheet = parsed.Sheets[parsed.SheetNames[0]];
    const rows = XLSX.utils.sheet_to_json(sheet, { header: 1, raw: true });
    expect(rows).toHaveLength(2001);
    expect(rows[0]).toContain("medicinename");
    expect(rows[0]).toContain("stockquantity");
    expect(sheet.M2.z).toBe("yyyy-mm-dd");
    expect(sheet.N2.z).toBe("yyyy-mm-dd");
  });

  test("clicking View fetches medicine by id and renders Medicine Details modal", async () => {
    global.fetch = jest.fn(async (url) => {
      if (String(url).endsWith("/api/pharmacy/medicines")) {
        return {
          ok: true,
          status: 200,
          text: async () =>
            JSON.stringify([
              {
                id: 35,
                medicineCode: "MED-0035",
                medicineName: "Albendazole Sample 0035",
                genericName: "Albendazole",
                brandName: "DemoBrand-035",
                dosageForm: "Tablet",
                strength: "5 mg",
                quantity: 1308,
                batchNumber: "BAT-00035",
              },
            ]),
        };
      }
      if (String(url).endsWith("/api/pharmacy/medicines/35")) {
        return {
          ok: true,
          status: 200,
          text: async () =>
            JSON.stringify({
              id: 35,
              medicineCode: "MED-0035",
              name: "Albendazole Sample 0035",
              genericName: "Albendazole",
              brandName: "DemoBrand-035",
              manufacturer: "TestMed Industries",
            }),
        };
      }
      return { ok: false, status: 404, text: async () => JSON.stringify({ message: "Not found" }) };
    });

    render(
      <ToastProvider>
        <PharmacyMedicineImport />
      </ToastProvider>
    );

    const viewButton = await screen.findByRole("button", { name: "View" });
    fireEvent.click(viewButton);

    const dialog = await screen.findByRole("dialog", { name: "Medicine details" });
    expect(dialog).toHaveTextContent("Albendazole Sample 0035");
    expect(dialog).toHaveTextContent("TestMed Industries");
    expect(dialog).toHaveTextContent("1308");
  });
});
