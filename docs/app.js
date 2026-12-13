/* ========================================================================
   HACKINGCUBE 5.0 — SITE CONFIGURATION (Edit once before pushing to GitHub)
   ======================================================================== */
const SITE_CONFIG = {
  // GitHub repository settings
  githubUser: "debsankhasubhra91-wq",
  githubRepo: "HackingCube",
  releaseTag: "v5.0.0",

  // UPI donation configuration
  donate: {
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

  if (typeof window.syncGalleryTheme === "function") {
    window.syncGalleryTheme(mode);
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

// UPI Donate State
let selectedAmt = "100";
const donateBtn = document.getElementById("donateBtn");
const donateDesc = document.getElementById("donateMethodDesc");
const copyUpiBtn = document.getElementById("copyUpiBtn");
const tierBtns = Array.from(document.querySelectorAll(".tier-btn"));

function renderDonateState() {
  const upiParams = new URLSearchParams({
    pa: SITE_CONFIG.donate.upiId,
    pn: SITE_CONFIG.donate.upiName || "HackingCube",
    cu: "INR"
  });
  if (/^\d+$/.test(selectedAmt)) upiParams.set("am", selectedAmt);
  const upiHref = `upi://pay?${upiParams.toString()}`;
  const upiAmtLabel = selectedAmt === "Custom" ? "Custom" : `₹${selectedAmt}`;

  if (donateBtn) {
    donateBtn.querySelector("span").textContent = selectedAmt === "Custom" ? "Pay via UPI App" : `Pay ₹${selectedAmt} via UPI App`;
    donateBtn.href = upiHref;
  }
  if (copyUpiBtn) {
    copyUpiBtn.dataset.copy = SITE_CONFIG.donate.upiId;
  }
  if (donateDesc) {
    donateDesc.textContent = `Scan QR above or pay ${upiAmtLabel} to ${SITE_CONFIG.donate.upiId}. Zero requirement to download.`;
  }
}

tierBtns.forEach((btn) => {
  btn.addEventListener("click", () => {
    tierBtns.forEach((b) => b.classList.toggle("active", b === btn));
    selectedAmt = btn.dataset.amt;
    renderDonateState();
  });
});

if (donateBtn) {
  donateBtn.addEventListener("click", (e) => {
    const isMobileUpiDevice = /Android|iPhone|iPad|iPod/i.test(navigator.userAgent);
    if (!isMobileUpiDevice) {
      e.preventDefault();
      if (navigator.clipboard) {
        navigator.clipboard.writeText(SITE_CONFIG.donate.upiId).catch(() => {});
      }
      showToast(`UPI ID ${SITE_CONFIG.donate.upiId} copied — scan the QR code or paste in any UPI app.`);
    }
  });
}

renderDonateState();


/* ========================================================================
   5. REACTBITS INTERACTIVE MOTION SUITE (Dual-Theme Dark & Light Safe)
   ======================================================================== */
const REDUCED_MOTION = window.matchMedia("(prefers-reduced-motion: reduce)").matches;

// 5a. StarBorder animated perimeter ring injection
(function initStarBorders() {
  document.querySelectorAll(".star-border").forEach((el) => {
    if (el.querySelector(".star-ring")) return;
    const ring = document.createElement("span");
    ring.className = "star-ring";
    ring.setAttribute("aria-hidden", "true");
    el.appendChild(ring);
  });
})();

// 5b. ClickSpark Canvas Micro-Interaction
(function initClickSpark() {
  if (REDUCED_MOTION) return;
  const canvas = document.getElementById("clickSparkCanvas");
  if (!canvas) return;
  const ctx = canvas.getContext("2d");
  if (!ctx) return;

  function resize() {
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = window.innerWidth * dpr;
    canvas.height = window.innerHeight * dpr;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  }
  resize();
  window.addEventListener("resize", resize);

  const sparks = [];
  let animating = false;

  window.addEventListener("pointerdown", (e) => {
    const isLight = document.documentElement.dataset.theme === "light";
    const palette = isLight ? ["#0284c7", "#0ea5e9", "#16a34a"] : ["#00d4ff", "#00e5ff", "#2ecc71"];
    const count = 9;
    const now = performance.now();
    for (let i = 0; i < count; i++) {
      const angle = (Math.PI * 2 * i) / count + (Math.random() - 0.5) * 0.25;
      sparks.push({
        x: e.clientX,
        y: e.clientY,
        angle,
        dist: 24 + Math.random() * 14,
        color: palette[i % palette.length],
        start: now,
        duration: 420
      });
    }
    if (!animating) {
      animating = true;
      requestAnimationFrame(loop);
    }
  }, { passive: true });

  function loop(now) {
    ctx.clearRect(0, 0, window.innerWidth, window.innerHeight);
    for (let i = sparks.length - 1; i >= 0; i--) {
      const s = sparks[i];
      const elapsed = now - s.start;
      if (elapsed >= s.duration) {
        sparks.splice(i, 1);
        continue;
      }
      const p = elapsed / s.duration;
      const eased = p * (2 - p);
      const r1 = eased * s.dist;
      const len = 10 * (1 - eased);
      const x1 = s.x + Math.cos(s.angle) * r1;
      const y1 = s.y + Math.sin(s.angle) * r1;
      const x2 = s.x + Math.cos(s.angle) * (r1 + len);
      const y2 = s.y + Math.sin(s.angle) * (r1 + len);

      ctx.globalAlpha = 1 - eased;
      ctx.strokeStyle = s.color;
      ctx.lineWidth = 2;
      ctx.lineCap = "round";
      ctx.beginPath();
      ctx.moveTo(x1, y1);
      ctx.lineTo(x2, y2);
      ctx.stroke();
    }
    ctx.globalAlpha = 1;
    if (sparks.length > 0) {
      requestAnimationFrame(loop);
    } else {
      animating = false;
    }
  }
})();

// 5c. TargetCursor Reticle (snaps to interactive buttons/tabs on fine-pointer desktop)
(function initTargetCursor() {
  if (!HAS_FINE_POINTER || REDUCED_MOTION) return;
  const cursor = document.getElementById("targetCursor");
  if (!cursor) return;

  const TARGET_SEL = ".btn-primary, .btn-secondary, .btn-ghost, .btn-outline, .wb-tab, .pipe-step, .dock-item, .dm-tab, .tier-btn, .pill-btn, .tf-word";
  let curX = -100, curY = -100, targetX = -100, targetY = -100;
  let curW = 26, curH = 26, targetW = 26, targetH = 26;
  let lockedEl = null;

  document.addEventListener("pointermove", (e) => {
    cursor.classList.add("visible");
    const hit = e.target instanceof Element ? e.target.closest(TARGET_SEL) : null;
    if (hit) {
      lockedEl = hit;
      cursor.classList.add("locked");
      const r = hit.getBoundingClientRect();
      targetW = r.width + 10;
      targetH = r.height + 10;
      targetX = r.left + r.width / 2;
      targetY = r.top + r.height / 2;
    } else {
      lockedEl = null;
      cursor.classList.remove("locked");
      targetW = 24;
      targetH = 24;
      targetX = e.clientX;
      targetY = e.clientY;
    }
  }, { passive: true });

  document.addEventListener("pointerleave", () => cursor.classList.remove("visible"));

  window.addEventListener("scroll", () => {
    if (!lockedEl) return;
    const r = lockedEl.getBoundingClientRect();
    targetX = r.left + r.width / 2;
    targetY = r.top + r.height / 2;
  }, { passive: true });

  function tick() {
    curX += (targetX - curX) * 0.24;
    curY += (targetY - curY) * 0.24;
    curW += (targetW - curW) * 0.22;
    curH += (targetH - curH) * 0.22;
    cursor.style.width = `${curW.toFixed(1)}px`;
    cursor.style.height = `${curH.toFixed(1)}px`;
    cursor.style.transform = `translate3d(${(curX - curW / 2).toFixed(1)}px, ${(curY - curH / 2).toFixed(1)}px, 0)`;
    requestAnimationFrame(tick);
  }
  requestAnimationFrame(tick);
})();

// 5d. RotatingText inside Hero H1
(function initRotatingText() {
  const wrap = document.getElementById("heroRotating");
  if (!wrap || REDUCED_MOTION) return;
  const words = (wrap.dataset.words || "").split("|").map((s) => s.trim()).filter(Boolean);
  if (words.length < 2) return;

  let idx = 0;
  let paused = false;
  wrap.addEventListener("mouseenter", () => { paused = true; });
  wrap.addEventListener("mouseleave", () => { paused = false; });

  setInterval(() => {
    if (paused) return;
    const current = wrap.querySelector(".rotating-word");
    if (!current) return;
    idx = (idx + 1) % words.length;
    current.classList.add("is-exiting");

    setTimeout(() => {
      const next = document.createElement("span");
      next.className = "rotating-word is-entering";
      next.textContent = words[idx];
      wrap.replaceChildren(next);
      requestAnimationFrame(() => {
        requestAnimationFrame(() => next.classList.remove("is-entering"));
      });
    }, 240);
  }, 2900);
})();

// 5e. TrueFocus Sliding Corner Brackets
(function initTrueFocus() {
  const bar = document.getElementById("trueFocusBar");
  const brackets = document.getElementById("tfBrackets");
  if (!bar || !brackets) return;
  const words = Array.from(bar.querySelectorAll(".tf-word"));
  if (words.length === 0) return;

  let activeIdx = 0;
  let manualPause = false;

  function moveBracketsTo(wordEl) {
    const padX = 4, padY = 2;
    brackets.style.left = `${wordEl.offsetLeft - padX}px`;
    brackets.style.top = `${wordEl.offsetTop - padY}px`;
    brackets.style.width = `${wordEl.offsetWidth + padX * 2}px`;
    brackets.style.height = `${wordEl.offsetHeight + padY * 2}px`;
  }

  function setFocus(i) {
    activeIdx = i % words.length;
    words.forEach((w, idx) => w.classList.toggle("active", idx === activeIdx));
    moveBracketsTo(words[activeIdx]);
  }

  words.forEach((w, idx) => {
    w.addEventListener("mouseenter", () => { manualPause = true; setFocus(idx); });
    w.addEventListener("click", () => { manualPause = true; setFocus(idx); });
  });
  bar.addEventListener("mouseleave", () => { manualPause = false; });

  window.addEventListener("resize", () => moveBracketsTo(words[activeIdx]));
  requestAnimationFrame(() => setFocus(0));

  if (!REDUCED_MOTION) {
    setInterval(() => {
      if (!manualPause) setFocus(activeIdx + 1);
    }, 2600);
  }
})();

// 5f. PixelCard Shimmer Canvas on Anti-Honeypot Card
(function initPixelCards() {
  document.querySelectorAll(".pixel-card").forEach((card) => {
    const canvas = card.querySelector(".pixel-canvas");
    if (!canvas) return;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    const GAP = 10;
    let pixels = [];
    let rafId = null;

    function rebuild() {
      const r = card.getBoundingClientRect();
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      canvas.width = Math.max(1, r.width * dpr);
      canvas.height = Math.max(1, r.height * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

      pixels = [];
      for (let x = 6; x < r.width; x += GAP) {
        for (let y = 6; y < r.height; y += GAP) {
          pixels.push({
            x, y,
            phase: Math.random() * Math.PI * 2,
            speed: 0.025 + Math.random() * 0.045,
            size: Math.random() > 0.7 ? 3 : 2
          });
        }
      }
    }

    function render() {
      const r = card.getBoundingClientRect();
      ctx.clearRect(0, 0, r.width, r.height);
      const isLight = document.documentElement.dataset.theme === "light";
      const baseRgb = isLight ? "2, 132, 199" : "46, 204, 113";
      for (const px of pixels) {
        px.phase += px.speed;
        const a = Math.max(0, Math.sin(px.phase)) * 0.34;
        if (a > 0.04) {
          ctx.fillStyle = `rgba(${baseRgb}, ${a.toFixed(3)})`;
          ctx.fillRect(px.x, px.y, px.size, px.size);
        }
      }
      if (!REDUCED_MOTION) rafId = requestAnimationFrame(render);
    }

    const ro = new ResizeObserver(rebuild);
    ro.observe(card);
    rebuild();
    render();
  });
})();

// 5g. MagicBento Expanding Click Ripple Waves
(function initMagicBentoRipples() {
  if (REDUCED_MOTION) return;
  document.querySelectorAll(".bento-card, .pipe-step").forEach((card) => {
    card.addEventListener("pointerdown", (e) => {
      const r = card.getBoundingClientRect();
      const size = Math.max(r.width, r.height) * 1.6;
      const wave = document.createElement("span");
      wave.className = "magic-ripple";
      wave.style.width = `${size}px`;
      wave.style.height = `${size}px`;
      wave.style.left = `${e.clientX - r.left}px`;
      wave.style.top = `${e.clientY - r.top}px`;
      card.appendChild(wave);
      setTimeout(() => wave.remove(), 680);
    });
  });
})();

// 5h. Floating macOS-Style Magnification Dock + Pipeline Auto-Step
(function initFloatingDock() {
  const dock = document.getElementById("floatingDock");
  if (!dock) return;
  const items = Array.from(dock.querySelectorAll(".dock-item"));

  if (HAS_FINE_POINTER && !REDUCED_MOTION) {
    dock.addEventListener("pointermove", (e) => {
      items.forEach((item) => {
        const r = item.getBoundingClientRect();
        const cx = r.left + r.width / 2;
        const dist = Math.abs(e.clientX - cx);
        const maxDist = 115;
        if (dist < maxDist) {
          const factor = Math.cos((dist / maxDist) * (Math.PI / 2));
          const scale = 1 + 0.36 * factor;
          const lift = -7 * factor;
          item.style.transform = `translateY(${lift.toFixed(1)}px) scale(${scale.toFixed(3)})`;
        } else {
          item.style.transform = "translateY(0) scale(1)";
        }
      });
    });

    dock.addEventListener("pointerleave", () => {
      items.forEach((item) => { item.style.transform = "translateY(0) scale(1)"; });
    });
  }

  const dockThemeBtn = document.getElementById("dockThemeBtn");
  if (dockThemeBtn) {
    dockThemeBtn.addEventListener("click", () => {
      const next = document.documentElement.dataset.theme === "light" ? "dark" : "light";
      applyTheme(next, true);
    });
  }

  // Highlight active section icon in Dock while scrolling
  const secIds = ["hero", "gallery", "workbench", "capabilities", "pipeline", "download", "donate"];
  const secObs = new IntersectionObserver((entries) => {
    entries.forEach((entry) => {
      if (!entry.isIntersecting) return;
      items.forEach((it) => {
        const href = it.getAttribute("href");
        it.classList.toggle("active", href === `#${entry.target.id}`);
      });
    });
  }, { rootMargin: "-40% 0px -45% 0px" });

  secIds.forEach((id) => {
    const el = document.getElementById(id);
    if (el) secObs.observe(el);
  });

  // Gentle Pipeline Stepper auto-cycle while visible unless clicked
  const pTrack = document.getElementById("pipelineTrack");
  if (pTrack && !REDUCED_MOTION) {
    let pPaused = false;
    let pIdx = 0;
    pTrack.addEventListener("mouseenter", () => { pPaused = true; });
    pTrack.addEventListener("mouseleave", () => { pPaused = false; });
    pipeSteps.forEach((s, idx) => s.addEventListener("click", () => { pIdx = idx; pPaused = true; }));
    setInterval(() => {
      if (pPaused || pipeSteps.length === 0) return;
      pIdx = (pIdx + 1) % pipeSteps.length;
      pipeSteps.forEach((s, idx) => s.classList.toggle("active", idx === pIdx));
    }, 3200);
  }
})();

// 5i. TextPressure Subtle Hover Modulation on Brand Wordmark
(function initTextPressure() {
  if (!HAS_FINE_POINTER || REDUCED_MOTION) return;
  const brandName = document.querySelector(".brand-name");
  if (!brandName) return;
  const chars = brandName.textContent.split("");
  brandName.textContent = "";
  const spans = chars.map((ch) => {
    const sp = document.createElement("span");
    sp.className = "tp-char";
    sp.textContent = ch;
    brandName.appendChild(sp);
    return sp;
  });

  brandName.addEventListener("pointermove", (e) => {
    spans.forEach((sp) => {
      const r = sp.getBoundingClientRect();
      const d = Math.abs(e.clientX - (r.left + r.width / 2));
      const prox = Math.max(0, 1 - d / 56);
      sp.style.transform = `translateY(${(-2.5 * prox).toFixed(1)}px) scaleY(${(1 + 0.14 * prox).toFixed(2)})`;
      sp.style.color = prox > 0.35 ? "var(--cyan)" : "";
    });
  });

  brandName.addEventListener("pointerleave", () => {
    spans.forEach((sp) => {
      sp.style.transform = "";
      sp.style.color = "";
    });
  });
})();

/* ========================================================================
   6. LIVE APP SCREENSHOT SHOWCASE (Theme-Synced LTR Marquee + Lightbox)
   ======================================================================== */
(function initScreenshotGallery() {
  const track = document.getElementById("galleryTrack");
  const marquee = document.getElementById("galleryMarquee");
  if (!track || !marquee) return;

  const SLIDES = [
    {
      num: "01 // DASHBOARD",
      title: "Full Scan & Cyber Sectors",
      desc: "Severity breakdown donut, cyber sector matrix, scan profile selector & live verification console.",
      dark: "assets/screenshots/dark-1.png",
      light: "assets/screenshots/light-1.png"
    },
    {
      num: "02 // INVESTIGATOR",
      title: "Vulnerability Findings Investigator",
      desc: "Detailed CVSS & confidence badges, anti-honeypot verification trace, cURL export & Python PoC generator.",
      dark: "assets/screenshots/dark-2.png",
      light: "assets/screenshots/light-2.png"
    },
    {
      num: "03 // REPEATER",
      title: "Payload Repeater",
      desc: "Craft and replay custom HTTP requests with header/body editing, millisecond timing & one-click Intruder handoff.",
      dark: "assets/screenshots/dark-3.png",
      light: "assets/screenshots/light-3.png"
    },
    {
      num: "04 // INTRUDER",
      title: "Automated Intruder & Fuzzer",
      desc: "Sniper, Pitchfork & Cluster Bomb attacks using §payload§ markers, encoders, wordlists & Response Diff.",
      dark: "assets/screenshots/dark-4.png",
      light: "assets/screenshots/light-4.png"
    },
    {
      num: "05 // PROXY",
      title: "Intercepting HTTPS MITM Proxy",
      desc: "Capture browser traffic on 127.0.0.1:8081 with Forward/Drop controls, root CA installer & raw HTTP inspector.",
      dark: "assets/screenshots/dark-5.png",
      light: "assets/screenshots/light-5.png"
    },
    {
      num: "06 // NETWORK MAP",
      title: "CIDR Infrastructure & Subnet Auditor",
      desc: "Multi-threaded async port sweeping, live host discovery, latency probing & service banner fingerprinting.",
      dark: "assets/screenshots/dark-6.png",
      light: "assets/screenshots/light-6.png"
    },
    {
      num: "07 // COMPLIANCE",
      title: "Regulatory Compliance Audit",
      desc: "Maps findings against PCI-DSS v4.0, HIPAA, OWASP Top 10, CIS, ISO 27001 & SOC 2 Type II with PDF export.",
      dark: "assets/screenshots/dark-7.png",
      light: "assets/screenshots/light-7.png"
    },
    {
      num: "08 // CONFIG",
      title: "Global Scanner Configuration",
      desc: "Tune concurrent request limits, delay throttling, global auth headers/session cookies & custom fuzzing wordlists.",
      dark: "assets/screenshots/dark-8.png",
      light: "assets/screenshots/light-8.png"
    }
  ];

  const initialMode = document.documentElement.dataset.theme === "light" ? "light" : "dark";
  let activeIndex = 0;

  function makeCard(slide, idx, isClone) {
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = "shot-card spotlight-card glare-card";
    btn.dataset.index = String(idx);
    btn.dataset.spotlight = "rgba(0, 212, 255, 0.16)";
    btn.setAttribute("aria-label", `Inspect ${slide.title} screenshot`);
    if (isClone) {
      btn.setAttribute("aria-hidden", "true");
      btn.tabIndex = -1;
    }

    const frame = document.createElement("div");
    frame.className = "shot-frame";

    const img = document.createElement("img");
    img.className = "shot-img";
    img.dataset.dark = slide.dark;
    img.dataset.light = slide.light;
    img.src = initialMode === "light" ? slide.light : slide.dark;
    img.alt = isClone ? "" : `HackingCube 5.0 ${slide.title} (${initialMode} mode)`;
    img.loading = isClone ? "lazy" : "eager";
    img.decoding = "async";

    const lens = document.createElement("span");
    lens.className = "shot-lens";
    lens.setAttribute("aria-hidden", "true");

    const zoomBadge = document.createElement("span");
    zoomBadge.className = "shot-zoom-badge mono";
    zoomBadge.textContent = "Auto-Zoom · Click Full";

    frame.appendChild(img);
    frame.appendChild(lens);
    frame.appendChild(zoomBadge);

    const meta = document.createElement("div");
    meta.className = "shot-meta";

    const num = document.createElement("span");
    num.className = "shot-num mono";
    num.textContent = slide.num;

    const title = document.createElement("h3");
    title.className = "shot-title";
    title.textContent = slide.title;

    const desc = document.createElement("p");
    desc.className = "shot-desc";
    desc.textContent = slide.desc;

    meta.appendChild(num);
    meta.appendChild(title);
    meta.appendChild(desc);

    btn.appendChild(frame);
    btn.appendChild(meta);

    btn.addEventListener("click", () => openLightbox(idx));
    return btn;
  }

  // Render 8 primary cards + 8 seamless loop clones for continuous Right-to-Left scroll
  const frag = document.createDocumentFragment();
  SLIDES.forEach((s, i) => frag.appendChild(makeCard(s, i, false)));
  SLIDES.forEach((s, i) => frag.appendChild(makeCard(s, i, true)));
  track.appendChild(frag);

  // Unified ReactBits Motion Fusion:
  // Dock Proximity Magnification + Focus Dimming + 3D TiltedCard + Cursor Optical Lens Zoom
  const allCards = Array.from(track.querySelectorAll(".shot-card"));
  if (HAS_FINE_POINTER && !REDUCED_MOTION) {
    let marqueeActive = false;
    let pointerX = -9999;
    let pointerY = -9999;
    let activeCard = null;
    let rafPending = false;

    function updateProximityZoom() {
      rafPending = false;
      const maxDist = 390;

      allCards.forEach((card) => {
        if (!marqueeActive) {
          card.style.transform = "";
          card.style.opacity = "";
          card.style.zIndex = "";
          card.classList.remove("is-proximal", "is-focused");
          const img = card.querySelector(".shot-img");
          if (img) img.style.removeProperty("--img-scale");
          return;
        }

        const r = card.getBoundingClientRect();
        const cx = r.left + r.width / 2;
        const dist = Math.abs(pointerX - cx);
        const factor = dist < maxDist ? Math.cos((dist / maxDist) * (Math.PI / 2)) : 0;

        const isFocused = activeCard === card;
        const scale = isFocused ? 1.14 : (1 + 0.11 * factor);
        const lift = isFocused ? -10 : (-8 * factor);
        let rx = 0;
        let ry = 0;

        if (isFocused) {
          const nx = Math.max(-0.5, Math.min(0.5, (pointerX - r.left) / r.width - 0.5));
          const ny = Math.max(-0.5, Math.min(0.5, (pointerY - r.top) / r.height - 0.5));
          rx = -ny * 5.2;
          ry = nx * 6.0;
          card.style.setProperty("--mx", `${(nx + 0.5) * 100}%`);
          card.style.setProperty("--my", `${(ny + 0.5) * 100}%`);

          const frame = card.querySelector(".shot-frame");
          const img = card.querySelector(".shot-img");
          if (frame && img) {
            const fr = frame.getBoundingClientRect();
            const px = Math.max(0, Math.min(100, ((pointerX - fr.left) / fr.width) * 100));
            const py = Math.max(0, Math.min(100, ((pointerY - fr.top) / fr.height) * 100));
            img.style.setProperty("--zx", `${px.toFixed(1)}%`);
            img.style.setProperty("--zy", `${py.toFixed(1)}%`);
            img.style.setProperty("--img-scale", "1.34");
            frame.style.setProperty("--lx", `${px.toFixed(1)}%`);
            frame.style.setProperty("--ly", `${py.toFixed(1)}%`);
          }
        } else {
          const img = card.querySelector(".shot-img");
          if (img) {
            const nearZoom = factor > 0.25 ? (1 + (factor - 0.25) * 0.16) : 1;
            img.style.setProperty("--zx", "50%");
            img.style.setProperty("--zy", "40%");
            img.style.setProperty("--img-scale", nearZoom.toFixed(3));
          }
        }

        card.classList.toggle("is-focused", isFocused);
        card.classList.toggle("is-proximal", factor > 0.35);
        card.style.zIndex = String(isFocused ? 12 : Math.round(1 + factor * 8));
        card.style.opacity = isFocused ? "1" : (0.76 + 0.24 * factor).toFixed(2);
        card.style.transform = `perspective(950px) rotateX(${rx.toFixed(2)}deg) rotateY(${ry.toFixed(2)}deg) translateY(${lift.toFixed(1)}px) scale(${scale.toFixed(3)})`;
      });
    }

    function scheduleUpdate() {
      if (!rafPending) {
        rafPending = true;
        requestAnimationFrame(updateProximityZoom);
      }
    }

    marquee.addEventListener("pointermove", (e) => {
      marqueeActive = true;
      pointerX = e.clientX;
      pointerY = e.clientY;
      const hitCard = e.target instanceof Element ? e.target.closest(".shot-card") : null;
      activeCard = hitCard;
      marquee.classList.toggle("is-card-hover", Boolean(hitCard));

      const anim = typeof track.getAnimations === "function" ? track.getAnimations()[0] : null;
      if (anim) {
        try { anim.playbackRate = hitCard ? 1 : 0.32; } catch { }
      }
      scheduleUpdate();
    });

    marquee.addEventListener("pointerleave", () => {
      marqueeActive = false;
      activeCard = null;
      marquee.classList.remove("is-card-hover");
      const anim = typeof track.getAnimations === "function" ? track.getAnimations()[0] : null;
      if (anim) {
        try { anim.playbackRate = 1; } catch { }
      }
      scheduleUpdate();
    });
  }

  // Lightbox elements & handlers
  const lightbox = document.getElementById("screenshotLightbox");
  const lbImg = document.getElementById("lightboxImg");
  const lbCounter = document.getElementById("lightboxCounter");
  const lbThemeBadge = document.getElementById("lightboxThemeBadge");
  const lbThemeBtn = document.getElementById("lightboxThemeBtn");
  const lbTitle = document.getElementById("lightboxTitle");
  const lbDesc = document.getElementById("lightboxDesc");
  const lbClose = document.getElementById("lightboxCloseBtn");
  const lbPrev = document.getElementById("lightboxPrevBtn");
  const lbNext = document.getElementById("lightboxNextBtn");

  function renderLightbox(index) {
    activeIndex = (index + SLIDES.length) % SLIDES.length;
    const slide = SLIDES[activeIndex];
    const mode = document.documentElement.dataset.theme === "light" ? "light" : "dark";
    if (lbImg) {
      lbImg.src = mode === "light" ? slide.light : slide.dark;
      lbImg.alt = `HackingCube 5.0 ${slide.title} (${mode} mode)`;
    }
    if (lbCounter) lbCounter.textContent = `${String(activeIndex + 1).padStart(2, "0")} / ${String(SLIDES.length).padStart(2, "0")}  //  ${slide.num.split("//")[1].trim()}`;
    if (lbThemeBadge) lbThemeBadge.textContent = mode === "light" ? "LIGHT MODE" : "DARK MODE";
    if (lbThemeBtn) lbThemeBtn.textContent = mode === "light" ? "Switch to Dark Mode" : "Switch to Light Mode";
    if (lbTitle) lbTitle.textContent = slide.title;
    if (lbDesc) lbDesc.textContent = slide.desc;
  }

  function openLightbox(index) {
    if (!lightbox) return;
    renderLightbox(index);
    lightbox.hidden = false;
    marquee.classList.add("is-paused");
    document.body.style.overflow = "hidden";
    lbClose?.focus();
  }

  function closeLightbox() {
    if (!lightbox || lightbox.hidden) return;
    lightbox.hidden = true;
    document.body.style.overflow = "";
    const pauseBtn = document.getElementById("galleryPauseBtn");
    if (pauseBtn?.getAttribute("aria-pressed") !== "true") {
      marquee.classList.remove("is-paused");
    }
  }

  lbClose?.addEventListener("click", closeLightbox);
  lbPrev?.addEventListener("click", () => renderLightbox(activeIndex - 1));
  lbNext?.addEventListener("click", () => renderLightbox(activeIndex + 1));
  lbThemeBtn?.addEventListener("click", () => {
    const next = document.documentElement.dataset.theme === "light" ? "dark" : "light";
    applyTheme(next, true);
  });
  lightbox?.addEventListener("click", (e) => {
    if (e.target === lightbox) closeLightbox();
  });

  // Lightbox stage hover pan-zoom
  const lbStage = document.querySelector(".lightbox-stage");
  if (lbStage && lbImg && HAS_FINE_POINTER) {
    lbStage.addEventListener("pointermove", (e) => {
      const r = lbStage.getBoundingClientRect();
      const px = Math.max(0, Math.min(100, ((e.clientX - r.left) / r.width) * 100));
      const py = Math.max(0, Math.min(100, ((e.clientY - r.top) / r.height) * 100));
      lbImg.style.setProperty("--lbx", `${px.toFixed(1)}%`);
      lbImg.style.setProperty("--lby", `${py.toFixed(1)}%`);
    });
  }
  document.addEventListener("keydown", (e) => {
    if (!lightbox || lightbox.hidden) return;
    if (e.key === "Escape") closeLightbox();
    else if (e.key === "ArrowLeft") renderLightbox(activeIndex - 1);
    else if (e.key === "ArrowRight") renderLightbox(activeIndex + 1);
  });

  // Pause / Resume + Inspect buttons
  const pauseBtn = document.getElementById("galleryPauseBtn");
  pauseBtn?.addEventListener("click", () => {
    const paused = marquee.classList.toggle("is-paused");
    pauseBtn.setAttribute("aria-pressed", String(paused));
    pauseBtn.textContent = paused ? "Resume Scroll" : "Pause Scroll";
  });

  const inspectBtn = document.getElementById("galleryInspectBtn");
  inspectBtn?.addEventListener("click", () => openLightbox(0));

  // ReactBits ScrollVelocity effect: accelerate LTR marquee gently while scrolling page
  if (!REDUCED_MOTION && typeof track.getAnimations === "function") {
    let lastScrollY = window.scrollY;
    let boostTimeout = null;
    window.addEventListener("scroll", () => {
      const dy = Math.abs(window.scrollY - lastScrollY);
      lastScrollY = window.scrollY;
      const anim = track.getAnimations()[0];
      if (!anim) return;
      const rate = Math.min(3.4, 1 + dy / 22);
      try {
        anim.playbackRate = rate;
        clearTimeout(boostTimeout);
        boostTimeout = setTimeout(() => {
          try { anim.playbackRate = 1; } catch { }
        }, 160);
      } catch { }
    }, { passive: true });
  }

  // Expose live theme synchronization hook called by applyTheme()
  window.syncGalleryTheme = function (mode) {
    const normalized = mode === "light" ? "light" : "dark";
    track.querySelectorAll(".shot-img").forEach((img) => {
      const nextSrc = normalized === "light" ? img.dataset.light : img.dataset.dark;
      if (nextSrc && img.getAttribute("src") !== nextSrc) {
        img.src = nextSrc;
      }
      if (img.alt) {
        const cardTitle = img.closest(".shot-card")?.querySelector(".shot-title")?.textContent || "Screen";
        img.alt = `HackingCube 5.0 ${cardTitle} (${normalized} mode)`;
      }
    });

    const pillLabel = document.getElementById("galleryThemeLabel");
    if (pillLabel) pillLabel.textContent = normalized === "light" ? "LIGHT MODE PREVIEW" : "DARK MODE PREVIEW";

    if (lightbox && !lightbox.hidden) {
      renderLightbox(activeIndex);
    }
  };

  window.syncGalleryTheme(initialMode);

  // Idle preload opposite theme screenshots so Dark <-> Light switching is instant
  window.addEventListener("load", () => {
    setTimeout(() => {
      const otherMode = (document.documentElement.dataset.theme === "light") ? "dark" : "light";
      SLIDES.forEach((s) => {
        const pre = new Image();
        pre.src = s[otherMode];
      });
    }, 1000);
  }, { once: true });
})();

/* ========================================================================
   7. SCROLL PROGRESS TELEMETRY, VOLUMETRIC RAYS & STAGGERED REVEAL
   ======================================================================== */
(function initSiteMotionSuite() {
  const progressBar = document.getElementById("scrollProgress");
  if (progressBar) {
    const syncProgress = () => {
      const doc = document.documentElement;
      const maxScroll = Math.max(1, doc.scrollHeight - window.innerHeight);
      const ratio = Math.max(0, Math.min(1, window.scrollY / maxScroll));
      progressBar.style.transform = `scaleX(${ratio.toFixed(4)})`;
    };
    window.addEventListener("scroll", syncProgress, { passive: true });
    window.addEventListener("resize", syncProgress, { passive: true });
    syncProgress();
  }

  // Subtle Volumetric LightRays Parallax aligned with pointer
  const lightRays = document.getElementById("lightRays");
  if (lightRays && HAS_FINE_POINTER && !REDUCED_MOTION) {
    window.addEventListener("pointermove", (e) => {
      const nx = (e.clientX / window.innerWidth - 0.5) * 16;
      const ny = (e.clientY / window.innerHeight - 0.5) * 8;
      lightRays.style.marginLeft = `${nx.toFixed(1)}px`;
      lightRays.style.marginTop = `${ny.toFixed(1)}px`;
    }, { passive: true });
  }

  // Staggered spring entrance for grid cards & pipeline steps
  const staggerGroups = [".bento-grid .bento-card", ".download-grid .download-card", ".pipeline-track .pipe-step", ".stats-strip .stat-box"];
  const staggerObs = new IntersectionObserver((entries) => {
    entries.forEach((entry) => {
      if (!entry.isIntersecting) return;
      entry.target.classList.add("in-view");
      staggerObs.unobserve(entry.target);
    });
  }, { threshold: 0.14 });

  staggerGroups.forEach((selector) => {
    document.querySelectorAll(selector).forEach((el, idx) => {
      el.classList.add("stagger-item");
      el.style.transitionDelay = `${Math.min(idx * 65, 390)}ms`;
      staggerObs.observe(el);
    });
  });
})();
