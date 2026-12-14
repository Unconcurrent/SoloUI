const versionLabel = document.querySelector("#release-version");
const downloadLink = document.querySelector(".download");

function windowsRelease(manifest) {
  if (manifest?.schemaVersion !== 1 || !Array.isArray(manifest.releases)) return;

  let latest;
  for (const release of manifest.releases) {
    if (release?.platform !== "windows" || release.architecture !== "x64" ||
        release.runtime !== "paired" || typeof release.version !== "string" ||
        !/^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.test(release.version) ||
        !Number.isSafeInteger(release.sizeBytes) || release.sizeBytes <= 0 ||
        release.path !== `/releases/windows-x64/${release.version}/SoloTerm-Setup-x64.exe`) continue;

    const parts = release.version.split(".").map(Number);
    if (parts.some(part => part > 2147483647)) continue;
    const firstDifference = latest && parts.findIndex((part, i) => part !== latest.parts[i]);
    if (!latest || (firstDifference >= 0 && parts[firstDifference] > latest.parts[firstDifference])) {
      latest = { version: release.version, path: release.path, parts };
    }
  }

  return latest;
}

async function showVersion() {
  try {
    const response = await fetch("/updates/stable.json", { cache: "no-cache" });
    const release = response.ok && windowsRelease(await response.json());
    if (release) {
      downloadLink.href = release.path;
      versionLabel.textContent = `Version ${release.version}`;
      return;
    }
  } catch {
    // The stable download remains available without release metadata.
  }
  versionLabel.textContent = "Release version unavailable";
}

showVersion();
