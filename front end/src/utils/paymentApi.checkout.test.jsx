import { readCheckoutOrder, runVerifiedCheckout, runVerifiedUpiQrElement } from "./paymentApi";
import { validateUniqueMobileNumber } from "./mobileUniqueness";

function makeJwtWithRole(role) {
  const header = btoa(JSON.stringify({ alg: "HS256", typ: "JWT" }));
  const payload = btoa(
    JSON.stringify({
      "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": role,
      exp: Math.floor(Date.now() / 1000) + 3600,
    })
  );
  return `${header}.${payload}.sig`;
}

describe("Cashfree checkout domain safety & mobile uniqueness guards", () => {
  const originalLocation = window.location;

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    jest.restoreAllMocks();
  });

  afterEach(() => {
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: originalLocation,
    });
    delete global.fetch;
  });

  it("redirects away from www.pulseleef.com before opening Cashfree production checkout", async () => {
    const replaceMock = jest.fn();
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        hostname: "www.pulseleef.com",
        pathname: "/subscription",
        search: "?plan=11",
        hash: "#pay",
        replace: replaceMock,
      },
    });

    const loadMock = jest.fn();
    const verifyMock = jest.fn();

    await expect(
      runVerifiedCheckout({
        response: { localOrderId: "loc-1", paymentSessionId: "sess_live_1", mode: "Live" },
        verify: verifyMock,
        load: loadMock,
      })
    ).rejects.toThrow(/https:\/\/pulseleef\.com/i);

    expect(replaceMock).toHaveBeenCalledWith("https://pulseleef.com/subscription?plan=11#pay");
    expect(loadMock).not.toHaveBeenCalled();
    expect(verifyMock).not.toHaveBeenCalled();
  });

  it("redirects away from http://pulseleef.com to https://pulseleef.com before opening Cashfree production checkout", async () => {
    const replaceMock = jest.fn();
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        origin: "http://pulseleef.com",
        protocol: "http:",
        hostname: "pulseleef.com",
        pathname: "/subscription",
        search: "?order_id=cms-1",
        hash: "",
        replace: replaceMock,
      },
    });

    const loadMock = jest.fn();
    const verifyMock = jest.fn();

    await expect(
      runVerifiedCheckout({
        response: { purchaseId: 42, orderId: "cms-1", paymentSessionId: "sess_live_http", mode: "Live" },
        verify: verifyMock,
        load: loadMock,
      })
    ).rejects.toThrow(/https:\/\/pulseleef\.com/i);

    expect(replaceMock).toHaveBeenCalledWith("https://pulseleef.com/subscription?order_id=cms-1");
    expect(loadMock).not.toHaveBeenCalled();
    expect(verifyMock).not.toHaveBeenCalled();
  });

  it("launches Cashfree production modal on pulseleef.com, logs window.location.origin, and calls backend verify without exposing secrets", async () => {
    const infoSpy = jest.spyOn(console, "info").mockImplementation(() => {});
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        origin: "https://pulseleef.com",
        protocol: "https:",
        hostname: "pulseleef.com",
        pathname: "/pharmacy/billing",
        search: "",
        hash: "",
        replace: jest.fn(),
      },
    });

    const checkoutMock = jest.fn().mockResolvedValue({ paymentDetails: { paymentMessage: "Finished" } });
    const cashfreeFactory = jest.fn(() => ({ checkout: checkoutMock }));
    const verifyMock = jest.fn().mockResolvedValue({ verified: true, status: "Paid" });

    const outcome = await runVerifiedCheckout({
      response: { localOrderId: "loc-live-2", paymentSessionId: "sess_live_2", mode: "Live" },
      verify: verifyMock,
      load: async () => cashfreeFactory,
    });

    expect(infoSpy).toHaveBeenCalledWith(
      "[CashfreeCheckout] Initializing checkout",
      expect.objectContaining({
        origin: "https://pulseleef.com",
        hostname: "pulseleef.com",
        mode: "production",
        localOrderId: "loc-live-2",
        hasPaymentSessionId: true,
      })
    );
    expect(cashfreeFactory).toHaveBeenCalledWith({ mode: "production" });
    expect(checkoutMock).toHaveBeenCalledWith({
      paymentSessionId: "sess_live_2",
      redirectTarget: "_modal",
    });
    expect(verifyMock).toHaveBeenCalledWith({});
    expect(outcome).toEqual({ verified: true, status: "Paid" });
  });

  it("logs window.location.origin and orderId for CMS subscription Live checkout without modifying paymentSessionId", async () => {
    const infoSpy = jest.spyOn(console, "info").mockImplementation(() => {});
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        origin: "https://pulseleef.com",
        protocol: "https:",
        hostname: "pulseleef.com",
        pathname: "/subscription",
        search: "",
        hash: "",
        replace: jest.fn(),
      },
    });

    const exactSessionId = "session_exact_Preserved_12345_XYZ";
    const checkoutMock = jest.fn().mockResolvedValue({ paymentDetails: { paymentMessage: "Finished" } });
    const cashfreeFactory = jest.fn(() => ({ checkout: checkoutMock }));
    const verifyMock = jest.fn().mockResolvedValue({ paymentConfirmed: true, paymentStatus: "Paid" });

    await runVerifiedCheckout({
      response: {
        purchaseId: 99,
        orderId: "cms-d662659fa4ca47d5b605eb5cde0c4138",
        cfOrderId: "cf_99",
        paymentSessionId: exactSessionId,
        mode: "Live",
      },
      verify: verifyMock,
      load: async () => cashfreeFactory,
    });

    expect(infoSpy).toHaveBeenCalledWith(
      "[CashfreeCheckout] Initializing checkout",
      expect.objectContaining({
        origin: "https://pulseleef.com",
        hostname: "pulseleef.com",
        mode: "production",
        orderId: "cms-d662659fa4ca47d5b605eb5cde0c4138",
        purchaseId: 99,
        hasPaymentSessionId: true,
      })
    );
    expect(cashfreeFactory).toHaveBeenCalledWith({ mode: "production" });
    expect(checkoutMock).toHaveBeenCalledWith({
      paymentSessionId: exactSessionId,
      redirectTarget: "_modal",
    });
  });

  it("maps Test mode to sandbox Cashfree SDK mode without domain redirect", () => {
    const parsed = readCheckoutOrder({
      data: {
        localOrderId: "loc-sb-1",
        paymentSessionId: "sess_test_1",
        mode: "Test",
      },
    });

    expect(parsed).toEqual({
      localOrderId: "loc-sb-1",
      options: { paymentSessionId: "sess_test_1", mode: "sandbox" },
    });
  });

  it("avoids forbidden role-inaccessible mobile uniqueness probes while checking permitted sources", async () => {
    localStorage.setItem("token", makeJwtWithRole("Patient"));
    const fetchMock = jest.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: async () => [],
      text: async () => "[]",
    });
    global.fetch = fetchMock;

    await expect(validateUniqueMobileNumber("9876543210")).resolves.toBe("");
    expect(fetchMock).not.toHaveBeenCalled();

    fetchMock.mockClear();
    localStorage.setItem("token", makeJwtWithRole("Pharmacist"));
    await expect(validateUniqueMobileNumber("9876543210")).resolves.toBe("");
    const calledUrls = fetchMock.mock.calls.map(([url]) => String(url).toLowerCase());
    expect(calledUrls.some((url) => url.endsWith("/api/admins"))).toBe(false);
    expect(calledUrls.some((url) => url.endsWith("/api/users"))).toBe(false);
  });

  it("extracts nested and PascalCase LocalOrderId safely for verification", () => {
    expect(
      readCheckoutOrder({
        data: {
          order: { LocalOrderId: "  loc-nested-77  " },
          paymentSessionId: "sess_nested_1",
          mode: "Live",
        },
      })
    ).toEqual({
      localOrderId: "loc-nested-77",
      options: { paymentSessionId: "sess_nested_1", mode: "production" },
    });
  });

  it("sends restart=true query parameter only when explicit subscription payment restart is requested", async () => {
    const { resumeCmsSubscriptionPayment } = await import("./paymentApi");
    const fetchSpy = jest.fn().mockResolvedValue({
      ok: true,
      status: 200,
      text: async () => JSON.stringify({ orderId: "cms-restarted-1", paymentSessionId: "sess_r_1", mode: "Live", reusedExistingOrder: false }),
    });
    const prevFetch = global.fetch;
    global.fetch = fetchSpy;
    localStorage.setItem("token", makeJwtWithRole("Admin"));
    try {
      await resumeCmsSubscriptionPayment(4);
      await resumeCmsSubscriptionPayment(4, { restart: true });
    } finally {
      global.fetch = prevFetch;
    }

    expect(fetchSpy).toHaveBeenCalledTimes(2);
    expect(String(fetchSpy.mock.calls[0][0])).toMatch(/\/cms\/subscription-payments\/4\/resume$/);
    expect(String(fetchSpy.mock.calls[1][0])).toMatch(/\/cms\/subscription-payments\/4\/resume\?restart=true$/);
  });

  it("redirects away from www.pulseleef.com and http://pulseleef.com before mounting Cashfree Elements upiQr", async () => {
    const replaceWww = jest.fn();
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        hostname: "www.pulseleef.com",
        pathname: "/reception/billing",
        search: "?bill=43",
        hash: "",
        replace: replaceWww,
      },
    });
    const loadMock = jest.fn();
    const verifyMock = jest.fn();
    const mountTarget = document.createElement("div");

    await expect(
      runVerifiedUpiQrElement({
        response: { localOrderId: "loc-qr-www", paymentSessionId: "sess_qr_live", mode: "Live" },
        mountTarget,
        verify: verifyMock,
        load: loadMock,
      })
    ).rejects.toThrow(/https:\/\/pulseleef\.com/i);
    expect(replaceWww).toHaveBeenCalledWith("https://pulseleef.com/reception/billing?bill=43");
    expect(loadMock).not.toHaveBeenCalled();

    const replaceHttp = jest.fn();
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        origin: "http://pulseleef.com",
        protocol: "http:",
        hostname: "pulseleef.com",
        pathname: "/reception/billing",
        search: "",
        hash: "",
        replace: replaceHttp,
      },
    });
    await expect(
      runVerifiedUpiQrElement({
        response: { localOrderId: "loc-qr-http", paymentSessionId: "sess_qr_live", mode: "Live" },
        mountTarget,
        verify: verifyMock,
        load: loadMock,
      })
    ).rejects.toThrow(/https:\/\/pulseleef\.com/i);
    expect(replaceHttp).toHaveBeenCalledWith("https://pulseleef.com/reception/billing");
    expect(loadMock).not.toHaveBeenCalled();
  });

  it("mounts Cashfree Elements upiQr in production on https://pulseleef.com, invokes cashfree.pay, and calls verify without leaking secrets", async () => {
    const infoSpy = jest.spyOn(console, "info").mockImplementation(() => {});
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        origin: "https://pulseleef.com",
        protocol: "https:",
        hostname: "pulseleef.com",
        pathname: "/reception/billing",
        search: "",
        hash: "",
        replace: jest.fn(),
      },
    });

    const handlers = {};
    const element = {
      mount: jest.fn(() => {
        Promise.resolve().then(() => handlers.ready?.());
      }),
      on: jest.fn((evt, cb) => {
        handlers[evt] = cb;
      }),
      unmount: jest.fn(),
      destroy: jest.fn(),
    };
    const createMock = jest.fn(() => element);
    const payMock = jest.fn().mockImplementation(async () => {
      handlers.paymentrequested?.();
      return { paymentDetails: { paymentMessage: "Finished" } };
    });
    const cashfreeFactory = jest.fn(() => ({ create: createMock, pay: payMock }));
    const verifyMock = jest.fn().mockResolvedValue({ paymentConfirmed: true, status: "Captured" });
    const onReady = jest.fn();
    const onQrDisplayed = jest.fn();
    const mountTarget = document.createElement("div");

    const outcome = await runVerifiedUpiQrElement({
      response: { localOrderId: "loc-qr-ok", paymentSessionId: "sess_secret_qr_123", mode: "Live" },
      mountTarget,
      onReady,
      onQrDisplayed,
      verify: verifyMock,
      load: async () => cashfreeFactory,
    });

    expect(cashfreeFactory).toHaveBeenCalledWith({ mode: "production" });
    expect(createMock).toHaveBeenCalledWith("upiQr", { values: { size: "220px" } });
    expect(element.mount).toHaveBeenCalledWith(mountTarget);
    expect(payMock).toHaveBeenCalledWith({
      paymentMethod: element,
      paymentSessionId: "sess_secret_qr_123",
      redirect: "if_required",
    });
    expect(onReady).toHaveBeenCalled();
    expect(onQrDisplayed).toHaveBeenCalled();
    expect(verifyMock).toHaveBeenCalled();
    expect(outcome).toEqual({ paymentConfirmed: true, status: "Captured" });

    const serializedLogs = JSON.stringify(infoSpy.mock.calls);
    expect(serializedLogs).not.toContain("sess_secret_qr_123");
  });

  it("rejects cleanly on Elements upiQr loaderror or pay() error without calling verify", async () => {
    Object.defineProperty(window, "location", {
      configurable: true,
      writable: true,
      value: {
        origin: "https://pulseleef.com",
        protocol: "https:",
        hostname: "pulseleef.com",
        pathname: "/reception/billing",
        search: "",
        hash: "",
        replace: jest.fn(),
      },
    });

    // Case 1: loaderror emitted during mount
    const handlersErr = {};
    const elementErr = {
      mount: jest.fn(() => {
        handlersErr.loaderror?.({ error: { message: "Origin not approved for Elements" } });
      }),
      on: jest.fn((evt, cb) => {
        handlersErr[evt] = cb;
      }),
      unmount: jest.fn(),
      destroy: jest.fn(),
    };
    const verifyMock = jest.fn();

    await expect(
      runVerifiedUpiQrElement({
        response: { localOrderId: "loc-qr-err1", paymentSessionId: "sess_err_1", mode: "Live" },
        mountTarget: document.createElement("div"),
        verify: verifyMock,
        load: async () => () => ({ create: () => elementErr, pay: jest.fn() }),
      })
    ).rejects.toThrow(/Origin not approved for Elements/i);
    expect(verifyMock).not.toHaveBeenCalled();

    // Case 2: cashfree.pay resolves with { error }
    const handlersPayErr = {};
    const elementPayErr = {
      mount: jest.fn(() => handlersPayErr.ready?.()),
      on: jest.fn((evt, cb) => {
        handlersPayErr[evt] = cb;
      }),
      unmount: jest.fn(),
      destroy: jest.fn(),
    };
    await expect(
      runVerifiedUpiQrElement({
        response: { localOrderId: "loc-qr-err2", paymentSessionId: "sess_err_2", mode: "Live" },
        mountTarget: document.createElement("div"),
        verify: verifyMock,
        load: async () => () => ({
          create: () => elementPayErr,
          pay: jest.fn().mockResolvedValue({ error: { message: "QR session expired" } }),
        }),
      })
    ).rejects.toThrow(/QR session expired/i);
    expect(verifyMock).not.toHaveBeenCalled();
  });
});
