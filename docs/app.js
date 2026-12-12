/* ========================================================================
   HACKINGCUBE 5.0 — SITE CONFIGURATION (Edit once before pushing to GitHub)
   ======================================================================== */
const SITE_CONFIG = {
  // GitHub repository settings
  githubUser: "debsankhasubhra91-wq",
  githubRepo: "HackingCube",
  releaseTag: "v5.0.0",

  // Replace with any donation links you want active (leave "" if unused)
  donate: {
    bmcUrl: "https://buymeacoffee.com/YOUR_HANDLE",
    kofiUrl: "https://ko-fi.com/YOUR_HANDLE",
    sponsorsUrl: "https://github.com/sponsors/YOUR_GITHUB_USERNAME",
    upiId: "6009508840@nyes",
    upiName: "Nupur Deb"
  }
};

function isConfigured(val) {
  return Boolean(val && !val.includes("YOUR_GITHUB_USERNAME") && !val.includes("YOUR_HANDLE") && val !== "yourname@upi");
}

function getReleaseAssetUrl(assetName) {
  return `https://github.com/${SITE_CONFIG.githubUser}/${SITE_CONFIG.githubRepo}/releases/download/${SITE_CONFIG.releaseTag}/${assetName}`;
}

function getRepoUrl() {
  return `https://github.com/${SITE_CONFIG.githubUser}/${SITE_CONFIG.githubRepo}`;
}

/* ========================================================================
   0. APP-MATCHED THEME SWITCHER (DarkTheme.xaml <-> LightTheme.xaml)
   ======================================================================== */
function applyTheme(theme, persist = true) {
  const mode = theme === "light" ? "light" : "dark";
  document.documentElement.dataset.theme = mode;
  const meta = document.querySelector('meta[name="theme-color"]');
  if (meta) meta.content = mode === "light" ? "#e0f2fe" : "#08101a";

  const toggle = document.getElementById("themeToggle");
  if (toggle) toggle.setAttribute("aria-checked", String(mode === "dark"));

  const mobBtn = document.getElementById("mobileThemeBtn");
  if (mobBtn) mobBtn.textContent = mode === "light" ? "Switch to Dark Theme" : "Switch to Light Theme";

  if (persist) {
    try { localStorage.setItem("hkcube_theme", mode); } catch { }
  }
}

(function initTheme() {
  let saved = "dark";
  try {
    const stored = localStorage.getItem("hkcube_theme");
    if (stored === "light" || stored === "dark") saved = stored;
  } catch { }
  applyTheme(saved, false);

  const toggle = document.getElementById("themeToggle");
  if (toggle) {
    toggle.addEventListener("click", () => {
      const next = document.documentElement.dataset.theme === "light" ? "dark" : "light";
      applyTheme(next, true);
    });
  }
  const mobBtn = document.getElementById("mobileThemeBtn");
  if (mobBtn) {
    mobBtn.addEventListener("click", () => {
      const next = document.documentElement.dataset.theme === "light" ? "dark" : "light";
      applyTheme(next, true);
    });
  }
})();

/* ========================================================================
   1. INTERACTIVE CYBER GRID CANVAS (ReactBits GridMotion / Pulse feel)
   ======================================================================== */
(function initGridCanvas() {
  const canvas = document.getElementById("bgGridCanvas");
  if (!canvas) return;
  const ctx = canvas.getContext("2d");
  if (!ctx) return;

  const reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  const CELL = 48;
  const mouse = { x: -9999, y: -9999 };
  const pulses = [];

  function resize() {
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = window.innerWidth * dpr;
    canvas.height = window.innerHeight * dpr;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  }
  resize();
  window.addEventListener("resize", resize);

  window.addEventListener("pointermove", (e) => {
    mouse.x = e.clientX;
    mouse.y = e.clientY;
  }, { passive: true });

  for (let i = 0; i < 10; i++) {
    pulses.push({
      horizontal: Math.random() > 0.5,
      lineIdx: Math.floor(Math.random() * 28),
      pos: Math.random() * 1400,
      speed: 1.4 + Math.random() * 1.8,
      len: 75 + Math.random() * 75
    });
  }

  function draw() {
    const w = window.innerWidth;
    const h = window.innerHeight;
    const isLight = document.documentElement.dataset.theme === "light";
    ctx.clearRect(0, 0, w, h);

    // Base hairline grid
    ctx.lineWidth = 1;
    ctx.strokeStyle = isLight ? "rgba(2, 132, 199, 0.085)" : "rgba(0, 168, 204, 0.055)";
    ctx.beginPath();
    for (let x = 0; x <= w; x += CELL) {
      ctx.moveTo(x + 0.5, 0);
      ctx.lineTo(x + 0.5, h);
    }
    for (let y = 0; y <= h; y += CELL) {
      ctx.moveTo(0, y + 0.5);
      ctx.lineTo(w, y + 0.5);
    }
    ctx.stroke();

    // Subtle illuminated cell intersections near cursor
    if (mouse.x > -100) {
      const startX = Math.max(0, Math.floor((mouse.x - 180) / CELL) * CELL);
      const endX = Math.min(w, mouse.x + 180);
      const startY = Math.max(0, Math.floor((mouse.y - 180) / CELL) * CELL);
      const endY = Math.min(h, mouse.y + 180);

      for (let x = startX; x <= endX; x += CELL) {
        for (let y = startY; y <= endY; y += CELL) {
          const dist = Math.hypot(x - mouse.x, y - mouse.y);
          if (dist < 170) {
            const alpha = (1 - dist / 170) * (isLight ? 0.52 : 0.42);
            ctx.fillStyle = isLight ? `rgba(2, 132, 199, ${alpha.toFixed(3)})` : `rgba(0, 212, 255, ${alpha.toFixed(3)})`;
            ctx.fillRect(x - 1, y - 1, 3, 3);
          }
        }
      }
    }

    // Traveling cyan signal packets
    if (!reduced) {
      for (const p of pulses) {
        p.pos += p.speed;
        if (p.horizontal) {
          const y = (p.lineIdx * CELL) % Math.max(h, CELL) + 0.5;
          if (p.pos - p.len > w) {
            p.pos = -p.len;
            p.lineIdx = Math.floor(Math.random() * Math.max(1, Math.floor(h / CELL)));
          }
          const grad = ctx.createLinearGradient(p.pos - p.len, y, p.pos, y);
          grad.addColorStop(0, isLight ? "rgba(14, 165, 233, 0)" : "rgba(0, 212, 255, 0)");
          grad.addColorStop(1, isLight ? "rgba(2, 132, 199, 0.36)" : "rgba(0, 212, 255, 0.34)");
          ctx.strokeStyle = grad;
          ctx.beginPath();
          ctx.moveTo(p.pos - p.len, y);
          ctx.lineTo(p.pos, y);
          ctx.stroke();
        } else {
          const x = (p.lineIdx * CELL) % Math.max(w, CELL) + 0.5;
          if (p.pos - p.len > h) {
            p.pos = -p.len;
            p.lineIdx = Math.floor(Math.random() * Math.max(1, Math.floor(w / CELL)));
          }
          const grad = ctx.createLinearGradient(x, p.pos - p.len, x, p.pos);
          grad.addColorStop(0, isLight ? "rgba(22, 163, 74, 0)" : "rgba(46, 204, 113, 0)");
          grad.addColorStop(1, isLight ? "rgba(22, 163, 74, 0.28)" : "rgba(46, 204, 113, 0.25)");
          ctx.strokeStyle = grad;
          ctx.beginPath();
          ctx.moveTo(x, p.pos - p.len);
          ctx.lineTo(x, p.pos);
          ctx.stroke();
        }
      }
      requestAnimationFrame(draw);
    }
  }
  draw();
})();

/* ========================================================================
   2. REACTBITS-INSPIRED TEXT, MAGNETIC, SPOTLIGHT & TILT MOTION
   ======================================================================== */
const GLYPHS = "01_$#[]{}/*<>+=";

function runDecrypt(el) {
  const original = el.dataset.text || el.textContent;
  const speed = Number(el.dataset.speed || 20);
  if (el.dataset.decrypting === "1") return;
  el.dataset.decrypting = "1";

  let iteration = 0;
  const timer = setInterval(() => {
    el.textContent = original
      .split("")
      .map((ch, idx) => {
        if (ch === " " || ch === "/") return ch;
        if (idx < iteration) return original[idx];
        return GLYPHS[Math.floor(Math.random() * GLYPHS.length)];
      })
      .join("");
    iteration += 0.65;
    if (iteration >= original.length) {
      clearInterval(timer);
      el.textContent = original;
      el.dataset.decrypting = "0";
    }
  }, speed);
}

// Split headings into animated blur words while preserving child spans (e.g. .text-cyan)
document.querySelectorAll(".split-reveal").forEach((heading) => {
  const nodes = Array.from(heading.childNodes);
  heading.innerHTML = "";
  let wordIdx = 0;

  nodes.forEach((node) => {
    if (node.nodeType === Node.TEXT_NODE) {
      node.textContent.split(/(\s+)/).forEach((part) => {
        if (!part) return;
        if (/^\s+$/.test(part)) {
          heading.appendChild(document.createTextNode(part));
        } else {
          const span = document.createElement("span");
          span.className = "split-word";
          span.style.transitionDelay = `${wordIdx * 55}ms`;
          span.textContent = part;
          heading.appendChild(span);
          wordIdx++;
        }
      });
    } else if (node.nodeType === Node.ELEMENT_NODE) {
      if (node.tagName === "BR") {
        heading.appendChild(node.cloneNode());
      } else {
        const wrapper = node.cloneNode(false);
        node.textContent.split(/(\s+)/).forEach((part) => {
          if (!part) return;
          if (/^\s+$/.test(part)) {
            wrapper.appendChild(document.createTextNode(part));
          } else {
            const span = document.createElement("span");
            span.className = "split-word";
            span.style.transitionDelay = `${wordIdx * 55}ms`;
            span.textContent = part;
            wrapper.appendChild(span);
            wordIdx++;
          }
        });
        heading.appendChild(wrapper);
      }
    }
  });
});

// IntersectionObserver for Decrypt, SplitReveal, BlurReveal & CountUp
const io = new IntersectionObserver((entries) => {
  entries.forEach((entry) => {
    if (!entry.isIntersecting) return;
    const el = entry.target;
    el.classList.add("in-view");
    if (el.classList.contains("decrypt-text")) runDecrypt(el);
    if (el.dataset.count !== undefined && !el.dataset.counted) {
      el.dataset.counted = "1";
      animateCount(el);
    }
    io.unobserve(el);
  });
}, { threshold: 0.22 });

document.querySelectorAll(".decrypt-text, .split-reveal, .blur-reveal, .stat-num").forEach((el) => {
  io.observe(el);
  if (el.classList.contains("decrypt-text")) {
    el.addEventListener("mouseenter", () => runDecrypt(el));
  }
});

function animateCount(el) {
  const target = Number(el.dataset.count || 0);
  const suffix = el.dataset.suffix || "";
  if (target === 0) {
    el.textContent = `0${suffix}`;
    return;
  }
  const duration = 950;
  const start = performance.now();
  function tick(now) {
    const t = Math.min(1, (now - start) / duration);
    const eased = 1 - Math.pow(1 - t, 3);
    el.textContent = `${Math.round(target * eased)}${suffix}`;
    if (t < 1) requestAnimationFrame(tick);
  }
  requestAnimationFrame(tick);
}

const HAS_FINE_POINTER = window.matchMedia("(hover: hover) and (pointer: fine)").matches;

// SpotlightCard cursor radial tracking
document.querySelectorAll(".spotlight-card").forEach((card) => {
  const spotColor = card.dataset.spotlight;
  if (spotColor) card.style.setProperty("--spot-color", spotColor);
  if (!HAS_FINE_POINTER) return;
  card.addEventListener("pointermove", (e) => {
    const rect = card.getBoundingClientRect();
    card.style.setProperty("--mx", `${e.clientX - rect.left}px`);
    card.style.setProperty("--my", `${e.clientY - rect.top}px`);
  });
});

// Magnetic CTA spring physics (desktop fine-pointer only)
if (HAS_FINE_POINTER) {
  document.querySelectorAll(".magnetic").forEach((btn) => {
    const strength = Number(btn.dataset.strength || 0.2);
    btn.addEventListener("pointermove", (e) => {
      const rect = btn.getBoundingClientRect();
      const dx = (e.clientX - (rect.left + rect.width / 2)) * strength;
      const dy = (e.clientY - (rect.top + rect.height / 2)) * strength;
      btn.style.transform = `translate(${dx.toFixed(1)}px, ${dy.toFixed(1)}px)`;
    });
    btn.addEventListener("pointerleave", () => {
      btn.style.transform = "translate(0px, 0px)";
    });
  });

  // Tilted 3D Hero Stage
  const tiltedStage = document.getElementById("heroTiltedStage");
  if (tiltedStage) {
    const card = tiltedStage.querySelector(".hero-terminal-card");
    tiltedStage.addEventListener("pointermove", (e) => {
      const rect = tiltedStage.getBoundingClientRect();
      const px = (e.clientX - rect.left) / rect.width - 0.5;
      const py = (e.clientY - rect.top) / rect.height - 0.5;
      card.style.transform = `rotateX(${(-py * 8).toFixed(2)}deg) rotateY(${(px * 9).toFixed(2)}deg)`;
    });
    tiltedStage.addEventListener("pointerleave", () => {
      card.style.transform = "rotateX(0deg) rotateY(0deg)";
    });
  }
}

/* ========================================================================
   3. TOPBAR, LIVE FEED, WORKBENCH TABS, PIPELINE & COPY
   ======================================================================== */
const topbar = document.getElementById("topbar");
window.addEventListener("scroll", () => {
  topbar.classList.toggle("scrolled", window.scrollY > 18);
}, { passive: true });

const menuToggle = document.getElementById("menuToggle");
const mobileNav = document.getElementById("mobileNav");
if (menuToggle && mobileNav) {
  menuToggle.addEventListener("click", () => {
    const open = mobileNav.hidden;
    mobileNav.hidden = !open;
    menuToggle.setAttribute("aria-expanded", String(open));
  });
  mobileNav.querySelectorAll("a").forEach((a) => {
    a.addEventListener("click", () => {
      mobileNav.hidden = true;
      menuToggle.setAttribute("aria-expanded", "false");
    });
  });
}

// Rotating mini telemetry feed inside Hero
const HERO_FEED_ROTATION = [
  [
    ["info", "[INIT]", "Anti-Honeypot 8-probe check passed (score 0/100)"],
    ["ok", "[CRAWL]", "Extracted 42 URLs & 11 JS API routes"],
    ["crit", "[CRIT]", "NoSQL Injection Auth Bypass (JSON $ne) /api/login"],
    ["ok", "[VERIFY]", "Control probe clean — false positives eliminated"]
  ],
  [
    ["info", "[PROXY]", "MITM SAN cert issued on the fly for api.target.local"],
    ["ok", "[TLS]", "Protocol TLS 1.3 OK · HSTS header missing (-15 pts)"],
    ["crit", "[CRIT]", "SQL Injection (Error-Based) on /item?id=1"],
    ["ok", "[EXPORT]", "Written SARIF 2.1.0 + executive PDF audit"]
  ]
];
let feedCycle = 0;
setInterval(() => {
  feedCycle = (feedCycle + 1) % HERO_FEED_ROTATION.length;
  const heroFeed = document.getElementById("heroFeed");
  if (!heroFeed) return;
  heroFeed.innerHTML = HERO_FEED_ROTATION[feedCycle]
    .map(([cls, tag, msg]) => `<div class="feed-line"><span class="tag ${cls}">${tag}</span>${msg}</div>`)
    .join("");
}, 5200);

// Workbench Tabs
document.querySelectorAll(".wb-tab").forEach((tab) => {
  tab.addEventListener("click", () => {
    const target = tab.dataset.tab;
    document.querySelectorAll(".wb-tab").forEach((t) => {
      t.classList.toggle("active", t === tab);
      t.setAttribute("aria-selected", String(t === tab));
    });
    document.querySelectorAll(".wb-panel").forEach((panel) => {
      const match = panel.dataset.panel === target;
      panel.hidden = !match;
      panel.classList.toggle("active", match);
    });
  });
});

// Hex Sector Pulse Button
const simSectorBtn = document.getElementById("simulateSectorBtn");
if (simSectorBtn) {
  simSectorBtn.addEventListener("click", () => {
    const cells = document.querySelectorAll("#hexGrid .hex-cell");
    cells.forEach((cell, i) => {
      cell.classList.remove("pulsing");
      setTimeout(() => cell.classList.add("pulsing"), i * 95);
    });
  });
}

// Payload Inspector Switcher
const PAYLOAD_SAMPLES = {
  json: `POST /api/login HTTP/1.1
Content-Type: application/json

// Control 1 (scalar)  -> 401 Unauthorized
// Control 2 ($eq)     -> 401 Unauthorized
// Probe ($ne):
{"username": {"$ne": null}, "password": {"$ne": null}}

=> HTTP/1.1 200 OK {"authenticated": true, "role": "admin"}
[CRITICAL CWE-943] Confidence 0.95 — Verified Auth Bypass`,
  query: `GET /api/users?user[$ne]=__hkcube_nomatch_9f3a HTTP/1.1

// Control 1 (?user=__hkcube_nomatch)     -> 200 OK (2 bytes: [])
// Control 2 (?user[$eq]=__hkcube_nomatch) -> 200 OK (2 bytes: [])
// Probe     (?user[$ne]=__hkcube_nomatch) -> 200 OK (184 bytes: all users)

[CRITICAL CWE-943] Operator '$ne' Extra Record Extraction`,
  sqli: `GET /products?id=1' HTTP/1.1

// Safe Control (?id=HKCUBE_SAFE) -> normal HTML (clean)
// Attack Probe (?id=1')          -> "You have an error in your SQL syntax"

[CRITICAL CWE-89] Layer-2 Control-Probe Verified SQL Injection`
};

document.querySelectorAll(".pill-btn").forEach((btn) => {
  btn.addEventListener("click", () => {
    document.querySelectorAll(".pill-btn").forEach((b) => b.classList.toggle("active", b === btn));
    const box = document.querySelector("#payloadInspector code");
    if (box) box.textContent = PAYLOAD_SAMPLES[btn.dataset.payload] || PAYLOAD_SAMPLES.json;
  });
});

// Interactive Pipeline Stepper
const pipeSteps = Array.from(document.querySelectorAll(".pipe-step"));
pipeSteps.forEach((step) => {
  step.addEventListener("click", () => {
    pipeSteps.forEach((s) => s.classList.toggle("active", s === step));
  });
});

// Toast Helper + Clipboard Buttons
const toastEl = document.getElementById("toast");
let toastTimer;
function showToast(msg) {
  if (!toastEl) return;
  toastEl.textContent = msg;
  toastEl.classList.add("show");
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toastEl.classList.remove("show"), 2600);
}

document.querySelectorAll("[data-copy]").forEach((btn) => {
  btn.addEventListener("click", async () => {
    const txt = btn.dataset.copy;
    if (!txt) return;
    try {
      await navigator.clipboard.writeText(txt);
      showToast("Copied to clipboard.");
    } catch {
      showToast("Copy failed — copy manually from code box.");
    }
  });
});

/* ========================================================================
   4. DOWNLOAD TRIGGERS & OPTIONAL DONATE CONFIG
   ======================================================================== */
const navGithubLink = document.getElementById("navGithubLink");
if (navGithubLink && isConfigured(SITE_CONFIG.githubUser)) {
  navGithubLink.href = getRepoUrl();
}

const modal = document.getElementById("releaseModal");
const modalTitle = document.getElementById("modalTitle");
const modalDesc = document.getElementById("modalDesc");
const modalCode = document.getElementById("modalCode");
const modalBadge = document.getElementById("modalBadge");
const modalCopyBtn = document.getElementById("modalCopyBtn");

function openConfigModal(badge, title, desc, codeText) {
  modalBadge.textContent = badge;
  modalTitle.textContent = title;
  modalDesc.textContent = desc;
  modalCode.textContent = codeText;
  modalCopyBtn.dataset.copy = codeText;
  modal.hidden = false;
}

["modalClose", "modalOkBtn"].forEach((id) => {
  const el = document.getElementById(id);
  if (el) el.addEventListener("click", () => { modal.hidden = true; });
});
if (modal) {
  modal.addEventListener("click", (e) => {
    if (e.target === modal) modal.hidden = true;
  });
}

document.querySelectorAll(".dl-trigger").forEach((link) => {
  const asset = link.dataset.asset;
  const releaseUrl = getReleaseAssetUrl(asset);
  if (isConfigured(SITE_CONFIG.githubUser)) {
    link.href = releaseUrl;
    link.setAttribute("download", asset);
  }
  link.addEventListener("click", (e) => {
    if (!isConfigured(SITE_CONFIG.githubUser)) {
      e.preventDefault();
      openConfigModal(
        "READY FOR GITHUB RELEASES",
        `Connect ${asset} Release Link`,
        "Set your GitHub username and repo in docs/app.js (SITE_CONFIG), then upload this binary under GitHub -> Releases -> tag v5.0.0.",
        `// In docs/app.js:\nconst SITE_CONFIG = {\n  githubUser: "your-username",\n  githubRepo: "${SITE_CONFIG.githubRepo}",\n  releaseTag: "${SITE_CONFIG.releaseTag}"\n};\n\n// Auto-resolves download button to:\nhttps://github.com/<your-username>/${SITE_CONFIG.githubRepo}/releases/download/${SITE_CONFIG.releaseTag}/${asset}`
      );
    }
  });
});

// Donate switcher
let selectedMethod = "upi";
let selectedAmt = "100";
const donateBtn = document.getElementById("donateBtn");
const donateDesc = document.getElementById("donateMethodDesc");
const copyUpiBtn = document.getElementById("copyUpiBtn");
const upiQrCard = document.getElementById("upiQrCard");
const tierBtns = Array.from(document.querySelectorAll(".tier-btn"));

const INR_TIERS = [
  ["50", "₹50 · Coffee"],
  ["100", "₹100 · Fuel"],
  ["250", "₹250 · Supporter"],
  ["Custom", "Custom"]
];
const USD_TIERS = [
  ["$3", "$3 · Coffee"],
  ["$5", "$5 · Fuel"],
  ["$15", "$15 · Supporter"],
  ["Custom", "Custom"]
];

function syncTierLabels() {
  const tiers = selectedMethod === "upi" ? INR_TIERS : USD_TIERS;
  let hasActive = false;
  tierBtns.forEach((btn, idx) => {
    const [val, label] = tiers[idx];
    btn.dataset.amt = val;
    btn.textContent = label;
    if (btn.classList.contains("active")) {
      selectedAmt = val;
      hasActive = true;
    }
  });
  if (!hasActive && tierBtns[1]) {
    tierBtns[1].classList.add("active");
    selectedAmt = tierBtns[1].dataset.amt;
  }
}

function renderDonateState() {
  const isUpi = selectedMethod === "upi";
  const upiParams = new URLSearchParams({
    pa: SITE_CONFIG.donate.upiId,
    pn: SITE_CONFIG.donate.upiName || "HackingCube",
    cu: "INR"
  });
  if (isUpi && /^\d+$/.test(selectedAmt)) upiParams.set("am", selectedAmt);
  const upiHref = `upi://pay?${upiParams.toString()}`;
  const upiAmtLabel = selectedAmt === "Custom" ? "Custom" : `₹${selectedAmt}`;

  const labels = {
    bmc: ["Support on Buy Me a Coffee", SITE_CONFIG.donate.bmcUrl],
    kofi: ["Support on Ko-fi", SITE_CONFIG.donate.kofiUrl],
    sponsors: ["Sponsor on GitHub", SITE_CONFIG.donate.sponsorsUrl],
    upi: [selectedAmt === "Custom" ? "Pay via UPI App" : `Pay ₹${selectedAmt} via UPI App`, upiHref]
  };
  const [btnText, url] = labels[selectedMethod];
  donateBtn.querySelector("span").textContent = btnText;
  donateBtn.href = url;

  if (isUpi) {
    donateBtn.removeAttribute("target");
    donateBtn.removeAttribute("rel");
    if (upiQrCard) upiQrCard.classList.remove("hidden");
    copyUpiBtn.classList.remove("hidden");
    copyUpiBtn.dataset.copy = SITE_CONFIG.donate.upiId;
    donateDesc.textContent = `Scan QR above or pay ${upiAmtLabel} to ${SITE_CONFIG.donate.upiId}. Zero requirement to download.`;
  } else {
    donateBtn.setAttribute("target", "_blank");
    donateBtn.setAttribute("rel", "noopener");
    if (upiQrCard) upiQrCard.classList.add("hidden");
    copyUpiBtn.classList.add("hidden");
    donateDesc.textContent = `Optional ${selectedAmt} contribution via ${btnText.replace("Support on ", "").replace("Sponsor on ", "")}. Zero requirement to download.`;
  }
}

document.querySelectorAll(".dm-tab").forEach((tab) => {
  tab.addEventListener("click", () => {
    document.querySelectorAll(".dm-tab").forEach((t) => t.classList.toggle("active", t === tab));
    selectedMethod = tab.dataset.method;
    syncTierLabels();
    renderDonateState();
  });
});

tierBtns.forEach((btn) => {
  btn.addEventListener("click", () => {
    tierBtns.forEach((b) => b.classList.toggle("active", b === btn));
    selectedAmt = btn.dataset.amt;
    renderDonateState();
  });
});

if (donateBtn) {
  donateBtn.addEventListener("click", (e) => {
    if (selectedMethod === "upi") {
      const isMobileUpiDevice = /Android|iPhone|iPad|iPod/i.test(navigator.userAgent);
      if (!isMobileUpiDevice) {
        e.preventDefault();
        if (navigator.clipboard) {
          navigator.clipboard.writeText(SITE_CONFIG.donate.upiId).catch(() => {});
        }
        showToast(`UPI ID ${SITE_CONFIG.donate.upiId} copied — scan the QR code or paste in any UPI app.`);
      }
      return;
    }
    const activeVal = donateBtn.href;
    if (!isConfigured(activeVal)) {
      e.preventDefault();
      openConfigModal(
        "OPTIONAL DONATE LINK",
        "Add Your Donation Handle",
        "Update your Buy Me a Coffee, Ko-fi, GitHub Sponsors, or UPI ID inside docs/app.js (SITE_CONFIG.donate) and .github/FUNDING.yml before publishing.",
        `// In docs/app.js:\ndonate: {\n  bmcUrl: "https://buymeacoffee.com/yourhandle",\n  kofiUrl: "https://ko-fi.com/yourhandle",\n  sponsorsUrl: "https://github.com/sponsors/your-username",\n  upiId: "${SITE_CONFIG.donate.upiId}"\n}`
      );
    }
  });
}

syncTierLabels();
renderDonateState();
