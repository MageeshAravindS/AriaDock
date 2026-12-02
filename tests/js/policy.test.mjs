import test from "node:test";
import assert from "node:assert/strict";

import {
  DEFAULT_SETTINGS,
  normalizeSettings,
  hostOf,
  isIgnoredHost,
  isMagnetUrl,
  shouldIntercept,
  formatBytes,
} from "../../EdgeExtension/lib/policy.js";

const MB = 1024 * 1024;

function download(overrides = {}) {
  return {
    url: "https://files.example.com/archive.zip",
    state: "in_progress",
    paused: false,
    totalBytes: 5 * MB,
    incognito: false,
    byExtensionId: undefined,
    ...overrides,
  };
}

test("defaults are used for missing or garbage settings", () => {
  assert.deepEqual(DEFAULT_SETTINGS, { enabled: true, minSizeMb: 1, ignoredHosts: [] });
  assert.deepEqual(normalizeSettings(null), DEFAULT_SETTINGS);
  assert.deepEqual(normalizeSettings(undefined), DEFAULT_SETTINGS);
  assert.deepEqual(normalizeSettings("nonsense"), DEFAULT_SETTINGS);
  assert.deepEqual(normalizeSettings(42), DEFAULT_SETTINGS);
  assert.deepEqual(normalizeSettings([]), DEFAULT_SETTINGS);
  assert.deepEqual(normalizeSettings({}), DEFAULT_SETTINGS);
});

test("normalizeSettings preserves booleans and clamps the size range", () => {
  assert.equal(normalizeSettings({ enabled: false }).enabled, false);
  assert.equal(normalizeSettings({ enabled: "false" }).enabled, true);
  assert.equal(normalizeSettings({ minSizeMb: -5 }).minSizeMb, 0);
  assert.equal(normalizeSettings({ minSizeMb: 0 }).minSizeMb, 0);
  assert.equal(normalizeSettings({ minSizeMb: 50000 }).minSizeMb, 10000);
  assert.equal(normalizeSettings({ minSizeMb: 2.5 }).minSizeMb, 2.5);
  assert.equal(normalizeSettings({ minSizeMb: "2.5" }).minSizeMb, 2.5);
  assert.equal(normalizeSettings({ minSizeMb: "garbage" }).minSizeMb, 1);
  assert.equal(normalizeSettings({ minSizeMb: Number.NaN }).minSizeMb, 1);
  assert.equal(normalizeSettings({ minSizeMb: Number.POSITIVE_INFINITY }).minSizeMb, 1);
});

test("normalizeSettings dedupes, trims, and lowercases ignored hosts", () => {
  assert.deepEqual(
    normalizeSettings({
      ignoredHosts: [
        "Example.com",
        " example.com ",
        "a.example.com",
        "https://b.example.org/path",
        "*.c.example.net",
        "",
        "*",
        "not a host",
      ],
    }).ignoredHosts,
    ["example.com", "a.example.com", "b.example.org", "c.example.net"]
  );

  assert.deepEqual(
    normalizeSettings({ ignoredHosts: "One.com, two.com\nTHREE.com\none.com" }).ignoredHosts,
    ["one.com", "two.com", "three.com"]
  );

  assert.deepEqual(normalizeSettings({ ignoredHosts: 123 }).ignoredHosts, []);
});

test("normalizeSettings does not mutate the raw object", () => {
  const raw = { enabled: false, minSizeMb: -2, ignoredHosts: ["Example.com"] };
  const result = normalizeSettings(raw);
  assert.equal(result.enabled, false);
  assert.equal(raw.minSizeMb, -2);
  assert.deepEqual(raw.ignoredHosts, ["Example.com"]);
  assert.notEqual(result.ignoredHosts, raw.ignoredHosts);
});

test("hostOf returns a lowercase hostname or an empty string", () => {
  assert.equal(hostOf("https://Example.COM/path?q=1#frag"), "example.com");
  assert.equal(hostOf("HTTP://Sub.Example.com:8080/file"), "sub.example.com");
  assert.equal(hostOf("https://example.com./file"), "example.com");
  assert.equal(hostOf("ftp://files.example.com/file"), "files.example.com");
  assert.equal(hostOf("https://[::1]:8080/file"), "[::1]");
  assert.equal(hostOf("example.com/file"), "");
  assert.equal(hostOf(""), "");
  assert.equal(hostOf(null), "");
  assert.equal(hostOf(42), "");
});

test("isIgnoredHost matches exact hosts and parent domains", () => {
  const list = ["example.com", "files.example.org"];
  assert.equal(isIgnoredHost("example.com", list), true);
  assert.equal(isIgnoredHost("a.example.com", list), true);
  assert.equal(isIgnoredHost("deep.a.example.com", list), true);
  assert.equal(isIgnoredHost("files.example.org", list), true);
  assert.equal(isIgnoredHost("other.org", list), false);
  assert.equal(isIgnoredHost("notexample.com", list), false);
  assert.equal(isIgnoredHost("example.com.evil", list), false);
  assert.equal(isIgnoredHost("badfiles.example.org", list), false);
});

test("isIgnoredHost is case-insensitive and tolerates decorated list entries", () => {
  assert.equal(isIgnoredHost("A.EXAMPLE.COM", ["EXAMPLE.COM"]), true);
  assert.equal(isIgnoredHost("a.example.com", [".example.com"]), true);
  assert.equal(isIgnoredHost("a.example.com", ["*.example.com"]), true);
  assert.equal(isIgnoredHost("a.example.com", "https://example.com/download"), true);
  assert.equal(isIgnoredHost("a.example.com", []), false);
  assert.equal(isIgnoredHost("", ["example.com"]), false);
});

test("shouldIntercept accepts a normal HTTP download", () => {
  assert.deepEqual(shouldIntercept(download(), DEFAULT_SETTINGS), {
    intercept: true,
    reason: "ok",
  });
  assert.equal(shouldIntercept(download({ url: "http://example.com/file" })).intercept, true);
});

test("shouldIntercept intercepts unknown sizes", () => {
  for (const totalBytes of [0, -1, undefined, Number.NaN]) {
    assert.equal(shouldIntercept(download({ totalBytes })).intercept, true);
  }
});

test("shouldIntercept rejects downloads when interception is disabled", () => {
  const result = shouldIntercept(download(), { enabled: false });
  assert.deepEqual(result, { intercept: false, reason: "disabled" });
});

test("shouldIntercept rejects incognito and extension downloads", () => {
  assert.deepEqual(shouldIntercept(download({ incognito: true })), {
    intercept: false,
    reason: "incognito",
  });
  assert.deepEqual(shouldIntercept(download({ byExtensionId: "extension-id" })), {
    intercept: false,
    reason: "by-extension",
  });
  assert.equal(shouldIntercept(download({ byExtensionId: "" })).intercept, true);
});

test("shouldIntercept rejects downloads that are not actively progressing", () => {
  assert.deepEqual(shouldIntercept(download({ state: "complete" })), {
    intercept: false,
    reason: "state",
  });
  assert.deepEqual(shouldIntercept(download({ state: undefined })), {
    intercept: false,
    reason: "state",
  });
  assert.deepEqual(shouldIntercept(download({ paused: true })), {
    intercept: false,
    reason: "paused",
  });
});

test("shouldIntercept rejects non-HTTP protocols and invalid URLs", () => {
  for (const url of [
    "ftp://files.example.com/file",
    "chrome-extension://abc/file",
    "file:///C:/file.zip",
    "about:blank",
    "",
    "not a url",
  ]) {
    assert.deepEqual(shouldIntercept(download({ url })), {
      intercept: false,
      reason: "protocol",
    });
  }
});

test("shouldIntercept rejects ignored hosts including subdomains", () => {
  const settings = { ignoredHosts: ["example.com"] };
  assert.deepEqual(shouldIntercept(download({ url: "https://a.example.com/file" }), settings), {
    intercept: false,
    reason: "ignored-host",
  });
  assert.deepEqual(
    shouldIntercept(download({ url: "https://notexample.com/file" }), settings),
    { intercept: true, reason: "ok" }
  );
});

test("shouldIntercept rejects known sizes below the minimum", () => {
  assert.deepEqual(shouldIntercept(download({ totalBytes: 0.5 * MB }), { minSizeMb: 1 }), {
    intercept: false,
    reason: "too-small",
  });
  assert.equal(shouldIntercept(download({ totalBytes: 1 * MB }), { minSizeMb: 1 }).intercept, true);
  assert.equal(shouldIntercept(download({ totalBytes: 0.5 * MB }), { minSizeMb: 0 }).intercept, true);
  assert.equal(shouldIntercept(download({ totalBytes: 0.5 * MB }), { minSizeMb: 2 }).intercept, false);
});

test("shouldIntercept applies rules in priority order", () => {
  const conflicting = {
    incognito: true,
    byExtensionId: "extension-id",
    state: "complete",
    paused: true,
  };
  assert.equal(shouldIntercept(download(conflicting), { enabled: false }).reason, "disabled");
  assert.equal(shouldIntercept(download(conflicting)).reason, "incognito");
  assert.equal(
    shouldIntercept(download({ ...conflicting, incognito: false })).reason,
    "by-extension"
  );
});

test("shouldIntercept tolerates missing settings and a missing download", () => {
  assert.equal(shouldIntercept(download(), undefined).intercept, true);
  assert.equal(shouldIntercept(download(), null).intercept, true);
  assert.deepEqual(shouldIntercept(null), { intercept: false, reason: "invalid" });
  assert.deepEqual(shouldIntercept(undefined), { intercept: false, reason: "invalid" });
});

test("formatBytes uses binary units and trims trailing zeroes", () => {
  assert.equal(formatBytes(0), "0 B");
  assert.equal(formatBytes(-10), "0 B");
  assert.equal(formatBytes(Number.NaN), "0 B");
  assert.equal(formatBytes(undefined), "0 B");
  assert.equal(formatBytes(512), "512 B");
  assert.equal(formatBytes(1023), "1023 B");
  assert.equal(formatBytes(1024), "1 KB");
  assert.equal(formatBytes(1536), "1.5 KB");
  assert.equal(formatBytes(1.5 * MB), "1.5 MB");
  assert.equal(formatBytes(5 * 1024 ** 3), "5 GB");
  assert.equal(formatBytes(1024 ** 4), "1 TB");
  assert.equal(formatBytes(1024 ** 5), "1 PB");
});

test("isMagnetUrl validates magnet links for context menu grabbing", () => {
  assert.equal(isMagnetUrl("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=Demo"), true);
  assert.equal(isMagnetUrl("MAGNET:?dn=Demo&xt=urn:btmh:1220abcdef"), true);
  assert.equal(isMagnetUrl("https://example.com/file.torrent"), false);
  assert.equal(isMagnetUrl("magnet:?dn=MissingHash"), false);
  assert.equal(isMagnetUrl("magnet:?xt=urn:btih:abc\n"), false);
  assert.equal(isMagnetUrl(null), false);
});
