// Download interception policy. This module is deliberately free of chrome.*
// APIs so the extension service worker and Node tests share the same rules.

export const DEFAULT_SETTINGS = {
  enabled: true,
  minSizeMb: 1,
  ignoredHosts: [],
};

const MIN_SIZE_MB = 0;
const MAX_SIZE_MB = 10000;

function finiteNumber(value) {
  if (typeof value === "number") return Number.isFinite(value) ? value : null;
  if (typeof value === "string" && value.trim() !== "") {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : null;
  }
  return null;
}

function cleanHost(value) {
  if (typeof value !== "string") return "";
  let host = value.trim().toLowerCase();
  if (!host) return "";
  if (host.includes("://")) {
    try {
      host = new URL(host).hostname;
    } catch {
      return "";
    }
  } else {
    host = host.replace(/^\*\./, "").replace(/^\.+/, "");
    try {
      host = new URL("http://" + host).hostname;
    } catch {
      return "";
    }
  }
  host = host.replace(/^\*\./, "").replace(/^\.+/, "").replace(/\.+$/, "");
  if (!host || host === "*" || /[\s/?#@]/.test(host)) return "";
  return host;
}

function normalizeHostList(input) {
  let values;
  if (Array.isArray(input)) values = input;
  else if (typeof input === "string") values = input.split(/[\n,]+/);
  else return [];

  const seen = new Set();
  const hosts = [];
  for (const value of values) {
    const host = cleanHost(value);
    if (!host || seen.has(host)) continue;
    seen.add(host);
    hosts.push(host);
  }
  return hosts;
}

export function normalizeSettings(raw) {
  const source = raw !== null && typeof raw === "object" && !Array.isArray(raw) ? raw : {};
  const size = finiteNumber(source.minSizeMb);
  return {
    enabled: typeof source.enabled === "boolean" ? source.enabled : DEFAULT_SETTINGS.enabled,
    minSizeMb:
      size === null ? DEFAULT_SETTINGS.minSizeMb : Math.min(MAX_SIZE_MB, Math.max(MIN_SIZE_MB, size)),
    ignoredHosts: normalizeHostList(source.ignoredHosts),
  };
}

export function hostOf(url) {
  if (typeof url !== "string" || url.trim() === "") return "";
  try {
    return new URL(url.trim()).hostname.toLowerCase().replace(/\.+$/, "");
  } catch {
    return "";
  }
}

export function isIgnoredHost(host, list) {
  const target = typeof host === "string" ? host.trim().toLowerCase().replace(/\.+$/, "") : "";
  if (!target) return false;
  return normalizeHostList(list).some(
    (entry) => target === entry || target.endsWith("." + entry)
  );
}

export function shouldIntercept(download, settings) {
  if (!download || typeof download !== "object") return { intercept: false, reason: "invalid" };

  const options = normalizeSettings(settings);
  if (!options.enabled) return { intercept: false, reason: "disabled" };
  if (download.incognito) return { intercept: false, reason: "incognito" };
  if (download.byExtensionId) return { intercept: false, reason: "by-extension" };
  if (download.state !== "in_progress") return { intercept: false, reason: "state" };
  if (download.paused) return { intercept: false, reason: "paused" };

  let protocol = "";
  try {
    protocol = new URL(String(download.url || "")).protocol;
  } catch {
    protocol = "";
  }
  if (protocol !== "http:" && protocol !== "https:") return { intercept: false, reason: "protocol" };

  if (isIgnoredHost(hostOf(download.url), options.ignoredHosts)) {
    return { intercept: false, reason: "ignored-host" };
  }

  const total = download.totalBytes;
  if (typeof total === "number" && Number.isFinite(total) && total > 0) {
    if (total < options.minSizeMb * 1024 * 1024) return { intercept: false, reason: "too-small" };
  }

  // Zero, negative, or missing sizes are unknown, so the manager still gets a look.
  return { intercept: true, reason: "ok" };
}

export function isMagnetUrl(url) {
  if (typeof url !== "string") return false;
  const text = url.trim();
  if (!text || text.length > 8192 || /[\r\n]/.test(text)) return false;
  return /^magnet:\?/i.test(text) && /(?:^|[?&])xt=urn:(?:btih|btmh):/i.test(text);
}

export function formatBytes(bytes) {
  const value = typeof bytes === "number" && Number.isFinite(bytes) ? bytes : 0;
  if (value <= 0) return "0 B";

  const units = ["B", "KB", "MB", "GB", "TB", "PB"];
  let size = value;
  let unit = 0;
  while (size >= 1024 && unit < units.length - 1) {
    size /= 1024;
    unit += 1;
  }

  const text = unit === 0 ? String(Math.round(size)) : size.toFixed(1).replace(/\.0$/, "");
  return text + " " + units[unit];
}
