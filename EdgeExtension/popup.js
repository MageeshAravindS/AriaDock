import { normalizeSettings, formatBytes } from "./lib/policy.js";

const SETTING_KEYS = ["enabled", "minSizeMb", "ignoredHosts"];

const form = document.getElementById("settings-form");
const enabledInput = document.getElementById("enabled");
const minSizeInput = document.getElementById("min-size");
const minSizeHint = document.getElementById("min-size-hint");
const ignoredHostsInput = document.getElementById("ignored-hosts");
const saveButton = document.getElementById("save");
const statusLine = document.getElementById("status");

// Do not let a fast click write blank defaults before saved settings load.
saveButton.disabled = true;

function hasSettingValues(data) {
  return Boolean(data) && SETTING_KEYS.some((key) => key in data);
}

async function readArea(name) {
  try {
    const area = chrome.storage && chrome.storage[name];
    if (!area || typeof area.get !== "function") return null;
    const data = await area.get(null);
    return data && typeof data === "object" ? data : null;
  } catch {
    return null;
  }
}

async function writeArea(name, values) {
  try {
    const area = chrome.storage && chrome.storage[name];
    if (!area || typeof area.set !== "function") return false;
    await area.set(values);
    return true;
  } catch {
    return false;
  }
}

async function loadSettings() {
  let data = await readArea("sync");
  if (!hasSettingValues(data)) {
    const local = await readArea("local");
    if (hasSettingValues(local)) data = local;
  }
  return normalizeSettings(data);
}

function applySettings(settings) {
  enabledInput.checked = settings.enabled;
  minSizeInput.value = String(settings.minSizeMb);
  ignoredHostsInput.value = settings.ignoredHosts.join("\n");
}

function updateSizeHint() {
  if (minSizeInput.value.trim() === "") {
    minSizeHint.textContent = "Downloads smaller than 1 MB stay in Edge.";
    return;
  }
  const { minSizeMb } = normalizeSettings({ minSizeMb: minSizeInput.value });
  minSizeHint.textContent =
    minSizeMb <= 0
      ? "Every size is handed to AriaDock."
      : `Downloads smaller than ${formatBytes(minSizeMb * 1024 * 1024)} stay in Edge.`;
}

function setStatus(text, state) {
  statusLine.textContent = text;
  if (state) statusLine.dataset.state = state;
  else delete statusLine.dataset.state;
}

async function saveSettings(event) {
  event.preventDefault();
  if (saveButton.disabled) return;

  const settings = normalizeSettings({
    enabled: enabledInput.checked,
    minSizeMb: minSizeInput.value,
    ignoredHosts: ignoredHostsInput.value,
  });
  applySettings(settings);
  updateSizeHint();

  saveButton.disabled = true;
  setStatus("", "");
  try {
    const values = {
      enabled: settings.enabled,
      minSizeMb: settings.minSizeMb,
      ignoredHosts: settings.ignoredHosts,
    };
    // Prefer sync so settings follow the browser profile; local is the fallback
    // when sync is unavailable or over quota.
    const saved = (await writeArea("sync", values)) || (await writeArea("local", values));
    if (saved) setStatus("Saved.", "success");
    else setStatus("Couldn't save settings. Try reopening the popup.", "error");
  } finally {
    saveButton.disabled = false;
  }
}

async function init() {
  try {
    applySettings(await loadSettings());
    updateSizeHint();
  } finally {
    saveButton.disabled = false;
  }
}

form.addEventListener("submit", (event) => {
  saveSettings(event).catch(() => {
    saveButton.disabled = false;
    setStatus("Couldn't save settings. Try reopening the popup.", "error");
  });
});
minSizeInput.addEventListener("input", updateSizeHint);

init().catch(() => {
  applySettings(normalizeSettings(null));
  updateSizeHint();
});
