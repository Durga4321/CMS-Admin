export const HALF_GST_RATE = 0.09;
export const DEFAULT_GST_RATE = HALF_GST_RATE * 2;

export const toCents = (value = 0) => Math.round(Math.max(0, Number(value) || 0) * 100);
export const fromCents = (cents = 0) => Math.round(Number(cents) || 0) / 100;

export const roundCurrency = (value = 0) => fromCents(toCents(value));

export const normalizeDiscountPercent = (value) =>
  Math.min(100, Math.max(0, Number(value) || 0));

export const getDiscountAmount = (amount, discountPercent) =>
  fromCents(Math.round((toCents(amount) * normalizeDiscountPercent(discountPercent)) / 100));

export const getTaxableFromGstTotal = (amount = 0, gstRate = DEFAULT_GST_RATE) => {
  const cents = toCents(amount);
  const rate = Math.max(0, Number(gstRate) || 0);
  if (rate <= 0) return fromCents(cents);
  return fromCents(Math.round(cents / (1 + rate)));
};

export const computeServiceTaxBreakdown = ({
  grossAmount = 0,
  discountPercent = 0,
  taxInclusive = false,
  gstRate = DEFAULT_GST_RATE,
} = {}) => {
  const rate = Math.max(0, Number(gstRate) || 0);
  const discountPercentage = normalizeDiscountPercent(discountPercent);

  if (taxInclusive && rate > 0) {
    const grossCents = toCents(grossAmount);
    const discountCents = Math.round((grossCents * discountPercentage) / 100);
    const totalCents = Math.max(0, grossCents - discountCents);
    const taxableCents = Math.round(totalCents / (1 + rate));
    const gstCents = totalCents - taxableCents;
    const cgstCents = Math.round(gstCents / 2);
    const sgstCents = gstCents - cgstCents;

    const preDiscountSubTotalCents =
      discountPercentage === 0 ? taxableCents : Math.round(grossCents / (1 + rate));
    const preDiscountGstCents = grossCents - preDiscountSubTotalCents;
    const preDiscountCgstCents = Math.round(preDiscountGstCents / 2);
    const preDiscountSgstCents = preDiscountGstCents - preDiscountCgstCents;

    const gstPercentage = Math.round(rate * 10000) / 100;
    const halfPercent = Math.round((gstPercentage / 2) * 100) / 100;

    return {
      subtotal: fromCents(preDiscountSubTotalCents),
      taxableAmount: fromCents(taxableCents),
      cgst: fromCents(cgstCents),
      sgst: fromCents(sgstCents),
      gst: fromCents(gstCents),
      grossCgst: fromCents(preDiscountCgstCents),
      grossSgst: fromCents(preDiscountSgstCents),
      grossGst: fromCents(preDiscountGstCents),
      grossTotal: fromCents(grossCents),
      discountPercentage,
      discountAmount: fromCents(discountCents),
      total: fromCents(totalCents),
      gstPercentage,
      cgstPercentage: halfPercent,
      sgstPercentage: halfPercent,
      taxInclusive: true,
    };
  }

  const subtotal = Math.max(0, Number(grossAmount) || 0);
  const subTotalCents = toCents(subtotal);
  const discountCents =
    discountPercentage > 0
      ? Math.round((subTotalCents * discountPercentage) / 100)
      : 0;
  const taxableCents = Math.max(0, subTotalCents - discountCents);
  const grossGstCents = rate > 0 ? Math.round(subTotalCents * rate) : 0;
  const grossCgstCents = Math.round(grossGstCents / 2);
  const grossSgstCents = grossGstCents - grossCgstCents;
  const gstCents = rate > 0 ? Math.round(taxableCents * rate) : 0;
  const cgstCents = Math.round(gstCents / 2);
  const sgstCents = gstCents - cgstCents;
  const grossTotalCents = subTotalCents + grossGstCents;
  const totalCents = taxableCents + gstCents;
  const gstPercentage = Math.round(rate * 10000) / 100;
  const halfPercent = Math.round((gstPercentage / 2) * 100) / 100;

  return {
    subtotal: fromCents(subTotalCents),
    taxableAmount: fromCents(taxableCents),
    cgst: fromCents(cgstCents),
    sgst: fromCents(sgstCents),
    gst: fromCents(gstCents),
    grossCgst: fromCents(grossCgstCents),
    grossSgst: fromCents(grossSgstCents),
    grossGst: fromCents(grossGstCents),
    grossTotal: fromCents(grossTotalCents),
    discountPercentage,
    discountAmount: fromCents(discountCents),
    total: fromCents(totalCents),
    gstPercentage,
    cgstPercentage: halfPercent,
    sgstPercentage: halfPercent,
    taxInclusive: false,
  };
};

const computeItemWiseTaxBreakdown = (
  rows = [],
  discountPercent = 0,
  taxInclusive = false
) => {
  const safeRows = Array.isArray(rows) ? rows : [];
  const discountPercentage = normalizeDiscountPercent(discountPercent);
  const inclusive = Boolean(taxInclusive);

  if (!safeRows.length) {
    return {
      summary: {
        subtotal: 0,
        taxableAmount: 0,
        cgst: 0,
        sgst: 0,
        gst: 0,
        grossCgst: 0,
        grossSgst: 0,
        grossGst: 0,
        grossTotal: 0,
        discountPercentage,
        discountAmount: 0,
        total: 0,
        gstPercentage: 0,
        cgstPercentage: 0,
        sgstPercentage: 0,
        taxInclusive: inclusive,
        hasMixedGstRates: false,
      },
      lines: [],
    };
  }

  const lineCents = safeRows.map((row) =>
    toCents((Number(row?.unitPrice) || 0) * (Number(row?.quantity) || 0))
  );
  const lineRates = safeRows.map((row) =>
    Math.min(
      100,
      Math.max(0, Number(row?.gstPercentage ?? row?.GstPercentage ?? row?.gst ?? row?.Gst ?? 0) || 0)
    )
  );
  const grossCents = lineCents.reduce((sum, cents) => sum + cents, 0);
  let adjustmentIndex = 0;
  for (let i = 1; i < lineCents.length; i += 1) {
    if (lineCents[i] >= lineCents[adjustmentIndex]) adjustmentIndex = i;
  }

  const discountCents =
    discountPercentage > 0 ? Math.round((grossCents * discountPercentage) / 100) : 0;
  const lineDiscounts = new Array(safeRows.length).fill(0);
  if (discountCents > 0) {
    let runningDiscount = 0;
    for (let i = 0; i < safeRows.length; i += 1) {
      if (i === adjustmentIndex) continue;
      lineDiscounts[i] = Math.round((lineCents[i] * discountPercentage) / 100);
      runningDiscount += lineDiscounts[i];
    }
    lineDiscounts[adjustmentIndex] = Math.min(
      lineCents[adjustmentIndex],
      Math.max(0, discountCents - runningDiscount)
    );
  }

  const lineTaxableCents = new Array(safeRows.length).fill(0);
  const lineGstCents = new Array(safeRows.length).fill(0);
  const linePreTaxGrossCents = new Array(safeRows.length).fill(0);
  const linePreGstCents = new Array(safeRows.length).fill(0);

  for (let i = 0; i < safeRows.length; i += 1) {
    const rate = lineRates[i];
    if (inclusive) {
      const discountedLine = Math.max(0, lineCents[i] - lineDiscounts[i]);
      lineTaxableCents[i] =
        rate > 0 ? Math.round(discountedLine / (1 + rate / 100)) : discountedLine;
      lineGstCents[i] = discountedLine - lineTaxableCents[i];
      linePreTaxGrossCents[i] =
        discountPercentage === 0
          ? lineTaxableCents[i]
          : rate > 0
          ? Math.round(lineCents[i] / (1 + rate / 100))
          : lineCents[i];
      linePreGstCents[i] = lineCents[i] - linePreTaxGrossCents[i];
    } else {
      lineTaxableCents[i] = Math.max(0, lineCents[i] - lineDiscounts[i]);
      lineGstCents[i] =
        rate > 0 ? Math.round((lineTaxableCents[i] * rate) / 100) : 0;
      linePreTaxGrossCents[i] = lineCents[i];
      linePreGstCents[i] = rate > 0 ? Math.round((lineCents[i] * rate) / 100) : 0;
    }
  }

  const subtotalCents = inclusive ? linePreTaxGrossCents.reduce((s, c) => s + c, 0) : grossCents;
  const taxableCents = inclusive
    ? lineTaxableCents.reduce((s, c) => s + c, 0)
    : Math.max(0, grossCents - discountCents);
  const gstCents = lineGstCents.reduce((s, c) => s + c, 0);
  const totalCents = inclusive
    ? Math.max(0, grossCents - discountCents)
    : taxableCents + gstCents;
  const cgstCents = Math.round(gstCents / 2);
  const sgstCents = gstCents - cgstCents;

  const grossGstCents = linePreGstCents.reduce((s, c) => s + c, 0);
  const grossCgstCents = Math.round(grossGstCents / 2);
  const grossSgstCents = grossGstCents - grossCgstCents;
  const grossTotalCents = inclusive ? grossCents : subtotalCents + grossGstCents;

  const positiveRates = Array.from(
    new Set(lineRates.filter((_, i) => lineCents[i] > 0))
  );
  const hasMixedGstRates = positiveRates.length > 1;
  const gstPercentage =
    gstCents <= 0
      ? 0
      : positiveRates.length === 1
      ? positiveRates[0]
      : taxableCents > 0
      ? Math.max(0.01, Math.round((gstCents * 10000) / taxableCents) / 100)
      : 0;
  const cgstPercentage = Math.round((gstPercentage / 2) * 100) / 100;
  const sgstPercentage = Math.round((gstPercentage - cgstPercentage) * 100) / 100;

  let gstAdjustmentIndex = 0;
  for (let i = 1; i < safeRows.length; i += 1) {
    if (lineGstCents[i] >= lineGstCents[gstAdjustmentIndex]) gstAdjustmentIndex = i;
  }
  const lineCgstCents = new Array(safeRows.length).fill(0);
  const lineSgstCents = new Array(safeRows.length).fill(0);
  if (gstCents > 0) {
    let runningCgst = 0;
    let runningSgst = 0;
    for (let i = 0; i < safeRows.length; i += 1) {
      if (i === gstAdjustmentIndex) continue;
      lineCgstCents[i] = Math.round(lineGstCents[i] / 2);
      lineSgstCents[i] = lineGstCents[i] - lineCgstCents[i];
      runningCgst += lineCgstCents[i];
      runningSgst += lineSgstCents[i];
    }
    lineCgstCents[gstAdjustmentIndex] = cgstCents - runningCgst;
    lineSgstCents[gstAdjustmentIndex] = sgstCents - runningSgst;
  }

  return {
    summary: {
      subtotal: fromCents(subtotalCents),
      taxableAmount: fromCents(taxableCents),
      cgst: fromCents(cgstCents),
      sgst: fromCents(sgstCents),
      gst: fromCents(gstCents),
      grossCgst: fromCents(grossCgstCents),
      grossSgst: fromCents(grossSgstCents),
      grossGst: fromCents(grossGstCents),
      grossTotal: fromCents(grossTotalCents),
      discountPercentage,
      discountAmount: fromCents(discountCents),
      total: fromCents(totalCents),
      gstPercentage,
      cgstPercentage,
      sgstPercentage,
      taxInclusive: inclusive,
      hasMixedGstRates,
    },
    lines: safeRows.map((_, i) => ({
      taxableAmount: fromCents(lineTaxableCents[i]),
      cgst: fromCents(lineCgstCents[i]),
      sgst: fromCents(lineSgstCents[i]),
      gst: fromCents(lineGstCents[i]),
      gstPercentage: lineRates[i],
      netAmount: fromCents(lineTaxableCents[i] + lineGstCents[i]),
    })),
  };
};

export const getBillingTotals = (rows = [], discountPercent = 0, options = {}) => {
  if (options?.useItemGst) {
    return computeItemWiseTaxBreakdown(
      rows,
      discountPercent,
      Boolean(options?.taxInclusive)
    ).summary;
  }

  const grossAmount = rows.reduce(
    (sum, row) => sum + (Number(row.unitPrice) || 0) * (Number(row.quantity) || 0),
    0
  );
  return computeServiceTaxBreakdown({
    grossAmount,
    discountPercent,
    taxInclusive: Boolean(options?.taxInclusive),
    gstRate: options?.gstRate !== undefined ? options.gstRate : DEFAULT_GST_RATE,
  });
};

export const getServiceLineBreakdowns = (
  rows = [],
  { taxInclusive = false, gstRate = DEFAULT_GST_RATE, useItemGst = false, discountPercent = 0 } = {}
) => {
  if (!Array.isArray(rows) || !rows.length) return [];

  if (useItemGst) {
    return computeItemWiseTaxBreakdown(rows, discountPercent, taxInclusive).lines;
  }

  const rate = Math.max(0, Number(gstRate) || 0);
  const halfRate = rate / 2;

  if (!taxInclusive || rate <= 0) {
    return rows.map((row) => {
      const amount = (Number(row.unitPrice) || 0) * (Number(row.quantity) || 0);
      const amountCents = toCents(amount);
      const gstCents = rate > 0 ? Math.round(amountCents * rate) : 0;
      const cgstCents = Math.round(gstCents / 2);
      const sgstCents = gstCents - cgstCents;
      return {
        taxableAmount: fromCents(amountCents),
        cgst: fromCents(cgstCents),
        sgst: fromCents(sgstCents),
        netAmount: fromCents(amountCents + gstCents),
      };
    });
  }

  // Match backend ProjectLabBillingLines so line sums equal the pre-discount inclusive summary.
  const lineCents = rows.map((row) =>
    toCents((Number(row.unitPrice) || 0) * (Number(row.quantity) || 0))
  );
  const grossCents = lineCents.reduce((sum, cents) => sum + cents, 0);
  const targetTaxableCents = Math.round(grossCents / (1 + rate));
  const targetGstCents = grossCents - targetTaxableCents;
  const targetCgstCents = Math.round(targetGstCents / 2);
  const targetSgstCents = targetGstCents - targetCgstCents;

  let adjustmentIndex = 0;
  for (let i = 1; i < lineCents.length; i += 1) {
    if (lineCents[i] >= lineCents[adjustmentIndex]) adjustmentIndex = i;
  }

  let runningTaxable = 0;
  let runningCgst = 0;
  let runningSgst = 0;
  const breakdowns = new Array(rows.length);

  for (let i = 0; i < rows.length; i += 1) {
    if (i === adjustmentIndex) continue;
    const cents = lineCents[i];
    const taxable = Math.round(cents / (1 + rate));
    const gst = cents - taxable;
    const cgst = Math.round(gst / 2);
    const sgst = gst - cgst;
    runningTaxable += taxable;
    runningCgst += cgst;
    runningSgst += sgst;
    breakdowns[i] = {
      taxableAmount: fromCents(taxable),
      cgst: fromCents(cgst),
      sgst: fromCents(sgst),
      netAmount: fromCents(cents),
    };
  }

  breakdowns[adjustmentIndex] = {
    taxableAmount: fromCents(targetTaxableCents - runningTaxable),
    cgst: fromCents(targetCgstCents - runningCgst),
    sgst: fromCents(targetSgstCents - runningSgst),
    netAmount: fromCents(lineCents[adjustmentIndex]),
  };

  return breakdowns;
};

const pickFiniteNumber = (source = {}, keys = []) => {
  for (const key of keys) {
    const value = source?.[key];
    if (value === undefined || value === null || value === "") continue;
    const numeric = Number(typeof value === "string" ? value.replace(/[^0-9.-]/g, "") : value);
    if (Number.isFinite(numeric)) return numeric;
  }
  return undefined;
};

export const hydrateSavedServiceTotals = (bill = {}, fallbackTotals = {}) => {
  const backendTotal = pickFiniteNumber(bill, [
    "totalAmount",
    "TotalAmount",
    "netAmount",
    "NetAmount",
    "payableAmount",
    "PayableAmount",
    "grandTotal",
    "GrandTotal",
  ]);
  if (backendTotal === undefined) return fallbackTotals;

  const billingType = String(bill?.billingType || bill?.BillingType || bill?.type || "").toLowerCase();
  const isLab = billingType === "lab" || billingType === "diagnostic";

  const explicitGstPct = pickFiniteNumber(bill, ["gstPercentage", "GstPercentage"]);
  const explicitCgstAmt = pickFiniteNumber(bill, ["cgstAmount", "CgstAmount", "CGSTAmount"]);
  const explicitSgstAmt = pickFiniteNumber(bill, ["sgstAmount", "SgstAmount", "SGSTAmount"]);
  const explicitIgstAmt = pickFiniteNumber(bill, ["igstAmount", "IgstAmount", "IGSTAmount"]);
  const explicitGstAmt = pickFiniteNumber(bill, ["gstAmount", "GstAmount", "GSTAmount"]);

  const gstPercentage =
    explicitGstPct !== undefined
      ? explicitGstPct
      : explicitGstAmt === 0 && explicitCgstAmt === 0
      ? 0
      : fallbackTotals?.gstPercentage ?? 18;

  const hasTax = gstPercentage > 0 || (explicitGstAmt ?? 0) > 0;
  const cgst = explicitCgstAmt ?? (!hasTax ? 0 : fallbackTotals?.cgst ?? 0);
  const sgst = explicitSgstAmt ?? (!hasTax ? 0 : fallbackTotals?.sgst ?? 0);
  const igst = explicitIgstAmt ?? (!hasTax ? 0 : fallbackTotals?.igst ?? 0);
  const gst = explicitGstAmt ?? cgst + sgst + igst;
  const discountAmount =
    pickFiniteNumber(bill, ["discountAmount", "DiscountAmount"]) ?? fallbackTotals?.discountAmount ?? 0;
  const discountPercentage =
    pickFiniteNumber(bill, ["discountPercentage", "DiscountPercentage"]) ??
    fallbackTotals?.discountPercentage ??
    0;
  const apiSubTotal = pickFiniteNumber(bill, [
    "subTotal",
    "SubTotal",
    "subtotal",
    "Subtotal",
    "medicineCharge",
    "MedicineCharge",
  ]);
  const apiTaxable = pickFiniteNumber(bill, ["taxableAmount", "TaxableAmount"]);
  const labCharge = pickFiniteNumber(bill, ["labCharge", "LabCharge"]);

  const taxInclusive =
    bill?.taxInclusive !== undefined || bill?.TaxInclusive !== undefined
      ? Boolean(bill.taxInclusive ?? bill.TaxInclusive)
      : gstPercentage > 0 &&
        ((isLab && labCharge !== undefined && Math.abs(backendTotal + discountAmount - labCharge) <= 0.05) ||
          Boolean(fallbackTotals?.taxInclusive));

  if (gstPercentage === 0 && gst === 0) {
    const subtotal = apiSubTotal ?? apiTaxable ?? backendTotal + discountAmount;
    const grossTotal = pickFiniteNumber(bill, ["grossTotal", "GrossTotal"]) ?? subtotal;
    return {
      ...fallbackTotals,
      subtotal,
      taxableAmount: apiTaxable ?? backendTotal,
      cgst: 0,
      sgst: 0,
      igst: 0,
      gst: 0,
      grossCgst: 0,
      grossSgst: 0,
      grossGst: 0,
      grossTotal,
      discountPercentage,
      discountAmount,
      total: backendTotal,
      gstPercentage: 0,
      cgstPercentage: 0,
      sgstPercentage: 0,
      taxInclusive: false,
    };
  }

  const subtotal = apiSubTotal ?? fallbackTotals?.subtotal ?? backendTotal;
  const taxableAmount = apiTaxable ?? fallbackTotals?.taxableAmount ?? subtotal;
  const grossTotal = taxInclusive
    ? labCharge ?? backendTotal + discountAmount
    : pickFiniteNumber(bill, ["grossTotal", "GrossTotal"]) ?? subtotal + gst;

  const preDiscountSummary =
    taxInclusive && discountAmount > 0
      ? computeServiceTaxBreakdown({
          grossAmount: grossTotal,
          discountPercent: 0,
          taxInclusive: true,
          gstRate: gstPercentage / 100,
        })
      : null;

  return {
    ...fallbackTotals,
    subtotal,
    taxableAmount,
    cgst,
    sgst,
    gst,
    grossCgst: preDiscountSummary ? preDiscountSummary.grossCgst : cgst,
    grossSgst: preDiscountSummary ? preDiscountSummary.grossSgst : sgst,
    grossGst: preDiscountSummary ? preDiscountSummary.grossGst : gst,
    grossTotal,
    discountPercentage,
    discountAmount,
    total: backendTotal,
    gstPercentage,
    cgstPercentage:
      pickFiniteNumber(bill, ["cgstPercentage", "CgstPercentage"]) ?? gstPercentage / 2,
    sgstPercentage:
      pickFiniteNumber(bill, ["sgstPercentage", "SgstPercentage"]) ?? gstPercentage / 2,
    taxInclusive,
  };
};

