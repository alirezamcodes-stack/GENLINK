(() => {
  const OWNER = "alirezamcodes-stack";
  const REPO = "GENLINK";
  const API_URL = `https://api.github.com/repos/${OWNER}/${REPO}/releases/latest`;
  const FALLBACK_DL = `https://github.com/${OWNER}/${REPO}/releases/latest/download/GENLINK-Setup.exe`;
  const FALLBACK_SHA = `https://github.com/${OWNER}/${REPO}/releases/latest/download/SHA256SUMS.txt`;
  const CACHE_KEY = "genlink_latest_release_v2";
  const CACHE_TTL_MS = 10 * 60 * 1000;
  const VALID_THEMES = new Set(["ember", "usa", "china", "gla"]);

  const I18N = {
    fa: {
      dir: "rtl",
      lang: "fa",
      title: "GENLINK — شبکه‌ی محلی اختصاصی جنرالز زیرو آور",
      langToggle: "English",
      platform: "ویندوز ۱۰ و ۱۱ (۶۴ بیتی)",
      headline: 'شبکه‌ی محلی اختصاصی <span class="accent">جنرالز زیرو آور</span>',
      subtitle:
        "بدون نیاز به سرور، پورت‌فورواردینگ یا VPN — اتصال مستقیم P2P ساخته‌شده برای اینترنت ایران با ضدپکت‌لاس هوشمند و آپدیت خودکار.",
      downloadCta: "دانلود آخرین نسخه GENLINK",
      releaseNotes: "تغییرات نسخه",
      copySha: "کپی SHA-256",
      shaCopied: "SHA-256 کپی شد ✓",
      allReleases: "همه‌ی نسخه‌ها",
      previewLive: "آنلاین",
      previewSquad: "بازیکنان اتاق",
      previewCount: "۳ / ۸",
      previewHost: "میزبان",
      previewInviteLabel: "کد دعوت‌نامه‌ی اتاق",
      previewCopy: "کپی",
      previewCopied: "کپی شد ✓",
      previewC1: "ضدپکت‌لاس ۲× فعال",
      previewC2: "ضدقطعی Alt+Tab",
      previewLaunch: "اجرای زیرو آور",
      themeLabel: "تم جناح‌ها",
      tEmber: "اخگر",
      f1Title: "مقاوم برای اینترنت ایران",
      f1Desc:
        "ضدپکت‌لاس هوشمند ۲ برابری، سوییچ ۲٫۵ ثانیه‌ای به رله در اختلال UDP و حفظ اتصال Direct بدون فریز.",
      f2Title: "ابزار کامل Zero Hour",
      f2Desc:
        "اجرای ضدقطعی Alt+Tab، ساخت سریال‌کی یکتا با یک کلیک، تعمیر خودکار Options.ini و تنظیم فایروال.",
      f3Title: "چک‌لیست زنده‌ی ۶ مرحله‌ای",
      f3Desc:
        "پاکسازی پردازش‌های بازمانده، بررسی کارت شبکه پیش از اتصال و رفع خودکار تداخل با یک کلیک.",
      f4Title: "آپدیت خودکار با SHA-256",
      f4Desc:
        "دریافت مستقیم نسخه‌های جدید از GitHub، بررسی اصالت فایل با SHA-256 و نصب + اجرای مجدد خودکار.",
      stepsKicker: "شروع در ۶۰ ثانیه",
      fullGuide: "راهنمای کامل ←",
      s1Title: "نصب سریع",
      s1Desc: "نصاب GENLINK-Setup.exe را اجرا کنید تا کارت شبکه‌ی مجازی خودکار آماده شود.",
      s2Title: "ساخت یا ورود به اتاق",
      s2Desc: "میزبان اتاق می‌سازد و کد کوتاه GL-XXXX-XXXX را برای دوستانش می‌فرستد.",
      s3Title: "اجرای زیرو آور",
      s3Desc: "روی اجرای زیرو آور بزنید و از منوی Multiplayer → Network وارد لابی شوید.",
      builtBy: "ساخته‌شده توسط",
      licenseNote:
        'متن‌باز تحت <a href="https://github.com/alirezamcodes-stack/GENLINK/blob/main/LICENSE" target="_blank" rel="noopener noreferrer">MIT</a>',
      navGuide: "راهنمای فارسی",
      navTrouble: "رفع اشکال",
      navPatch: "تغییرات",
      navLicense: "لایسنس",
      openGithub: "مشاهده در گیت‌هاب",
      downloadShort: "دانلود نصاب",
      defaultNotes:
        "• بازطراحی خلوت و مینیمال پنجره‌ی تنظیمات و درباره\n• سیستم آپدیت خودکار با بررسی امنیتی SHA-256 و اجرای مجدد خودکار\n• ۴ تم جناح Zero Hour (اخگر، USA، China و GLA) + نشان بازیکن\n• موتور ضدپکت‌لاس اینترنت ایران و ضدقطعی Alt+Tab (-win)",
      publishedPrefix: "تاریخ انتشار: "
    },
    en: {
      dir: "ltr",
      lang: "en",
      title: "GENLINK — Private Virtual LAN for Generals Zero Hour",
      langToggle: "فارسی",
      platform: "Windows 10 / 11 x64",
      headline: 'Private Virtual LAN for <span class="accent">Zero Hour 1.04</span>',
      subtitle:
        "No servers, no port forwarding, and no full-tunnel VPN. Engineered for high-latency links with Direct WebRTC P2P, anti-packet-loss redundancy, and SHA-256 auto-updates.",
      downloadCta: "Download Latest GENLINK",
      releaseNotes: "Release notes",
      copySha: "Copy SHA-256",
      shaCopied: "SHA-256 copied ✓",
      allReleases: "All releases",
      previewLive: "Online",
      previewSquad: "Squad Roster",
      previewCount: "3 / 8",
      previewHost: "Host",
      previewInviteLabel: "Room Invite Code",
      previewCopy: "Copy",
      previewCopied: "Copied ✓",
      previewC1: "2× Anti-Loss Active",
      previewC2: "Alt+Tab Safe",
      previewLaunch: "Launch Zero Hour",
      themeLabel: "Faction theme",
      tEmber: "Ember",
      f1Title: "Built for Unstable Links",
      f1Desc:
        "Adaptive 2× anti-packet-loss redundancy, 2.5s Direct-to-Relay failover on UDP drops, and zero-freeze signaling recovery.",
      f2Title: "Complete Zero Hour Toolkit",
      f2Desc:
        "Alt+Tab safe windowed launch (-win), one-click unique serial key generator, automatic Options.ini repair, and Firewall rules.",
      f3Title: "6-Stage Live Pre-Flight",
      f3Desc:
        "Cleans stale processes, checks the GENLINK LAN adapter before connecting, and resolves legacy conflicts in one click.",
      f4Title: "SHA-256 Auto-Updater",
      f4Desc:
        "Checks GitHub Releases automatically, verifies installer integrity against SHA256SUMS.txt, and silently upgrades & relaunches.",
      stepsKicker: "READY IN 60 SECONDS",
      fullGuide: "Full guide →",
      s1Title: "Quick Install",
      s1Desc: "Run GENLINK-Setup.exe to configure the signed virtual LAN adapter automatically.",
      s2Title: "Create or Join Room",
      s2Desc: "Host creates a private room and shares the short GL-XXXX-XXXX code with friends.",
      s3Title: "Launch Zero Hour",
      s3Desc: "Click Launch Zero Hour and open Multiplayer → Network to see your squad.",
      builtBy: "Built by",
      licenseNote:
        'Open-source under <a href="https://github.com/alirezamcodes-stack/GENLINK/blob/main/LICENSE" target="_blank" rel="noopener noreferrer">MIT</a>',
      navGuide: "Persian Guide",
      navTrouble: "Troubleshooting",
      navPatch: "Patch Notes",
      navLicense: "License",
      openGithub: "View on GitHub",
      downloadShort: "Download Setup",
      defaultNotes:
        "• Calm minimal redesign across Settings and About dialogs\n• Built-in SHA-256 Auto-Updater with silent upgrade and relaunch\n• 4 Zero Hour Faction Themes (Ember, USA, China, GLA) + player crests\n• Adaptive 2× anti-packet-loss & Alt+Tab safe (-win) launch",
      publishedPrefix: "Released: "
    }
  };

  let lang = "fa";
  try {
    if (localStorage.getItem("genlink_lang") === "en") lang = "en";
  } catch {}

  let activeTheme = "ember";
  try {
    const savedTheme = localStorage.getItem("genlink_site_theme");
    if (savedTheme && VALID_THEMES.has(savedTheme)) activeTheme = savedTheme;
  } catch {}

  let releaseData = {
    tag: "v0.9.7",
    name: "GENLINK v0.9.7",
    body: "",
    date: "",
    pageUrl: `https://github.com/${OWNER}/${REPO}/releases/latest`,
    installerUrl: FALLBACK_DL,
    installerSize: 0,
    shaUrl: FALLBACK_SHA,
    sha256: ""
  };

  const $ = (id) => document.getElementById(id);

  function applyTheme(id) {
    const next = VALID_THEMES.has(id) ? id : "ember";
    activeTheme = next;
    document.documentElement.setAttribute("data-theme", next);
    document.querySelectorAll("[data-set-theme]").forEach((btn) => {
      const match = btn.getAttribute("data-set-theme") === next;
      btn.classList.toggle("is-active", match);
      btn.setAttribute("aria-pressed", match ? "true" : "false");
    });
    try {
      localStorage.setItem("genlink_site_theme", next);
    } catch {}
  }

  function formatSize(bytes) {
    if (!bytes || bytes <= 0) return "";
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  function cleanNotes(md) {
    if (!md) return "";
    return md
      .replace(/\r\n/g, "\n")
      .replace(/^#{1,4}\s*/gm, "")
      .replace(/\*\*(.*?)\*\*/g, "$1")
      .replace(/`([^`]+)`/g, "$1")
      .replace(/^---+$/gm, "")
      .replace(/\n{3,}/g, "\n\n")
      .trim();
  }

  function renderRelease() {
    const t = I18N[lang];
    $("versionBadge").textContent = releaseData.tag;
    $("downloadBtn").href = releaseData.installerUrl || FALLBACK_DL;
    $("modalDownloadLink").href = releaseData.installerUrl || FALLBACK_DL;
    $("modalGithubLink").href = releaseData.pageUrl;
    $("shaFileLink").href = releaseData.shaUrl || FALLBACK_SHA;

    const sizeTxt = formatSize(releaseData.installerSize);
    const metaParts = ["GENLINK-Setup.exe", releaseData.tag];
    if (sizeTxt) metaParts.push(sizeTxt);
    else metaParts.push("Windows x64");
    $("downloadMeta").textContent = metaParts.join(" · ");

    if (releaseData.sha256) {
      $("shaBtn").hidden = false;
      $("shaFileLink").hidden = true;
    } else {
      $("shaBtn").hidden = true;
      $("shaFileLink").hidden = false;
    }

    $("modalTitle").textContent = releaseData.name || `GENLINK ${releaseData.tag}`;
    $("modalDate").textContent = releaseData.date ? `${t.publishedPrefix}${releaseData.date}` : "";
    $("modalBody").textContent = cleanNotes(releaseData.body) || t.defaultNotes;
  }

  function applyLanguage() {
    const t = I18N[lang];
    document.documentElement.lang = t.lang;
    document.documentElement.dir = t.dir;
    document.title = t.title;
    $("langLabel").textContent = t.langToggle;

    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const key = el.getAttribute("data-i18n");
      if (!key || !(key in t)) return;
      if (key === "headline" || key === "licenseNote") {
        el.innerHTML = t[key];
      } else {
        el.textContent = t[key];
      }
    });

    const guideUrl =
      lang === "fa"
        ? `https://github.com/${OWNER}/${REPO}/blob/main/docs/INSTALL-FA.md`
        : `https://github.com/${OWNER}/${REPO}#quick-start`;
    const guideLink = document.querySelector(".guide-link");
    if (guideLink) guideLink.href = guideUrl;

    renderRelease();
  }

  const SAFE_HOSTS = new Set([
    "github.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
    "github-releases.githubusercontent.com"
  ]);

  function safeUrl(raw, fallback) {
    try {
      const u = new URL(raw);
      if (u.protocol === "https:" && SAFE_HOSTS.has(u.hostname.toLowerCase())) return u.href;
    } catch {}
    return fallback;
  }

  function parseApiRelease(json) {
    if (!json || !json.tag_name) return null;
    const assets = Array.isArray(json.assets) ? json.assets : [];
    const installer =
      assets.find((a) => /^GENLINK-Setup\.exe$/i.test(a.name)) ||
      assets.find((a) => /\.exe$/i.test(a.name));
    const shaAsset = assets.find((a) => /^SHA256SUMS(\.txt)?$/i.test(a.name));

    let sha256 = "";
    if (installer && typeof installer.digest === "string" && installer.digest.startsWith("sha256:")) {
      sha256 = installer.digest.slice(7).toLowerCase();
    }

    return {
      tag: json.tag_name,
      name: json.name || `GENLINK ${json.tag_name}`,
      body: json.body || "",
      date: json.published_at ? String(json.published_at).slice(0, 10) : "",
      pageUrl: safeUrl(json.html_url, `https://github.com/${OWNER}/${REPO}/releases/latest`),
      installerUrl: safeUrl(installer?.browser_download_url, FALLBACK_DL),
      installerSize: installer?.size || 0,
      shaUrl: safeUrl(shaAsset?.browser_download_url, FALLBACK_SHA),
      sha256
    };
  }

  async function loadLatestRelease() {
    try {
      const cachedRaw = localStorage.getItem(CACHE_KEY);
      if (cachedRaw) {
        const cached = JSON.parse(cachedRaw);
        if (cached && cached.ts && Date.now() - cached.ts < CACHE_TTL_MS && cached.data) {
          releaseData = cached.data;
          renderRelease();
          return;
        }
      }
    } catch {}

    try {
      const resp = await fetch(API_URL, {
        headers: { Accept: "application/vnd.github+json" }
      });
      if (!resp.ok) return;
      const json = await resp.json();
      const parsed = parseApiRelease(json);
      if (!parsed) return;
      releaseData = parsed;
      renderRelease();
      try {
        localStorage.setItem(CACHE_KEY, JSON.stringify({ ts: Date.now(), data: parsed }));
      } catch {}
    } catch {
      // Static fallback remains fully functional
    }
  }

  // Subtle Cursor Spotlight on Feature Grid
  const grid = $("featuresGrid");
  if (grid) {
    grid.addEventListener("pointermove", (e) => {
      const cell = e.target.closest(".feature-cell");
      if (!cell) return;
      const r = cell.getBoundingClientRect();
      cell.style.setProperty("--mx", `${e.clientX - r.left}px`);
      cell.style.setProperty("--my", `${e.clientY - r.top}px`);
    });
  }

  // Interactive Faction Theme Switcher
  document.querySelectorAll("[data-set-theme]").forEach((btn) => {
    btn.addEventListener("click", () => applyTheme(btn.getAttribute("data-set-theme")));
  });

  // Sample Invite Micro-Interaction in App Preview
  const demoInviteBtn = $("demoInviteBtn");
  if (demoInviteBtn) {
    let demoTimer = 0;
    demoInviteBtn.addEventListener("click", () => {
      clearTimeout(demoTimer);
      demoInviteBtn.classList.add("copied");
      $("demoInviteStatus").textContent = I18N[lang].previewCopied;
      demoTimer = setTimeout(() => {
        demoInviteBtn.classList.remove("copied");
        $("demoInviteStatus").textContent = I18N[lang].previewCopy;
      }, 1500);
    });
  }

  // Language Toggle
  $("langToggle").addEventListener("click", () => {
    lang = lang === "fa" ? "en" : "fa";
    try {
      localStorage.setItem("genlink_lang", lang);
    } catch {}
    applyLanguage();
  });

  // SHA-256 Copy
  $("shaBtn").addEventListener("click", async () => {
    if (!releaseData.sha256) return;
    try {
      await navigator.clipboard.writeText(releaseData.sha256);
      const btn = $("shaBtn");
      const label = $("shaBtnText");
      btn.classList.add("copied");
      label.textContent = I18N[lang].shaCopied;
      setTimeout(() => {
        btn.classList.remove("copied");
        label.textContent = I18N[lang].copySha;
      }, 1800);
    } catch {
      window.open(releaseData.shaUrl || FALLBACK_SHA, "_blank", "noopener,noreferrer");
    }
  });

  // Release Notes Modal
  const modal = $("notesModal");
  const openModal = () => {
    renderRelease();
    modal.hidden = false;
    document.body.style.overflow = "hidden";
  };
  const closeModal = () => {
    modal.hidden = true;
    document.body.style.overflow = "";
  };

  $("releasePill").addEventListener("click", openModal);
  $("notesBtn").addEventListener("click", openModal);
  $("closeModal").addEventListener("click", closeModal);
  modal.addEventListener("click", (e) => {
    if (e.target === modal) closeModal();
  });
  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && !modal.hidden) closeModal();
  });

  // Subtle Winter Snowfall Canvas (respects reduced motion & user toggle)
  const snowCanvas = $("snowCanvas");
  const snowToggle = $("snowToggle");
  let snowOn = !window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  try {
    const savedSnow = localStorage.getItem("genlink_site_snow");
    if (savedSnow === "0") snowOn = false;
    else if (savedSnow === "1") snowOn = true;
  } catch {}

  if (snowCanvas) {
    const ctx = snowCanvas.getContext("2d");
    let w = 0, h = 0, raf = 0, tick = 0;
    const flakes = Array.from({ length: 30 }, (_, i) => ({
      x: Math.random(),
      y: Math.random(),
      r: 1.1 + (i % 4) * 0.55,
      s: 0.28 + Math.random() * 0.55,
      p: Math.random() * Math.PI * 2,
      a: 0.16 + Math.random() * 0.28
    }));
    const resize = () => {
      w = snowCanvas.width = window.innerWidth;
      h = snowCanvas.height = window.innerHeight;
    };
    const draw = () => {
      if (!snowOn || !ctx) { raf = 0; return; }
      ctx.clearRect(0, 0, w, h);
      tick += 0.015;
      for (const f of flakes) {
        f.y += f.s / Math.max(h, 600);
        f.x += (Math.sin(tick + f.p) * 0.22) / Math.max(w, 800);
        if (f.y > 1.02) { f.y = -0.02; f.x = Math.random(); }
        if (f.x < -0.02) f.x = 1.02;
        if (f.x > 1.02) f.x = -0.02;
        ctx.fillStyle = `rgba(220, 238, 255, ${f.a})`;
        ctx.beginPath();
        ctx.arc(f.x * w, f.y * h, f.r, 0, Math.PI * 2);
        ctx.fill();
      }
      raf = requestAnimationFrame(draw);
    };
    const syncSnow = () => {
      document.documentElement.dataset.snow = snowOn ? "on" : "off";
      snowCanvas.classList.toggle("is-off", !snowOn);
      if (snowToggle) snowToggle.classList.toggle("is-on", snowOn);
      if (snowOn && !raf) raf = requestAnimationFrame(draw);
      else if (!snowOn && ctx) ctx.clearRect(0, 0, w, h);
    };
    resize();
    window.addEventListener("resize", resize, { passive: true });
    if (snowToggle) {
      snowToggle.addEventListener("click", () => {
        snowOn = !snowOn;
        try { localStorage.setItem("genlink_site_snow", snowOn ? "1" : "0"); } catch {}
        syncSnow();
      });
    }
    syncSnow();
  }

  applyTheme(activeTheme);
  applyLanguage();
  loadLatestRelease();
})();
