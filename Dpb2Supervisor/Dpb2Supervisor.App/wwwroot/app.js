const logLines = [];

function setBadge(id, text, cls) {
  const el = document.getElementById(id);
  el.textContent = text;
  el.className = "badge " + cls;
}

function fmtCompact(n) {
  if (n == null || isNaN(n)) return "0";
  if (n >= 1_000_000_000) return (n / 1_000_000_000).toFixed(2) + "B";
  if (n >= 1_000_000) return (n / 1_000_000).toFixed(2) + "M";
  if (n >= 10_000) return (n / 1_000).toFixed(1) + "K";
  return Math.round(n).toLocaleString();
}

function fmtDuration(sec) {
  if (sec == null || isNaN(sec) || sec < 0) return "-";
  const s = Math.floor(sec);
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const rem = s % 60;
  return `${String(h).padStart(2, "0")}:${String(m).padStart(2, "0")}:${String(rem).padStart(2, "0")}`;
}

function escapeHtml(text) {
  return String(text || "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

function renderSession(sess) {
  if (!sess) return;
  document.getElementById("session-timer").textContent = fmtDuration(sess.elapsedSeconds);
  document.getElementById("kpi-xp-hr").textContent = `${fmtCompact(sess.xpPerHour)} / hr`;
  const pct = Math.max(0, Math.min(100, sess.experiencePercent || 0));
  document.getElementById("xp-progress-fill").style.width = `${pct.toFixed(1)}%`;
  const eta = sess.estimatedSecondsToNextLevel != null ? fmtDuration(sess.estimatedSecondsToNextLevel) : "-";
  document.getElementById("kpi-xp-sub").textContent =
    `Lvl ${sess.level || "-"} (${pct.toFixed(1)}%) | +${fmtCompact(sess.xpGained)} XP | ETA: ${eta}`;

  document.getElementById("kpi-total-profit-hr").textContent = `${(sess.combinedProfitPerHour || 0).toFixed(2)} Ex/hr`;
  document.getElementById("kpi-total-profit-sub").textContent = `Total: ${(sess.combinedProfitEx || 0).toFixed(2)} Ex`;

  document.getElementById("kpi-farm-profit-hr").textContent = `${(sess.farmingProfitPerHour || 0).toFixed(2)} Ex/hr`;
  document.getElementById("kpi-farm-profit-sub").textContent =
    `${(sess.farmingProfitEx || 0).toFixed(2)} Ex | ${sess.lootedCount || 0} items (${sess.currencyLootedCount || 0} Cur / ${sess.uniqueLootedCount || 0} Uniq)`;

  document.getElementById("kpi-market-profit-hr").textContent = `${(sess.marketProfitPerHour || 0).toFixed(2)} Ex/hr`;
  document.getElementById("kpi-market-profit-sub").textContent =
    `${(sess.marketProfitEx || 0).toFixed(2)} Ex | ${sess.marketTradeCount || 0} trades`;

  document.getElementById("kpi-gold-hr").textContent = `${fmtCompact(sess.goldPerHour)} / hr`;
  document.getElementById("kpi-gold-sub").textContent =
    `On Hand: ${fmtCompact(sess.currentGold)} | Gained: ${fmtCompact(sess.goldGained)}`;

  document.getElementById("kpi-zones-hr").textContent = `${(sess.zonesPerHour || 0).toFixed(1)} / hr`;
  const avgZone = sess.averageZoneSeconds != null ? `${sess.averageZoneSeconds.toFixed(0)}s` : "-";
  document.getElementById("kpi-zones-sub").textContent =
    `Zones: ${sess.zonesVisited || 0} | Avg: ${avgZone} | Deaths: ${sess.sessionDeaths || 0}`;

  document.getElementById("kpi-general-dps").textContent = `${fmtCompact(sess.generalAverageDps || 0)} / s`;
  document.getElementById("kpi-general-dps-sub").textContent =
    `Dmg: ${fmtCompact(sess.totalDamageDealt || 0)} | Combat: ${(sess.generalCombatSeconds || 0).toFixed(0)}s`;

  document.getElementById("kpi-boss-dps").textContent = `${fmtCompact(sess.bossAverageDps || 0)} / s`;
  document.getElementById("kpi-boss-dps-sub").textContent =
    `Boss Dmg: ${fmtCompact(sess.bossDamageDealt || 0)} | Combat: ${(sess.bossCombatSeconds || 0).toFixed(0)}s`;

  const dropsEl = document.getElementById("recent-drops");
  const drops = sess.recentDrops || [];
  if (drops.length === 0) {
    dropsEl.innerHTML = '<span class="muted">No notable drops recorded yet this session.</span>';
  } else {
    dropsEl.innerHTML = drops.map(d => {
      const cls = d.rarity === "Unique" ? "drop-pill drop-unique" : "drop-pill drop-currency";
      const stack = d.stackCount > 1 ? `${d.stackCount}x ` : "";
      const val = d.valueEx > 0 ? ` (${d.valueEx.toFixed(2)} Ex)` : "";
      return `<span class="${cls}">${stack}${escapeHtml(d.name)}${val}</span>`;
    }).join("");
  }
}

function renderStatus(s) {
  document.getElementById("poe-status").textContent = s.poeRunning ? "Running" : "Stopped";
  document.getElementById("dpb-status").textContent = s.dpbRunning ? "Running" : "Stopped";
  document.getElementById("loop-counts").textContent = `${s.recentCrashCount} / ${s.recentDeathCount}`;
  document.getElementById("log-file").textContent = s.activeLogFile || "";

  let healText = "Active";
  if (s.loopBreakerTripped) healText = `PAUSED (${s.loopBreakerReason})`;
  else if (s.autoHealingPaused) healText = "Paused (Manual)";
  document.getElementById("heal-status").textContent = healText;

  renderSession(s.session);

  const snap = s.snapshot;
  if (!snap) {
    document.getElementById("hook-status").textContent = "-";
    document.getElementById("bot-status").textContent = "-";
    document.getElementById("active-bot").textContent = "-";
    document.getElementById("area-name").textContent = "-";
    document.getElementById("player-pos").textContent = "-";
    document.getElementById("is-dead").textContent = "-";
    document.getElementById("player-vitals").textContent = "-";
    document.getElementById("cursor-item").textContent = "-";
    document.getElementById("open-uis").textContent = "-";
    return;
  }

  document.getElementById("hook-status").textContent = snap.processHookEnabled ? "Enabled" : "Disabled";
  document.getElementById("bot-status").textContent = snap.botRunning ? "Running" : "Idle";
  document.getElementById("active-bot").textContent = snap.activeBot || "None";
  document.getElementById("area-name").textContent = `${snap.areaName} (${snap.areaHash})`;
  document.getElementById("player-pos").textContent = snap.position;
  document.getElementById("is-dead").textContent = snap.isDead ? "YES" : "No";
  document.getElementById("player-vitals").textContent = snap.inGame
    ? `${snap.health}/${snap.maxHealth} | ${snap.energyShield}/${snap.energyShieldMax} | ${snap.mana}/${snap.maxMana}`
    : "-";
  document.getElementById("cursor-item").textContent = snap.cursorItem;
  document.getElementById("open-uis").textContent = (snap.openUIs || []).join(", ") || "None";
}

let allIncidents = [];
let activeFilter = "all";

function categoryBadge(cat) {
  if (cat === "MajorIssue") return '<span class="badge badge-err">Major Issue</span>';
  if (cat === "Improvement") return '<span class="badge badge-warn">Improvement</span>';
  return '<span class="badge badge-ok">Auto-Handled</span>';
}

function setFilter(filter, btn) {
  activeFilter = filter;
  document.querySelectorAll(".filter-bar .btn-ghost").forEach(b => b.classList.remove("active"));
  if (btn) btn.classList.add("active");
  renderIncidents(allIncidents);
}

function toggleDetails(id) {
  const el = document.getElementById(`details-${id}`);
  if (el) el.style.display = el.style.display === "none" ? "block" : "none";
}

function renderIncidents(items) {
  allIncidents = items || [];
  const container = document.getElementById("incident-list");
  const filtered = activeFilter === "all"
    ? allIncidents
    : allIncidents.filter(i => i.category === activeFilter);

  if (filtered.length === 0) {
    container.innerHTML = '<p class="muted">No matching incidents in this view.</p>';
    return;
  }

  container.innerHTML = filtered.map(inc => {
    const tail = (inc.recentLogLines || []).slice(-8).join("\n");
    return `
    <div class="incident-item">
      <div class="incident-row">
        <div>
          ${categoryBadge(inc.category)}
          <strong>${inc.kind}</strong>
          <span class="muted">(${new Date(inc.timestampUtc).toLocaleTimeString()})</span><br>
          <span class="muted">${inc.summary} — Action: ${inc.actionTaken}</span>
        </div>
        <div class="incident-actions">
          <button class="btn btn-blue btn-sm" onclick="toggleDetails('${inc.id}')">Details</button>
          <button class="btn btn-ghost btn-sm" onclick="copyAntigravityPrompt('${inc.id}')">Copy for Antigravity</button>
          <button class="btn btn-ghost btn-sm" onclick="dismissIncident('${inc.id}')">Dismiss</button>
        </div>
      </div>
      <div id="details-${inc.id}" class="incident-details" style="display:none">
        <p><strong>What Was Found:</strong> ${inc.whatFound || inc.summary}</p>
        <p><strong>What Supervisor Did:</strong> ${inc.whatSupervisorDid || inc.actionTaken}</p>
        <p><strong>What Needs To Be Done:</strong> ${inc.whatNeedsToBeDone || "Review logs or Copy for Antigravity."}</p>
        ${tail ? `<pre>${tail}</pre>` : ""}
      </div>
    </div>`;
  }).join("");
}

async function clearIncidents(category) {
  await fetch(`/api/incidents/clear?category=${encodeURIComponent(category)}`, { method: "POST" });
  const res = await fetch("/api/incidents");
  renderIncidents(await res.json());
}

async function dismissIncident(id) {
  await fetch(`/api/incidents/${id}`, { method: "DELETE" });
  const res = await fetch("/api/incidents");
  renderIncidents(await res.json());
}

function appendLogs(lines) {
  for (const line of lines) {
    logLines.push(line);
    if (logLines.length > 200) logLines.shift();
  }
  const box = document.getElementById("log-box");
  box.textContent = logLines.join("\n");
  box.scrollTop = box.scrollHeight;
}

async function sendControl(action) {
  const res = await fetch(`/api/control/${action}`, { method: "POST" });
  const data = await res.json();
  document.getElementById("action-toast").textContent = data.message;
  setTimeout(() => { document.getElementById("action-toast").textContent = ""; }, 4000);
}

async function resetSession() {
  const res = await fetch("/api/session/reset", { method: "POST" });
  const data = await res.json();
  document.getElementById("action-toast").textContent = data.message;
  setTimeout(() => { document.getElementById("action-toast").textContent = ""; }, 4000);
}

async function copyAntigravityPrompt(id) {
  const res = await fetch(`/api/incidents/${id}/prompt`);
  const text = await res.text();
  await navigator.clipboard.writeText(text);
  document.getElementById("action-toast").textContent = "Copied incident report for Antigravity!";
  setTimeout(() => { document.getElementById("action-toast").textContent = ""; }, 4000);
}

async function setScheduleOverride(mode) {
  const res = await fetch("/api/schedule/override", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ mode })
  });
  if (res.ok) renderSchedule(await res.json());
}

async function rerollSchedule() {
  const res = await fetch("/api/schedule/reroll", { method: "POST" });
  if (res.ok) renderSchedule(await res.json());
}

function fmtUkTime(iso) {
  if (!iso) return "-";
  const d = new Date(iso);
  return d.toLocaleTimeString("en-GB", { timeZone: "Europe/London", hour12: false });
}

function renderSchedule(s) {
  if (!s) return;
  const stateCls = s.state === "Playing" ? "badge-ok" : (s.state === "Break" ? "badge-warn" : "badge-err");
  setBadge("sched-state-badge", s.state, stateCls);
  setBadge("sched-mode-badge", s.mode, s.mode === "Auto" ? "badge-ghost" : "badge-warn");

  document.getElementById("sched-uk-time").textContent = `${fmtUkTime(s.ukNow)} (${s.ukTimeZoneId})`;
  document.getElementById("sched-next").textContent = s.nextTransitionUk
    ? `${s.nextState || "-"} @ ${fmtUkTime(s.nextTransitionUk)}`
    : "-";
  document.getElementById("sched-day-type").textContent = s.isExtendedDay ? "Fri / Weekend (Extended)" : "Weekday";

  const container = document.getElementById("sched-windows");
  if (container && Array.isArray(s.todayWindows)) {
    container.innerHTML = s.todayWindows.map(w => {
      const cls = w.kind === "Playing" ? "win-play" : "win-break";
      return `<span class="sched-pill ${cls}">${w.kind}: ${fmtUkTime(w.startUk)} - ${fmtUkTime(w.endUk)}</span>`;
    }).join("");
  }
}

async function init() {
  const [statusRes, incRes, logRes, schedRes] = await Promise.all([
    fetch("/api/status"),
    fetch("/api/incidents"),
    fetch("/api/logs/tail"),
    fetch("/api/schedule")
  ]);

  renderStatus(await statusRes.json());
  renderIncidents(await incRes.json());
  appendLogs(await logRes.json());
  if (schedRes.ok) renderSchedule(await schedRes.json());

  const conn = new signalR.HubConnectionBuilder()
    .withUrl("/hub/telemetry")
    .withAutomaticReconnect()
    .build();

  conn.on("StatusUpdated", renderStatus);
  conn.on("ScheduleUpdated", renderSchedule);
  conn.on("LogsAppended", appendLogs);
  conn.on("IncidentRecorded", async () => {
    const res = await fetch("/api/incidents");
    renderIncidents(await res.json());
  });

  await conn.start();
  setBadge("conn-badge", "Live", "badge-ok");
}

const REGEX_PRESETS = {
  waystone: {
    blocks: [
      { id: "t15", label: "T15-16", on: true, block: '"r: (1[5-6])$"' },
      { id: "uncorr", label: "Uncorrupted", on: false, block: '"!corr"' },
      { id: "mods6", label: "6+ Mods (0 Revives)", on: false, block: '"s: 0"' }
    ],
    excludes: [
      { id: "recov", label: "!Less Recovery", on: true, token: "recov" },
      { id: "maxres", label: "!-Max Res", on: true, token: "m pl" },
      { id: "pen", label: "!Ele Pen", on: true, token: "pene" },
      { id: "nodmg", label: "!3/10s No Dmg", on: true, token: "no da" },
      { id: "siphon", label: "!Mana Siphon", on: true, token: "siph" },
      { id: "mark", label: "!Marked Death", on: true, token: "marked" },
      { id: "curse", label: "!TempChains/EleWeak", on: true, token: "temp|elem" },
      { id: "vine", label: "!Grasping Vine", on: false, token: "vine" },
      { id: "ground", label: "!Bad Ground", on: false, token: "lled g|ited g|cked g" }
    ]
  },
  vendor: {
    blocks: [
      { id: "noq", label: "!Quivers", on: true, block: '"!quiver"' },
      { id: "rare", label: "Magic/Rare Only", on: false, block: '"y: (m|r)"' }
    ],
    orTokens: [
      { id: "ms", label: "Movement Speed", on: true, token: "ent sp" },
      { id: "skills", label: "+Level of Skills", on: true, token: "to lev" },
      { id: "spirit", label: "+Spirit", on: true, token: "spirit" },
      { id: "res", label: "Resistances", on: true, token: "resi" },
      { id: "life", label: "Max Life", on: false, token: "m li" },
      { id: "att", label: "Added Attack Dmg", on: false, token: "to att" }
    ]
  },
  tablet: {
    blocks: [
      { id: "uses", label: "5+ Uses", on: false, block: '"s: ([5-9]|\\d\\d)"' }
    ],
    orTokens: [
      { id: "iir", label: "Item Rarity", on: true, token: "rarity of i" },
      { id: "pack", label: "Pack Size", on: true, token: "pack s" },
      { id: "omen", label: "Ritual Omens", on: true, token: "omens" },
      { id: "abyss", label: "Abyss Depths/Desecrated", on: true, token: "depths|desec" },
      { id: "exp", label: "Dup Runic / Logbook", on: false, token: "duplic|logb" }
    ]
  },
  relic: {
    blocks: [],
    orTokens: [
      { id: "hres", label: "Honour Res / Max", on: true, token: "honour res" },
      { id: "mhon", label: "Max Honour", on: true, token: "m hon" },
      { id: "merch", label: "Merchant Choice/Price", on: true, token: "merch" },
      { id: "room", label: "Revealed Rooms", on: true, token: "revea" },
      { id: "boss", label: "Bosses Take Inc Dmg", on: false, token: "bosses t" },
      { id: "water", label: "Sacred Water", on: false, token: "sacred" }
    ]
  }
};

let activeRegexPreset = "waystone";

function setRegexPreset(name, btn) {
  activeRegexPreset = name;
  if (btn && btn.parentElement) {
    btn.parentElement.querySelectorAll("button").forEach(b => b.classList.remove("active"));
    btn.classList.add("active");
  }
  renderRegexHelper();
}

function renderRegexHelper() {
  const host = document.getElementById("regex-toggles");
  if (!host) return;
  const cfg = REGEX_PRESETS[activeRegexPreset];
  host.innerHTML = "";
  const items = [
    ...(cfg.blocks || []).map(x => ({ ...x, kind: "block" })),
    ...(cfg.excludes || []).map(x => ({ ...x, kind: "excl" })),
    ...(cfg.orTokens || []).map(x => ({ ...x, kind: "or" }))
  ];
  items.forEach(item => {
    const lbl = document.createElement("label");
    lbl.style.cssText = "display:inline-flex;align-items:center;gap:5px;padding:4px 8px;border-radius:6px;background:#1e293b;font-size:12px;cursor:pointer;user-select:none;";
    const cb = document.createElement("input");
    cb.type = "checkbox";
    cb.checked = item.on;
    cb.onchange = () => {
      const list = item.kind === "block" ? cfg.blocks : item.kind === "excl" ? cfg.excludes : cfg.orTokens;
      const target = list.find(t => t.id === item.id);
      if (target) target.on = cb.checked;
      updateRegexOutput();
    };
    lbl.appendChild(cb);
    lbl.appendChild(document.createTextNode(item.label));
    host.appendChild(lbl);
  });
  updateRegexOutput();
}

function updateRegexOutput() {
  const cfg = REGEX_PRESETS[activeRegexPreset];
  const parts = [];
  (cfg.blocks || []).filter(b => b.on).forEach(b => parts.push(b.block));
  const ors = (cfg.orTokens || []).filter(o => o.on).map(o => o.token);
  if (ors.length) parts.push(`"${ors.join("|")}"`);
  const excls = (cfg.excludes || []).filter(e => e.on).map(e => e.token);
  if (excls.length) parts.push(`"!${excls.join("|")}"`);
  const out = parts.join(" ");
  const input = document.getElementById("regex-output");
  const lenEl = document.getElementById("regex-len");
  if (input) input.value = out;
  if (lenEl) {
    lenEl.textContent = `${out.length} / 250`;
    lenEl.style.color = out.length > 250 ? "#ef4444" : "";
  }
}

async function copyPoe2Regex() {
  const input = document.getElementById("regex-output");
  if (!input || !input.value) return;
  await navigator.clipboard.writeText(input.value);
  const toast = document.getElementById("action-toast");
  if (toast) {
    toast.textContent = `Copied PoE 2 regex (${input.value.length}/250 chars)!`;
    setTimeout(() => { toast.textContent = ""; }, 3000);
  }
}

renderRegexHelper();
init().catch(() => setBadge("conn-badge", "Disconnected", "badge-err"));
