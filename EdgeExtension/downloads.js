// Pauses eligible Edge downloads while the native AriaDock host asks the user
// where the transfer should go. The Edge copy stays paused until the host
// explicitly replies "manager"; every other outcome, including a disconnect,
// resumes it.

import { isMagnetUrl, normalizeSettings, shouldIntercept } from "./lib/policy.js";

const NATIVE_HOST = "local.aria2.manager";
const MAGNET_MENU_ID = "ariadock-grab-magnet";
const SETTING_KEYS = ["enabled", "minSizeMb", "ignoredHosts"];

let settingsCache = null;
let settingsPromise = null;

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

async function loadSettings() {
  let raw = await readArea("sync");
  if (!hasSettingValues(raw)) {
    const local = await readArea("local");
    if (hasSettingValues(local)) raw = local;
  }
  return normalizeSettings(raw);
}

async function getSettings() {
  if (settingsCache) return settingsCache;
  if (!settingsPromise) {
    settingsPromise = loadSettings()
      .catch(() => normalizeSettings(null))
      .then((settings) => {
        settingsCache = settings;
        return settings;
      })
      .finally(() => {
        settingsPromise = null;
      });
  }
  return settingsPromise;
}

function applyStorageChange(changes, areaName) {
  if (areaName !== "sync" && areaName !== "local") return;
  if (!changes || !SETTING_KEYS.some((key) => key in changes)) return;
  try {
    // Patch the cache immediately so popup edits apply to the next download.
    const patch = {};
    for (const key of SETTING_KEYS) {
      if (changes[key]) patch[key] = changes[key].newValue;
    }
    settingsCache = normalizeSettings({ ...(settingsCache || {}), ...patch });
  } catch {
    settingsCache = null; // Re-read from storage on the next download.
  }
}

function watchStorage() {
  try {
    const onChanged = chrome.storage && chrome.storage.onChanged;
    if (onChanged && typeof onChanged.addListener === "function") {
      onChanged.addListener((changes, areaName) => {
        try {
          applyStorageChange(changes, areaName);
        } catch {
          // A listener must never throw into the extension runtime.
        }
      });
    }
  } catch {
    // Settings simply stay at their defaults if storage is unavailable.
  }
}

async function pauseDownload(id) {
  try {
    await chrome.downloads.pause(id);
    return true;
  } catch {
    return false; // Edge may already have finished a small download.
  }
}

async function resumeDownload(id) {
  try {
    await chrome.downloads.resume(id);
  } catch {
    // The item may have been removed or completed in Edge.
  }
}

async function cancelDownload(id) {
  try {
    await chrome.downloads.cancel(id);
  } catch {
    // The manager already has the transfer, so leave Edge alone if this fails.
  }
}

function handOff(item, download) {
  return new Promise((resolve) => {
    let port = null;
    let answered = false;

    const finish = (toManager) => {
      if (answered) return;
      answered = true;
      try {
        if (port) port.disconnect();
      } catch {
        // The host already closed the port.
      }
      const action = toManager ? cancelDownload(item.id) : resumeDownload(item.id);
      action.then(resolve, resolve);
    };

    try {
      port = chrome.runtime.connectNative(NATIVE_HOST);
    } catch {
      finish(false);
      return;
    }

    try {
      port.onDisconnect.addListener(() => {
        try {
          const error = chrome.runtime.lastError;
          if (error) console.warn("AriaDock host disconnected:", error.message);
        } catch {
          // lastError is only readable inside the callback.
        }
        // A closed port means the host crashed, was killed, or never answered.
        if (!answered) finish(false);
      });

      port.onMessage.addListener((reply) => {
        // Only an explicit "manager" reply transfers ownership. Unknown replies,
        // nulls, and malformed objects all leave the Edge download intact.
        finish(Boolean(reply) && reply.result === "manager");
      });

      port.postMessage({
        url: download.url,
        userAgent:
          typeof navigator !== "undefined" && navigator.userAgent ? navigator.userAgent : "",
        size: String(
          typeof download.totalBytes === "number" && Number.isFinite(download.totalBytes)
            ? download.totalBytes
            : 0
        ),
        referrer: typeof item.referrer === "string" ? item.referrer : "",
      });
    } catch {
      finish(false);
    }
  });
}

async function handleCreated(item) {
  let paused = false;
  try {
    if (!item || typeof item.id !== "number") return;

    const settings = await getSettings();
    const download = {
      url: item.finalUrl || item.url || "",
      state: item.state,
      paused: item.paused,
      totalBytes: item.totalBytes,
      incognito: item.incognito,
      byExtensionId: item.byExtensionId,
    };
    if (!shouldIntercept(download, settings).intercept) return;

    paused = await pauseDownload(item.id);
    if (!paused) return;
    await handOff(item, download);
  } catch (error) {
    console.warn("AriaDock could not handle this download:", error);
    // Never leave a download we paused stranded because of an unexpected error.
    if (paused) await resumeDownload(item.id);
  }
}

function registerMagnetMenu() {
  try {
    const menus = chrome.contextMenus;
    if (!menus || typeof menus.create !== "function") return;
    menus.removeAll(() => {
      try {
        menus.create({
          id: MAGNET_MENU_ID,
          title: "Download with AriaDock",
          contexts: ["link"],
          targetUrlPatterns: ["magnet:*"],
        });
      } catch (error) {
        console.warn("AriaDock could not create magnet context menu:", error);
      }
    });
  } catch (error) {
    console.warn("AriaDock context menu setup failed:", error);
  }
}

function handOffMagnet(url) {
  try {
    chrome.runtime.sendNativeMessage(
      NATIVE_HOST,
      {
        url,
        userAgent: typeof navigator !== "undefined" && navigator.userAgent ? navigator.userAgent : "",
        size: "0",
        referrer: "",
      },
      () => {
        // Reading lastError prevents unchecked runtime.lastError warnings if the host exits early.
        void chrome.runtime.lastError;
      }
    );
  } catch (error) {
    console.warn("AriaDock could not hand off magnet link:", error);
  }
}

function start() {
  try {
    chrome.downloads.onCreated.addListener((item) => {
      // The listener itself must never throw, so all work stays in this promise.
      handleCreated(item).catch((error) => {
        console.warn("AriaDock download listener failed:", error);
      });
    });
  } catch (error) {
    console.warn("AriaDock could not watch downloads:", error);
  }

  try {
    if (chrome.runtime && chrome.runtime.onInstalled) {
      chrome.runtime.onInstalled.addListener(registerMagnetMenu);
    }
    if (chrome.runtime && chrome.runtime.onStartup) {
      chrome.runtime.onStartup.addListener(registerMagnetMenu);
    }
    if (chrome.contextMenus && chrome.contextMenus.onClicked) {
      chrome.contextMenus.onClicked.addListener((info) => {
        if (info && info.menuItemId === MAGNET_MENU_ID && isMagnetUrl(info.linkUrl)) {
          handOffMagnet(info.linkUrl);
        }
      });
    }
    registerMagnetMenu();
  } catch (error) {
    console.warn("AriaDock could not register magnet menu:", error);
  }
}

watchStorage();
start();
