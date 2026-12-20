"use strict";
(() => {
  const state = {
    token: null,
    user: null,
    owner: false,
    permissions: [],
    section: null,
    loginMode: null,
    filters: {},
    generatedKeys: null,
    statusTimer: null,
    systemCache: null
  };

  const $ = (selector, root = document) => root.querySelector(selector);
  const $$ = (selector, root = document) => Array.from(root.querySelectorAll(selector));
  const esc = (value) => String(value ?? "").replace(/[&<>"']/g, (ch) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[ch]));
  const fmtDate = (iso) => {
    if (!iso) return "—";
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return esc(iso);
    return new Intl.DateTimeFormat("es-ES", { dateStyle: "short", timeStyle: "short" }).format(date);
  };
  const fmtNumber = (value) => new Intl.NumberFormat("es-ES").format(Number(value ?? 0));
  const fmtBytes = (value) => {
    const bytes = Number(value ?? 0);
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
    return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB`;
  };
  const truncate = (value, max = 44) => {
    const text = String(value ?? "");
    return text.length > max ? text.slice(0, max - 1) + "…" : text;
  };

  const ICON_EYE = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12Z"/><circle cx="12" cy="12" r="3"/></svg>';
  const ICON_EYE_OFF = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M2.5 12S6 5.5 12 5.5c1.6 0 3 .4 4.2 1M21.5 12S18 18.5 12 18.5c-1.6 0-3-.4-4.2-1"/><path d="m4 4 16 16"/><path d="M9.9 9.9a3 3 0 0 0 4.2 4.2"/></svg>';

  function initEyeToggles(root) {
    $$("[data-toggle-password]", root).forEach((button) => {
      if (button.dataset.eyeReady === "1") return;
      button.dataset.eyeReady = "1";
      button.innerHTML = ICON_EYE;
      button.addEventListener("click", () => {
        const input = document.getElementById(button.dataset.togglePassword);
        if (!input) return;
        const show = input.type === "password";
        input.type = show ? "text" : "password";
        button.innerHTML = show ? ICON_EYE_OFF : ICON_EYE;
        button.setAttribute("aria-label", show ? "Ocultar contraseña" : "Mostrar contraseña");
        button.title = show ? "Ocultar contraseña" : "Mostrar contraseña";
      });
    });
  }

  function badge(value, extra = "") {
    const text = String(value ?? "—");
    const cls = text.toString().toLowerCase().replace(/[^a-z0-9_-]/g, "");
    return `<span class="badge ${cls} ${extra}">${esc(text)}</span>`;
  }
  function stateBadge(flag, trueLabel, trueCls, falseLabel, falseCls) {
    return flag ? `<span class="badge ${trueCls}">${esc(trueLabel)}</span>` : `<span class="badge ${falseCls}">${esc(falseLabel)}</span>`;
  }
  function toast(message, type = "ok") {
    const root = $("#toast-root");
    const el = document.createElement("div");
    el.className = `toast ${type}`;
    el.textContent = message;
    root.appendChild(el);
    setTimeout(() => { el.remove(); }, type === "error" ? 6500 : 4200);
  }
  function loadingBox(text = "Cargando datos…") {
    return `<div class="loading-box"><span class="spinner"></span><span>${esc(text)}</span></div>`;
  }
  function errorCard(err) {
    return `<div class="card"><div class="callout danger"><strong>No se pudo completar la operación.</strong><br>${esc(err?.message || "Error desconocido")}</div></div>`;
  }
  function emptyRow(cols, text = "Sin resultados.") {
    return `<tr><td colspan="${cols}"><div class="empty-state">${esc(text)}</div></td></tr>`;
  }

  class ApiError extends Error {
    constructor(message, code, status, data) {
      super(message);
      this.name = "ApiError";
      this.code = code || "ERROR";
      this.status = status || 0;
      this.data = data || null;
    }
  }

  async function publicApi(path, payload) {
    const res = await fetch(path, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload || {}),
      cache: "no-store"
    });
    let data = null;
    const ct = res.headers.get("content-type") || "";
    if (ct.includes("json")) { try { data = await res.json(); } catch { data = null; } }
    if (!res.ok) {
      const message = data?.detail || data?.message || data?.title || `Error ${res.status}`;
      throw new ApiError(message, data?.code || "ERROR", res.status, data);
    }
    return data;
  }

  async function api(path, options = {}) {
    const headers = {};
    if (state.token) headers["Authorization"] = `Bearer ${state.token}`;
    let body;
    if (options.formData) body = options.formData;
    else if (options.body !== undefined) {
      headers["Content-Type"] = "application/json";
      body = JSON.stringify(options.body);
    }
    const res = await fetch(path, { method: options.method || "GET", headers, body, cache: "no-store" });
    if (res.status === 401 && !options.noLogout) {
      if (state.token) { logout(false, false); toast("La sesión ha caducado. Inicia sesión de nuevo.", "warn"); }
      throw new ApiError("Sesión no válida.", "SESSION_INVALID", 401, null);
    }
    const ct = res.headers.get("content-type") || "";
    let data = null;
    if (ct.includes("json")) { try { data = await res.json(); } catch { data = null; } }
    if (!res.ok) {
      const message = data?.detail || data?.message || data?.title || `Error ${res.status}`;
      throw new ApiError(message, data?.code || "ERROR", res.status, data);
    }
    if (options.raw) return res;
    if (ct.includes("json")) return data;
    return res;
  }

  async function downloadFile(path, fallbackName) {
    const res = await api(path, { raw: true });
    const blob = await res.blob();
    const disposition = res.headers.get("content-disposition") || "";
    const match = /filename="?([^";]+)"?/i.exec(disposition);
    const name = match ? match[1] : fallbackName;
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = name;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
  }

  async function copyText(text, okMessage = "Copiado al portapapeles.") {
    try {
      if (navigator.clipboard && window.isSecureContext) {
        await navigator.clipboard.writeText(text);
      } else {
        const area = document.createElement("textarea");
        area.value = text;
        document.body.appendChild(area);
        area.select();
        document.execCommand("copy");
        area.remove();
      }
      toast(okMessage, "ok");
    } catch {
      toast("No se pudo copiar automáticamente.", "error");
    }
  }

  const toIsoFromLocal = (value) => {
    if (!value) return null;
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? null : date.toISOString();
  };
  const toLocalInput = (iso) => {
    if (!iso) return "";
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return "";
    const pad = (n) => String(n).padStart(2, "0");
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
  };
  const dateInput = (iso) => (iso ? iso.slice(0, 10) : "");

  // --- Modal -----------------------------------------------------------------------------------
  function openModal({ title, html = "", footer = "", size = "", onOpen = null }) {
    const root = $("#modal-root");
    const panel = $(".modal-panel", root);
    panel.classList.remove("wide", "xwide");
    if (size) panel.classList.add(size);
    $("#modal-title").textContent = title;
    $("#modal-body").innerHTML = html;
    const foot = $("#modal-foot");
    if (footer) { foot.innerHTML = footer; foot.hidden = false; } else { foot.innerHTML = ""; foot.hidden = true; }
    root.hidden = false;
    document.body.classList.add("modal-open");
    initEyeToggles($("#modal-body"));
    if (onOpen) onOpen($("#modal-body"));
    const first = $("#modal-body input:not([type=hidden]), #modal-body select, #modal-body textarea");
    if (first) setTimeout(() => first.focus(), 30);
    return $("#modal-body");
  }
  function closeModal() {
    $("#modal-root").hidden = true;
    $("#modal-body").innerHTML = "";
    $("#modal-foot").innerHTML = "";
    $("#modal-foot").hidden = true;
    document.body.classList.remove("modal-open");
  }
  function openFormModal({ title, fieldsHtml, submitLabel = "Guardar", danger = false, size = "", onSubmit }) {
    const body = openModal({
      title,
      size,
      html: `<form id="modal-form" class="form-stack" novalidate>${fieldsHtml}<p class="form-error" id="modal-error" hidden></p></form>`,
      footer: `<button type="button" class="btn" data-modal-close="true">Cancelar</button><button type="submit" form="modal-form" id="modal-submit" class="btn ${danger ? "btn-danger" : "btn-primary"}">${esc(submitLabel)}</button>`
    });
    const form = $("#modal-form", body);
    form.addEventListener("submit", async (event) => {
      event.preventDefault();
      const errorEl = $("#modal-error", form);
      errorEl.hidden = true;
      const button = $("#modal-submit");
      const original = button.textContent;
      button.disabled = true;
      button.innerHTML = '<span class="spinner"></span> Procesando…';
      try {
        await onSubmit(new FormData(form), form);
        closeModal();
      } catch (err) {
        errorEl.textContent = err?.message || "Error inesperado.";
        errorEl.hidden = false;
        button.disabled = false;
        button.textContent = original;
      }
    });
    return { body, form };
  }
  function confirmModal({ title, message, confirmLabel = "Confirmar", danger = true, onConfirm }) {
    const html = `<div class="stack">
      <div class="callout ${danger ? "danger" : "info"}">${message}</div>
      <p class="form-error" id="confirm-error" hidden></p>
    </div>`;
    const body = openModal({
      title,
      html,
      footer: `<button type="button" class="btn" data-modal-close="true">Cancelar</button><button type="button" id="confirm-btn" class="btn ${danger ? "btn-danger" : "btn-primary"}">${esc(confirmLabel)}</button>`
    });
    $("#confirm-btn", body.parentElement || document).addEventListener("click", async (event) => {
      const button = event.currentTarget;
      const errEl = $("#confirm-error", $("#modal-body"));
      button.disabled = true;
      button.innerHTML = '<span class="spinner"></span> Procesando…';
      try {
        await onConfirm();
        closeModal();
      } catch (err) {
        errEl.textContent = err?.message || "Error inesperado.";
        errEl.hidden = false;
        button.disabled = false;
        button.textContent = confirmLabel;
      }
    });
  }

  // --- Charts ----------------------------------------------------------------------------------
  const CHART_COLORS = ["#2f8bff", "#2ecc8f", "#f0b429", "#f0566b", "#9b7bff"];
  function lineChart(points, seriesDefs) {
    const width = 660, height = 220, padL = 38, padR = 14, padT = 14, padB = 30;
    const count = points?.length || 0;
    if (!count) return `<div class="empty-state">Sin datos en el rango seleccionado.</div>`;
    let max = 1;
    seriesDefs.forEach((def) => { points.forEach((p) => { max = Math.max(max, Number(p[def.key] || 0)); }); });
    max = Math.ceil(max * 1.15);
    const innerW = width - padL - padR, innerH = height - padT - padB;
    const xAt = (i) => padL + (count === 1 ? innerW / 2 : (i * innerW) / (count - 1));
    const yAt = (v) => padT + innerH - (Number(v || 0) / max) * innerH;
    const grid = [];
    for (let g = 0; g <= 4; g++) {
      const y = padT + (innerH * g) / 4;
      const val = Math.round(max * (1 - g / 4));
      grid.push(`<line x1="${padL}" y1="${y.toFixed(1)}" x2="${width - padR}" y2="${y.toFixed(1)}" stroke="#1a2230" stroke-width="1"/>`);
      grid.push(`<text x="${padL - 8}" y="${(y + 3.5).toFixed(1)}" text-anchor="end" fill="#6f7c92" font-size="10" font-family="Segoe UI, sans-serif">${val}</text>`);
    }
    const labelEvery = Math.max(1, Math.ceil(count / 8));
    const labels = [];
    points.forEach((p, i) => {
      if (i % labelEvery === 0 || i === count - 1) {
        labels.push(`<text x="${xAt(i).toFixed(1)}" y="${height - 10}" text-anchor="middle" fill="#6f7c92" font-size="10" font-family="Segoe UI, sans-serif">${esc(p.label)}</text>`);
      }
    });
    const polylines = seriesDefs.map((def, idx) => {
      const color = def.color || CHART_COLORS[idx % CHART_COLORS.length];
      const pts = points.map((p, i) => `${xAt(i).toFixed(1)},${yAt(p[def.key]).toFixed(1)}`).join(" ");
      const dots = points.length <= 31
        ? points.map((p, i) => `<circle cx="${xAt(i).toFixed(1)}" cy="${yAt(p[def.key]).toFixed(1)}" r="2.2" fill="${color}"/>`).join("")
        : "";
      return `<polyline fill="none" stroke="${color}" stroke-width="2" stroke-linejoin="round" stroke-linecap="round" points="${pts}"/>${dots}`;
    }).join("");
    const legend = `<div class="chart-legend">${seriesDefs.map((def, idx) => `<span><i class="legend-swatch s${idx % CHART_COLORS.length}"></i>${esc(def.label)}</span>`).join("")}</div>`;
    return `<div class="chart-wrap"><svg viewBox="0 0 ${width} ${height}" role="img" aria-label="Gráfica">${grid.join("")}${labels.join("")}${polylines}</svg></div>${legend}`;
  }
  function barChart(items, emptyText = "Sin datos.") {
    const rows = (items || []).filter((item) => Number(item.value ?? item.count ?? 0) > 0).slice(0, 10);
    if (!rows.length) return `<div class="empty-state">${esc(emptyText)}</div>`;
    const max = Math.max(...rows.map((item) => Number(item.value ?? item.count ?? 0)), 1);
    return `<div class="bar-list">${rows.map((item) => {
      const value = Number(item.value ?? item.count ?? 0);
      const pct = Math.max(2, Math.round((value / max) * 100));
      const label = item.name ?? item.label ?? item.version ?? item.action ?? "—";
      return `<div class="bar-item"><div class="bar-meta"><span>${esc(truncate(label, 46))}</span><span>${fmtNumber(value)}</span></div><svg viewBox="0 0 100 6" preserveAspectRatio="none" width="100%" height="6"><rect x="0" y="0" width="100" height="6" rx="3" fill="#131c2c"/><rect x="0" y="0" width="${pct}" height="6" rx="3" fill="#2f8bff"/></svg></div>`;
    }).join("")}</div>`;
  }
  function lineChartSafe(points, seriesDefs) { return lineChart(points, seriesDefs); }

  // --- Login / session -------------------------------------------------------------------------
  function showLogin(message = "") {
    $("#boot").hidden = true;
    $("#app-shell").hidden = true;
    $("#login-view").hidden = false;
    const errorEl = $("#login-error");
    if (message) { errorEl.textContent = message; errorEl.hidden = false; } else { errorEl.hidden = true; }
    const username = $("#login-username");
    if (!username.value) setTimeout(() => username.focus(), 40);
  }
  function showApp() {
    $("#boot").hidden = true;
    $("#login-view").hidden = true;
    $("#app-shell").hidden = false;
    const user = state.user || {};
    $("#account-name").textContent = user.userName || "—";
    $("#account-role").textContent = state.owner ? "Propietario" : "Staff";
    $("#account-avatar").textContent = (user.userName || "?").slice(0, 1).toUpperCase();
    $$("#sidebar-nav .nav-item").forEach((item) => {
      const ownerOnly = item.dataset.owner === "true";
      const perm = item.dataset.perm;
      const allowed = state.owner || (!ownerOnly && (!perm || state.permissions.includes(perm)));
      item.hidden = !allowed;
    });
    api("/api/v1/health").then((health) => { $("#sidebar-version").textContent = `v${health.version || "?"}`; }).catch(() => {});
    const remembered = sessionStorage.getItem("cmz_admin_section");
    const allowedSections = $$("#sidebar-nav .nav-item").filter((item) => !item.hidden).map((item) => item.dataset.section);
    const initial = remembered && allowedSections.includes(remembered) ? remembered : (allowedSections[0] || "dashboard");
    selectSection(initial);
    refreshGlobalStatus();
    if (state.statusTimer) clearInterval(state.statusTimer);
    state.statusTimer = setInterval(refreshGlobalStatus, 60000);
  }
  function hydrateSession(data) {
    state.token = data.token;
    state.user = data.user;
    state.owner = !!data.owner;
    state.permissions = data.permissions || [];
    sessionStorage.setItem("cmz_admin_token", data.token);
  }
  function hydrateFromAccount(session) {
    state.user = session.account;
    state.owner = !!session.account.isOwner;
    state.permissions = session.account.permissions || [];
  }
  function logout(callServer = true, showMessage = true) {
    if (callServer && state.token) {
      api("/api/v1/auth/admin-logout", { method: "POST", noLogout: true }).catch(() => {});
    }
    state.token = null;
    state.user = null;
    state.owner = false;
    state.permissions = [];
    state.section = null;
    state.systemCache = null;
    sessionStorage.removeItem("cmz_admin_token");
    if (state.statusTimer) { clearInterval(state.statusTimer); state.statusTimer = null; }
    closeModal();
    const pill = $("#global-status-pill");
    pill.hidden = true;
    showLogin(showMessage ? "Sesión cerrada." : "");
  }

  async function submitLogin(event) {
    event.preventDefault();
    const username = $("#login-username").value.trim();
    const password = $("#login-password").value;
    const totp = $("#login-totp").value.trim();
    const errorEl = $("#login-error");
    const button = $("#login-submit");
    errorEl.hidden = true;
    if (!username || !password) {
      errorEl.textContent = "Escribe tu usuario y contraseña.";
      errorEl.hidden = false;
      return;
    }
    const payload = { userName: username, password, totpCode: totp || null };
    button.disabled = true;
    button.innerHTML = '<span class="spinner"></span> Verificando…';
    try {
      let data;
      if (state.loginMode === "staff") {
        data = await publicApi("/api/v1/auth/staff-login", payload);
      } else if (state.loginMode === "owner") {
        data = await publicApi("/api/v1/auth/owner-login", payload);
        data.owner = true;
      } else {
        try {
          data = await publicApi("/api/v1/auth/owner-login", payload);
          data.owner = true;
        } catch (firstError) {
          if (firstError.code === "TOTP_REQUIRED" || firstError.code === "INVALID_TOTP") {
            state.loginMode = "owner";
            showTotpField(firstError.code === "TOTP_REQUIRED" ? "Escribe el código de 6 dígitos de tu app de autenticación." : firstError.message);
            return;
          }
          try {
            data = await publicApi("/api/v1/auth/staff-login", payload);
            data.owner = false;
          } catch (staffError) {
            if (staffError.code === "TOTP_REQUIRED" || staffError.code === "INVALID_TOTP") {
              state.loginMode = "staff";
              showTotpField(staffError.code === "TOTP_REQUIRED" ? "Escribe el código de 6 dígitos de tu app de autenticación." : staffError.message);
              return;
            }
            throw staffError;
          }
        }
      }
      hydrateSession(data);
      state.loginMode = null;
      $("#login-totp-field").hidden = true;
      $("#login-password").value = "";
      $("#login-totp").value = "";
      showApp();
    } catch (err) {
      errorEl.textContent = err?.message || "No se pudo iniciar sesión.";
      errorEl.hidden = false;
    } finally {
      button.disabled = false;
      button.textContent = "Iniciar sesión";
    }
  }
  function showTotpField(message) {
    $("#login-totp-field").hidden = false;
    const errorEl = $("#login-error");
    errorEl.textContent = message;
    errorEl.hidden = false;
    setTimeout(() => $("#login-totp").focus(), 30);
  }

  async function refreshGlobalStatus() {
    const pill = $("#global-status-pill");
    if (!state.token) return;
    try {
      const system = await api("/api/v1/system", { noLogout: true });
      state.systemCache = system;
      if (system.state?.emergency?.active) {
        pill.textContent = "KILL SWITCH ACTIVO";
        pill.className = "status-pill danger";
        pill.hidden = false;
      } else if (system.state?.maintenance?.enabled) {
        pill.textContent = "MANTENIMIENTO";
        pill.className = "status-pill warn";
        pill.hidden = false;
      } else if ((system.counts?.criticalOpen || 0) > 0) {
        pill.textContent = "INCIDENTE CRÍTICO";
        pill.className = "status-pill danger";
        pill.hidden = false;
      } else {
        pill.hidden = true;
      }
    } catch {
      pill.hidden = true;
    }
  }

  // --- Navigation ------------------------------------------------------------------------------
  function selectSection(section) {
    const target = $(`#sidebar-nav .nav-item[data-section="${section}"]`);
    if (!target || target.hidden) return;
    state.section = section;
    sessionStorage.setItem("cmz_admin_section", section);
    $$("#sidebar-nav .nav-item").forEach((item) => item.classList.toggle("active", item.dataset.section === section));
    $("#app-shell").classList.remove("mobile-open");
    $(".sidebar").classList.remove("open");
    $(".view")?.focus();
    loadSection();
  }
  async function loadSection() {
    const view = $("#view");
    const section = state.section;
    if (!section) return;
    view.innerHTML = loadingBox();
    try {
      switch (section) {
        case "dashboard": await renderDashboard(view); break;
        case "users": await renderUsers(view); break;
        case "keys": await renderKeys(view); break;
        case "devices": await renderDevices(view); break;
        case "staff": await renderStaff(view); break;
        case "security": await renderSecurity(view); break;
        case "updates": await renderUpdates(view); break;
        case "optimizations": await renderOptimizations(view); break;
        case "analytics": await renderAnalytics(view); break;
        case "notifications": await renderNotifications(view); break;
        case "system": await renderSystem(view); break;
        case "logs": await renderLogs(view); break;
        case "backup": await renderBackup(view); break;
        case "settings": await renderSettings(view); break;
        default: view.innerHTML = `<div class="callout warn">Sección desconocida.</div>`;
      }
    } catch (err) {
      view.innerHTML = errorCard(err);
    }
  }
  function refreshSection() { loadSection(); }

  // --- Dashboard -------------------------------------------------------------------------------
  async function renderDashboard(view) {
    const [system, audit, overview] = await Promise.all([
      api("/api/v1/system"),
      api("/api/v1/audit?pageSize=8"),
      api("/api/v1/analytics/overview?range=7d").catch(() => null)
    ]);
    state.systemCache = system;
    const stats = system.stats;
    const emergency = system.state.emergency;
    const maintenance = system.state.maintenance;
    const series = overview?.series || [];
    const auditRows = (audit.items || []).map((entry) => `<tr>
      <td class="nowrap">${esc(fmtDate(entry.createdUtc))}</td>
      <td>${esc(entry.actor || "—")} ${entry.role ? badge(entry.role, "no-dot blue") : ""}</td>
      <td>${badge(entry.category || "server", "no-dot")}</td>
      <td class="mono">${esc(truncate(entry.action, 30))}</td>
      <td>${esc(truncate(entry.target || entry.detail || "—", 42))}</td>
      <td>${entry.result ? badge(entry.result, "no-dot") : "—"}</td>
    </tr>`).join("");
    const components = (system.components || []).map((comp) => {
      const cls = comp.status === "online" ? "online" : ["degraded", "warning", "maintenance"].includes(comp.status) ? "degraded" : ["emergency", "critical", "offline", "bad"].includes(comp.status) ? "emergency" : "disabled";
      return `<div class="component-row"><span class="component-dot ${cls}"></span><div class="component-info"><strong>${esc(comp.name)}</strong><small>${esc(comp.detail)}</small></div><span class="component-state">${esc(comp.status)}</span></div>`;
    }).join("");
    const canGenerate = state.permissions.includes("keys.generate") || state.owner;
    const quickButtons = [];
    if (canGenerate) quickButtons.push(`<button class="btn btn-primary btn-sm" data-goto="keys">Generar keys</button>`);
    if (state.owner) quickButtons.push(`<button class="btn btn-sm" data-act="quick-backup">Crear backup</button>`);
    if (state.owner) quickButtons.push(`<button class="btn btn-sm" data-act="quick-maintenance">Ejecutar mantenimiento</button>`);
    if (state.permissions.includes("logs.view") || state.owner) quickButtons.push(`<button class="btn btn-sm" data-goto="logs">Ver auditoría</button>`);
    if (state.owner) quickButtons.push(`<button class="btn btn-danger btn-sm" data-goto="system">Kill switch / Sistema</button>`);

    view.innerHTML = `
      <div class="page-head">
        <div><h1>Dashboard</h1><p>Resumen operativo en tiempo real del backend, licencias y seguridad de Cloud Modz.</p></div>
        <div class="page-actions"><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      ${emergency.active ? `<div class="callout danger mb-16"><strong>Kill switch activo.</strong> ${esc(emergency.reason || "")} · activado por ${esc(emergency.activatedBy || "—")} el ${esc(fmtDate(emergency.activatedUtc))}. Activaciones, inicios de sesión, actualizaciones y staff están bloqueados.</div>` : ""}
      ${maintenance.enabled ? `<div class="callout warn mb-16"><strong>Modo mantenimiento activo.</strong> ${esc(maintenance.message || "")}</div>` : ""}
      <div class="kpi-grid mb-16">
        <div class="kpi accent"><span class="kpi-label">Usuarios</span><span class="kpi-value">${fmtNumber(stats.users)}</span><span class="kpi-sub">${stats.owners} owner(s) · ${system.counts.activeStaff} staff activo(s)</span></div>
        <div class="kpi ${stats.licensesActive > 0 ? "good" : ""}"><span class="kpi-label">Licencias activas</span><span class="kpi-value">${fmtNumber(stats.licensesActive)}</span><span class="kpi-sub">${fmtNumber(stats.licenses)} totales · ${stats.licensesRevoked} revocadas</span></div>
        <div class="kpi"><span class="kpi-label">Sesiones activas</span><span class="kpi-value">${fmtNumber(stats.activeSessions)}</span><span class="kpi-sub">${fmtNumber(stats.activeBindings)} vínculo(s) activo(s)</span></div>
        <div class="kpi"><span class="kpi-label">Dispositivos</span><span class="kpi-value">${fmtNumber(stats.devices)}</span><span class="kpi-sub">${overview ? overview.totals.registrationsInRange : 0} registro(s) en 7 días</span></div>
        <div class="kpi ${system.counts.criticalOpen > 0 ? "bad" : system.counts.openIncidents > 0 ? "warn" : "good"}"><span class="kpi-label">Incidentes abiertos</span><span class="kpi-value">${fmtNumber(system.counts.openIncidents)}</span><span class="kpi-sub">${system.counts.criticalOpen} crítico(s)</span></div>
        <div class="kpi"><span class="kpi-label">Base de datos</span><span class="kpi-value">${fmtBytes(system.databaseBytes)}</span><span class="kpi-sub">SQLite WAL · esquema v${system.schemaVersion}</span></div>
      </div>
      <div class="grid-main-side mb-16">
        <div class="card">
          <div class="card-head"><div><h2>Actividad de los últimos 7 días</h2><p>Inicios de sesión, usuarios nuevos y dispositivos activos.</p></div></div>
          ${overview ? lineChartSafe(series, [
            { key: "logins", label: "Logins", color: "#2f8bff" },
            { key: "usersCreated", label: "Usuarios nuevos", color: "#2ecc8f" },
            { key: "activeDevices", label: "Dispositivos activos", color: "#f0b429" }
          ]) : `<div class="empty-state">Analítica no disponible.</div>`}
        </div>
        <div class="card">
          <div class="card-head"><div><h2>Estado del sistema</h2><p>Comprobaciones reales del backend.</p></div></div>
          <div class="component-list">${components}</div>
        </div>
      </div>
      <div class="grid-2 mb-16">
        <div class="card">
          <div class="card-head"><div><h2>Política de actualizaciones</h2><p>Fuente de verdad: GitHub Releases + SemVer.</p></div></div>
          <dl class="kv-list">
            <dt>Versión mínima</dt><dd>${esc(system.policy.minVersion || "Sin mínimo")}</dd>
            <dt>Actualizaciones</dt><dd>${stateBadge(system.policy.updatesEnabled, "Activadas", "ok", "Desactivadas", "warn")}</dd>
            <dt>Obligatoria</dt><dd>${system.policy.mandatory ? "Sí" : "No"}</dd>
            <dt>Bloqueadas</dt><dd>${(system.policy.blockedVersions || []).length ? system.policy.blockedVersions.map((v) => `<span class="badge bad no-dot">${esc(v)}</span>`).join(" ") : "Ninguna"}</dd>
            <dt>Aviso</dt><dd>${esc(system.policy.notice || "—")}</dd>
            <dt>GitHub token</dt><dd>${system.github.tokenConfigured ? "<span class='badge ok'>Configurado</span>" : "<span class='badge warn'>No configurado</span>"}</dd>
          </dl>
          <hr class="divider">
          <div class="stack-sm">
            <span class="field-label">Distribución de versiones</span>
            ${barChart((system.counts.versions || []).map((v) => ({ name: v.version, value: v.devices })), "Aún no hay equipos reportando versión.")}
          </div>
        </div>
        <div class="card">
          <div class="card-head"><div><h2>Acciones rápidas</h2><p>Operaciones reales con permisos verificados.</p></div></div>
          <div class="row gap-6">${quickButtons.join("")}</div>
          <hr class="divider">
          <div class="row gap-6">
            <span class="badge no-dot blue">Servidor v${esc(system.version)}</span>
            <span class="badge no-dot">Uptime ${Math.floor((system.uptimeSeconds || 0) / 3600)}h</span>
            <span class="badge no-dot">API ${system.api.totalRequests} req · ${system.api.averageMs} ms</span>
            <span class="badge no-dot">${system.counts.activeNotifications} notificación(es)</span>
          </div>
        </div>
      </div>
      <div class="card">
        <div class="card-head"><div><h2>Auditoría reciente</h2><p>Últimos eventos registrados en el servidor.</p></div><button class="btn btn-sm" data-goto="logs">Ver todo</button></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Fecha</th><th>Actor</th><th>Categoría</th><th>Acción</th><th>Objetivo / detalle</th><th>Resultado</th></tr></thead><tbody>${auditRows || emptyRow(6)}</tbody></table></div>
      </div>`;

    $$("[data-goto]", view).forEach((btn) => btn.addEventListener("click", () => selectSection(btn.dataset.goto)));
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("[data-act='quick-backup']", view)?.addEventListener("click", async (event) => {
      const btn = event.currentTarget; btn.disabled = true; btn.textContent = "Creando…";
      try { await api("/api/v1/backups", { method: "POST" }); toast("Copia de seguridad cifrada creada.", "ok"); refreshSection(); }
      catch (err) { toast(err.message, "error"); btn.disabled = false; btn.textContent = "Crear backup"; }
    });
    $("[data-act='quick-maintenance']", view)?.addEventListener("click", () => {
      openFormModal({
        title: "Ejecutar mantenimiento general",
        fieldsHtml: `<div class="callout info">Purga sesiones caducadas/revocadas, heartbeats y auditoría antigua según las políticas, caduca licencias vencidas y ejecuta VACUUM. No borra usuarios, licencias ni la marca de cambio de contraseña del owner.</div>
          <div class="field"><label for="mnt-reason">Motivo (opcional)</label><input id="mnt-reason" name="reason" maxlength="300" placeholder="Mantenimiento programado"></div>`,
        submitLabel: "Ejecutar mantenimiento",
        onSubmit: async (form) => {
          const result = await api("/api/v1/maintenance/run", { method: "POST", body: { reason: form.get("reason") || null } });
          toast(`Mantenimiento completado: ${result.sessionsPurged} sesiones, ${result.heartbeatsPurged} heartbeats, ${result.auditPurged} auditoría, ${fmtBytes(result.bytesReclaimed)} recuperados.`, "ok");
          refreshSection();
        }
      });
    });
  }

  // --- Users -----------------------------------------------------------------------------------
  const usersFilters = () => (state.filters.users ||= { search: "", outdated: false });
  async function renderUsers(view) {
    const filters = usersFilters();
    const params = new URLSearchParams();
    if (filters.search) params.set("search", filters.search);
    if (filters.outdated) params.set("outdatedOnly", "true");
    const data = await api(`/api/v1/users?${params.toString()}`);
    const canManage = state.owner || state.permissions.includes("users.manage");
    const rows = (data.items || []).map((user) => {
      const statuses = [];
      if (user.isOwner) statuses.push('<span class="badge owner">Owner</span>');
      if (user.isBlocked) statuses.push('<span class="badge blocked">Bloqueado</span>');
      if (user.isSuspended) statuses.push('<span class="badge suspended">Suspendido</span>');
      if (user.lockoutUntil && new Date(user.lockoutUntil) > new Date()) statuses.push('<span class="badge warn">Bloqueo por intentos</span>');
      if (!statuses.length) statuses.push('<span class="badge ok">Activo</span>');
      const lic = user.license ? `<div class="stack-sm"><code>${esc(user.license.keyMasked)}</code><span class="muted">${esc(user.license.status)} · ${esc(fmtDate(user.license.expiresUtc))}</span></div>` : '<span class="muted">Sin licencia</span>';
      return `<tr>
        <td><strong>${esc(user.userName)}</strong><div class="muted mono">${esc(truncate(user.id, 18))}</div></td>
        <td><div class="row gap-6">${statuses.join("")}</div></td>
        <td>${lic}</td>
        <td>${user.deviceCount}/${user.maxDevices}</td>
        <td>${user.appVersion ? `<span class="badge no-dot">${esc(user.appVersion)}</span> ${user.isUpToDate ? '<span class="badge ok no-dot">Al día</span>' : '<span class="badge warn no-dot">Desactualizado</span>'}` : '<span class="muted">—</span>'}</td>
        <td class="nowrap">${esc(fmtDate(user.lastSeenUtc || user.lastHeartbeatUtc))}</td>
        <td><div class="actions"><button class="btn btn-xs" data-user-detail="${esc(user.id)}">Detalle</button></div></td>
      </tr>`;
    }).join("");
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Usuarios</h1><p>Cuentas con licencia, dispositivos, versiones y estado de acceso. El detalle incluye notas, sesiones, incidentes y auditoría.</p></div>
        <div class="page-actions"><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="toolbar">
        <input type="search" id="user-search" class="grow-input" placeholder="Buscar por usuario…" value="${esc(filters.search)}" maxlength="60">
        <label class="row gap-6"><input type="checkbox" id="user-outdated" ${filters.outdated ? "checked" : ""}> Solo desactualizados</label>
        <button class="btn btn-sm btn-primary" id="user-filter-apply">Filtrar</button>
        <span class="muted">${fmtNumber(data.total)} cuenta(s) · mínimo ${esc(data.minVersion || "sin definir")}</span>
      </div>
      <div class="table-wrap"><table class="data">
        <thead><tr><th>Usuario</th><th>Estado</th><th>Licencia</th><th>Dispositivos</th><th>Versión</th><th>Último acceso</th><th></th></tr></thead>
        <tbody>${rows || emptyRow(7, "No hay usuarios que coincidan con el filtro.")}</tbody>
      </table></div>`;
    const apply = () => {
      filters.search = $("#user-search", view).value.trim();
      filters.outdated = $("#user-outdated", view).checked;
      refreshSection();
    };
    $("#user-filter-apply", view).addEventListener("click", apply);
    $("#user-search", view).addEventListener("keydown", (e) => { if (e.key === "Enter") apply(); });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $$("[data-user-detail]", view).forEach((btn) => btn.addEventListener("click", () => openUserDetail(btn.dataset.userDetail)));
  }

  async function openUserDetail(userId) {
    let data;
    try { data = await api(`/api/v1/users/${encodeURIComponent(userId)}`); }
    catch (err) { toast(err.message, "error"); return; }
    const user = data.user;
    const canManage = state.owner || state.permissions.includes("users.manage");
    const license = data.license;
    const bindings = (data.bindings || []).map((b) => `<tr>
      <td class="mono">${esc(b.deviceId)}</td><td>${esc(b.deviceLabel || "—")}</td><td>${badge(b.status)}</td>
      <td>${esc(b.appVersion || "—")} / ${esc(b.osVersion || "—")}</td><td class="nowrap">${esc(fmtDate(b.lastSeenUtc))}</td>
    </tr>`).join("");
    const sessions = (data.sessions || []).map((s) => `<tr>
      <td class="mono">${esc(s.id)}…</td><td class="mono">${esc(truncate(s.deviceId, 24))}</td>
      <td class="nowrap">${esc(fmtDate(s.issuedUtc))}</td><td class="nowrap">${esc(fmtDate(s.expiresUtc))}</td>
      <td>${s.active ? '<span class="badge ok">Activa</span>' : '<span class="badge disabled">Inactiva</span>'}</td>
    </tr>`).join("");
    const notes = (data.notes || []).map((n) => `<div class="note-item">${esc(n.note)}<small>${esc(n.createdBy || "—")} · ${esc(fmtDate(n.createdUtc))}</small></div>`).join("") || '<div class="empty-state">Sin notas administrativas.</div>';
    const incidents = (data.incidents || []).map((i) => `<tr><td>${badge(i.severity)}</td><td class="mono">${esc(i.kind)}</td><td>${esc(truncate(i.detail, 60))}</td><td>${badge(i.status)}</td><td class="nowrap">${esc(fmtDate(i.createdUtc))}</td></tr>`).join("");
    const updates = (data.updateHistory || []).map((u) => `<tr><td class="nowrap">${esc(fmtDate(u.createdUtc))}</td><td>${esc(u.fromVersion || "—")} → ${esc(u.toVersion || "—")}</td><td>${badge(u.status)}</td><td>${esc(u.detail || "")}</td></tr>`).join("");
    const audit = (data.audit || []).slice(0, 25).map((a) => `<tr><td class="nowrap">${esc(fmtDate(a.createdUtc))}</td><td>${esc(a.actor || "—")}</td><td class="mono">${esc(a.action)}</td><td>${esc(truncate(a.detail || a.target || "—", 70))}</td><td>${a.result ? badge(a.result, "no-dot") : "—"}</td></tr>`).join("");

    const actionButtons = [];
    if (canManage && !user.isOwner) {
      actionButtons.push(`<button class="btn btn-sm ${user.isBlocked ? "btn-ok" : "btn-warn"}" data-uact="${user.isBlocked ? "unblock" : "block"}">${user.isBlocked ? "Desbloquear" : "Bloquear"}</button>`);
      actionButtons.push(`<button class="btn btn-sm ${user.isSuspended ? "btn-ok" : "btn-warn"}" data-uact="${user.isSuspended ? "reactivate" : "suspend"}">${user.isSuspended ? "Reactivar" : "Suspender"}</button>`);
      actionButtons.push(`<button class="btn btn-sm" data-uact="clear-lockout">Limpiar bloqueo</button>`);
      actionButtons.push(`<button class="btn btn-sm" data-uact="reset-password">Restablecer contraseña</button>`);
    }
    if (canManage) {
      actionButtons.push(`<button class="btn btn-sm" data-uact="revoke-sessions">Revocar sesiones</button>`);
      actionButtons.push(`<button class="btn btn-sm btn-danger" data-uact="unlink-license" ${license ? "" : "disabled"}>Desvincular licencia</button>`);
    }

    const html = `
      <div class="stack">
        <div class="row">
          <span class="badge ${user.isOwner ? "owner" : ""}">${user.isOwner ? "Owner" : "Usuario"}</span>
          ${user.isBlocked ? '<span class="badge blocked">Bloqueado</span>' : ""}
          ${user.isSuspended ? '<span class="badge suspended">Suspendido</span>' : ""}
          ${user.isLockedOut ? '<span class="badge warn">Bloqueado por intentos</span>' : ""}
          ${user.totpEnabled ? '<span class="badge ok">2FA activo</span>' : ""}
          ${user.legacyAccount ? `<span class="badge no-dot">Legacy ${esc(user.legacyAccount)}</span>` : ""}
        </div>
        <div class="detail-grid">
          <div class="detail-item"><span class="k">ID</span><span class="v mono">${esc(user.id)}</span></div>
          <div class="detail-item"><span class="k">Creado</span><span class="v">${esc(fmtDate(user.createdAtUtc))}</span></div>
          <div class="detail-item"><span class="k">Último acceso</span><span class="v">${esc(fmtDate(user.lastSeenUtc))}</span></div>
          <div class="detail-item"><span class="k">Intentos fallidos</span><span class="v">${user.failedAttempts}${user.lockoutUntil ? ` · hasta ${esc(fmtDate(user.lockoutUntil))}` : ""}</span></div>
        </div>
        <div class="card pad-sm">
          <div class="card-head"><h3>Licencia</h3></div>
          ${license ? `<dl class="kv-list">
            <dt>Key</dt><dd class="mono">${esc(license.keyMasked)}</dd>
            <dt>Estado</dt><dd>${badge(license.status)}</dd>
            <dt>Plan</dt><dd>${esc(license.plan)} · ${license.maxDevices} dispositivo(s) · ${license.activeDevices} activo(s)</dd>
            <dt>Emitida</dt><dd>${esc(fmtDate(license.issuedUtc))}</dd>
            <dt>Expira</dt><dd>${license.expiresUtc ? esc(fmtDate(license.expiresUtc)) : "Vitalicia"}</dd>
            <dt>Nota</dt><dd>${esc(license.note || "—")}</dd>
          </dl>
          <div class="table-wrap mt-8"><table class="data"><thead><tr><th>Equipo</th><th>Etiqueta</th><th>Estado</th><th>App / SO</th><th>Último visto</th></tr></thead><tbody>${bindings || emptyRow(5, "Sin vínculos.")}</tbody></table></div>` : '<div class="empty-state">Sin licencia vinculada.</div>'}
        </div>
        <div class="grid-2">
          <div class="card pad-sm"><div class="card-head"><h3>Sesiones (${(data.sessions || []).length})</h3></div><div class="table-wrap"><table class="data"><thead><tr><th>ID</th><th>Equipo</th><th>Emitida</th><th>Expira</th><th>Estado</th></tr></thead><tbody>${sessions || emptyRow(5, "Sin sesiones.")}</tbody></table></div></div>
          <div class="card pad-sm"><div class="card-head"><h3>Incidentes (${(data.incidents || []).length})</h3></div><div class="table-wrap"><table class="data"><thead><tr><th>Severidad</th><th>Tipo</th><th>Detalle</th><th>Estado</th><th>Fecha</th></tr></thead><tbody>${incidents || emptyRow(5, "Sin incidentes.")}</tbody></table></div></div>
        </div>
        <div class="card pad-sm">
          <div class="card-head"><h3>Notas administrativas</h3></div>
          <div class="notes-list">${notes}</div>
          ${canManage ? `<div class="field mt-8"><label for="user-note-input">Añadir nota</label><textarea id="user-note-input" rows="2" maxlength="2000" placeholder="Observaciones internas sobre esta cuenta…"></textarea></div><div class="row mt-8"><button class="btn btn-sm btn-primary" id="user-note-save">Guardar nota</button></div>` : ""}
        </div>
        <div class="card pad-sm">
          <div class="card-head"><h3>Historial de actualizaciones</h3></div>
          <div class="table-wrap"><table class="data"><thead><tr><th>Fecha</th><th>Versiones</th><th>Estado</th><th>Detalle</th></tr></thead><tbody>${updates || emptyRow(4, "Sin actualizaciones registradas.")}</tbody></table></div>
        </div>
        <div class="card pad-sm">
          <div class="card-head"><h3>Auditoría de la cuenta</h3></div>
          <div class="table-wrap"><table class="data"><thead><tr><th>Fecha</th><th>Actor</th><th>Acción</th><th>Detalle</th><th>Resultado</th></tr></thead><tbody>${audit || emptyRow(5, "Sin eventos.")}</tbody></table></div>
        </div>
        ${canManage ? `<div class="row">${actionButtons.join("")}</div>` : ""}
      </div>`;

    const body = openModal({ title: `Usuario · ${user.userName}`, html, size: "xwide" });
    const closeAndRefresh = () => { refreshSection(); };
    const withReopen = async (promise, message) => {
      try { await promise; toast(message, "ok"); closeAndRefresh(); openUserDetail(userId); }
      catch (err) { toast(err.message, "error"); }
    };
    $$("[data-uact]", body).forEach((btn) => btn.addEventListener("click", async () => {
      const action = btn.dataset.uact;
      if (action === "block") withReopen(api(`/api/v1/users/${encodeURIComponent(userId)}/block`, { method: "POST", body: {} }), "Usuario bloqueado.");
      else if (action === "unblock") withReopen(api(`/api/v1/users/${encodeURIComponent(userId)}/unblock`, { method: "POST", body: {} }), "Usuario desbloqueado.");
      else if (action === "reactivate") withReopen(api(`/api/v1/users/${encodeURIComponent(userId)}/reactivate`, { method: "POST", body: {} }), "Usuario reactivado.");
      else if (action === "clear-lockout") withReopen(api(`/api/v1/users/${encodeURIComponent(userId)}/clear-lockout`, { method: "POST", body: {} }), "Bloqueo por intentos eliminado.");
      else if (action === "revoke-sessions") withReopen(api(`/api/v1/users/${encodeURIComponent(userId)}/revoke-sessions`, { method: "POST", body: {} }), "Sesiones revocadas.");
      else if (action === "unlink-license") confirmModal({
        title: "Desvincular licencia",
        message: `Se liberarán todos los vínculos de la licencia de <strong>${esc(user.userName)}</strong> y se cerrarán sus sesiones. La licencia quedará disponible para otra cuenta.`,
        confirmLabel: "Desvincular",
        onConfirm: async () => { await api(`/api/v1/users/${encodeURIComponent(userId)}/unlink-license`, { method: "POST", body: {} }); toast("Licencia desvinculada.", "ok"); closeAndRefresh(); openUserDetail(userId); }
      });
      else if (action === "suspend") openFormModal({
        title: "Suspender usuario",
        fieldsHtml: `<div class="callout warn">La cuenta quedará suspendida temporalmente y se cerrarán todas sus sesiones activas.</div><div class="field"><label for="suspend-reason">Motivo</label><input id="suspend-reason" name="reason" maxlength="300" placeholder="Motivo de la suspensión"></div>`,
        submitLabel: "Suspender",
        danger: true,
        onSubmit: async (form) => { await api(`/api/v1/users/${encodeURIComponent(userId)}/suspend`, { method: "POST", body: { reason: form.get("reason") || null } }); toast("Usuario suspendido.", "ok"); closeAndRefresh(); openUserDetail(userId); }
      });
      else if (action === "reset-password") openFormModal({
        title: "Restablecer contraseña del usuario",
        fieldsHtml: `<div class="callout warn">Se cerrarán todas las sesiones del usuario. Mínimo 8 caracteres, con letras y números.</div>
          <div class="field"><label for="reset-pw">Nueva contraseña</label><div class="input-with-icon"><input id="reset-pw" name="newPassword" type="password" required autocomplete="new-password"><button type="button" class="icon-btn eye-btn" data-toggle-password="reset-pw" aria-label="Mostrar contraseña"></button></div></div>`,
        submitLabel: "Restablecer",
        danger: true,
        onSubmit: async (form) => { await api(`/api/v1/users/${encodeURIComponent(userId)}/reset-password`, { method: "POST", body: { newPassword: form.get("newPassword") } }); toast("Contraseña restablecida.", "ok"); closeAndRefresh(); openUserDetail(userId); }
      });
    }));
    const noteSave = $("#user-note-save", body);
    if (noteSave) noteSave.addEventListener("click", async () => {
      const note = $("#user-note-input", body).value.trim();
      if (note.length < 2) { toast("Escribe una nota de al menos 2 caracteres.", "warn"); return; }
      noteSave.disabled = true;
      try { await api(`/api/v1/users/${encodeURIComponent(userId)}/notes`, { method: "POST", body: { note } }); toast("Nota guardada.", "ok"); openUserDetail(userId); }
      catch (err) { toast(err.message, "error"); noteSave.disabled = false; }
    });
  }

  // --- KEY Manager -----------------------------------------------------------------------------
  const keysFilters = () => (state.filters.keys ||= { search: "", status: "", page: 1, pageSize: 25 });
  function renderGeneratedKeys() {
    const generated = state.generatedKeys;
    if (!generated) return "";
    const rows = generated.keys.map((item) => `<div class="key-row"><code>${esc(item.key)}</code><button class="btn btn-xs" data-copy-key="${esc(item.key)}">Copiar</button></div>`).join("");
    return `<div class="keys-output mb-16">
      <div class="row-between">
        <div><strong>${generated.keys.length} key(s) generadas</strong> · plan ${esc(generated.plan)} · ${generated.maxDevices} dispositivo(s) · expira ${generated.expiresUtc ? esc(fmtDate(generated.expiresUtc)) : "nunca (vitalicia)"}<div class="muted">${esc(generated.notice || "")}</div></div>
        <div class="row gap-6">
          <button class="btn btn-sm" data-act="copy-all-keys">Copiar todas</button>
          <button class="btn btn-sm" data-act="download-keys">Descargar TXT</button>
          <button class="btn btn-sm btn-ghost" data-act="clear-keys">Ocultar</button>
        </div>
      </div>
      <div class="key-list">${rows}</div>
    </div>`;
  }
  async function renderKeys(view) {
    const filters = keysFilters();
    const params = new URLSearchParams({ page: String(filters.page), pageSize: String(filters.pageSize) });
    if (filters.search) params.set("search", filters.search);
    if (filters.status) params.set("status", filters.status);
    const data = await api(`/api/v1/licenses?${params.toString()}`);
    const canGenerate = state.owner || state.permissions.includes("keys.generate");
    const canManage = state.owner || state.permissions.includes("keys.manage");
    const canRevoke = state.owner || state.permissions.includes("keys.revoke");
    const rows = (data.items || []).map((item) => {
      const lic = item.license;
      return `<tr>
        <td><input type="checkbox" class="lic-check" value="${esc(lic.id)}"></td>
        <td><code>${esc(lic.keyMasked)}</code>${item.keyHint ? `<div class="muted mono">${esc(truncate(item.keyHint, 24))}</div>` : ""}<div class="muted mono">${esc(lic.id.slice(0, 14))}…</div></td>
        <td>${badge(lic.status)}</td>
        <td>${esc(lic.plan)}</td>
        <td>${lic.activeDevices}/${lic.maxDevices}</td>
        <td class="nowrap">${lic.expiresUtc ? esc(fmtDate(lic.expiresUtc)) : "Vitalicia"}</td>
        <td>${esc(lic.userName || "—")}</td>
        <td><div class="actions"><button class="btn btn-xs" data-license-detail="${esc(lic.id)}">Detalle</button>${canManage && lic.status === "ACTIVE" ? `<button class="btn btn-xs btn-warn" data-license-quick="suspend" data-id="${esc(lic.id)}">Suspender</button>` : ""}${canManage && lic.status === "SUSPENDED" ? `<button class="btn btn-xs btn-ok" data-license-quick="activate" data-id="${esc(lic.id)}">Reactivar</button>` : ""}${canRevoke && lic.status !== "REVOKED" ? `<button class="btn btn-xs btn-danger" data-license-quick="revoke" data-id="${esc(lic.id)}">Revocar</button>` : ""}</div></td>
      </tr>`;
    }).join("");
    const pages = Math.max(1, Math.ceil((data.total || 0) / data.pageSize));

    view.innerHTML = `
      <div class="page-head">
        <div><h1>KEY Manager</h1><p>Generación de keys CKU (CSPRNG, hash en base de datos), vigencia, dispositivos, suspensión, revocación permanente, historial e importación legacy CMZ1.</p></div>
        <div class="page-actions"><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      ${renderGeneratedKeys()}
      ${canGenerate ? `<div class="card mb-16">
        <div class="card-head"><div><h2>Generar keys</h2><p>Se muestran completas una sola vez; en la base solo queda el hash y la máscara.</p></div></div>
        <form id="key-form" class="form-grid" novalidate>
          <div class="field"><label for="kf-count">Cantidad (1–100)</label><input id="kf-count" name="count" type="number" min="1" max="100" value="1" required></div>
          <div class="field"><label for="kf-plan">Plan</label><select id="kf-plan" name="plan"><option value="LIFETIME">LIFETIME (vitalicia)</option><option value="WEEKLY">WEEKLY (7 días)</option><option value="CUSTOM">CUSTOM</option></select></div>
          <div class="field"><label for="kf-days">Duración en días (opcional)</label><input id="kf-days" name="durationDays" type="number" min="1" max="3650" placeholder="Ej. 30"></div>
          <div class="field"><label for="kf-expires">Fecha de expiración (opcional)</label><input id="kf-expires" name="expiresUtc" type="datetime-local"></div>
          <div class="field"><label for="kf-max">Máx. dispositivos</label><input id="kf-max" name="maxDevices" type="number" min="1" max="10" value="1"></div>
          <div class="field"><label for="kf-note">Nota interna</label><input id="kf-note" name="note" maxlength="200" placeholder="Lote, campaña, cliente…"></div>
          <div class="field"><button class="btn btn-primary btn-block" type="submit" id="key-submit">Generar</button></div>
        </form>
        <p class="form-error mt-8" id="key-form-error" hidden></p>
      </div>` : ""}
      <div class="card">
        <div class="card-head">
          <div><h2>Licencias</h2><p>${fmtNumber(data.total)} licencia(s) · ${data.expiredNow} expirada(s) detectada(s) al cargar.</p></div>
          <div class="row gap-6">
            <button class="btn btn-sm" id="keys-export">Exportar CSV</button>
            ${canGenerate ? `<button class="btn btn-sm" id="keys-legacy">Importar legacy CMZ1</button>` : ""}
            ${canManage ? `<button class="btn btn-sm" id="keys-expire">Caducar vencidas</button>` : ""}
          </div>
        </div>
        <div class="toolbar">
          <input type="search" id="key-search" class="grow-input" placeholder="Buscar por key, ID, usuario o nota…" value="${esc(filters.search)}" maxlength="80">
          <select id="key-status">
            <option value="">Todos los estados</option>
            <option value="ACTIVE" ${filters.status === "ACTIVE" ? "selected" : ""}>ACTIVE</option>
            <option value="SUSPENDED" ${filters.status === "SUSPENDED" ? "selected" : ""}>SUSPENDED</option>
            <option value="REVOKED" ${filters.status === "REVOKED" ? "selected" : ""}>REVOKED</option>
            <option value="EXPIRED" ${filters.status === "EXPIRED" ? "selected" : ""}>EXPIRED</option>
          </select>
          <button class="btn btn-sm btn-primary" id="key-filter">Filtrar</button>
          ${canManage ? `<select id="bulk-action" aria-label="Acción masiva"><option value="">Acción masiva…</option><option value="suspend">Suspender</option><option value="activate">Reactivar</option><option value="unbind">Liberar vínculos</option><option value="extend">Ampliar días</option>${canRevoke ? '<option value="revoke">Revocar</option>' : ""}</select><button class="btn btn-sm" id="bulk-apply">Aplicar</button>` : ""}
        </div>
        <div class="table-wrap"><table class="data">
          <thead><tr><th><input type="checkbox" id="lic-check-all" aria-label="Seleccionar todas"></th><th>Key</th><th>Estado</th><th>Plan</th><th>Dispositivos</th><th>Expira</th><th>Usuario</th><th>Acciones</th></tr></thead>
          <tbody>${rows || emptyRow(8, "No hay licencias con ese filtro.")}</tbody>
        </table></div>
        <div class="pagination"><span>Página ${data.page} de ${pages} · ${fmtNumber(data.total)} resultados</span><div class="row gap-6"><button class="btn btn-xs" id="keys-prev" ${data.page <= 1 ? "disabled" : ""}>Anterior</button><button class="btn btn-xs" id="keys-next" ${data.page >= pages ? "disabled" : ""}>Siguiente</button></div></div>
      </div>`;

    const applyFilters = () => {
      filters.search = $("#key-search", view).value.trim();
      filters.status = $("#key-status", view).value;
      filters.page = 1;
      refreshSection();
    };
    $("#key-filter", view).addEventListener("click", applyFilters);
    $("#key-search", view).addEventListener("keydown", (e) => { if (e.key === "Enter") applyFilters(); });
    $("#keys-prev", view).addEventListener("click", () => { filters.page = Math.max(1, filters.page - 1); refreshSection(); });
    $("#keys-next", view).addEventListener("click", () => { filters.page += 1; refreshSection(); });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#keys-export", view).addEventListener("click", () => downloadFile(`/api/v1/licenses/export?search=${encodeURIComponent(filters.search)}&status=${encodeURIComponent(filters.status)}`, "cloudmodz-licencias.csv").catch((err) => toast(err.message, "error")));
    $("#keys-expire", view)?.addEventListener("click", async () => {
      try { const res = await api("/api/v1/licenses/maintenance/expire", { method: "POST" }); toast(`${res.expired} licencia(s) marcadas como expiradas.`, "ok"); refreshSection(); }
      catch (err) { toast(err.message, "error"); }
    });

    // Generated keys actions
    const generated = state.generatedKeys;
    if (generated) {
      $("[data-act='copy-all-keys']", view)?.addEventListener("click", () => copyText(generated.keys.map((k) => k.key).join("\n"), `${generated.keys.length} key(s) copiadas.`));
      $("[data-act='download-keys']", view)?.addEventListener("click", () => {
        const text = `Cloud Modz - Keys generadas\nPlan: ${generated.plan}\nMax dispositivos: ${generated.maxDevices}\nExpira: ${generated.expiresUtc || "vitalicia"}\n\n${generated.keys.map((k) => k.key).join("\n")}\n`;
        const blob = new Blob([text], { type: "text/plain;charset=utf-8" });
        const url = URL.createObjectURL(blob);
        const a = document.createElement("a"); a.href = url; a.download = `cloudmodz-keys-${Date.now()}.txt`; document.body.appendChild(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 4000);
      });
      $("[data-act='clear-keys']", view)?.addEventListener("click", () => { state.generatedKeys = null; refreshSection(); });
      $$("[data-copy-key]", view).forEach((btn) => btn.addEventListener("click", () => copyText(btn.dataset.copyKey, "Key copiada.")));
    }

    // Generate form
    const keyForm = $("#key-form", view);
    if (keyForm) keyForm.addEventListener("submit", async (event) => {
      event.preventDefault();
      const errorEl = $("#key-form-error", view);
      errorEl.hidden = true;
      const form = new FormData(keyForm);
      const body = {
        count: Number(form.get("count") || 1),
        plan: form.get("plan") || "LIFETIME",
        durationDays: form.get("durationDays") ? Number(form.get("durationDays")) : null,
        expiresUtc: toIsoFromLocal(form.get("expiresUtc")),
        maxDevices: Number(form.get("maxDevices") || 1),
        note: form.get("note") || null
      };
      if (body.count < 1 || body.count > 100) { errorEl.textContent = "La cantidad debe estar entre 1 y 100."; errorEl.hidden = false; return; }
      if (body.maxDevices < 1 || body.maxDevices > 10) { errorEl.textContent = "Máximo de dispositivos entre 1 y 10."; errorEl.hidden = false; return; }
      const btn = $("#key-submit", view);
      btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Generando…';
      try {
        const result = await api("/api/v1/licenses/batch", { method: "POST", body });
        state.generatedKeys = result;
        toast(`${result.count} key(s) generadas.`, "ok");
        keysFilters().page = 1;
        refreshSection();
      } catch (err) {
        errorEl.textContent = err.message; errorEl.hidden = false;
        btn.disabled = false; btn.textContent = "Generar";
      }
    });

    // Bulk
    const checkAll = $("#lic-check-all", view);
    if (checkAll) checkAll.addEventListener("change", () => $$(".lic-check", view).forEach((cb) => { cb.checked = checkAll.checked; }));
    $("#bulk-apply", view)?.addEventListener("click", async () => {
      const action = $("#bulk-action", view).value;
      const ids = $$(".lic-check", view).filter((cb) => cb.checked).map((cb) => cb.value);
      if (!action) { toast("Elige una acción masiva.", "warn"); return; }
      if (!ids.length) { toast("Selecciona al menos una licencia.", "warn"); return; }
      const run = async (addDays, reason) => {
        const res = await api("/api/v1/licenses/bulk", { method: "POST", body: { action, ids, addDays: addDays || null, reason: reason || null } });
        toast(`Acción masiva: ${res.succeeded} correcta(s), ${res.failed?.length || 0} fallida(s).`, res.failed?.length ? "warn" : "ok");
        refreshSection();
      };
      if (action === "extend") {
        openFormModal({ title: "Ampliar licencias seleccionadas", fieldsHtml: `<div class="field"><label for="bulk-days">Días a añadir</label><input id="bulk-days" name="addDays" type="number" min="1" max="3650" required></div>`, submitLabel: "Ampliar", onSubmit: async (form) => run(Number(form.get("addDays")), null) });
      } else if (action === "revoke") {
        openFormModal({ title: "Revocar licencias seleccionadas", fieldsHtml: `<div class="callout danger">La revocación es permanente e irreversible: libera vínculos y cierra sesiones.</div><div class="field"><label for="bulk-reason">Motivo</label><input id="bulk-reason" name="reason" maxlength="300"></div>`, submitLabel: "Revocar", danger: true, onSubmit: async (form) => run(null, form.get("reason")) });
      } else {
        confirmModal({ title: `Confirmar acción masiva`, message: `Se aplicará <strong>${esc(action)}</strong> a ${ids.length} licencia(s).`, confirmLabel: "Aplicar", danger: action === "suspend" || action === "unbind", onConfirm: () => run(null, null) });
      }
    });

    // Legacy import
    $("#keys-legacy", view)?.addEventListener("click", () => openFormModal({
      title: "Importar keys legacy CMZ1",
      size: "wide",
      fieldsHtml: `<div class="callout info">Acepta un array JSON <code>[{"code":"CMZ1...","plan":"...","keyId":"...","expiresUtc":"..."}]</code> o una key por línea. Las keys se validan con su firma ECDSA y se migran sin perder cuentas, dispositivos ni historial.</div>
        <div class="field"><label for="legacy-keys">Keys CMZ1</label><textarea id="legacy-keys" name="keys" rows="8" placeholder="CMZ1-...&#10;CMZ1-..." required></textarea></div>`,
      submitLabel: "Importar",
      onSubmit: async (form) => {
        const raw = String(form.get("keys") || "").trim();
        let keys = [];
        if (raw.startsWith("[")) {
          keys = JSON.parse(raw);
        } else {
          keys = raw.split(/\r?\n/).map((line) => line.trim()).filter(Boolean).map((line) => {
            const parts = line.split("|");
            return { code: parts[0], plan: parts[1] || null, keyId: parts[2] || null, expiresUtc: parts[3] || null };
          });
        }
        const res = await api("/api/v1/licenses/import-legacy", { method: "POST", body: { keys } });
        const ok = (res.results || res.items || []).filter((r) => r.ok || r.imported || r.status === "IMPORTED").length;
        toast(`Importación legacy procesada: ${ok || res.imported || (res.results || res.items || []).length} resultado(s).`, "ok");
        refreshSection();
      }
    }));

    $$("[data-license-detail]", view).forEach((btn) => btn.addEventListener("click", () => openLicenseDetail(btn.dataset.licenseDetail)));
    $$("[data-license-quick]", view).forEach((btn) => btn.addEventListener("click", () => {
      const id = btn.dataset.id;
      const action = btn.dataset.licenseQuick;
      if (action === "revoke") askRevokeLicense(id);
      else runLicenseAction(id, action, "Licencia actualizada.");
    }));
  }

  async function runLicenseAction(id, action, okMessage, body = {}) {
    try {
      await api(`/api/v1/licenses/${encodeURIComponent(id)}/${action}`, { method: "POST", body });
      toast(okMessage, "ok");
      return true;
    } catch (err) { toast(err.message, "error"); return false; }
  }
  function askRevokeLicense(id) {
    openFormModal({
      title: "Revocar licencia permanentemente",
      fieldsHtml: `<div class="callout danger">La revocación es <strong>permanente e irreversible</strong>. La key no podrá volver a activarse, se liberarán los dispositivos y se cerrarán las sesiones.</div><div class="field"><label for="revoke-reason">Motivo</label><input id="revoke-reason" name="reason" maxlength="300" placeholder="Fraude, reembolso, abuso…"></div>`,
      submitLabel: "Revocar permanentemente",
      danger: true,
      onSubmit: async (form) => {
        await api(`/api/v1/licenses/${encodeURIComponent(id)}/revoke`, { method: "POST", body: { reason: form.get("reason") || null } });
        toast("Licencia revocada permanentemente.", "ok");
        refreshSection();
      }
    });
  }

  async function openLicenseDetail(id) {
    let data;
    try { data = await api(`/api/v1/licenses/${encodeURIComponent(id)}/history`); }
    catch (err) { toast(err.message, "error"); return; }
    const lic = data.license;
    const history = data.history || {};
    const canManage = state.owner || state.permissions.includes("keys.manage");
    const canRevoke = state.owner || state.permissions.includes("keys.revoke");
    const bindings = (history.bindings || []).map((b) => `<tr>
      <td class="mono">${esc(b.deviceId)}</td><td>${esc(b.userName || "—")}</td><td>${esc(b.deviceLabel || "—")}</td><td>${badge(b.status)}</td>
      <td class="nowrap">${esc(fmtDate(b.boundUtc))}</td><td class="nowrap">${esc(fmtDate(b.lastSeenUtc))}</td>
      <td>${canManage && b.status !== "RELEASED" ? `<button class="btn btn-xs" data-binding-unbind="${esc(b.deviceId)}">Liberar</button>` : ""}</td>
    </tr>`).join("");
    const audit = (history.audit || []).map((a) => `<tr><td class="nowrap">${esc(fmtDate(a.createdUtc))}</td><td>${esc(a.actor || "—")}</td><td class="mono">${esc(a.action)}</td><td>${esc(a.detail || "")}</td><td>${esc(a.reason || "")}</td></tr>`).join("");
    const actions = [];
    if (canManage) {
      actions.push(lic.status === "ACTIVE" ? `<button class="btn btn-sm btn-warn" data-lact="suspend">Suspender</button>` : "");
      actions.push(lic.status === "SUSPENDED" ? `<button class="btn btn-sm btn-ok" data-lact="activate">Reactivar</button>` : "");
      actions.push(`<button class="btn btn-sm" data-lact="unbind">Liberar todos</button>`);
      actions.push(`<button class="btn btn-sm" data-lact="bind">Vincular a usuario</button>`);
      actions.push(`<button class="btn btn-sm" data-lact="maxdevices">Máx. dispositivos</button>`);
      actions.push(`<button class="btn btn-sm" data-lact="extend">Ampliar vigencia</button>`);
      actions.push(`<button class="btn btn-sm" data-lact="note">Editar nota</button>`);
    }
    if (canRevoke && lic.status !== "REVOKED") actions.push(`<button class="btn btn-sm btn-danger" data-lact="revoke">Revocar permanentemente</button>`);

    const html = `<div class="stack">
      <div class="row">${badge(lic.status)} ${badge(lic.plan, "no-dot blue")} <span class="mono">${esc(lic.id)}</span></div>
      <dl class="kv-list">
        <dt>Key (máscara)</dt><dd class="mono">${esc(lic.keyMasked)}</dd>
        <dt>Dispositivos</dt><dd>${lic.activeDevices} activo(s) de ${lic.maxDevices}</dd>
        <dt>Emitida</dt><dd>${esc(fmtDate(lic.issuedUtc))} por ${esc(lic.issuedBy || "—")}</dd>
        <dt>Expira</dt><dd>${lic.expiresUtc ? esc(fmtDate(lic.expiresUtc)) : "Vitalicia"}${lic.durationDays ? ` (${lic.durationDays} días)` : ""}</dd>
        <dt>Nota</dt><dd>${esc(lic.note || "—")}</dd>
        <dt>Sesiones</dt><dd>${history.sessions ?? 0}</dd>
      </dl>
      <div class="row gap-6">${actions.join("")}</div>
      <div class="card pad-sm"><div class="card-head"><h3>Vínculos (${(history.bindings || []).length})</h3></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Equipo</th><th>Usuario</th><th>Etiqueta</th><th>Estado</th><th>Vinculado</th><th>Último visto</th><th></th></tr></thead><tbody>${bindings || emptyRow(7, "Sin vínculos.")}</tbody></table></div></div>
      <div class="card pad-sm"><div class="card-head"><h3>Historial de auditoría</h3></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Fecha</th><th>Actor</th><th>Acción</th><th>Detalle</th><th>Motivo</th></tr></thead><tbody>${audit || emptyRow(5, "Sin eventos.")}</tbody></table></div></div>
    </div>`;
    const body = openModal({ title: `Licencia · ${lic.keyMasked}`, html, size: "wide" });
    const reopen = () => { refreshSection(); openLicenseDetail(id); };
    const act = async (action, bodyData, message) => {
      const ok = await runLicenseAction(id, action, message, bodyData);
      if (ok) reopen();
    };
    $$("[data-lact]", body).forEach((btn) => btn.addEventListener("click", () => {
      const action = btn.dataset.lact;
      if (action === "suspend") act("suspend", {}, "Licencia suspendida.");
      else if (action === "activate") act("activate", {}, "Licencia reactivada.");
      else if (action === "unbind") confirmModal({ title: "Liberar todos los vínculos", message: "Se liberarán todos los dispositivos de esta licencia y se cerrarán sus sesiones.", confirmLabel: "Liberar", onConfirm: async () => { await api(`/api/v1/licenses/${encodeURIComponent(id)}/unbind`, { method: "POST", body: {} }); toast("Vínculos liberados.", "ok"); refreshSection(); openLicenseDetail(id); } });
      else if (action === "bind") openFormModal({ title: "Vincular licencia a usuario", fieldsHtml: `<div class="field"><label for="bind-user">ID o usuario (@nombre)</label><input id="bind-user" name="userId" required maxlength="60"></div><div class="field"><label for="bind-device">Equipo (opcional)</label><input id="bind-device" name="deviceId" placeholder="Se genera uno manual si se deja vacío"></div>`, submitLabel: "Vincular", onSubmit: async (form) => { await api(`/api/v1/licenses/${encodeURIComponent(id)}/bind`, { method: "POST", body: { userId: form.get("userId"), deviceId: form.get("deviceId") || null } }); toast("Licencia vinculada.", "ok"); refreshSection(); openLicenseDetail(id); } });
      else if (action === "maxdevices") openFormModal({ title: "Límite de dispositivos", fieldsHtml: `<div class="field"><label for="max-dev">Máximo (1–10)</label><input id="max-dev" name="maxDevices" type="number" min="1" max="10" value="${lic.maxDevices}" required></div>`, submitLabel: "Guardar", onSubmit: async (form) => { await api(`/api/v1/licenses/${encodeURIComponent(id)}/max-devices`, { method: "POST", body: { maxDevices: Number(form.get("maxDevices")) } }); toast("Límite actualizado.", "ok"); refreshSection(); openLicenseDetail(id); } });
      else if (action === "extend") openFormModal({ title: "Ampliar vigencia", fieldsHtml: `<div class="field"><label for="ext-days">Días a añadir</label><input id="ext-days" name="addDays" type="number" min="1" max="3650" placeholder="Ej. 30"></div><div class="field"><label for="ext-date">Nueva fecha de expiración (opcional)</label><input id="ext-date" name="expiresUtc" type="datetime-local"></div><label class="checkbox-row"><input type="checkbox" name="lifetime" value="true"><span><strong>Convertir en vitalicia</strong><small>Elimina la fecha de expiración</small></span></label><div class="field"><label for="ext-note">Nota</label><input id="ext-note" name="note" maxlength="300"></div>`, submitLabel: "Guardar", onSubmit: async (form) => { const lifetime = form.get("lifetime") === "true"; await api(`/api/v1/licenses/${encodeURIComponent(id)}/extend`, { method: "POST", body: { addDays: form.get("addDays") ? Number(form.get("addDays")) : null, expiresUtc: toIsoFromLocal(form.get("expiresUtc")), lifetime, note: form.get("note") || null } }); toast("Vigencia actualizada.", "ok"); refreshSection(); openLicenseDetail(id); } });
      else if (action === "note") openFormModal({ title: "Nota de licencia", fieldsHtml: `<div class="field"><label for="lic-note">Nota (máx. 300)</label><textarea id="lic-note" name="note" maxlength="300" rows="3">${esc(lic.note || "")}</textarea></div>`, submitLabel: "Guardar nota", onSubmit: async (form) => { await api(`/api/v1/licenses/${encodeURIComponent(id)}/note`, { method: "POST", body: { note: form.get("note") } }); toast("Nota guardada.", "ok"); refreshSection(); openLicenseDetail(id); } });
      else if (action === "revoke") openFormModal({ title: "Revocar licencia permanentemente", fieldsHtml: `<div class="callout danger">La revocación es permanente e irreversible.</div><div class="field"><label for="rev-reason">Motivo</label><input id="rev-reason" name="reason" maxlength="300"></div>`, submitLabel: "Revocar", danger: true, onSubmit: async (form) => { await api(`/api/v1/licenses/${encodeURIComponent(id)}/revoke`, { method: "POST", body: { reason: form.get("reason") || null } }); toast("Licencia revocada.", "ok"); refreshSection(); openLicenseDetail(id); } });
    }));
    $$("[data-binding-unbind]", body).forEach((btn) => btn.addEventListener("click", () => confirmModal({ title: "Liberar equipo", message: `Se liberará el equipo <code>${esc(btn.dataset.bindingUnbind)}</code> de esta licencia.`, confirmLabel: "Liberar", onConfirm: async () => { await api(`/api/v1/licenses/${encodeURIComponent(id)}/unbind`, { method: "POST", body: { deviceId: btn.dataset.bindingUnbind } }); toast("Equipo liberado.", "ok"); refreshSection(); openLicenseDetail(id); } })));
  }

  // --- Devices ---------------------------------------------------------------------------------
  const devicesState = () => (state.filters.devices ||= { search: "" });
  async function renderDevices(view) {
    const filters = devicesState();
    const data = await api(`/api/v1/devices?search=${encodeURIComponent(filters.search)}&limit=200`);
    const canManage = state.owner || state.permissions.includes("devices.manage");
    const rows = (data.items || []).map((d) => `<tr>
      <td><code>${esc(d.deviceId)}</code><div class="muted">${esc(d.osVersion || "SO desconocido")}</div></td>
      <td>${esc(d.userName || "—")}<div class="muted mono">${esc(truncate(d.userId || "", 16))}</div></td>
      <td><span class="badge no-dot">${esc(d.appVersion || "—")}</span></td>
      <td class="mono">${esc(d.lastIp || "—")}</td>
      <td>${d.activeBindings} activo(s)${d.blockedBindings ? ` · <span class="badge blocked no-dot">${d.blockedBindings} bloqueado(s)</span>` : ""}</td>
      <td>${d.activeSessions}</td>
      <td class="nowrap">${esc(fmtDate(d.lastSeenUtc))}</td>
      <td><div class="actions">
        <button class="btn btn-xs" data-device-history="${esc(d.deviceId)}">Historial</button>
        ${canManage ? (d.blocked ? `<button class="btn btn-xs btn-ok" data-device-act="unblock" data-device="${esc(d.deviceId)}">Desbloquear</button>` : `<button class="btn btn-xs btn-warn" data-device-act="block" data-device="${esc(d.deviceId)}" ${d.activeBindings ? "" : "disabled"}>Bloquear</button>`) : ""}
        ${canManage ? `<button class="btn btn-xs" data-device-act="unbind" data-device="${esc(d.deviceId)}" ${d.activeBindings + d.blockedBindings ? "" : "disabled"}>Desvincular</button>` : ""}
        ${canManage ? `<button class="btn btn-xs btn-danger" data-device-act="revoke" data-device="${esc(d.deviceId)}">Cerrar sesiones</button>` : ""}
      </div></td>
    </tr>`).join("");
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Dispositivos</h1><p>Equipos que han usado Cloud Modz: vínculos por licencia, estado de bloqueo, sesiones activas y dirección IP enmascarada.</p></div>
        <div class="page-actions"><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="kpi-grid mb-16">
        <div class="kpi"><span class="kpi-label">Dispositivos listados</span><span class="kpi-value">${fmtNumber(data.total)}</span><span class="kpi-sub">máx. 200 por consulta</span></div>
        <div class="kpi ${data.blockedDevices ? "bad" : "good"}"><span class="kpi-label">Bloqueados</span><span class="kpi-value">${fmtNumber(data.blockedDevices)}</span><span class="kpi-sub">con al menos un vínculo bloqueado</span></div>
        <div class="kpi"><span class="kpi-label">Vínculos activos/bloqueados</span><span class="kpi-value">${fmtNumber(data.totalBindings)}</span><span class="kpi-sub">no liberados</span></div>
      </div>
      <div class="card">
        <div class="toolbar">
          <input type="search" id="device-search" class="grow-input" placeholder="Buscar por deviceId, usuario o IP…" value="${esc(filters.search)}" maxlength="80">
          <button class="btn btn-sm btn-primary" id="device-filter">Filtrar</button>
        </div>
        <div class="table-wrap"><table class="data">
          <thead><tr><th>Equipo</th><th>Usuario</th><th>App</th><th>IP</th><th>Vínculos</th><th>Sesiones</th><th>Último visto</th><th>Acciones</th></tr></thead>
          <tbody>${rows || emptyRow(8, "Sin dispositivos registrados.")}</tbody>
        </table></div>
      </div>`;
    const apply = () => { filters.search = $("#device-search", view).value.trim(); refreshSection(); };
    $("#device-filter", view).addEventListener("click", apply);
    $("#device-search", view).addEventListener("keydown", (e) => { if (e.key === "Enter") apply(); });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $$("[data-device-history]", view).forEach((btn) => btn.addEventListener("click", () => openDeviceHistory(btn.dataset.deviceHistory)));
    $$("[data-device-act]", view).forEach((btn) => btn.addEventListener("click", () => deviceAction(btn.dataset.deviceAct, btn.dataset.device, null)));
  }
  function deviceAction(action, deviceId, licenseId) {
    const safeDevice = String(deviceId).replace(/[^A-Za-z0-9._:-]/g, "_");
    const base = `/api/v1/devices/${encodeURIComponent(deviceId)}`;
    if (action === "revoke") {
      confirmModal({ title: "Cerrar sesiones del equipo", message: `Se revocarán todas las sesiones activas de <code>${esc(deviceId)}</code>.`, confirmLabel: "Revocar sesiones", onConfirm: async () => { const res = await api(`${base}/revoke-sessions`, { method: "POST", body: {} }); toast(`${res.revoked} sesión(es) revocadas.`, "ok"); refreshSection(); } });
    } else if (action === "unbind") {
      confirmModal({ title: "Desvincular equipo", message: `Se liberarán los vínculos${licenseId ? " de la licencia seleccionada" : " de todas las licencias"} del equipo <code>${esc(deviceId)}</code>.`, confirmLabel: "Desvincular", onConfirm: async () => { const res = await api(`${base}/unbind`, { method: "POST", body: { licenseId: licenseId || null } }); toast(`${res.released} vínculo(s) liberado(s).`, "ok"); refreshSection(); } });
    } else {
      openFormModal({
        title: action === "block" ? "Bloquear vínculos del equipo" : "Reactivar vínculos del equipo",
        fieldsHtml: `<div class="callout ${action === "block" ? "warn" : "info"}">${action === "block" ? "Los vínculos activos pasarán a BLOCKED y se cerrarán las sesiones del equipo. La licencia no se revoca." : "Los vínculos bloqueados volverán a ACTIVE si la licencia sigue vigente."}</div>
          <div class="field"><label for="dev-license">License ID (opcional, vacío = todos los vínculos)</label><input id="dev-license" name="licenseId" value="${esc(licenseId || "")}" maxlength="60"></div>
          <div class="field"><label for="dev-reason">Motivo</label><input id="dev-reason" name="reason" maxlength="300"></div>`,
        submitLabel: action === "block" ? "Bloquear" : "Reactivar",
        danger: action === "block",
        onSubmit: async (form) => {
          const res = await api(`${base}/${action}`, { method: "POST", body: { licenseId: form.get("licenseId") || null, reason: form.get("reason") || null } });
          toast(`${res.changed} vínculo(s) actualizado(s).`, "ok");
          refreshSection();
        }
      });
    }
  }
  async function openDeviceHistory(deviceId) {
    let data;
    try { data = await api(`/api/v1/devices/${encodeURIComponent(deviceId)}/history`); }
    catch (err) { toast(err.message, "error"); return; }
    const d = data.device;
    const canManage = state.owner || state.permissions.includes("devices.manage");
    const bindings = (data.bindings || []).map((b) => `<tr>
      <td><code>${esc(b.keyMasked)}</code><div class="muted mono">${esc(b.licenseId)}</div></td>
      <td>${badge(b.licenseStatus)}</td><td>${esc(b.userName || "—")}</td><td>${badge(b.status)}</td>
      <td class="nowrap">${esc(fmtDate(b.boundUtc))}</td><td class="nowrap">${esc(fmtDate(b.lastSeenUtc))}</td>
      <td>${canManage && b.status !== "RELEASED" ? `<button class="btn btn-xs" data-dev-bind-unbind="${esc(b.licenseId)}">Liberar</button>` : ""}</td>
    </tr>`).join("");
    const sessions = (data.sessions || []).map((s) => `<tr><td class="mono">${esc(s.tokenHashPrefix)}…</td><td>${esc(s.userName || s.userId)}</td><td class="nowrap">${esc(fmtDate(s.issuedUtc))}</td><td class="nowrap">${esc(fmtDate(s.expiresUtc))}</td><td>${s.active ? '<span class="badge ok">Activa</span>' : '<span class="badge disabled">Inactiva</span>'}</td></tr>`).join("");
    const html = `<div class="stack">
      <dl class="kv-list">
        <dt>Device ID</dt><dd class="mono">${esc(d.deviceId)}</dd>
        <dt>Usuario</dt><dd>${esc(d.userName || "—")}</dd>
        <dt>App / SO</dt><dd>${esc(d.appVersion || "—")} · ${esc(d.osVersion || "—")}</dd>
        <dt>IP (enmascarada)</dt><dd class="mono">${esc(d.lastIp || "—")}</dd>
        <dt>Primera vez</dt><dd>${esc(fmtDate(d.firstSeenUtc))}</dd>
        <dt>Último visto</dt><dd>${esc(fmtDate(d.lastSeenUtc))}</dd>
        <dt>Vínculos</dt><dd>${d.activeBindings} activo(s) · ${d.blockedBindings} bloqueado(s)</dd>
      </dl>
      <div class="card pad-sm"><div class="card-head"><h3>Vínculos (${(data.bindings || []).length})</h3></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Licencia</th><th>Estado lic.</th><th>Usuario</th><th>Vínculo</th><th>Vinculado</th><th>Visto</th><th></th></tr></thead><tbody>${bindings || emptyRow(7, "Sin vínculos.")}</tbody></table></div></div>
      <div class="card pad-sm"><div class="card-head"><h3>Sesiones</h3></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Token</th><th>Usuario</th><th>Emitida</th><th>Expira</th><th>Estado</th></tr></thead><tbody>${sessions || emptyRow(5, "Sin sesiones.")}</tbody></table></div></div>
      ${canManage ? `<div class="row gap-6">
        ${d.activeBindings ? `<button class="btn btn-sm btn-warn" data-dhist="block">Bloquear todos</button>` : ""}
        ${d.blockedBindings ? `<button class="btn btn-sm btn-ok" data-dhist="unblock">Reactivar bloqueados</button>` : ""}
        <button class="btn btn-sm" data-dhist="unbind">Desvincular todo</button>
        <button class="btn btn-sm btn-danger" data-dhist="revoke">Cerrar sesiones</button>
      </div>` : ""}
    </div>`;
    const body = openModal({ title: `Equipo · ${deviceId}`, html, size: "wide" });
    $$("[data-dhist]", body).forEach((btn) => btn.addEventListener("click", () => {
      closeModal();
      if (btn.dataset.dhist === "unbind") deviceAction("unbind", deviceId, null);
      else deviceAction(btn.dataset.dhist, deviceId, null);
    }));
    $$("[data-dev-bind-unbind]", body).forEach((btn) => btn.addEventListener("click", () => {
      closeModal();
      deviceAction("unbind", deviceId, btn.dataset.devBindUnbind);
    }));
  }

  // --- Staff -----------------------------------------------------------------------------------
  const PERMISSION_LABELS = {
    "users.view": "Ver usuarios", "users.manage": "Gestionar usuarios",
    "keys.view": "Ver keys", "keys.generate": "Generar keys", "keys.manage": "Gestionar keys", "keys.revoke": "Revocar keys",
    "devices.view": "Ver dispositivos", "devices.manage": "Gestionar dispositivos",
    "stats.view": "Ver estadísticas y dashboard", "logs.view": "Ver logs y auditoría",
    "notifications.manage": "Gestionar notificaciones",
    "updates.view": "Ver actualizaciones", "updates.manage": "Gestionar actualizaciones y GitHub",
    "optimizations.view": "Ver optimizaciones", "optimizations.manage": "Gestionar optimizaciones",
    "security.view": "Centro de seguridad e incidentes"
  };
  function permissionsGrid(selected = []) {
    return `<div class="checkbox-grid">${Object.entries(PERMISSION_LABELS).map(([perm, label]) => `<label class="checkbox-row"><input type="checkbox" name="permissions" value="${esc(perm)}" ${selected.includes(perm) ? "checked" : ""}><span>${esc(label)}<small class="mono">${esc(perm)}</small></span></label>`).join("")}</div>`;
  }
  async function renderStaff(view) {
    const data = await api("/api/v1/staff");
    const rows = (data.items || []).map((s) => `<tr>
      <td><strong>${esc(s.userName)}</strong><div class="muted mono">${esc(truncate(s.id, 18))}</div></td>
      <td><div class="permission-tags">${(s.permissions || []).map((p) => `<span class="badge no-dot blue">${esc(PERMISSION_LABELS[p] || p)}</span>`).join("")}</div></td>
      <td><div class="row gap-6">
        ${s.isBlocked ? '<span class="badge blocked">Bloqueado</span>' : s.isActive ? '<span class="badge ok">Activo</span>' : '<span class="badge inactive">Inactivo</span>'}
        ${s.totpEnabled ? '<span class="badge ok no-dot">2FA</span>' : '<span class="badge warn no-dot">Sin 2FA</span>'}
      </div></td>
      <td class="muted">${esc(s.createdBy || "—")}<br>${esc(fmtDate(s.createdUtc))}</td>
      <td class="nowrap">${esc(fmtDate(s.lastSeenUtc))}</td>
      <td><div class="actions">
        <button class="btn btn-xs" data-staff-edit="${esc(s.id)}">Editar</button>
        <button class="btn btn-xs ${s.isBlocked ? "btn-ok" : "btn-warn"}" data-staff-block="${esc(s.id)}" data-blocked="${s.isBlocked}">${s.isBlocked ? "Desbloquear" : "Bloquear"}</button>
        <button class="btn btn-xs" data-staff-password="${esc(s.id)}">Contraseña</button>
        <button class="btn btn-xs" data-staff-sessions="${esc(s.id)}">Cerrar sesiones</button>
        <button class="btn btn-xs btn-danger" data-staff-delete="${esc(s.id)}" data-name="${esc(s.userName)}">Eliminar</button>
      </div></td>
    </tr>`).join("");
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Staff Management <span class="owner-only-tag">Owner</span></h1><p>Administradores secundarios con permisos granulares aplicados en el backend en cada endpoint. No pueden acceder a operaciones exclusivas del owner.</p></div>
        <div class="page-actions"><button class="btn btn-sm btn-primary" id="staff-new">Nuevo administrador</button><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="table-wrap"><table class="data">
        <thead><tr><th>Administrador</th><th>Permisos</th><th>Estado</th><th>Creado</th><th>Último acceso</th><th>Acciones</th></tr></thead>
        <tbody>${rows || emptyRow(6, "Aún no hay administradores secundarios.")}</tbody>
      </table></div>`;
    $("#staff-new", view).addEventListener("click", () => openFormModal({
      title: "Crear administrador secundario",
      size: "wide",
      fieldsHtml: `<div class="form-grid"><div class="field"><label for="staff-user">Usuario</label><input id="staff-user" name="userName" required maxlength="24" autocomplete="off"></div>
        <div class="field"><label for="staff-pass">Contraseña</label><div class="input-with-icon"><input id="staff-pass" name="password" type="password" required autocomplete="new-password"><button type="button" class="icon-btn eye-btn" data-toggle-password="staff-pass" aria-label="Mostrar contraseña"></button></div></div></div>
        <div class="field"><span class="field-label">Permisos</span>${permissionsGrid()}</div>`,
      submitLabel: "Crear administrador",
      onSubmit: async (form) => {
        const permissions = form.getAll("permissions");
        if (!permissions.length) throw new Error("Selecciona al menos un permiso.");
        await api("/api/v1/staff", { method: "POST", body: { userName: form.get("userName"), password: form.get("password"), permissions } });
        toast("Administrador creado.", "ok");
        refreshSection();
      }
    }));
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $$("[data-staff-edit]", view).forEach((btn) => btn.addEventListener("click", () => {
      const staff = data.items.find((s) => s.id === btn.dataset.staffEdit);
      if (!staff) return;
      openFormModal({
        title: `Editar · ${staff.userName}`,
        size: "wide",
        fieldsHtml: `<div class="field"><span class="field-label">Permisos</span>${permissionsGrid(staff.permissions)}</div>
          <label class="checkbox-row"><input type="checkbox" name="isActive" value="true" ${staff.isActive ? "checked" : ""}><span><strong>Cuenta activa</strong><small>Si se desactiva, se revocan sus sesiones</small></span></label>`,
        submitLabel: "Guardar cambios",
        onSubmit: async (form) => {
          const permissions = form.getAll("permissions");
          if (!permissions.length) throw new Error("Selecciona al menos un permiso.");
          await api(`/api/v1/staff/${encodeURIComponent(staff.id)}`, { method: "PUT", body: { permissions, isActive: form.get("isActive") === "true" } });
          toast("Administrador actualizado.", "ok");
          refreshSection();
        }
      });
    }));
    $$("[data-staff-block]", view).forEach((btn) => btn.addEventListener("click", async () => {
      const blocked = btn.dataset.blocked === "true";
      try {
        await api(`/api/v1/staff/${encodeURIComponent(btn.dataset.staffBlock)}/${blocked ? "unblock" : "block"}`, { method: "POST", body: {} });
        toast(blocked ? "Administrador desbloqueado." : "Administrador bloqueado.", "ok");
        refreshSection();
      } catch (err) { toast(err.message, "error"); }
    }));
    $$("[data-staff-password]", view).forEach((btn) => btn.addEventListener("click", () => openFormModal({
      title: "Restablecer contraseña del administrador",
      fieldsHtml: `<div class="callout warn">Se revocarán todas las sesiones activas del administrador.</div>
        <div class="field"><label for="staff-newpw">Nueva contraseña</label><div class="input-with-icon"><input id="staff-newpw" name="newPassword" type="password" required autocomplete="new-password"><button type="button" class="icon-btn eye-btn" data-toggle-password="staff-newpw" aria-label="Mostrar contraseña"></button></div></div>`,
      submitLabel: "Restablecer",
      danger: true,
      onSubmit: async (form) => {
        await api(`/api/v1/staff/${encodeURIComponent(btn.dataset.staffPassword)}/password`, { method: "POST", body: { newPassword: form.get("newPassword") } });
        toast("Contraseña restablecida.", "ok");
        refreshSection();
      }
    })));
    $$("[data-staff-sessions]", view).forEach((btn) => btn.addEventListener("click", () => confirmModal({
      title: "Revocar sesiones del administrador",
      message: "Se cerrarán todas las sesiones activas de este administrador.",
      confirmLabel: "Revocar sesiones",
      danger: false,
      onConfirm: async () => { await api(`/api/v1/staff/${encodeURIComponent(btn.dataset.staffSessions)}/revoke-sessions`, { method: "POST", body: {} }); toast("Sesiones revocadas.", "ok"); refreshSection(); }
    })));
    $$("[data-staff-delete]", view).forEach((btn) => btn.addEventListener("click", () => confirmModal({
      title: "Eliminar administrador",
      message: `Se eliminará permanentemente la cuenta de staff <strong>${esc(btn.dataset.name)}</strong> y sus sesiones.`,
      confirmLabel: "Eliminar",
      onConfirm: async () => { await api(`/api/v1/staff/${encodeURIComponent(btn.dataset.staffDelete)}`, { method: "DELETE" }); toast("Administrador eliminado.", "ok"); refreshSection(); }
    })));
  }

  // --- Security Center -------------------------------------------------------------------------
  const secFilters = () => (state.filters.security ||= { severity: "", status: "", search: "", page: 1 });
  async function renderSecurity(view) {
    const filters = secFilters();
    const params = new URLSearchParams({ page: String(filters.page), pageSize: "50" });
    if (filters.severity) params.set("severity", filters.severity);
    if (filters.status) params.set("status", filters.status);
    if (filters.search) params.set("search", filters.search);
    const [overview, incidents] = await Promise.all([
      api("/api/v1/security/overview"),
      api(`/api/v1/security/incidents?${params.toString()}`)
    ]);
    const checks = (overview.checks || []).map((check) => `<div class="check-card"><span class="component-dot ${check.status === "ok" ? "ok" : check.status === "critical" ? "critical" : "warning"}"></span><div><strong>${esc(check.label)}</strong><small>${esc(check.detail)}</small></div></div>`).join("");
    const rows = (incidents.items || []).map((i) => `<tr>
      <td class="nowrap">${esc(fmtDate(i.createdUtc))}</td>
      <td class="mono">${esc(i.kind)}</td>
      <td>${badge(i.severity)}</td>
      <td>${badge(i.status)}</td>
      <td>${esc(i.username || "—")}<div class="muted mono">${esc(truncate(i.ip || "", 20))}</div></td>
      <td>${esc(truncate(i.detail, 70))}</td>
      <td><button class="btn btn-xs" data-incident-open="${esc(i.id)}">Abrir</button></td>
    </tr>`).join("");
    const pages = Math.max(1, Math.ceil((incidents.total || 0) / incidents.pageSize));
    const metrics = overview.metrics;
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Security Center</h1><p>Postura de seguridad del servidor, incidentes reales, detección de fuerza bruta y credenciales filtradas/stuffing, y acciones de contención.</p></div>
        <div class="page-actions">
          <button class="btn btn-sm btn-primary" id="sec-scan">Escanear ahora</button>
          <button class="btn btn-sm" id="sec-export">Exportar CSV</button>
          <button class="btn btn-sm" data-act="reload">Actualizar</button>
        </div>
      </div>
      ${overview.state.emergency.active ? `<div class="callout danger mb-16"><strong>KILL SWITCH ACTIVO:</strong> ${esc(overview.state.emergency.reason || "")}</div>` : ""}
      <div class="kpi-grid mb-16">
        <div class="kpi ${metrics.openIncidents ? "warn" : "good"}"><span class="kpi-label">Incidentes abiertos</span><span class="kpi-value">${fmtNumber(metrics.openIncidents)}</span><span class="kpi-sub">${metrics.openCritical} crítico(s)</span></div>
        <div class="kpi ${metrics.failedLoginsLast24h > 25 ? "bad" : ""}"><span class="kpi-label">Logins fallidos 24h</span><span class="kpi-value">${fmtNumber(metrics.failedLoginsLast24h)}</span><span class="kpi-sub">${metrics.failedLoginsLastHour} en la última hora</span></div>
        <div class="kpi ${metrics.lockedAccounts ? "warn" : "good"}"><span class="kpi-label">Cuentas bloqueadas</span><span class="kpi-value">${fmtNumber(metrics.lockedAccounts)}</span><span class="kpi-sub">por intentos fallidos</span></div>
        <div class="kpi"><span class="kpi-label">Sesiones de cliente</span><span class="kpi-value">${fmtNumber(metrics.activeClientSessions)}</span><span class="kpi-sub">${metrics.activeBindings} vínculo(s) · ${metrics.devices} equipo(s)</span></div>
      </div>
      <div class="card mb-16">
        <div class="card-head"><div><h2>Comprobaciones de seguridad</h2><p>Estado calculado con configuración, auditoría y datos reales del servidor.</p></div></div>
        <div class="check-grid">${checks}</div>
      </div>
      <div class="card">
        <div class="card-head"><div><h2>Incidentes</h2><p>${fmtNumber(incidents.total)} incidente(s) · ${incidents.open} abierto(s).</p></div></div>
        <div class="toolbar">
          <input type="search" id="sec-search" class="grow-input" placeholder="Buscar por tipo, usuario, detalle o IP…" value="${esc(filters.search)}" maxlength="80">
          <select id="sec-severity"><option value="">Toda severidad</option>${["critical","high","medium","low"].map((v) => `<option value="${v}" ${filters.severity === v ? "selected" : ""}>${v}</option>`).join("")}</select>
          <select id="sec-status"><option value="">Todo estado</option>${["open","investigating","resolved","dismissed"].map((v) => `<option value="${v}" ${filters.status === v ? "selected" : ""}>${v}</option>`).join("")}</select>
          <button class="btn btn-sm btn-primary" id="sec-filter">Filtrar</button>
        </div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Fecha</th><th>Tipo</th><th>Severidad</th><th>Estado</th><th>Usuario / IP</th><th>Detalle</th><th></th></tr></thead><tbody>${rows || emptyRow(7, "Sin incidentes registrados.")}</tbody></table></div>
        <div class="pagination"><span>Página ${incidents.page} de ${pages} · ${fmtNumber(incidents.total)} resultados</span><div class="row gap-6"><button class="btn btn-xs" id="sec-prev" ${incidents.page <= 1 ? "disabled" : ""}>Anterior</button><button class="btn btn-xs" id="sec-next" ${incidents.page >= pages ? "disabled" : ""}>Siguiente</button></div></div>
      </div>`;
    const apply = () => { filters.search = $("#sec-search", view).value.trim(); filters.severity = $("#sec-severity", view).value; filters.status = $("#sec-status", view).value; filters.page = 1; refreshSection(); };
    $("#sec-filter", view).addEventListener("click", apply);
    $("#sec-search", view).addEventListener("keydown", (e) => { if (e.key === "Enter") apply(); });
    $("#sec-prev", view).addEventListener("click", () => { filters.page = Math.max(1, filters.page - 1); refreshSection(); });
    $("#sec-next", view).addEventListener("click", () => { filters.page += 1; refreshSection(); });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#sec-export", view).addEventListener("click", () => downloadFile(`/api/v1/security/export?severity=${encodeURIComponent(filters.severity)}&status=${encodeURIComponent(filters.status)}`, "cloudmodz-incidentes.csv").catch((err) => toast(err.message, "error")));
    $("#sec-scan", view).addEventListener("click", async (event) => {
      const btn = event.currentTarget; btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Escaneando…';
      try {
        const res = await api("/api/v1/security/scan", { method: "POST", body: {} });
        toast(`Escaneo completado: ${res.failedLoginsAnalyzed} intento(s) analizados, ${res.created.length} incidente(s) nuevo(s).`, res.created.length ? "warn" : "ok");
        refreshSection();
      } catch (err) { toast(err.message, "error"); btn.disabled = false; btn.textContent = "Escanear ahora"; }
    });
    $$("[data-incident-open]", view).forEach((btn) => btn.addEventListener("click", () => openIncident(btn.dataset.incidentOpen)));
  }
  async function openIncident(id) {
    let incident;
    try { incident = await api(`/api/v1/security/incidents/${encodeURIComponent(id)}`); }
    catch (err) { toast(err.message, "error"); return; }
    const html = `<div class="stack">
      <div class="row">${badge(incident.severity)} ${badge(incident.status)} <span class="mono">${esc(incident.kind)}</span></div>
      <dl class="kv-list">
        <dt>ID</dt><dd class="mono">${esc(incident.id)}</dd>
        <dt>Detalle</dt><dd>${esc(incident.detail)}</dd>
        <dt>Origen</dt><dd>${esc(incident.source || "—")}</dd>
        <dt>Usuario</dt><dd>${esc(incident.username || "—")} ${incident.userId ? `<span class="muted mono">(${esc(incident.userId)})</span>` : ""}</dd>
        <dt>Equipo</dt><dd class="mono">${esc(incident.deviceId || "—")}</dd>
        <dt>IP</dt><dd class="mono">${esc(incident.ip || "—")}</dd>
        <dt>Creado</dt><dd>${esc(fmtDate(incident.createdUtc))}</dd>
        <dt>Revisado</dt><dd>${esc(incident.reviewedBy || "—")} · ${esc(fmtDate(incident.reviewedUtc))}</dd>
      </dl>
      <div class="field"><span class="field-label">Expediente / notas</span><pre class="json-view">${esc(incident.notes || "Sin notas.")}</pre></div>
      <div class="card pad-sm">
        <div class="card-head"><h3>Actualizar estado</h3></div>
        <div class="form-grid">
          <div class="field"><label for="inc-status">Estado</label><select id="inc-status">${["open","investigating","resolved","dismissed"].map((v) => `<option value="${v}" ${incident.status === v ? "selected" : ""}>${v}</option>`).join("")}</select></div>
          <div class="field"><label for="inc-notes">Notas</label><input id="inc-notes" maxlength="4000" value="${esc(incident.notes || "")}"></div>
          <div class="field"><button class="btn btn-primary" id="inc-save">Guardar estado</button></div>
        </div>
      </div>
      <div class="card pad-sm">
        <div class="card-head"><h3>Añadir nota al expediente</h3></div>
        <div class="field"><textarea id="inc-note-add" rows="2" maxlength="1000" placeholder="Acción tomada, evidencia, seguimiento…"></textarea></div>
        <div class="row mt-8"><button class="btn btn-sm" id="inc-note-save">Añadir nota</button></div>
      </div>
      <p class="form-error" id="inc-error" hidden></p>
    </div>`;
    const body = openModal({ title: "Incidente de seguridad", html, size: "wide" });
    $("#inc-save", body).addEventListener("click", async () => {
      const errEl = $("#inc-error", body); errEl.hidden = true;
      try {
        await api(`/api/v1/security/incidents/${encodeURIComponent(id)}/status`, { method: "POST", body: { status: $("#inc-status", body).value, notes: $("#inc-notes", body).value || null } });
        toast("Incidente actualizado.", "ok"); refreshSection(); openIncident(id);
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
    $("#inc-note-save", body).addEventListener("click", async () => {
      const errEl = $("#inc-error", body); errEl.hidden = true;
      const note = $("#inc-note-add", body).value.trim();
      if (note.length < 2) { errEl.textContent = "Escribe una nota."; errEl.hidden = false; return; }
      try {
        await api(`/api/v1/security/incidents/${encodeURIComponent(id)}/notes`, { method: "POST", body: { note } });
        toast("Nota añadida.", "ok"); refreshSection(); openIncident(id);
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
  }

  // --- Updates ---------------------------------------------------------------------------------
  async function renderUpdates(view) {
    const [policy, versions, history, repository, releases, whitelist] = await Promise.all([
      api("/api/v1/updates/policy"),
      api("/api/v1/updates/versions"),
      api("/api/v1/updates/history?limit=100"),
      api("/api/v1/owner/github/repository").catch((err) => ({ __error: err.message })),
      api("/api/v1/owner/github/releases").catch((err) => ({ __error: err.message })),
      api("/api/v1/owner/github/whitelist")
    ]);
    const canManage = state.owner || state.permissions.includes("updates.manage");
    const ghRepoHtml = repository?.__error
      ? `<div class="callout warn"><strong>No se pudo consultar el repositorio:</strong> ${esc(repository.__error)}</div>`
      : repository ? `<dl class="kv-list">
          <dt>Repositorio</dt><dd class="mono">${esc(repository.fullName)}</dd>
          <dt>Visibilidad</dt><dd>${repository.private ? '<span class="badge warn">Privado</span>' : '<span class="badge ok">Público</span>'} ${repository.repositoryWhitelisted ? '<span class="badge ok no-dot">Verificado</span>' : '<span class="badge bad no-dot">No verificado</span>'}</dd>
          <dt>Rama por defecto</dt><dd>${esc(repository.defaultBranch || "—")}</dd>
          <dt>Descripción</dt><dd>${esc(repository.description || "—")}</dd>
        </dl>` : `<div class="empty-state">Sin datos del repositorio.</div>`;
    const latest = releases?.latest;
    const ghReleasesHtml = releases?.__error
      ? `<div class="callout warn"><strong>No se pudieron consultar las releases:</strong> ${esc(releases.__error)}</div>`
      : latest ? `<dl class="kv-list">
          <dt>Última versión (SemVer)</dt><dd><span class="badge blue no-dot">${esc(latest.version)}</span> ${releases.isNewer ? '<span class="badge ok no-dot">Más reciente</span>' : ""}</dd>
          <dt>Nombre</dt><dd>${esc(latest.name || "—")}</dd>
          <dt>Publicada</dt><dd>${esc(fmtDate(latest.publishedUtc))}</dd>
          <dt>Assets (${(latest.assets || []).length})</dt><dd>${(latest.assets || []).map((a) => `<span class="badge no-dot">${esc(a.name)} · ${fmtBytes(a.size)}</span>`).join(" ") || "—"}</dd>
          <dt>Changelog</dt><dd><pre class="json-view">${esc(latest.body || "—")}</pre></dd>
        </dl>` : `<div class="empty-state">No hay releases publicadas con SemVer en GitHub.</div>`;

    const versionRows = (versions.versions || []).map((v) => `<tr>
      <td><span class="badge no-dot blue">${esc(v.version)}</span></td>
      <td>${fmtNumber(v.devices)}</td>
      <td>${v.minimum ? '<span class="badge ok no-dot">Cumple mínimo</span>' : '<span class="badge warn no-dot">Bajo mínimo</span>'}</td>
      <td>${v.blocked ? '<span class="badge bad">Bloqueada</span>' : '<span class="badge ok">Permitida</span>'}</td>
      <td>${canManage ? `<button class="btn btn-xs ${v.blocked ? "btn-ok" : "btn-warn"}" data-version-toggle="${esc(v.version)}" data-blocked="${v.blocked}">${v.blocked ? "Desbloquear" : "Bloquear"}</button>` : ""}</td>
    </tr>`).join("");
    const historyRows = (history.items || []).map((h) => `<tr>
      <td class="nowrap">${esc(fmtDate(h.createdUtc))}</td>
      <td>${esc(h.userName || h.userId || "—")}<div class="muted mono">${esc(truncate(h.deviceId || "", 24))}</div></td>
      <td>${esc(h.fromVersion || "—")} → ${esc(h.toVersion || "—")}</td>
      <td>${badge(h.status)}</td>
      <td>${esc(h.detail || "—")}</td>
    </tr>`).join("");
    const whitelistRows = (whitelist.items || []).map((item) => `<tr>
      <td class="mono">${esc(item.repository)}</td><td>${esc(item.note || "—")}</td><td>${esc(item.addedBy || "—")}</td>
      <td class="nowrap">${esc(fmtDate(item.addedUtc))}</td>
      <td>${item.removable && canManage ? `<button class="btn btn-xs btn-danger" data-whitelist-remove="${esc(item.repository)}">Quitar</button>` : '<span class="badge no-dot">Fijo</span>'}</td>
    </tr>`).join("");

    view.innerHTML = `
      <div class="page-head">
        <div><h1>Updates</h1><p>Fuente de verdad: GitHub Releases del repositorio <code>${esc(whitelist.official)}</code> + SemVer. Aquí se controla la política que aplica el cliente/updater (mínimo, bloqueos, avisos, publicación).</p></div>
        <div class="page-actions"><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="grid-2 mb-16">
        <div class="card"><div class="card-head"><div><h2>Repositorio GitHub</h2><p>Verificación con el token del servidor.</p></div></div>${ghRepoHtml}</div>
        <div class="card"><div class="card-head"><div><h2>Última release</h2><p>Seleccionada por SemVer, no por fecha.</p></div></div>${ghReleasesHtml}</div>
      </div>
      <div class="grid-2 mb-16">
        <div class="card">
          <div class="card-head"><div><h2>Política de actualizaciones</h2><p>Aplica a <code>/version-policy</code> y a la validación del cliente.</p></div></div>
          <form id="policy-form" class="form-stack" novalidate>
            <div class="form-grid">
              <div class="field"><label for="pol-min">Versión mínima (SemVer)</label><input id="pol-min" name="minVersion" value="${esc(policy.minVersion || "")}" placeholder="Ej. 1.2.0" ${canManage ? "" : "disabled"}></div>
              <div class="field"><label for="pol-updates">Actualizaciones</label><label class="checkbox-row"><input type="checkbox" id="pol-updates" name="updatesEnabled" ${policy.updatesEnabled ? "checked" : ""} ${canManage ? "" : "disabled"}><span>Servicio de actualizaciones activo</span></label></div>
            </div>
            <div class="field"><label for="pol-blocked">Versiones bloqueadas (una por línea o separadas por coma)</label><textarea id="pol-blocked" name="blockedVersions" rows="3" ${canManage ? "" : "disabled"}>${esc((policy.blockedVersions || []).join("\n"))}</textarea></div>
            <div class="field"><label for="pol-notice">Aviso para clientes</label><textarea id="pol-notice" name="notice" rows="2" maxlength="1000" ${canManage ? "" : "disabled"}>${esc(policy.notice || "")}</textarea></div>
            <label class="checkbox-row"><input type="checkbox" name="mandatory" ${policy.mandatory ? "checked" : ""} ${canManage ? "" : "disabled"}><span><strong>Actualización obligatoria</strong><small>Fuerza la actualización aunque no haya bloqueo de versión</small></span></label>
            ${canManage ? `<div class="row"><button class="btn btn-primary" type="submit" id="policy-save">Guardar política</button></div>` : `<div class="callout">Solo lectura: necesitas <code>updates.manage</code>.</div>`}
            <p class="form-error" id="policy-error" hidden></p>
          </form>
        </div>
        <div class="card">
          <div class="card-head"><div><h2>Versiones reportadas</h2><p>Mínimo actual: ${esc(versions.minVersion || "sin definir")} · ${versions.updatesEnabled ? "actualizaciones activas" : "actualizaciones desactivadas"}</p></div></div>
          <div class="table-wrap"><table class="data"><thead><tr><th>Versión</th><th>Equipos</th><th>Mínimo</th><th>Estado</th><th></th></tr></thead><tbody>${versionRows || emptyRow(5, "Sin versiones reportadas.")}</tbody></table></div>
        </div>
      </div>
      ${canManage ? `<div class="card mb-16">
        <div class="card-head"><div><h2>Publicar release en GitHub</h2><p>Crea la release real con el token del servidor. Los assets binarios se adjuntan con el script de publicación del repositorio.</p></div></div>
        <form id="publish-form" class="form-grid" novalidate>
          <div class="field"><label for="pub-tag">Tag SemVer</label><input id="pub-tag" name="tag" placeholder="v1.3.0" required maxlength="60"></div>
          <div class="field"><label for="pub-name">Nombre</label><input id="pub-name" name="name" placeholder="Cloud Modz 1.3.0" maxlength="150"></div>
          <div class="field"><label for="pub-pre">Canal</label><select id="pub-pre" name="prerelease"><option value="false">Estable</option><option value="true">Pre-release</option></select></div>
          <div class="field"><label for="pub-body">Changelog</label><textarea id="pub-body" name="changelog" rows="3" maxlength="12000" placeholder="Cambios de la versión…"></textarea></div>
          <div class="field"><button class="btn btn-primary" type="submit" id="publish-submit">Publicar release</button></div>
        </form>
        <p class="form-error mt-8" id="publish-error" hidden></p>
      </div>` : ""}
      <div class="grid-2 mb-16">
        <div class="card">
          <div class="card-head"><div><h2>Whitelist de repositorios</h2><p>El repositorio oficial siempre está permitido.</p></div></div>
          <div class="table-wrap"><table class="data"><thead><tr><th>Repositorio</th><th>Nota</th><th>Añadido por</th><th>Fecha</th><th></th></tr></thead><tbody>${whitelistRows || emptyRow(5)}</tbody></table></div>
          ${canManage ? `<form id="whitelist-form" class="form-grid mt-16" novalidate>
            <div class="field"><label for="wl-url">URL del repositorio</label><input id="wl-url" name="url" placeholder="https://github.com/owner/repo" required></div>
            <div class="field"><label for="wl-note">Nota</label><input id="wl-note" name="note" maxlength="200"></div>
            <div class="field"><button class="btn" type="submit">Añadir a whitelist</button></div>
          </form>` : ""}
        </div>
        <div class="card">
          <div class="card-head"><div><h2>Historial de actualizaciones</h2><p>Reportes reales del updater y detecciones por heartbeat.</p></div></div>
          <div class="table-wrap"><table class="data"><thead><tr><th>Fecha</th><th>Usuario / equipo</th><th>Versiones</th><th>Estado</th><th>Detalle</th></tr></thead><tbody>${historyRows || emptyRow(5, "Sin actualizaciones registradas.")}</tbody></table></div>
        </div>
      </div>`;

    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    const policyForm = $("#policy-form", view);
    policyForm?.addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#policy-error", view); errEl.hidden = true;
      const form = new FormData(policyForm);
      const blocked = String(form.get("blockedVersions") || "").split(/[\n,]+/).map((v) => v.trim()).filter(Boolean);
      const btn = $("#policy-save", view); btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Guardando…';
      try {
        await api("/api/v1/updates/policy", { method: "PUT", body: {
          minVersion: form.get("minVersion") || null,
          blockedVersions: blocked,
          updatesEnabled: form.get("updatesEnabled") === "on",
          mandatory: form.get("mandatory") === "on",
          notice: form.get("notice") || null
        }});
        toast("Política de actualizaciones guardada.", "ok");
        refreshSection();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; btn.disabled = false; btn.textContent = "Guardar política"; }
    });
    $$("[data-version-toggle]", view).forEach((btn) => btn.addEventListener("click", async () => {
      const version = btn.dataset.versionToggle;
      const blocked = btn.dataset.blocked === "true";
      try {
        await api("/api/v1/updates/block", { method: "POST", body: { version, blocked: !blocked, reason: blocked ? "Desbloqueo manual" : "Bloqueo manual" } });
        toast(blocked ? `Versión ${version} desbloqueada.` : `Versión ${version} bloqueada.`, "ok");
        refreshSection();
      } catch (err) { toast(err.message, "error"); }
    }));
    const publishForm = $("#publish-form", view);
    publishForm?.addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#publish-error", view); errEl.hidden = true;
      const form = new FormData(publishForm);
      const btn = $("#publish-submit", view); btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Publicando…';
      try {
        const res = await api("/api/v1/updates/publish", { method: "POST", body: {
          tag: form.get("tag"), name: form.get("name") || null, changelog: form.get("changelog") || null,
          prerelease: form.get("prerelease") === "true"
        }});
        toast(`Release ${res.tag} publicada en GitHub.`, "ok");
        refreshSection();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; btn.disabled = false; btn.textContent = "Publicar release"; }
    });
    const wlForm = $("#whitelist-form", view);
    wlForm?.addEventListener("submit", async (event) => {
      event.preventDefault();
      const form = new FormData(wlForm);
      try {
        await api("/api/v1/owner/github/whitelist", { method: "POST", body: { url: form.get("url"), note: form.get("note") || null } });
        toast("Repositorio añadido a la whitelist.", "ok");
        refreshSection();
      } catch (err) { toast(err.message, "error"); }
    });
    $$("[data-whitelist-remove]", view).forEach((btn) => btn.addEventListener("click", () => confirmModal({
      title: "Quitar de la whitelist",
      message: `Se dejará de permitir el repositorio <code>${esc(btn.dataset.whitelistRemove)}</code> en el gateway de actualizaciones.`,
      confirmLabel: "Quitar",
      onConfirm: async () => {
        await api(`/api/v1/owner/github/whitelist?url=${encodeURIComponent("https://github.com/" + btn.dataset.whitelistRemove)}`, { method: "DELETE" });
        toast("Repositorio eliminado de la whitelist.", "ok");
        refreshSection();
      }
    })));
  }

  // --- Optimizations ---------------------------------------------------------------------------
  const optFilters = () => (state.filters.optimizations ||= { search: "", status: "", category: "", risk: "", page: 1 });
  function openOptimizationModal(item = null) {
    const editing = !!item;
    const value = (key, fallback = "") => esc(item ? (item[key] ?? "") : fallback);
    openFormModal({
      title: editing ? `Editar optimización · ${item.name}` : "Nueva optimización",
      size: "wide",
      fieldsHtml: `
        ${editing ? "" : `<div class="field"><label for="opt-id">ID (opcional, se genera del nombre)</label><input id="opt-id" name="id" maxlength="64" pattern="[A-Za-z0-9._-]{3,64}" placeholder="mi-optimizacion"></div>`}
        <div class="form-grid">
          <div class="field"><label for="opt-name">Nombre</label><input id="opt-name" name="name" required maxlength="120" value="${value("name")}"></div>
          <div class="field"><label for="opt-cat">Categoría</label><input id="opt-cat" name="category" required maxlength="60" value="${value("category")}"></div>
          <div class="field"><label for="opt-risk">Riesgo</label><select id="opt-risk" name="risk">${["low","medium","high"].map((v) => `<option value="${v}" ${(item?.risk || "low") === v ? "selected" : ""}>${v}</option>`).join("")}</select></div>
          <div class="field"><label for="opt-status">Estado</label><select id="opt-status" name="status">${["active","beta","retired","disabled"].map((v) => `<option value="${v}" ${(item?.status || "active") === v ? "selected" : ""}>${v}</option>`).join("")}</select></div>
          <div class="field"><label for="opt-compat">Compatibilidad</label><input id="opt-compat" name="compatibility" maxlength="200" value="${value("compatibility", "Windows 10/11")}"></div>
          <div class="field"><label for="opt-version">Versión</label><input id="opt-version" name="version" maxlength="20" value="${value("version", "1.0")}"></div>
        </div>
        <div class="field"><label for="opt-desc">Descripción</label><textarea id="opt-desc" name="description" rows="2" maxlength="1000">${value("description")}</textarea></div>
        <div class="field"><label for="opt-req">Requisitos</label><textarea id="opt-req" name="requirements" rows="2" maxlength="1000">${value("requirements")}</textarea></div>
        <div class="field"><label for="opt-apply">Método de aplicación</label><textarea id="opt-apply" name="applyMethod" rows="2" maxlength="1000">${value("applyMethod")}</textarea></div>
        <div class="field"><label for="opt-restore">Método de restauración</label><textarea id="opt-restore" name="restoreMethod" rows="2" maxlength="1000">${value("restoreMethod")}</textarea></div>`,
      submitLabel: editing ? "Guardar cambios" : "Registrar optimización",
      onSubmit: async (form) => {
        const body = {
          id: editing ? undefined : (form.get("id") || null),
          name: form.get("name"), description: form.get("description"),
          category: form.get("category"), compatibility: form.get("compatibility"),
          risk: form.get("risk"), status: form.get("status"), version: form.get("version"),
          requirements: form.get("requirements") || null, applyMethod: form.get("applyMethod") || null,
          restoreMethod: form.get("restoreMethod") || null
        };
        if (editing) await api(`/api/v1/optimizations/${encodeURIComponent(item.id)}`, { method: "PUT", body });
        else await api("/api/v1/optimizations", { method: "POST", body });
        toast(editing ? "Optimización actualizada." : "Optimización registrada.", "ok");
        refreshSection();
      }
    });
  }
  async function renderOptimizations(view) {
    const filters = optFilters();
    const params = new URLSearchParams({ page: String(filters.page), pageSize: "50" });
    ["search", "status", "category", "risk"].forEach((key) => { if (filters[key]) params.set(key, filters[key]); });
    const data = await api(`/api/v1/optimizations?${params.toString()}`);
    const canManage = state.owner || state.permissions.includes("optimizations.manage");
    const rows = (data.items || []).map((item) => `<tr>
      <td><strong>${esc(item.name)}</strong><div class="muted mono">${esc(item.id)}</div></td>
      <td>${esc(item.category)}</td>
      <td>${badge(item.risk)}</td>
      <td>${badge(item.status)}</td>
      <td>${esc(truncate(item.compatibility || "—", 24))}</td>
      <td>${fmtNumber(item.usageCount)}<div class="muted">${item.successCount} ok · ${item.errorCount} err · ${item.rollbackCount} rollback</div></td>
      <td class="nowrap">${esc(fmtDate(item.updatedAt || item.createdUtc))}</td>
      <td>${canManage ? `<div class="actions"><button class="btn btn-xs" data-opt-edit="${esc(item.id)}">Editar</button><button class="btn btn-xs" data-opt-status="${esc(item.id)}">Estado</button></div>` : ""}</td>
    </tr>`).join("");
    const pages = Math.max(1, Math.ceil((data.total || 0) / data.pageSize));
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Optimizaciones</h1><p>Registro de optimizaciones con estado (active/beta/retired/disabled) y estadísticas de uso reales reportadas por los clientes.</p></div>
        <div class="page-actions">${canManage ? `<button class="btn btn-sm btn-primary" id="opt-new">Nueva optimización</button>` : ""}<button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="card">
        <div class="toolbar">
          <input type="search" id="opt-search" class="grow-input" placeholder="Buscar por nombre, id, descripción o categoría…" value="${esc(filters.search)}" maxlength="80">
          <select id="opt-status-filter"><option value="">Todos los estados</option>${["active","beta","retired","disabled"].map((v) => `<option value="${v}" ${filters.status === v ? "selected" : ""}>${v}</option>`).join("")}</select>
          <select id="opt-cat-filter"><option value="">Todas las categorías</option>${(data.categories || []).map((c) => `<option value="${esc(c)}" ${filters.category === c ? "selected" : ""}>${esc(c)}</option>`).join("")}</select>
          <select id="opt-risk-filter"><option value="">Todo riesgo</option>${["low","medium","high"].map((v) => `<option value="${v}" ${filters.risk === v ? "selected" : ""}>${v}</option>`).join("")}</select>
          <button class="btn btn-sm btn-primary" id="opt-filter">Filtrar</button>
        </div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Optimización</th><th>Categoría</th><th>Riesgo</th><th>Estado</th><th>Compatibilidad</th><th>Uso</th><th>Actualizado</th><th></th></tr></thead><tbody>${rows || emptyRow(8, "Sin optimizaciones registradas. Crea la primera o las reportará el catálogo del cliente.")}</tbody></table></div>
        <div class="pagination"><span>Página ${data.page} de ${pages} · ${fmtNumber(data.total)} registros</span><div class="row gap-6"><button class="btn btn-xs" id="opt-prev" ${data.page <= 1 ? "disabled" : ""}>Anterior</button><button class="btn btn-xs" id="opt-next" ${data.page >= pages ? "disabled" : ""}>Siguiente</button></div></div>
      </div>`;
    const apply = () => {
      filters.search = $("#opt-search", view).value.trim(); filters.status = $("#opt-status-filter", view).value;
      filters.category = $("#opt-cat-filter", view).value; filters.risk = $("#opt-risk-filter", view).value; filters.page = 1; refreshSection();
    };
    $("#opt-filter", view).addEventListener("click", apply);
    $("#opt-search", view).addEventListener("keydown", (e) => { if (e.key === "Enter") apply(); });
    $("#opt-prev", view).addEventListener("click", () => { filters.page = Math.max(1, filters.page - 1); refreshSection(); });
    $("#opt-next", view).addEventListener("click", () => { filters.page += 1; refreshSection(); });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#opt-new", view)?.addEventListener("click", () => openOptimizationModal(null));
    $$("[data-opt-edit]", view).forEach((btn) => btn.addEventListener("click", () => {
      const item = data.items.find((x) => x.id === btn.dataset.optEdit);
      if (item) openOptimizationModal(item);
    }));
    $$("[data-opt-status]", view).forEach((btn) => btn.addEventListener("click", () => {
      const item = data.items.find((x) => x.id === btn.dataset.optStatus);
      if (!item) return;
      openFormModal({
        title: `Estado de ${item.name}`,
        fieldsHtml: `<div class="field"><label for="opt-st">Nuevo estado</label><select id="opt-st" name="status">${["active","beta","retired","disabled"].map((v) => `<option value="${v}" ${item.status === v ? "selected" : ""}>${v}</option>`).join("")}</select></div>
          <div class="field"><label for="opt-reason">Motivo</label><input id="opt-reason" name="reason" maxlength="300"></div>
          <div class="callout info">Los estados <code>retired</code>/<code>disabled</code> se incluyen en <code>disabledIds</code> que el cliente usa para desactivar tweaks.</div>`,
        submitLabel: "Actualizar estado",
        onSubmit: async (form) => {
          await api(`/api/v1/optimizations/${encodeURIComponent(item.id)}/status`, { method: "POST", body: { status: form.get("status"), reason: form.get("reason") || null } });
          toast("Estado actualizado.", "ok");
          refreshSection();
        }
      });
    }));
  }

  // --- Analytics -------------------------------------------------------------------------------
  const analyticsFilters = () => (state.filters.analytics ||= { range: "7d", from: "", to: "" });
  function analyticsParams(filters) {
    const params = new URLSearchParams({ range: filters.range });
    if (filters.range === "custom") {
      params.set("from", filters.from ? `${filters.from}T00:00:00Z` : "");
      params.set("to", filters.to ? `${filters.to}T23:59:59Z` : "");
    }
    return params;
  }
  async function renderAnalytics(view) {
    const filters = analyticsFilters();
    const params = analyticsParams(filters);
    const overview = await api(`/api/v1/analytics/overview?${params.toString()}`);
    const points = overview.series || [];
    const exportUrl = (format) => {
      const p = analyticsParams(filters); p.set("format", format);
      return `/api/v1/analytics/export?${p.toString()}`;
    };
    const optRows = (overview.optimizations || []).filter((o) => o.usage > 0).slice(0, 15).map((o) => `<tr><td>${esc(o.name)}<div class="muted mono">${esc(o.id)}</div></td><td>${esc(o.category)}</td><td>${fmtNumber(o.usage)}</td><td>${o.success}</td><td>${o.errors}</td><td>${o.rollbacks}</td><td>${badge(o.status)}</td></tr>`).join("");
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Analytics</h1><p>Métricas calculadas sobre la base de datos real y el tráfico HTTP del proceso. Exportables en CSV y PDF.</p></div>
        <div class="page-actions">
          <button class="btn btn-sm" id="an-csv">Exportar CSV</button>
          <button class="btn btn-sm" id="an-pdf">Exportar PDF</button>
          <button class="btn btn-sm" data-act="reload">Actualizar</button>
        </div>
      </div>
      <div class="toolbar">
        <select id="an-range" aria-label="Rango">
          ${[["24h","Últimas 24 horas"],["7d","Últimos 7 días"],["30d","Últimos 30 días"],["90d","Últimos 90 días"],["12m","Últimos 12 meses"],["custom","Personalizado"]].map(([value, label]) => `<option value="${value}" ${filters.range === value ? "selected" : ""}>${label}</option>`).join("")}
        </select>
        <div id="an-custom" class="row gap-6" ${filters.range === "custom" ? "" : "hidden"}>
          <input type="date" id="an-from" value="${esc(filters.from)}" aria-label="Desde">
          <input type="date" id="an-to" value="${esc(filters.to)}" aria-label="Hasta">
        </div>
        <button class="btn btn-sm btn-primary" id="an-apply">Aplicar</button>
        <span class="muted">Rango: ${esc(overview.fromUtc)} → ${esc(overview.toUtc)} · generado ${esc(fmtDate(overview.generatedUtc))}</span>
      </div>
      <div class="kpi-grid mb-16">
        <div class="kpi accent"><span class="kpi-label">Usuarios</span><span class="kpi-value">${fmtNumber(overview.totals.users)}</span><span class="kpi-sub">${fmtNumber(overview.totals.usersNew)} nuevo(s) en el rango · ${overview.totals.activeStaff} staff</span></div>
        <div class="kpi good"><span class="kpi-label">Licencias activas</span><span class="kpi-value">${fmtNumber(overview.licenses.active)}</span><span class="kpi-sub">${fmtNumber(overview.licenses.total)} totales · ${overview.licenses.available} disponibles</span></div>
        <div class="kpi"><span class="kpi-label">Sesiones / dispositivos</span><span class="kpi-value">${fmtNumber(overview.totals.sessionsActive)}</span><span class="kpi-sub">${fmtNumber(overview.totals.devices)} dispositivo(s) · ${overview.totals.sessionsActive} sesión(es)</span></div>
        <div class="kpi"><span class="kpi-label">Registros / activaciones</span><span class="kpi-value">${fmtNumber(overview.totals.registrationsInRange)}</span><span class="kpi-sub">${overview.totals.activationsInRange} activación(es) en el rango</span></div>
        <div class="kpi"><span class="kpi-label">Duración media licencia</span><span class="kpi-value">${overview.licenses.averageDurationDays} d</span><span class="kpi-sub">${overview.licenses.averageDevicesPerLicense} dispositivo(s) por licencia</span></div>
        <div class="kpi ${overview.security.openIncidents ? "warn" : "good"}"><span class="kpi-label">Incidentes abiertos</span><span class="kpi-value">${fmtNumber(overview.security.openIncidents)}</span><span class="kpi-sub">${overview.security.failedLoginsInRange} login(s) fallido(s) · ${overview.security.lockedAccounts} bloqueada(s)</span></div>
      </div>
      <div class="grid-2 mb-16">
        <div class="card"><div class="card-head"><div><h2>Actividad</h2><p>Logins, usuarios nuevos y dispositivos activos por ${overview.bucketKind === "hour" ? "hora" : "día"}.</p></div></div>
          ${lineChart(points, [ { key: "logins", label: "Logins", color: "#2f8bff" }, { key: "usersCreated", label: "Usuarios nuevos", color: "#2ecc8f" }, { key: "activeDevices", label: "Dispositivos activos", color: "#f0b429" } ])}</div>
        <div class="card"><div class="card-head"><div><h2>Licencias y seguridad</h2><p>Keys emitidas, revocaciones, expiraciones y logins fallidos.</p></div></div>
          ${lineChart(points, [ { key: "licensesIssued", label: "Keys emitidas", color: "#2f8bff" }, { key: "revocations", label: "Revocaciones", color: "#f0566b" }, { key: "expirations", label: "Expiraciones", color: "#f0b429" }, { key: "failedLogins", label: "Logins fallidos", color: "#9b7bff" } ])}</div>
      </div>
      <div class="grid-3 mb-16">
        <div class="card"><div class="card-head"><div><h2>Versiones de cliente</h2><p>Equipos por versión reportada.</p></div></div>${barChart(overview.versions, "Sin datos de versiones.")}</div>
        <div class="card"><div class="card-head"><div><h2>Estado de actualizaciones</h2><p>Historial en el rango.</p></div></div>${barChart(overview.updateStatuses, "Sin actualizaciones en el rango.")}</div>
        <div class="card"><div class="card-head"><div><h2>Incidentes por severidad</h2><p>Total acumulado en la base.</p></div></div>${barChart(overview.incidents, "Sin incidentes registrados.")}</div>
      </div>
      <div class="grid-2 mb-16">
        <div class="card"><div class="card-head"><div><h2>Optimizaciones más usadas</h2><p>Reportes reales de uso de clientes.</p></div></div>
          <div class="table-wrap"><table class="data"><thead><tr><th>Optimización</th><th>Categoría</th><th>Usos</th><th>OK</th><th>Err</th><th>Rollback</th><th>Estado</th></tr></thead><tbody>${optRows || emptyRow(7, "Sin uso reportado todavía.")}</tbody></table></div></div>
        <div class="card"><div class="card-head"><div><h2>Rendimiento de la API</h2><p>Medido en memoria desde el arranque del proceso.</p></div></div>
          <dl class="kv-list">
            <dt>Inicio</dt><dd>${esc(fmtDate(overview.api.startedUtc))}</dd>
            <dt>Uptime</dt><dd>${Math.floor((overview.api.uptimeSeconds || 0) / 3600)}h ${Math.floor(((overview.api.uptimeSeconds || 0) % 3600) / 60)}m</dd>
            <dt>Solicitudes totales</dt><dd>${fmtNumber(overview.api.totalRequests)}</dd>
            <dt>Errores 5xx</dt><dd>${fmtNumber(overview.api.serverErrors)}</dd>
            <dt>Latencia media / máxima</dt><dd>${overview.api.averageMs} ms / ${overview.api.maxMs} ms</dd>
            <dt>Solicitudes último minuto</dt><dd>${fmtNumber(overview.api.requestsLastMinute)} <span class="muted">(5 min: ${fmtNumber(overview.api.requestsLast5Minutes)}, pico/min: ${fmtNumber(overview.api.peakPerMinute)})</span></dd>
          </dl>
          <hr class="divider">
          <span class="field-label">Eventos auditados más frecuentes</span>
          <div class="mt-8">${barChart(overview.topEvents, "Sin eventos en el rango.")}</div>
        </div>
      </div>
      <div class="card"><div class="card-head"><div><h2>Serie temporal completa</h2><p>Datos exactos usados en las gráficas.</p></div></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Periodo</th><th>Usuarios nuevos</th><th>Logins</th><th>Fallidos</th><th>Dispositivos activos</th><th>Keys emitidas</th><th>Revocaciones</th><th>Expiraciones</th></tr></thead><tbody>${points.map((p) => `<tr><td>${esc(p.label)}</td><td>${p.usersCreated}</td><td>${p.logins}</td><td>${p.failedLogins}</td><td>${p.activeDevices}</td><td>${p.licensesIssued}</td><td>${p.revocations}</td><td>${p.expirations}</td></tr>`).join("") || emptyRow(8)}</tbody></table></div>
      </div>`;

    const rangeSelect = $("#an-range", view);
    rangeSelect.addEventListener("change", () => { $("#an-custom", view).hidden = rangeSelect.value !== "custom"; });
    $("#an-apply", view).addEventListener("click", () => {
      filters.range = rangeSelect.value; filters.from = $("#an-from", view)?.value || ""; filters.to = $("#an-to", view)?.value || "";
      refreshSection();
    });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#an-csv", view).addEventListener("click", () => downloadFile(exportUrl("csv"), "cloudmodz-analitica.csv").catch((err) => toast(err.message, "error")));
    $("#an-pdf", view).addEventListener("click", () => downloadFile(exportUrl("pdf"), "cloudmodz-analitica.pdf").catch((err) => toast(err.message, "error")));
  }

  // --- Notifications ---------------------------------------------------------------------------
  const notifFilters = () => (state.filters.notifications ||= { search: "", status: "" });
  function openNotificationModal(item = null) {
    const editing = !!item;
    const val = (key, fallback = "") => esc(item ? (item[key] ?? "") : fallback);
    const { body } = openFormModal({
      title: editing ? `Editar notificación · ${item.title}` : "Nueva notificación",
      size: "wide",
      fieldsHtml: `
        <div class="field"><label for="nt-title">Título</label><input id="nt-title" name="title" required maxlength="120" value="${val("title")}"></div>
        <div class="field"><label for="nt-body">Mensaje</label><textarea id="nt-body" name="body" required maxlength="2000" rows="3">${val("body")}</textarea></div>
        <div class="form-grid">
          <div class="field"><label for="nt-priority">Prioridad</label><select id="nt-priority" name="priority">${["info","warning","critical"].map((v) => `<option value="${v}" ${(item?.priority || "info") === v ? "selected" : ""}>${v}</option>`).join("")}</select></div>
          <div class="field"><label for="nt-audience">Audiencia</label><select id="nt-audience" name="audience"><option value="all" ${(item?.audience || "all") === "all" ? "selected" : ""}>Todos los clientes</option><option value="user" ${item?.audience === "user" ? "selected" : ""}>Un usuario concreto</option></select></div>
          <div class="field" id="nt-target-wrap" ${item?.audience === "user" ? "" : "hidden"}><label for="nt-target">User ID</label><input id="nt-target" name="targetUserId" maxlength="60" value="${val("targetUserId")}" placeholder="ID del usuario"></div>
          <div class="field"><label for="nt-status">Estado</label><select id="nt-status" name="status">${["draft","active","expired"].map((v) => `<option value="${v}" ${(item?.status || "draft") === v ? "selected" : ""}>${v}</option>`).join("")}</select></div>
          <div class="field"><label for="nt-publish">Publicar desde (opcional)</label><input id="nt-publish" name="publishUtc" type="datetime-local" value="${toLocalInput(item?.publishUtc)}"></div>
          <div class="field"><label for="nt-expires">Expira (opcional)</label><input id="nt-expires" name="expiresUtc" type="datetime-local" value="${toLocalInput(item?.expiresUtc)}"></div>
        </div>
        <label class="checkbox-row"><input type="checkbox" name="publishNow" value="true"><span><strong>Publicar inmediatamente</strong><small>Ignora el estado/borrador y la fecha de publicación</small></span></label>`,
      submitLabel: editing ? "Guardar cambios" : "Crear notificación",
      onSubmit: async (form) => {
        const payload = {
          title: form.get("title"), body: form.get("body"), priority: form.get("priority"),
          audience: form.get("audience"), targetUserId: form.get("audience") === "user" ? (form.get("targetUserId") || null) : null,
          status: form.get("status"), publishNow: form.get("publishNow") === "true",
          publishUtc: toIsoFromLocal(form.get("publishUtc")), expiresUtc: toIsoFromLocal(form.get("expiresUtc"))
        };
        if (editing) await api(`/api/v1/notifications/${encodeURIComponent(item.id)}`, { method: "PUT", body: payload });
        else await api("/api/v1/notifications", { method: "POST", body: payload });
        toast(editing ? "Notificación actualizada." : "Notificación creada.", "ok");
        refreshSection();
      }
    });
    const audience = $("#nt-audience", body);
    audience.addEventListener("change", () => { $("#nt-target-wrap", body).hidden = audience.value !== "user"; });
  }
  async function renderNotifications(view) {
    const filters = notifFilters();
    const params = new URLSearchParams();
    if (filters.search) params.set("search", filters.search);
    if (filters.status) params.set("status", filters.status);
    const data = await api(`/api/v1/notifications?${params.toString()}`);
    const rows = (data.items || []).map((item) => `<tr>
      <td><strong>${esc(item.title)}</strong><div class="muted">${esc(truncate(item.body, 90))}</div></td>
      <td>${badge(item.priority)}</td>
      <td>${item.audience === "user" ? `Usuario <span class="mono">${esc(item.targetUserId || "—")}</span>` : "Todos"}</td>
      <td>${badge(item.status)}</td>
      <td class="nowrap">${esc(fmtDate(item.publishUtc))}<div class="muted">${item.expiresUtc ? "expira " + esc(fmtDate(item.expiresUtc)) : "sin caducidad"}</div></td>
      <td>${esc(item.createdBy || "—")}<div class="muted">${esc(fmtDate(item.createdUtc))}</div></td>
      <td><div class="actions">
        <button class="btn btn-xs" data-nt-edit="${esc(item.id)}">Editar</button>
        ${item.status !== "active" ? `<button class="btn btn-xs btn-ok" data-nt-publish="${esc(item.id)}">Publicar ahora</button>` : ""}
        <button class="btn btn-xs btn-danger" data-nt-delete="${esc(item.id)}">Eliminar</button>
      </div></td>
    </tr>`).join("");
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Notificaciones</h1><p>Centro de avisos para los clientes (se entregan en la validación del cliente y se muestran en el panel). El envío a clientes requiere que el módulo de notificaciones esté activo.</p></div>
        <div class="page-actions"><button class="btn btn-sm btn-primary" id="nt-new">Nueva notificación</button><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="card">
        <div class="toolbar">
          <input type="search" id="nt-search" class="grow-input" placeholder="Buscar por título o mensaje…" value="${esc(filters.search)}" maxlength="80">
          <select id="nt-status-filter"><option value="">Todos los estados</option>${["draft","active","expired"].map((v) => `<option value="${v}" ${filters.status === v ? "selected" : ""}>${v}</option>`).join("")}</select>
          <button class="btn btn-sm btn-primary" id="nt-filter">Filtrar</button>
        </div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Título / mensaje</th><th>Prioridad</th><th>Audiencia</th><th>Estado</th><th>Publicación</th><th>Creada por</th><th>Acciones</th></tr></thead><tbody>${rows || emptyRow(7, "Sin notificaciones.")}</tbody></table></div>
      </div>`;
    const apply = () => { filters.search = $("#nt-search", view).value.trim(); filters.status = $("#nt-status-filter", view).value; refreshSection(); };
    $("#nt-filter", view).addEventListener("click", apply);
    $("#nt-search", view).addEventListener("keydown", (e) => { if (e.key === "Enter") apply(); });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#nt-new", view).addEventListener("click", () => openNotificationModal(null));
    $$("[data-nt-edit]", view).forEach((btn) => btn.addEventListener("click", () => {
      const item = data.items.find((x) => x.id === btn.dataset.ntEdit);
      if (item) openNotificationModal(item);
    }));
    $$("[data-nt-publish]", view).forEach((btn) => btn.addEventListener("click", async () => {
      const item = data.items.find((x) => x.id === btn.dataset.ntPublish);
      if (!item) return;
      try {
        await api(`/api/v1/notifications/${encodeURIComponent(item.id)}`, { method: "PUT", body: {
          title: item.title, body: item.body, priority: item.priority, audience: item.audience, targetUserId: item.targetUserId,
          status: "active", publishNow: true, publishUtc: item.publishUtc, expiresUtc: item.expiresUtc
        }});
        toast("Notificación publicada.", "ok");
        refreshSection();
      } catch (err) { toast(err.message, "error"); }
    }));
    $$("[data-nt-delete]", view).forEach((btn) => btn.addEventListener("click", () => confirmModal({
      title: "Eliminar notificación",
      message: "La notificación dejará de mostrarse a los clientes.",
      confirmLabel: "Eliminar",
      onConfirm: async () => { await api(`/api/v1/notifications/${encodeURIComponent(btn.dataset.ntDelete)}`, { method: "DELETE" }); toast("Notificación eliminada.", "ok"); refreshSection(); }
    })));
  }

  // --- System Control --------------------------------------------------------------------------
  async function renderSystem(view) {
    const system = await api("/api/v1/system");
    state.systemCache = system;
    const st = system.state;
    const components = (system.components || []).map((comp) => {
      const cls = comp.status === "online" ? "online" : ["degraded", "warning", "maintenance"].includes(comp.status) ? "degraded" : ["emergency", "critical", "offline", "bad"].includes(comp.status) ? "emergency" : "disabled";
      return `<div class="component-row"><span class="component-dot ${cls}"></span><div class="component-info"><strong>${esc(comp.name)}</strong><small>${esc(comp.detail)}</small></div><span class="component-state">${esc(comp.status)}</span></div>`;
    }).join("");
    const statsRows = Object.entries(system.stats).map(([key, value]) => `<dt>${esc(key)}</dt><dd>${fmtNumber(value)}</dd>`).join("");
    view.innerHTML = `
      <div class="page-head">
        <div><h1>System Control <span class="owner-only-tag">Owner</span></h1><p>Kill switch de emergencia, mantenimiento, módulos, mantenimiento general de la base y estado real de los componentes.</p></div>
        <div class="page-actions"><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="grid-2 mb-16">
        <div class="card ${st.emergency.active ? "danger-card" : ""}">
          <div class="card-head"><div><h2>Kill switch de emergencia</h2><p>Solo owner · doble autenticación (contraseña) + motivo obligatorio.</p></div>${st.emergency.active ? '<span class="badge emergency">ACTIVO</span>' : '<span class="badge ok">Inactivo</span>'}</div>
          ${st.emergency.active ? `<div class="callout danger mb-8"><strong>Activado:</strong> ${esc(st.emergency.reason)}<br><em>${esc(st.emergency.activatedBy)} · ${esc(fmtDate(st.emergency.activatedUtc))}</em></div>` : ""}
          <div class="callout mb-8">Al activarlo: se bloquean registro, login, activación, validación de clientes, actualizaciones y operaciones de staff; se revocan las sesiones de cliente. El owner conserva acceso y recuperación.</div>
          <form id="emergency-form" class="form-stack" novalidate>
            <div class="field"><label for="em-pass">Contraseña del owner</label><div class="input-with-icon"><input id="em-pass" name="password" type="password" required autocomplete="current-password"><button type="button" class="icon-btn eye-btn" data-toggle-password="em-pass" aria-label="Mostrar contraseña"></button></div></div>
            <div class="field"><label for="em-reason">Motivo (mín. 8 caracteres)</label><input id="em-reason" name="reason" required minlength="8" maxlength="500" placeholder="Describe la emergencia"></div>
            <div class="row"><button class="btn ${st.emergency.active ? "btn-ok" : "btn-danger"}" type="submit" id="em-submit">${st.emergency.active ? "Desactivar kill switch" : "Activar kill switch"}</button></div>
            <p class="form-error" id="em-error" hidden></p>
          </form>
        </div>
        <div class="card">
          <div class="card-head"><div><h2>Modo mantenimiento</h2><p>Bloquea nuevas activaciones/registros y permite avisar a los clientes.</p></div>${st.maintenance.enabled ? '<span class="badge maintenance">Activo</span>' : '<span class="badge ok">Inactivo</span>'}</div>
          <form id="maintenance-form" class="form-stack" novalidate>
            <label class="checkbox-row"><input type="checkbox" name="enabled" ${st.maintenance.enabled ? "checked" : ""}><span><strong>Activar mantenimiento</strong><small>Los endpoints de cliente responden 503 MAINTENANCE según la configuración</small></span></label>
            <div class="field"><label for="mt-message">Mensaje para clientes</label><textarea id="mt-message" name="message" rows="2" maxlength="500">${esc(st.maintenance.message || "")}</textarea></div>
            <div class="field"><label for="mt-ends">Fin estimado (opcional)</label><input id="mt-ends" name="endsUtc" type="datetime-local" value="${toLocalInput(st.maintenance.endsUtc)}"></div>
            <label class="checkbox-row"><input type="checkbox" name="blockNewActivations" ${st.maintenance.blockNewActivations ? "checked" : ""}><span>Bloquear nuevos registros, logins y activaciones</span></label>
            <label class="checkbox-row"><input type="checkbox" name="allowExistingSessions" ${st.maintenance.allowExistingSessions ? "checked" : ""}><span>Permitir validación de sesiones existentes</span></label>
            <div class="row"><button class="btn btn-primary" type="submit">Guardar mantenimiento</button></div>
            <p class="form-error" id="mt-error" hidden></p>
          </form>
        </div>
      </div>
      <div class="grid-2 mb-16">
        <div class="card">
          <div class="card-head"><div><h2>Módulos del servicio</h2><p>Activa o desactiva funciones de extremo a extremo.</p></div></div>
          <form id="modules-form" class="form-stack" novalidate>
            ${[["registrationsEnabled","Registros","Permite crear cuentas nuevas con key"],["clientLoginEnabled","Login de clientes","Permite iniciar sesión en el cliente"],["updatesEnabled","Actualizaciones","Gateway de GitHub, descargas y avisos"],["optimizationsEnabled","Optimizaciones","Catálogo y reporte de uso"],["notificationsEnabled","Notificaciones","Envío de avisos activos al cliente"]].map(([key, label, help]) => `<label class="checkbox-row"><input type="checkbox" name="${key}" ${st.modules[key] ? "checked" : ""}><span><strong>${label}</strong><small>${help}</small></span></label>`).join("")}
            <div class="row"><button class="btn btn-primary" type="submit">Guardar módulos</button></div>
            <p class="form-error" id="mod-error" hidden></p>
          </form>
        </div>
        <div class="card">
          <div class="card-head"><div><h2>Mantenimiento general de la base</h2><p>Purga datos vencidos, caduca licencias y compacta SQLite.</p></div></div>
          <div class="callout mb-8">Políticas actuales: auditoría ${st.security.auditRetentionDays} días · heartbeats ${st.security.heartbeatRetentionDays} días · sesión ${st.security.sessionDays} días. La marca de cambio de contraseña del owner nunca se purga.</div>
          <form id="run-maintenance-form" class="form-stack" novalidate>
            <div class="field"><label for="run-reason">Motivo (opcional)</label><input id="run-reason" name="reason" maxlength="300"></div>
            <div class="row"><button class="btn btn-primary" type="submit" id="run-maint-btn">Ejecutar mantenimiento</button></div>
            <p class="form-error" id="run-error" hidden></p>
          </form>
          <div id="run-result"></div>
        </div>
      </div>
      <div class="grid-main-side">
        <div class="card"><div class="card-head"><div><h2>Componentes</h2><p>Comprobaciones calculadas en cada petición.</p></div></div><div class="component-list">${components}</div></div>
        <div class="card"><div class="card-head"><div><h2>Datos del servidor</h2><p>v${esc(system.version)} · esquema v${system.schemaVersion} · ${fmtBytes(system.databaseBytes)}</p></div></div>
          <dl class="kv-list">${statsRows}</dl>
        </div>
      </div>`;

    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#emergency-form", view).addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#em-error", view); errEl.hidden = true;
      const form = new FormData(event.currentTarget);
      const activate = !st.emergency.active;
      const btn = $("#em-submit", view); btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Procesando…';
      try {
        await api(`/api/v1/emergency/${activate ? "activate" : "deactivate"}`, { method: "POST", body: { password: form.get("password"), reason: form.get("reason") } });
        toast(activate ? "Kill switch activado. Sesiones de cliente revocadas." : "Kill switch desactivado.", activate ? "warn" : "ok");
        refreshSection();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; btn.disabled = false; btn.textContent = activate ? "Activar kill switch" : "Desactivar kill switch"; }
    });
    $("#maintenance-form", view).addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#mt-error", view); errEl.hidden = true;
      const form = new FormData(event.currentTarget);
      try {
        await api("/api/v1/system/maintenance", { method: "POST", body: {
          enabled: form.get("enabled") === "on", message: form.get("message") || null,
          endsUtc: toIsoFromLocal(form.get("endsUtc")),
          blockNewActivations: form.get("blockNewActivations") === "on",
          allowExistingSessions: form.get("allowExistingSessions") === "on"
        }});
        toast("Modo mantenimiento actualizado.", "ok");
        refreshSection();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
    $("#modules-form", view).addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#mod-error", view); errEl.hidden = true;
      const form = new FormData(event.currentTarget);
      try {
        await api("/api/v1/system/modules", { method: "POST", body: {
          registrationsEnabled: form.get("registrationsEnabled") === "on", clientLoginEnabled: form.get("clientLoginEnabled") === "on",
          updatesEnabled: form.get("updatesEnabled") === "on", optimizationsEnabled: form.get("optimizationsEnabled") === "on",
          notificationsEnabled: form.get("notificationsEnabled") === "on"
        }});
        toast("Módulos actualizados.", "ok");
        refreshSection();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
    $("#run-maintenance-form", view).addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#run-error", view); errEl.hidden = true;
      const form = new FormData(event.currentTarget);
      const btn = $("#run-maint-btn", view); btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Ejecutando…';
      try {
        const res = await api("/api/v1/maintenance/run", { method: "POST", body: { reason: form.get("reason") || null } });
        $("#run-result", view).innerHTML = `<div class="callout ok mt-8">Mantenimiento completado: ${res.expiredLicenses} licencia(s) expirada(s), ${res.sessionsPurged} sesión(es), ${res.heartbeatsPurged} heartbeats, ${res.updateHistoryPurged} historial, ${res.auditPurged} auditoría. ${fmtBytes(res.bytesBefore)} → ${fmtBytes(res.bytesAfter)} (${fmtBytes(res.bytesReclaimed)} recuperados).</div>`;
        toast("Mantenimiento completado.", "ok");
        btn.disabled = false; btn.textContent = "Ejecutar mantenimiento";
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; btn.disabled = false; btn.textContent = "Ejecutar mantenimiento"; }
    });
  }

  // --- Logs & Audit ----------------------------------------------------------------------------
  const logsFilters = () => (state.filters.logs ||= { search: "", category: "", action: "", actor: "", result: "", from: "", to: "", page: 1, pageSize: 50 });
  async function renderLogs(view) {
    const filters = logsFilters();
    const params = new URLSearchParams({ page: String(filters.page), pageSize: String(filters.pageSize) });
    ["search", "category", "action", "actor", "result"].forEach((key) => { if (filters[key]) params.set(key, filters[key]); });
    if (filters.from) params.set("from", `${filters.from}T00:00:00Z`);
    if (filters.to) params.set("to", `${filters.to}T23:59:59Z`);
    const data = await api(`/api/v1/audit?${params.toString()}`);
    const pages = Math.max(1, Math.ceil((data.total || 0) / data.pageSize));
    const rows = (data.items || []).map((entry, index) => {
      const detail = `<tr class="expand-row" data-expand="${index}" hidden><td colspan="10">
        <div class="detail-grid">
          <div class="detail-item"><span class="k">Detalle</span><span class="v">${esc(entry.detail || "—")}</span></div>
          <div class="detail-item"><span class="k">Objetivo</span><span class="v mono">${esc(entry.target || "—")}</span></div>
          <div class="detail-item"><span class="k">IP</span><span class="v mono">${esc(entry.ip || "—")}</span></div>
          <div class="detail-item"><span class="k">Request ID</span><span class="v mono">${esc(entry.requestId || "—")}</span></div>
          <div class="detail-item"><span class="k">Valor anterior</span><span class="v"><pre class="json-view">${esc(entry.oldValue || "—")}</pre></span></div>
          <div class="detail-item"><span class="k">Valor nuevo</span><span class="v"><pre class="json-view">${esc(entry.newValue || "—")}</pre></span></div>
          <div class="detail-item"><span class="k">Motivo</span><span class="v">${esc(entry.reason || "—")}</span></div>
          <div class="detail-item"><span class="k">Resultado</span><span class="v">${esc(entry.result || "—")}</span></div>
        </div>
      </td></tr>`;
      return `<tr data-log-row="${index}">
        <td class="nowrap">${esc(fmtDate(entry.createdUtc))}</td>
        <td>${esc(entry.actor || "—")}<div class="muted">${escapeRole(entry.role)}</div></td>
        <td>${badge(entry.category || "server", "no-dot")}</td>
        <td class="mono">${esc(entry.action)}</td>
        <td>${esc(truncate(entry.target || "—", 26))}</td>
        <td>${entry.result ? badge(entry.result, "no-dot") : "—"}</td>
        <td class="mono">${esc(entry.ip || "—")}</td>
        <td>${esc(truncate(entry.detail || "—", 46))}</td>
        <td><button class="btn btn-xs" data-log-toggle="${index}">Detalles</button></td>
      </tr>${detail}`;
    }).join("");
    function escapeRole(role) { return role === "owner" ? '<span class="badge owner no-dot">owner</span>' : role === "staff" ? '<span class="badge staff no-dot">staff</span>' : esc(role || ""); }
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Logs &amp; Audit</h1><p>Registro inmutable de acciones con categoría, rol, valores anterior/nuevo, resultado, motivo, IP enmascarada y requestId.</p></div>
        <div class="page-actions"><button class="btn btn-sm" id="log-export">Exportar CSV</button><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="card">
        <div class="toolbar">
          <input type="search" id="log-search" class="grow-input" placeholder="Buscar en detalle, actor, objetivo…" value="${esc(filters.search)}" maxlength="100">
          <select id="log-category"><option value="">Toda categoría</option>${(data.categories || []).map((c) => `<option value="${esc(c)}" ${filters.category === c ? "selected" : ""}>${esc(c)}</option>`).join("")}</select>
          <input type="text" id="log-action" placeholder="Acción exacta" value="${esc(filters.action)}" maxlength="60">
          <input type="text" id="log-actor" placeholder="Actor" value="${esc(filters.actor)}" maxlength="60">
          <select id="log-result"><option value="">Todo resultado</option>${["success","denied","failure","failed"].map((r) => `<option value="${r}" ${filters.result === r ? "selected" : ""}>${r}</option>`).join("")}</select>
        </div>
        <div class="toolbar">
          <label class="row gap-6"><span class="muted">Desde</span><input type="date" id="log-from" value="${esc(filters.from)}"></label>
          <label class="row gap-6"><span class="muted">Hasta</span><input type="date" id="log-to" value="${esc(filters.to)}"></label>
          <select id="log-pagesize" aria-label="Tamaño de página">${[25,50,100,250].map((n) => `<option value="${n}" ${filters.pageSize === n ? "selected" : ""}>${n} por página</option>`).join("")}</select>
          <button class="btn btn-sm btn-primary" id="log-filter">Filtrar</button>
          <button class="btn btn-sm btn-ghost" id="log-clear">Limpiar filtros</button>
          <span class="muted">${fmtNumber(data.total)} entrada(s)</span>
        </div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Fecha</th><th>Actor</th><th>Categoría</th><th>Acción</th><th>Objetivo</th><th>Resultado</th><th>IP</th><th>Detalle</th><th></th></tr></thead><tbody>${rows || emptyRow(9, "Sin entradas de auditoría con ese filtro.")}</tbody></table></div>
        <div class="pagination"><span>Página ${data.page} de ${pages} · ${fmtNumber(data.total)} resultados</span><div class="row gap-6"><button class="btn btn-xs" id="log-prev" ${data.page <= 1 ? "disabled" : ""}>Anterior</button><button class="btn btn-xs" id="log-next" ${data.page >= pages ? "disabled" : ""}>Siguiente</button></div></div>
      </div>`;
    const apply = () => {
      filters.search = $("#log-search", view).value.trim(); filters.category = $("#log-category", view).value;
      filters.action = $("#log-action", view).value.trim(); filters.actor = $("#log-actor", view).value.trim();
      filters.result = $("#log-result", view).value; filters.from = $("#log-from", view).value; filters.to = $("#log-to", view).value;
      filters.pageSize = Number($("#log-pagesize", view).value); filters.page = 1; refreshSection();
    };
    $("#log-filter", view).addEventListener("click", apply);
    $("#log-search", view).addEventListener("keydown", (e) => { if (e.key === "Enter") apply(); });
    $("#log-clear", view).addEventListener("click", () => { state.filters.logs = { search: "", category: "", action: "", actor: "", result: "", from: "", to: "", page: 1, pageSize: 50 }; refreshSection(); });
    $("#log-prev", view).addEventListener("click", () => { filters.page = Math.max(1, filters.page - 1); refreshSection(); });
    $("#log-next", view).addEventListener("click", () => { filters.page += 1; refreshSection(); });
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#log-export", view).addEventListener("click", () => {
      const p = new URLSearchParams();
      ["search", "category", "action", "actor", "result"].forEach((key) => { if (filters[key]) p.set(key, filters[key]); });
      if (filters.from) p.set("from", `${filters.from}T00:00:00Z`);
      if (filters.to) p.set("to", `${filters.to}T23:59:59Z`);
      downloadFile(`/api/v1/audit/export?${p.toString()}`, "cloudmodz-auditoria.csv").catch((err) => toast(err.message, "error"));
    });
    $$("[data-log-toggle]", view).forEach((btn) => btn.addEventListener("click", () => {
      const idx = btn.dataset.logToggle;
      const row = $(`tr[data-expand="${idx}"]`, view);
      if (row) row.hidden = !row.hidden;
    }));
  }

  // --- Backup & Restore ------------------------------------------------------------------------
  async function renderBackup(view) {
    const data = await api("/api/v1/backups");
    const rows = (data.items || []).map((item) => `<tr>
      <td><strong>${esc(item.fileName)}</strong><div class="muted mono">${esc(item.id)}</div></td>
      <td>${badge(item.kind, "no-dot")}</td>
      <td>${fmtBytes(item.sizeBytes)}</td>
      <td class="mono" title="${esc(item.sha256)}">${esc(item.sha256.slice(0, 20))}…</td>
      <td>${esc(item.createdBy || "—")}<div class="muted">${esc(fmtDate(item.createdUtc))}</div></td>
      <td><div class="actions"><button class="btn btn-xs" data-backup-download="${esc(item.id)}">Descargar</button><button class="btn btn-xs btn-danger" data-backup-delete="${esc(item.id)}">Eliminar</button></div></td>
    </tr>`).join("");
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Backup &amp; Restore <span class="owner-only-tag">Owner</span></h1><p>Copias cifradas AES-256-GCM con SHA-256 e integridad verificada. La restauración exige contraseña del owner, confirmación y crea una copia previa automática.</p></div>
        <div class="page-actions"><button class="btn btn-sm btn-primary" id="backup-create">Crear copia ahora</button><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="callout warn mb-16">${esc(data.encryption)}. En planes gratuitos como Render el disco del contenedor es efímero: descarga las copias que quieras conservar fuera del servidor. La restauración cierra las sesiones actuales.</div>
      <div class="card mb-16">
        <div class="card-head"><div><h2>Copias disponibles</h2><p>${(data.items || []).length} copia(s) · se conservan las 20 más recientes.</p></div></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>Archivo</th><th>Tipo</th><th>Tamaño</th><th>SHA-256</th><th>Creada</th><th>Acciones</th></tr></thead><tbody>${rows || emptyRow(6, "Aún no hay copias de seguridad.")}</tbody></table></div>
      </div>
      <div class="grid-2">
        <div class="card">
          <div class="card-head"><div><h2>Verificar copia subida</h2><p>Descifra y ejecuta PRAGMA integrity_check sin restaurar.</p></div></div>
          <form id="verify-form" class="form-stack" novalidate>
            <div class="field file-drop"><label for="verify-file">Archivo .cmzbak</label><input id="verify-file" name="file" type="file" accept=".cmzbak,.bak,.db" required></div>
            <div class="field"><label for="verify-pass">Contraseña del owner</label><div class="input-with-icon"><input id="verify-pass" name="password" type="password" required autocomplete="off"><button type="button" class="icon-btn eye-btn" data-toggle-password="verify-pass" aria-label="Mostrar contraseña"></button></div></div>
            <div class="row"><button class="btn btn-primary" type="submit">Verificar integridad</button></div>
            <div id="verify-result"></div>
            <p class="form-error" id="verify-error" hidden></p>
          </form>
        </div>
        <div class="card danger-card">
          <div class="card-head"><div><h2>Restaurar copia</h2><p>Sustituye la base actual por la copia cifrada validada.</p></div></div>
          <div class="callout danger mb-8">Se crea una copia previa del estado actual. Tras restaurar se reaplican migraciones y la sesión actual se invalida.</div>
          <form id="restore-form" class="form-stack" novalidate>
            <div class="field file-drop"><label for="restore-file">Archivo .cmzbak</label><input id="restore-file" name="file" type="file" accept=".cmzbak,.bak,.db" required></div>
            <div class="field"><label for="restore-pass">Contraseña del owner</label><div class="input-with-icon"><input id="restore-pass" name="password" type="password" required autocomplete="off"><button type="button" class="icon-btn eye-btn" data-toggle-password="restore-pass" aria-label="Mostrar contraseña"></button></div></div>
            <div class="field"><label for="restore-confirm">Escribe RESTAURAR para confirmar</label><input id="restore-confirm" name="confirmation" required autocomplete="off" placeholder="RESTAURAR"></div>
            <div class="row"><button class="btn btn-danger" type="submit">Restaurar base de datos</button></div>
            <p class="form-error" id="restore-error" hidden></p>
          </form>
        </div>
      </div>`;

    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#backup-create", view).addEventListener("click", async (event) => {
      const btn = event.currentTarget; btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Creando…';
      try { const res = await api("/api/v1/backups", { method: "POST" }); toast(`Copia creada: ${res.backup.fileName}`, "ok"); refreshSection(); }
      catch (err) { toast(err.message, "error"); btn.disabled = false; btn.textContent = "Crear copia ahora"; }
    });
    $$("[data-backup-download]", view).forEach((btn) => btn.addEventListener("click", () => downloadFile(`/api/v1/backups/${encodeURIComponent(btn.dataset.backupDownload)}/download`, "cloudmodz-backup.cmzbak").catch((err) => toast(err.message, "error"))));
    $$("[data-backup-delete]", view).forEach((btn) => btn.addEventListener("click", () => confirmModal({
      title: "Eliminar copia de seguridad",
      message: "El archivo cifrado se borrará del servidor de forma permanente.",
      confirmLabel: "Eliminar copia",
      onConfirm: async () => { await api(`/api/v1/backups/${encodeURIComponent(btn.dataset.backupDelete)}`, { method: "DELETE" }); toast("Copia eliminada.", "ok"); refreshSection(); }
    })));
    $("#verify-form", view).addEventListener("submit", async (event) => {
      event.preventDefault();
      const formEl = event.currentTarget;
      const errEl = $("#verify-error", view); errEl.hidden = true;
      const resultEl = $("#verify-result", view); resultEl.innerHTML = "";
      const fileInput = $("#verify-file", formEl);
      if (!fileInput.files || !fileInput.files[0]) { errEl.textContent = "Selecciona un archivo."; errEl.hidden = false; return; }
      const fd = new FormData();
      fd.append("file", fileInput.files[0]);
      fd.append("password", $("#verify-pass", formEl).value);
      try {
        const res = await api("/api/v1/backups/verify", { method: "POST", formData: fd });
        resultEl.innerHTML = `<div class="callout ok mt-8"><strong>Copia válida.</strong> Tamaño descifrado: ${fmtBytes(res.sizeBytes)} · SHA-256: <span class="mono">${esc(res.sha256)}</span></div>`;
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
    $("#restore-form", view).addEventListener("submit", async (event) => {
      event.preventDefault();
      const formEl = event.currentTarget;
      const errEl = $("#restore-error", view); errEl.hidden = true;
      const fileInput = $("#restore-file", formEl);
      if (!fileInput.files || !fileInput.files[0]) { errEl.textContent = "Selecciona un archivo."; errEl.hidden = false; return; }
      if ($("#restore-confirm", formEl).value.trim() !== "RESTAURAR") { errEl.textContent = "Escribe RESTAURAR para confirmar."; errEl.hidden = false; return; }
      const fd = new FormData();
      fd.append("file", fileInput.files[0]);
      fd.append("password", $("#restore-pass", formEl).value);
      fd.append("confirmation", "RESTAURAR");
      try {
        const res = await api("/api/v1/backups/restore", { method: "POST", formData: fd });
        openModal({
          title: "Restauración completada",
          html: `<div class="stack"><div class="callout ok"><strong>Base restaurada y verificada.</strong><br>${esc(res.message || "")}</div><dl class="kv-list"><dt>Copia previa</dt><dd class="mono">${esc(res.preRestoreBackupId || "—")}</dd><dt>SHA-256 restaurado</dt><dd class="mono">${esc(res.sha256)}</dd></dl></div>`,
          footer: `<button type="button" class="btn btn-primary" id="restore-relogin">Volver a iniciar sesión</button>`
        });
        $("#restore-relogin").addEventListener("click", () => logout(false, false));
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
  }

  // --- Settings --------------------------------------------------------------------------------
  async function renderSettings(view) {
    const system = await api("/api/v1/system");
    const state = system.state;
    const sec = state.security;
    const lic = state.licenses;
    const not = state.notifications;
    view.innerHTML = `
      <div class="page-head">
        <div><h1>Settings <span class="owner-only-tag">Owner</span></h1><p>Políticas globales de seguridad, licencias y notificaciones. Los cambios se auditan y aplican de inmediato en el backend.</p></div>
        <div class="page-actions"><button class="btn btn-sm" id="open-account">Cuenta, 2FA y sesiones</button><button class="btn btn-sm" data-act="reload">Actualizar</button></div>
      </div>
      <div class="card mb-16">
        <div class="card-head"><div><h2>Políticas del sistema</h2><p>El owner siempre puede recuperar el acceso.</p></div></div>
        <form id="policies-form" class="form-stack" novalidate>
          <div class="field-label">Seguridad y acceso</div>
          <div class="form-grid">
            <div class="field"><label for="p-maxatt">Intentos fallidos máximos (3–10)</label><input id="p-maxatt" name="maxFailedAttempts" type="number" min="3" max="10" value="${sec.maxFailedAttempts}" required></div>
            <div class="field"><label for="p-lock">Minutos de bloqueo (1–120)</label><input id="p-lock" name="lockoutMinutes" type="number" min="1" max="120" value="${sec.lockoutMinutes}" required></div>
            <div class="field"><label for="p-session">Días de sesión (1–90)</label><input id="p-session" name="sessionDays" type="number" min="1" max="90" value="${sec.sessionDays}" required></div>
            <div class="field"><label for="p-audit">Retención auditoría en días (7–3650)</label><input id="p-audit" name="auditRetentionDays" type="number" min="7" max="3650" value="${sec.auditRetentionDays}" required></div>
            <div class="field"><label for="p-hb">Retención heartbeats en días (7–3650)</label><input id="p-hb" name="heartbeatRetentionDays" type="number" min="7" max="3650" value="${sec.heartbeatRetentionDays}" required></div>
            <div class="field"><label for="p-offline">Gracia offline en horas (1–720)</label><input id="p-offline" name="offlineGraceHours" type="number" min="1" max="720" value="${sec.offlineGraceHours}" required></div>
          </div>
          <div class="field-label">Licencias y notificaciones</div>
          <div class="form-grid">
            <div class="field"><label for="p-defdev">Dispositivos por defecto (1–10)</label><input id="p-defdev" name="defaultMaxDevices" type="number" min="1" max="10" value="${lic.defaultMaxDevices}" required></div>
            <div class="field"><label for="p-maxdev">Techo de dispositivos (1–10)</label><input id="p-maxdev" name="maxDevicesCeiling" type="number" min="1" max="10" value="${lic.maxDevicesCeiling}" required></div>
            <div class="field"><label for="p-expdays">Aviso de expiración (días, 0–365)</label><input id="p-expdays" name="defaultExpiryDays" type="number" min="0" max="365" value="${not.defaultExpiryDays}" required></div>
            <div class="field"><label>Mantenimiento</label><label class="checkbox-row"><input type="checkbox" name="autoNotifyMaintenance" ${not.autoNotifyMaintenance ? "checked" : ""}><span>Notificar automáticamente al activar mantenimiento</span></label></div>
          </div>
          <div class="row"><button class="btn btn-primary" type="submit" id="policies-save">Guardar políticas</button></div>
          <p class="form-error" id="policies-error" hidden></p>
        </form>
      </div>
      <div class="card">
        <div class="card-head"><div><h2>Cuenta y seguridad</h2><p>Cambio de contraseña propio, verificación en dos pasos (TOTP) y sesiones activas.</p></div><button class="btn btn-sm" id="open-account-2">Abrir gestión de cuenta</button></div>
        <div class="row gap-6">
          <span class="badge no-dot">Owner: ${esc(system.owner.userName)}</span>
          <span class="badge no-dot ${system.owner.totpEnabled ? "ok" : "warn"}">2FA ${system.owner.totpEnabled ? "activado" : "desactivado"}</span>
          <span class="badge no-dot ${system.owner.passwordChanged ? "ok" : "warn"}">${system.owner.passwordChanged ? "Contraseña personalizada" : "Usando contraseña inicial"}</span>
          <span class="badge no-dot">Staff activo: ${system.counts.activeStaff}</span>
        </div>
      </div>`;
    $("[data-act='reload']", view)?.addEventListener("click", refreshSection);
    $("#open-account", view).addEventListener("click", openAccountModal);
    $("#open-account-2", view).addEventListener("click", openAccountModal);
    $("#policies-form", view).addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#policies-error", view); errEl.hidden = true;
      const form = new FormData(event.currentTarget);
      const num = (key) => Number(form.get(key));
      const btn = $("#policies-save", view); btn.disabled = true; btn.innerHTML = '<span class="spinner"></span> Guardando…';
      try {
        await api("/api/v1/system/policies", { method: "PUT", body: {
          security: {
            maxFailedAttempts: num("maxFailedAttempts"), lockoutMinutes: num("lockoutMinutes"), sessionDays: num("sessionDays"),
            auditRetentionDays: num("auditRetentionDays"), heartbeatRetentionDays: num("heartbeatRetentionDays"), offlineGraceHours: num("offlineGraceHours")
          },
          licenses: { defaultMaxDevices: num("defaultMaxDevices"), maxDevicesCeiling: num("maxDevicesCeiling") },
          notifications: { defaultExpiryDays: num("defaultExpiryDays"), autoNotifyMaintenance: form.get("autoNotifyMaintenance") === "on" }
        }});
        toast("Políticas guardadas.", "ok");
        refreshSection();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; btn.disabled = false; btn.textContent = "Guardar políticas"; }
    });
  }

  // --- Account modal (all admins) --------------------------------------------------------------
  async function openAccountModal() {
    let session;
    try { session = await api("/api/v1/account/sessions"); }
    catch (err) { toast(err.message, "error"); return; }
    const account = session.account;
    const sessions = (session.sessions || []).map((s) => `<tr>
      <td class="mono">${esc(s.id)}… ${s.current ? '<span class="badge ok no-dot">Actual</span>' : ""}</td>
      <td class="mono">${esc(s.deviceId || "—")}</td><td class="nowrap">${esc(fmtDate(s.issuedUtc))}</td>
      <td class="nowrap">${esc(fmtDate(s.expiresUtc))}</td><td class="nowrap">${esc(fmtDate(s.lastSeenUtc))}</td>
      <td>${s.active ? '<span class="badge ok">Activa</span>' : '<span class="badge disabled">Inactiva</span>'}</td>
    </tr>`).join("");
    const html = `<div class="stack">
      <div class="row">
        <span class="badge ${account.isOwner ? "owner" : "staff"}">${account.isOwner ? "Owner" : "Staff"}</span>
        <strong>${esc(account.userName)}</strong>
        <span class="muted mono">${esc(account.id)}</span>
      </div>
      <div class="card pad-sm">
        <div class="card-head"><h3>Cambiar contraseña</h3></div>
        <form id="acc-pass-form" class="form-stack" novalidate>
          <div class="form-grid">
            <div class="field"><label for="acc-cur">Contraseña actual</label><div class="input-with-icon"><input id="acc-cur" name="currentPassword" type="password" required autocomplete="current-password"><button type="button" class="icon-btn eye-btn" data-toggle-password="acc-cur" aria-label="Mostrar contraseña"></button></div></div>
            <div class="field"><label for="acc-new">Contraseña nueva (mín. 8, letras y números)</label><div class="input-with-icon"><input id="acc-new" name="newPassword" type="password" required autocomplete="new-password"><button type="button" class="icon-btn eye-btn" data-toggle-password="acc-new" aria-label="Mostrar contraseña"></button></div></div>
          </div>
          <div class="row"><button class="btn btn-primary btn-sm" type="submit">Cambiar contraseña</button></div>
          <p class="form-error" id="acc-pass-error" hidden></p>
        </form>
      </div>
      <div class="card pad-sm" id="acc-2fa-card">
        <div class="card-head"><h3>Verificación en dos pasos (TOTP)</h3>${session.totpEnabled ? '<span class="badge ok">Activada</span>' : '<span class="badge warn">Desactivada</span>'}</div>
        ${session.totpEnabled
          ? `<form id="acc-2fa-disable" class="form-stack" novalidate>
              <div class="callout info">Para desactivar 2FA confirma tu contraseña y un código TOTP o de recuperación.</div>
              <div class="form-grid">
                <div class="field"><label for="acc-2fa-pass">Contraseña</label><div class="input-with-icon"><input id="acc-2fa-pass" name="password" type="password" required autocomplete="current-password"><button type="button" class="icon-btn eye-btn" data-toggle-password="acc-2fa-pass" aria-label="Mostrar contraseña"></button></div></div>
                <div class="field"><label for="acc-2fa-code">Código TOTP / recuperación</label><input id="acc-2fa-code" name="code" required autocomplete="one-time-code" maxlength="24"></div>
              </div>
              <div class="row"><button class="btn btn-danger btn-sm" type="submit">Desactivar 2FA</button></div>
              <p class="form-error" id="acc-2fa-error" hidden></p>
            </form>`
          : `<div class="stack-sm"><p class="soft">Protege el panel con una app de autenticación (Google Authenticator, Authy, 1Password…). Se generarán 10 códigos de recuperación de un solo uso.</p>
              <div class="row"><button class="btn btn-primary btn-sm" id="acc-2fa-begin">Configurar 2FA</button></div>
              <div id="acc-2fa-setup"></div><p class="form-error" id="acc-2fa-error" hidden></p></div>`}
      </div>
      <div class="card pad-sm">
        <div class="card-head"><h3>Sesiones activas</h3><button class="btn btn-sm" id="acc-revoke-others">Cerrar otras sesiones</button></div>
        <div class="table-wrap"><table class="data"><thead><tr><th>ID</th><th>Equipo</th><th>Emitida</th><th>Expira</th><th>Último uso</th><th>Estado</th></tr></thead><tbody>${sessions || emptyRow(6, "Sin sesiones.")}</tbody></table></div>
      </div>
      <button type="button" class="btn btn-ghost btn-sm" id="acc-logout">Cerrar sesión</button>
    </div>`;
    const body = openModal({ title: "Cuenta y seguridad", html, size: "wide" });
    $("#acc-logout", body).addEventListener("click", () => logout(true, true));
    $("#acc-pass-form", body).addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#acc-pass-error", body); errEl.hidden = true;
      const form = new FormData(event.currentTarget);
      try {
        await api("/api/v1/account/password", { method: "POST", body: { currentPassword: form.get("currentPassword"), newPassword: form.get("newPassword") } });
        toast("Contraseña actualizada. Las demás sesiones se cerraron.", "ok");
        openAccountModal();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
    $("#acc-revoke-others", body).addEventListener("click", async () => {
      try { const res = await api("/api/v1/account/sessions/revoke-others", { method: "POST", body: {} }); toast(`${res.revoked} sesión(es) adicionales revocadas.`, "ok"); openAccountModal(); }
      catch (err) { toast(err.message, "error"); }
    });
    const disableForm = $("#acc-2fa-disable", body);
    disableForm?.addEventListener("submit", async (event) => {
      event.preventDefault();
      const errEl = $("#acc-2fa-error", body); errEl.hidden = true;
      const form = new FormData(event.currentTarget);
      try {
        await api("/api/v1/account/2fa/disable", { method: "POST", body: { password: form.get("password"), code: form.get("code") } });
        toast("2FA desactivado.", "ok");
        openAccountModal();
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
    });
    const beginBtn = $("#acc-2fa-begin", body);
    beginBtn?.addEventListener("click", async () => {
      const errEl = $("#acc-2fa-error", body); errEl.hidden = true;
      beginBtn.disabled = true; beginBtn.innerHTML = '<span class="spinner"></span> Generando…';
      try {
        const setup = await api("/api/v1/account/2fa/setup", { method: "POST", body: {} });
        $("#acc-2fa-setup", body).innerHTML = `<div class="callout info mt-8">
          <strong>1)</strong> Añade esta cuenta en tu app TOTP con la clave o la URI:
          <div class="mt-8"><span class="field-label">Clave secreta</span><pre class="code-block">${esc(setup.secret)}</pre></div>
          <div class="mt-8"><span class="field-label">URI otpauth</span><pre class="code-block">${esc(setup.otpAuthUri)}</pre></div>
          <div class="row mt-8"><button type="button" class="btn btn-xs" id="copy-totp-secret">Copiar clave</button><button type="button" class="btn btn-xs" id="copy-totp-uri">Copiar URI</button></div>
          <hr class="divider">
          <strong>2)</strong> Escribe el código de 6 dígitos que muestra la app para confirmar:
          <div class="row mt-8"><input id="acc-2fa-confirm-code" inputmode="numeric" maxlength="6" placeholder="000000" aria-label="Código de 6 dígitos"><button type="button" class="btn btn-primary btn-sm" id="acc-2fa-confirm">Activar 2FA</button></div>
          <div id="acc-2fa-codes" class="mt-8"></div>
        </div>`;
        $("#copy-totp-secret", body).addEventListener("click", () => copyText(setup.secret, "Clave copiada."));
        $("#copy-totp-uri", body).addEventListener("click", () => copyText(setup.otpAuthUri, "URI copiada."));
        $("#acc-2fa-confirm", body).addEventListener("click", async () => {
          const code = $("#acc-2fa-confirm-code", body).value.trim();
          try {
            const res = await api("/api/v1/account/2fa/enable", { method: "POST", body: { code } });
            $("#acc-2fa-codes", body).innerHTML = `<div class="callout ok"><strong>2FA activado.</strong> Guarda estos códigos de recuperación (no se volverán a mostrar):<pre class="code-block mt-8">${esc((res.recoveryCodes || []).join("\n"))}</pre><div class="row mt-8"><button type="button" class="btn btn-sm" id="copy-recovery">Copiar códigos</button></div></div>`;
            $("#copy-recovery", body).addEventListener("click", () => copyText((res.recoveryCodes || []).join("\n"), "Códigos copiados."));
            toast("2FA activado correctamente.", "ok");
          } catch (err) { errEl.textContent = err.message; errEl.hidden = false; }
        });
      } catch (err) { errEl.textContent = err.message; errEl.hidden = false; beginBtn.disabled = false; beginBtn.textContent = "Configurar 2FA"; }
    });
  }

  // --- Global search ---------------------------------------------------------------------------
  function initGlobalSearch() {
    const input = $("#global-search-input");
    const results = $("#global-search-results");
    let timer = null;
    let lastQuery = "";
    input.addEventListener("input", () => {
      clearTimeout(timer);
      const q = input.value.trim();
      if (q.length < 2) { results.hidden = true; results.innerHTML = ""; return; }
      timer = setTimeout(() => runSearch(q), 260);
    });
    input.addEventListener("keydown", (event) => { if (event.key === "Escape") { results.hidden = true; input.blur(); } });
    document.addEventListener("click", (event) => { if (!event.target.closest(".global-search")) results.hidden = true; });
    async function runSearch(q) {
      try {
        const data = await api(`/api/v1/search?q=${encodeURIComponent(q)}`);
        if (input.value.trim() !== q) return;
        lastQuery = q;
        const groups = [];
        const addGroup = (title, items, section, kind, idKey = "id", titleKey = "title", subtitleKey = "subtitle") => {
          if (!items || !items.length) return;
          groups.push(`<div class="search-group-title">${esc(title)}</div>${items.map((item) => `<button type="button" class="search-result" data-search-section="${esc(section)}" data-search-kind="${esc(kind)}" data-search-id="${esc(item[idKey])}"><strong>${esc(item[titleKey])}</strong><small>${esc(item[subtitleKey] || "")}</small></button>`).join("")}`);
        };
        addGroup("Usuarios", data.users, "users", "user");
        addGroup("Licencias", data.licenses, "keys", "license", "id", "title", "subtitle");
        addGroup("Dispositivos", data.devices, "devices", "device");
        addGroup("Staff", data.staff, "staff", "staff");
        addGroup("Notificaciones", data.notifications, "notifications", "notification", "id", "title");
        addGroup("Optimizaciones", data.optimizations, "optimizations", "optimization", "id", "title");
        addGroup("Incidentes", data.incidents, "security", "incident", "id", "title");
        results.innerHTML = groups.join("") || `<div class="empty-state">Sin resultados para “${esc(q)}”.</div>`;
        results.hidden = false;
        $$(".search-result", results).forEach((btn) => btn.addEventListener("click", () => {
          results.hidden = true;
          const section = btn.dataset.searchSection;
          const kind = btn.dataset.searchKind;
          const id = btn.dataset.searchId;
          selectSection(section);
          setTimeout(() => {
            if (kind === "user") openUserDetail(id);
            else if (kind === "license") openLicenseDetail(id);
            else if (kind === "device") openDeviceHistory(id);
            else if (kind === "incident") openIncident(id);
          }, 250);
        }));
      } catch {
        results.hidden = true;
      }
    }
  }


  // --- Boot ------------------------------------------------------------------------------------
  async function boot() {
    initEyeToggles(document);
    $("#login-form").addEventListener("submit", submitLogin);
    ["#login-username", "#login-password"].forEach((sel) => $(sel).addEventListener("input", () => {
      state.loginMode = null;
      $("#login-totp-field").hidden = true;
    }));
    $("#logout-btn").addEventListener("click", () => logout(true, true));
    $("#account-btn").addEventListener("click", openAccountModal);
    $$("#sidebar-nav .nav-item").forEach((item) => item.addEventListener("click", () => selectSection(item.dataset.section)));
    $("#mobile-menu-btn").addEventListener("click", () => $(".sidebar").classList.toggle("open"));
    $("#modal-root").addEventListener("click", (event) => {
      if (event.target.closest("[data-modal-close]")) closeModal();
    });
    document.addEventListener("keydown", (event) => { if (event.key === "Escape" && !$("#modal-root").hidden) closeModal(); });
    initGlobalSearch();

    const saved = sessionStorage.getItem("cmz_admin_token");
    if (saved) {
      state.token = saved;
      try {
        const session = await api("/api/v1/account/sessions", { noLogout: true });
        hydrateFromAccount(session);
        $("#boot").hidden = true;
        showApp();
      } catch {
        state.token = null;
        sessionStorage.removeItem("cmz_admin_token");
        showLogin();
      }
    } else {
      showLogin();
    }
  }
  document.addEventListener("DOMContentLoaded", boot);

  /* SECTIONS_PART2_END */
})();
