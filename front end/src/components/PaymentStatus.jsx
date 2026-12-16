import React from "react";
import { formatUtcDateTimeIST } from "../utils/dateTimeFormat";

export const formatPaidDateTime = (value) => {
  return formatUtcDateTimeIST(value, "");
};

export const formatPaymentStatusLabel = (status = "Paid") => {
  const normalizedStatus = String(status || "Paid").trim();
  const compactKey = normalizedStatus.toLowerCase().replace(/[\s_-]+/g, "");

  if (["partiallypaid", "partial", "partialpaid"].includes(compactKey)) return "PARTIALLY PAID";
  if (["paid", "completed", "success", "succeeded", "captured"].includes(compactKey)) return "PAID";
  if (["pending", "awaitingpayment", "created", "initiated", "draft", "unpaid"].includes(compactKey)) return "PENDING";
  if (["cancelled", "canceled"].includes(compactKey)) return "CANCELLED";
  if (["void", "voided"].includes(compactKey)) return "VOIDED";
  if (["failed", "expired"].includes(compactKey)) return compactKey.toUpperCase();
  return normalizedStatus.toUpperCase();
};

export const PaymentStatusBadge = ({ status = "Paid", className = "" }) => {
  const displayLabel = formatPaymentStatusLabel(status);
  const compactKey = displayLabel.toLowerCase().replace(/[\s_-]+/g, "");

  let statusClass = "rc-status-badge-pending";

  if (compactKey === "paid") {
    statusClass = "rc-status-badge-paid";
  } else if (compactKey === "partiallypaid") {
    statusClass = "rc-status-badge-partial";
  } else if (["cancelled", "voided", "failed", "expired"].includes(compactKey)) {
    statusClass = "rc-status-badge-cancelled";
  }

  return (
    <span className={`rc-status-badge ${statusClass} ${className}`.trim()}>
      {displayLabel}
    </span>
  );
};

export const PaidStamp = () => null;

export const PaymentDetails = ({
  paymentStatus = "Paid",
  paidDate,
  paymentMethod,
  transactionId,
}) => {
  if (paymentStatus !== "Paid") return null;

  const formattedDate = paidDate
    ? formatPaidDateTime(paidDate)
    : formatPaidDateTime(new Date());

  return (
    <div className="rc-payment-details">
      <div>
        <strong>Status:</strong> <PaymentStatusBadge status={paymentStatus} />
      </div>
      <div>
        <strong>Paid Date:</strong> {formattedDate}
      </div>
      {paymentMethod && (
        <div>
          <strong>Method:</strong> {paymentMethod}
        </div>
      )}
      {transactionId && (
        <div>
          <strong>Txn ID:</strong> {transactionId}
        </div>
      )}
    </div>
  );
};

export default PaymentStatusBadge;
