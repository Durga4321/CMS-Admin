const MOBILE_DEVICE_PATTERN = /android|iphone|ipad|ipod|mobile/i;

/**
 * Return the normalized metadata accepted by the hospital dynamic QR endpoint.
 * Unknown or mobile environments are rejected instead of guessed.
 */
export function getDesktopPaymentEnvironment(
  browserNavigator = typeof navigator === "undefined" ? null : navigator,
) {
  if (!browserNavigator) return null;

  const userAgent = String(browserNavigator.userAgent || "");
  const platform = String(
    browserNavigator.userAgentData?.platform || browserNavigator.platform || "",
  );
  const deviceDescription = `${platform} ${userAgent}`;
  const lowerPlatform = platform.toLowerCase();

  if (
    browserNavigator.userAgentData?.mobile === true ||
    MOBILE_DEVICE_PATTERN.test(deviceDescription) ||
    (/macintel/i.test(platform) && Number(browserNavigator.maxTouchPoints) > 1)
  ) {
    return null;
  }

  let desktopOs = null;
  if (/windows|^win/i.test(deviceDescription)) {
    desktopOs = "windows";
  } else if (/macintosh|mac os|macos/i.test(deviceDescription)) {
    desktopOs = "macos";
  } else if (/linux|x11/i.test(deviceDescription)) {
    desktopOs = "linux";
  } else if (/chrome\s?os|cros|freebsd|openbsd|netbsd|haiku/i.test(deviceDescription)) {
    desktopOs = "others";
  } else if (browserNavigator.userAgentData?.mobile === false && lowerPlatform) {
    // The browser explicitly identifies this as non-mobile; the backend
    // represents desktop operating systems outside its named set as "others".
    desktopOs = "others";
  }

  if (!desktopOs) return null;

  const brands = (browserNavigator.userAgentData?.brands || [])
    .map(({ brand }) => String(brand || "").toLowerCase());
  const hasBrand = (pattern) => brands.some((brand) => pattern.test(brand));
  let desktopBrowser = "others";

  if (hasBrand(/microsoft edge/) || /(?:edg|edge|edga|edgios)\//i.test(userAgent)) {
    desktopBrowser = "edge";
  } else if (/firefox\//i.test(userAgent)) {
    desktopBrowser = "firefox";
  } else if (/safari\//i.test(userAgent) && !/(?:chrome|chromium|crios|edg)\//i.test(userAgent)) {
    desktopBrowser = "safari";
  } else if (/opr\//i.test(userAgent) || /vivaldi\//i.test(userAgent) || browserNavigator.brave) {
    desktopBrowser = "others";
  } else if (hasBrand(/google chrome/) || (!brands.length && /(?:chrome|chromium)\//i.test(userAgent))) {
    desktopBrowser = "chrome";
  }

  return { desktopBrowser, desktopOs };
}
