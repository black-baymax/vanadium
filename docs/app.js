(function () {
  "use strict";

  var REPO = "black-baymax/vanadium";
  var FALLBACK_TAG = "v0.1.0";
  var RELEASES_API = "https://api.github.com/repos/" + REPO + "/releases/latest";

  var MATRIX = {
    windows: [
      {
        title: "Windows Installer (x64)",
        arch: "x64",
        kind: "InnoSetup .exe",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-windows-x64-" + variant + "-setup.exe";
        }
      },
      {
        title: "Windows Portable (x64)",
        arch: "x64",
        kind: "Portable .zip",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-windows-x64-" + variant + "-portable.zip";
        }
      },
      {
        title: "Windows Installer (ARM64)",
        arch: "arm64",
        kind: "InnoSetup .exe",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-windows-arm64-" + variant + "-setup.exe";
        }
      },
      {
        title: "Windows Portable (ARM64)",
        arch: "arm64",
        kind: "Portable .zip",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-windows-arm64-" + variant + "-portable.zip";
        }
      }
    ],
    linux: [
      {
        title: "Debian / Ubuntu Package (x64)",
        arch: "amd64",
        kind: ".deb package",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-linux-x64-" + variant + ".deb";
        }
      },
      {
        title: "Linux AppImage (x64)",
        arch: "x86_64",
        kind: "Portable AppImage",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-linux-x64-" + variant + ".AppImage";
        }
      },
      {
        title: "Linux Portable (x64)",
        arch: "x64",
        kind: ".tar.gz archive",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-linux-x64-" + variant + ".tar.gz";
        }
      },
      {
        title: "Debian / Ubuntu Package (ARM64)",
        arch: "arm64",
        kind: ".deb package",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-linux-arm64-" + variant + ".deb";
        }
      },
      {
        title: "Linux AppImage (ARM64)",
        arch: "aarch64",
        kind: "Portable AppImage",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-linux-arm64-" + variant + ".AppImage";
        }
      },
      {
        title: "Linux Portable (ARM64)",
        arch: "arm64",
        kind: ".tar.gz archive",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-linux-arm64-" + variant + ".tar.gz";
        }
      }
    ],
    macos: [
      {
        title: "macOS Disk Image (Apple Silicon)",
        arch: "arm64",
        kind: ".dmg bundle",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-macos-arm64-" + variant + ".dmg";
        }
      },
      {
        title: "macOS Portable (Apple Silicon)",
        arch: "arm64",
        kind: ".tar.gz archive",
        pattern: function (v, variant) {
          return "Vanadium-" + v + "-macos-arm64-" + variant + ".tar.gz";
        }
      }
    ]
  };

  function detectOs() {
    var ua = (navigator.userAgent || "").toLowerCase();
    var plat = ((navigator.userAgentData && navigator.userAgentData.platform) || navigator.platform || "").toLowerCase();
    if (plat.indexOf("mac") !== -1 || ua.indexOf("mac os") !== -1) {
      return "macos";
    }
    if (plat.indexOf("linux") !== -1 || ua.indexOf("linux") !== -1) {
      return "linux";
    }
    return "windows";
  }

  function osDisplayName(os) {
    if (os === "macos") return "macOS";
    if (os === "linux") return "Linux";
    return "Windows";
  }

  function formatBytes(bytes) {
    if (!bytes || bytes <= 0) return "";
    var mb = bytes / (1024 * 1024);
    return mb.toFixed(1) + " MB";
  }

  var state = {
    os: detectOs(),
    variant: "full",
    tag: FALLBACK_TAG,
    version: FALLBACK_TAG.replace(/^v/, ""),
    assetsByName: Object.create(null),
    liveLoaded: false
  };

  var osTabs = document.querySelectorAll("[data-os]");
  var variantBtns = document.querySelectorAll("[data-variant]");
  var downloadGrid = document.getElementById("download-grid");
  var releaseStatus = document.getElementById("release-status");
  var heroVersionTag = document.getElementById("hero-version-tag");
  var heroDownloadBtn = document.getElementById("hero-download-btn");
  var checksumsLink = document.getElementById("checksums-link");
  var allReleasesLink = document.getElementById("all-releases-link");
  var themeToggle = document.getElementById("theme-toggle");
  var copyBuildBtn = document.getElementById("copy-build-cmd");
  var buildCmdBlock = document.getElementById("build-cmd-block");

  function updateThemeToggleUi() {
    var isDark = document.documentElement.getAttribute("data-theme") === "dark";
    if (themeToggle) {
      themeToggle.setAttribute("aria-pressed", isDark ? "true" : "false");
    }
  }

  if (themeToggle) {
    updateThemeToggleUi();
    themeToggle.addEventListener("click", function () {
      var current = document.documentElement.getAttribute("data-theme") === "dark" ? "dark" : "light";
      var next = current === "dark" ? "light" : "dark";
      document.documentElement.setAttribute("data-theme", next);
      try {
        localStorage.setItem("vanadium-landing-theme", next);
      } catch (e) {
        // Ignore storage errors
      }
      updateThemeToggleUi();
    });
  }

  if (heroDownloadBtn) {
    var labelSpan = heroDownloadBtn.querySelector("span");
    if (labelSpan) {
      labelSpan.textContent = "Download for " + osDisplayName(state.os);
    }
  }

  function renderControls() {
    osTabs.forEach(function (tab) {
      var active = tab.getAttribute("data-os") === state.os;
      tab.classList.toggle("is-active", active);
      tab.setAttribute("aria-selected", active ? "true" : "false");
    });

    variantBtns.forEach(function (btn) {
      var active = btn.getAttribute("data-variant") === state.variant;
      btn.classList.toggle("is-active", active);
      btn.setAttribute("aria-pressed", active ? "true" : "false");
    });
  }

  function renderDownloads() {
    if (!downloadGrid) return;

    var entries = MATRIX[state.os] || MATRIX.windows;
    var baseReleaseUrl = "https://github.com/" + REPO + "/releases/tag/" + encodeURIComponent(state.tag);
    var baseDownloadUrl = "https://github.com/" + REPO + "/releases/download/" + encodeURIComponent(state.tag) + "/";

    if (checksumsLink) {
      var sumAsset = state.assetsByName["SHA256SUMS.txt"];
      checksumsLink.href = sumAsset ? sumAsset.browser_download_url : baseDownloadUrl + "SHA256SUMS.txt";
    }
    if (allReleasesLink) {
      allReleasesLink.href = "https://github.com/" + REPO + "/releases";
    }
    if (heroVersionTag) {
      heroVersionTag.textContent = state.tag;
    }
    if (releaseStatus) {
      releaseStatus.textContent = state.liveLoaded
        ? "Latest Release: " + state.tag + " (" + state.variant.toUpperCase() + ")"
        : "Target Release: " + state.tag + " (" + state.variant.toUpperCase() + ")";
    }

    downloadGrid.innerHTML = "";

    entries.forEach(function (entry) {
      var fileName = entry.pattern(state.version, state.variant);
      var apiAsset = state.assetsByName[fileName];
      var href = apiAsset ? apiAsset.browser_download_url : (state.liveLoaded ? baseReleaseUrl : baseDownloadUrl + fileName);
      var sizeText = apiAsset ? formatBytes(apiAsset.size) : entry.kind;

      var card = document.createElement("div");
      card.className = "asset-card";

      var info = document.createElement("div");
      info.className = "asset-info";

      var titleRow = document.createElement("div");
      titleRow.className = "asset-title-row";

      var titleEl = document.createElement("span");
      titleEl.className = "asset-title";
      titleEl.textContent = entry.title;

      var archBadge = document.createElement("span");
      archBadge.className = "badge";
      archBadge.textContent = entry.arch;

      var metaBadge = document.createElement("span");
      metaBadge.className = "badge";
      metaBadge.textContent = sizeText;

      titleRow.appendChild(titleEl);
      titleRow.appendChild(archBadge);
      titleRow.appendChild(metaBadge);

      var fileEl = document.createElement("p");
      fileEl.className = "asset-file";
      fileEl.textContent = fileName;
      fileEl.title = fileName;

      info.appendChild(titleRow);
      info.appendChild(fileEl);

      var dlBtn = document.createElement("a");
      dlBtn.className = "btn btn-primary btn-sm";
      dlBtn.href = href;
      dlBtn.target = "_blank";
      dlBtn.rel = "noopener noreferrer";
      dlBtn.textContent = "Download";

      card.appendChild(info);
      card.appendChild(dlBtn);
      downloadGrid.appendChild(card);
    });
  }

  osTabs.forEach(function (tab) {
    tab.addEventListener("click", function () {
      state.os = tab.getAttribute("data-os") || "windows";
      renderControls();
      renderDownloads();
    });
  });

  variantBtns.forEach(function (btn) {
    btn.addEventListener("click", function () {
      state.variant = btn.getAttribute("data-variant") || "full";
      renderControls();
      renderDownloads();
    });
  });

  if (copyBuildBtn && buildCmdBlock) {
    copyBuildBtn.addEventListener("click", function () {
      var text = buildCmdBlock.textContent || "";
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).then(function () {
          copyBuildBtn.textContent = "Copied";
          window.setTimeout(function () {
            copyBuildBtn.textContent = "Copy commands";
          }, 1800);
        }).catch(function () {
          copyBuildBtn.textContent = "Copy failed";
        });
      }
    });
  }

  renderControls();
  renderDownloads();

  // Fetch latest release metadata from GitHub API with graceful fallback
  if (typeof window.fetch === "function") {
    window.fetch(RELEASES_API, {
      headers: { Accept: "application/vnd.github+json" }
    })
      .then(function (resp) {
        if (!resp.ok) {
          throw new Error("GitHub Releases API returned HTTP " + resp.status);
        }
        return resp.json();
      })
      .then(function (data) {
        if (!data || !data.tag_name) return;
        state.tag = data.tag_name;
        state.version = data.tag_name.replace(/^v/, "");
        state.assetsByName = Object.create(null);
        if (Array.isArray(data.assets)) {
          data.assets.forEach(function (a) {
            if (a && a.name) {
              state.assetsByName[a.name] = a;
            }
          });
        }
        state.liveLoaded = true;
        renderDownloads();
      })
      .catch(function () {
        // Fallback to target v0.1.0 release links without noisy errors
      });
  }
})();
