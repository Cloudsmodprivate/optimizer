'use strict';

const API = '/api/v1';
const state = {
    token: sessionStorage.getItem('cmz.owner.token') || '',
    owner: sessionStorage.getItem('cmz.owner.name') || '',
    keyPage: 1,
    keyPageSize: 25,
    lastKeys: []
};

const $ = (id) => document.getElementById(id);
const esc = (value) => String(value ?? '')
    .replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;').replaceAll("'", '&#39;');

function toast(message, kind) {
    const node = $('toast');
    node.textContent = message;
    node.className = 'toast show ' + (kind || '');
    clearTimeout(toast.timer);
    toast.timer = setTimeout(() => { node.className = 'toast ' + (kind || ''); }, 4200);
}

function modal(title, html) {
    $('modal-title').textContent = title;
    $('modal-body').innerHTML = html;
    $('modal').classList.remove('hidden');
}

function date(value) {
    if (!value) return '—';
    const parsed = new Date(value);
    return Number.isNaN(parsed.getTime()) ? String(value) : parsed.toLocaleString('es-ES');
}

function statusChip(status) {
    const value = String(status || '');
    return `<span class="chip ${esc(value)}">${esc(value || '—')}</span>`;
}

async function api(path, options) {
    const settings = Object.assign({ method: 'GET' }, options || {});
    settings.headers = Object.assign({}, settings.headers || {});
    if (state.token) settings.headers.Authorization = 'Bearer ' + state.token;
    if (settings.body !== undefined && settings.body !== null) {
        settings.headers['Content-Type'] = 'application/json';
        settings.body = typeof settings.body === 'string' ? settings.body : JSON.stringify(settings.body);
    }
    const response = await fetch(API + path, settings);
    const text = await response.text();
    let data = null;
    if (text) {
        try { data = JSON.parse(text); } catch { data = { raw: text }; }
    }
    if (response.status === 401) {
        logout();
        throw new Error('La sesión ha caducado. Vuelve a entrar.');
    }
    if (!response.ok) {
        const error = new Error((data && (data.detail || data.message)) || ('Error HTTP ' + response.status));
        error.code = data && data.code;
        error.status = response.status;
        throw error;
    }
    return data;
}

function showLogin() {
    $('login').classList.remove('hidden');
    $('app').classList.add('hidden');
    $('login-password').value = '';
}

function showApp() {
    $('login').classList.add('hidden');
    $('app').classList.remove('hidden');
    $('owner-name').textContent = state.owner || 'owner';
    loadKeys();
    loadPolicy();
}

function logout() {
    state.token = '';
    state.owner = '';
    sessionStorage.removeItem('cmz.owner.token');
    sessionStorage.removeItem('cmz.owner.name');
    showLogin();
}

// ---------- Login ----------

$('login-form').addEventListener('submit', async (event) => {
    event.preventDefault();
    $('login-error').textContent = '';
    const button = event.submitter || event.target.querySelector('button');
    button.disabled = true;
    try {
        const data = await api('/auth/owner-login', {
            method: 'POST',
            body: { userName: $('login-user').value.trim(), password: $('login-password').value }
        });
        state.token = data.token;
        state.owner = data.user && data.user.userName ? data.user.userName : 'owner';
        sessionStorage.setItem('cmz.owner.token', state.token);
        sessionStorage.setItem('cmz.owner.name', state.owner);
        showApp();
        toast('Sesión de owner iniciada.', 'ok');
    } catch (error) {
        $('login-error').textContent = error.message;
    } finally {
        button.disabled = false;
    }
});

$('logout').addEventListener('click', logout);

// ---------- Tabs ----------

$('tabs').addEventListener('click', (event) => {
    const button = event.target.closest('.tab');
    if (!button) return;
    const tab = button.dataset.tab;
    document.querySelectorAll('.tab').forEach((item) => item.classList.toggle('active', item === button));
    document.querySelectorAll('.panel').forEach((panel) => panel.classList.toggle('active', panel.id === 'panel-' + tab));
    if (tab === 'users') loadUsers();
    if (tab === 'updates') { loadPolicy(); loadUpdateHistory(); }
    if (tab === 'github') { loadGithub(); }
    if (tab === 'audit') loadAudit();
});

// ---------- Licencias ----------

$('issue-form').addEventListener('submit', async (event) => {
    event.preventDefault();
    const count = Number($('issue-count').value);
    const plan = $('issue-plan').value;
    const days = $('issue-days').value ? Number($('issue-days').value) : null;
    const expires = $('issue-expires').value ? new Date($('issue-expires').value + 'T23:59:59').toISOString() : null;
    const maxDevices = Number($('issue-devices').value);
    const note = $('issue-note').value.trim() || null;
    $('issue-status').textContent = 'Generando…';
    try {
        const data = await api('/licenses/batch', {
            method: 'POST',
            body: { count, plan, durationDays: days, expiresUtc: expires, maxDevices, note }
        });
        state.lastKeys = data.keys || [];
        renderIssued(data);
        $('issue-status').textContent = data.notice || 'Listo.';
        toast(`${data.count || state.lastKeys.length} keys generadas.`, 'ok');
        loadKeys(1);
    } catch (error) {
        $('issue-status').textContent = '';
        toast(error.message, 'bad');
    }
});

function renderIssued(data) {
    const node = $('issued');
    const keys = state.lastKeys;
    if (!keys.length) {
        node.className = 'issued empty';
        node.textContent = 'No se generaron keys.';
        $('copy-all').disabled = true;
        $('download-keys').disabled = true;
        return;
    }
    node.className = 'issued';
    node.innerHTML = keys.map((item, index) => `
        <div class="issued-row">
            <div>
                <code>${esc(item.key)}</code>
                <div class="issued-meta">${esc(item.license && item.license.plan)} · ${esc(item.license && item.license.maxDevices)} equipo(s) · ${esc(item.license && item.license.expiresUtc ? date(item.license.expiresUtc) : 'sin caducidad')}</div>
            </div>
            <button class="btn ghost small" data-copy="${index}" type="button">Copiar</button>
        </div>`).join('');
    node.querySelectorAll('[data-copy]').forEach((button) => {
        button.addEventListener('click', () => copy(keys[Number(button.dataset.copy)].key));
    });
    $('copy-all').disabled = false;
    $('download-keys').disabled = false;
    $('issue-status').textContent = `${keys.length} key(s) generadas.`;
}

function copy(text) {
    navigator.clipboard.writeText(text).then(
        () => toast('Copiado al portapapeles.', 'ok'),
        () => toast('No se pudo copiar. Selecciona el texto.', 'bad'));
}

$('copy-all').addEventListener('click', () => {
    if (!state.lastKeys.length) return;
    copy(state.lastKeys.map((item) => item.key).join('\r\n'));
});

$('download-keys').addEventListener('click', () => {
    if (!state.lastKeys.length) return;
    const lines = state.lastKeys.map((item) => `${item.key}\t${item.license && item.license.plan}\t${item.license && item.license.maxDevices}\t${item.license && item.license.expiresUtc || 'sin caducidad'}`);
    const blob = new Blob([lines.join('\r\n')], { type: 'text/plain;charset=utf-8' });
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = 'cloudmodz-keys-' + new Date().toISOString().slice(0, 10) + '.txt';
    link.click();
    URL.revokeObjectURL(link.href);
});

$('refresh-keys').addEventListener('click', () => loadKeys(1));
$('key-search').addEventListener('keydown', (event) => { if (event.key === 'Enter') loadKeys(1); });
$('key-status').addEventListener('change', () => loadKeys(1));
$('keys-prev').addEventListener('click', () => { if (state.keyPage > 1) loadKeys(state.keyPage - 1); });
$('keys-next').addEventListener('click', () => loadKeys(state.keyPage + 1));

async function loadKeys(page) {
    state.keyPage = page || state.keyPage;
    const search = encodeURIComponent($('key-search').value.trim());
    const status = encodeURIComponent($('key-status').value);
    const body = $('keys-body');
    body.innerHTML = '<tr><td colspan="7" class="muted">Cargando…</td></tr>';
    try {
        const data = await api(`/licenses?search=${search}&status=${status}&page=${state.keyPage}&pageSize=${state.keyPageSize}`);
        $('keys-total').textContent = `${data.total || 0} licencia(s)`;
        $('keys-page').textContent = `Página ${data.page || state.keyPage}`;
        const items = data.items || [];
        if (!items.length) {
            body.innerHTML = '<tr><td colspan="7" class="muted">Sin licencias para este filtro.</td></tr>';
            return;
        }
        body.innerHTML = items.map((item) => {
            const license = item.license || {};
            const key = item.keyHint || license.keyMasked || '—';
            const statusValue = license.status || '';
            const actions = [];
            if (statusValue === 'ACTIVE') {
                actions.push(`<button class="btn ghost small" data-action="suspend" data-id="${esc(license.id)}">Suspender</button>`);
            }
            if (statusValue === 'SUSPENDED') {
                actions.push(`<button class="btn ghost small" data-action="activate" data-id="${esc(license.id)}">Reactivar</button>`);
            }
            if (statusValue !== 'REVOKED') {
                actions.push(`<button class="btn danger small" data-action="revoke" data-id="${esc(license.id)}">Revocar</button>`);
            }
            if (!license.userId) {
                actions.push(`<button class="btn ghost small" data-action="bind" data-id="${esc(license.id)}">Vincular</button>`);
            } else if ((license.activeDevices ?? 0) > 0) {
                actions.push(`<button class="btn ghost small" data-action="unbind" data-id="${esc(license.id)}">Desvincular</button>`);
            }
            if (item.keyHint) {
                actions.push(`<button class="btn ghost small" data-action="copy" data-key="${esc(item.keyHint)}">Copiar</button>`);
            }
            actions.push(`<button class="btn ghost small" data-action="history" data-id="${esc(license.id)}">Historial</button>`);
            return `<tr>
                <td class="mono">${esc(key)}</td>
                <td>${esc(license.plan)}</td>
                <td>${statusChip(statusValue)}</td>
                <td>${esc(license.userName || '—')}</td>
                <td>${esc(license.activeDevices ?? 0)}/${esc(license.maxDevices ?? 1)}</td>
                <td>${esc(license.expiresUtc ? date(license.expiresUtc) : 'Sin caducidad')}</td>
                <td>${actions.join('')}</td>
            </tr>`;
        }).join('');
        body.querySelectorAll('[data-action]').forEach((button) => {
            button.addEventListener('click', () => licenseAction(button.dataset.action, button.dataset.id, button.dataset.key));
        });
    } catch (error) {
        body.innerHTML = `<tr><td colspan="7" class="error">${esc(error.message)}</td></tr>`;
    }
}

async function licenseAction(action, id, key) {
    try {
        if (action === 'history') {
            const data = await api(`/licenses/${encodeURIComponent(id)}/history`);
            const items = data.items || data.bindings || data;
            modal('Historial de la licencia', `<pre>${esc(JSON.stringify(items, null, 2))}</pre>`);
            return;
        }
        if (action === 'copy') {
            copy(key);
            return;
        }
        if (action === 'bind') {
            const userId = prompt('Usuario o identificador de la cuenta a la que vincular la licencia:');
            if (!userId) return;
            await api(`/licenses/${encodeURIComponent(id)}/bind`, { method: 'POST', body: { userId: userId.trim() } });
            toast('Licencia vinculada.', 'ok');
            loadKeys();
            return;
        }
        if (action === 'unbind') {
            if (!confirm('¿Liberar los equipos vinculados a esta licencia?')) return;
            await api(`/licenses/${encodeURIComponent(id)}/unbind`, { method: 'POST', body: {} });
            toast('Licencia desvinculada.', 'ok');
            loadKeys();
            return;
        }
        if (action === 'revoke' && !confirm('¿Revocar esta licencia de forma permanente? No se podrá reactivar.')) return;
        const paths = { suspend: 'suspend', activate: 'activate', revoke: 'revoke' };
        if (!paths[action]) return;
        await api(`/licenses/${encodeURIComponent(id)}/${paths[action]}`, { method: 'POST', body: {} });
        toast('Licencia actualizada.', 'ok');
        loadKeys();
    } catch (error) {
        toast(error.message, 'bad');
    }
}

// ---------- Usuarios ----------

$('refresh-users').addEventListener('click', () => loadUsers());
$('user-search').addEventListener('keydown', (event) => { if (event.key === 'Enter') loadUsers(); });
$('user-outdated').addEventListener('change', () => loadUsers());

async function loadUsers() {
    const search = encodeURIComponent($('user-search').value.trim());
    const outdated = $('user-outdated').checked ? 'true' : 'false';
    const body = $('users-body');
    body.innerHTML = '<tr><td colspan="7" class="muted">Cargando…</td></tr>';
    try {
        const data = await api(`/users?search=${search}&outdatedOnly=${outdated}`);
        $('users-summary').textContent = `${data.total || 0} cuenta(s) · ${data.outdated || 0} desactualizada(s)`;
        const items = data.items || [];
        if (!items.length) {
            body.innerHTML = '<tr><td colspan="7" class="muted">Sin usuarios.</td></tr>';
            return;
        }
        body.innerHTML = items.map((user) => {
            const license = user.license || {};
            const action = user.isBlocked
                ? `<button class="btn ghost small" data-user="${esc(user.id)}" data-block="false">Desbloquear</button>`
                : `<button class="btn danger small" data-user="${esc(user.id)}" data-block="true">Bloquear</button>`;
            return `<tr>
                <td><strong>${esc(user.userName)}</strong>${user.isOwner ? ' <span class="chip">owner</span>' : ''}</td>
                <td>${esc(user.appVersion || '—')}</td>
                <td>${statusChip(user.isBlocked ? 'BLOQUEADO' : (user.isUpToDate ? 'ACTUALIZADO' : 'DESACTUALIZADO'))}</td>
                <td>${esc(license.status || '—')}<br><small class="muted">${esc(license.keyMasked || '')}</small></td>
                <td>${esc(user.deviceCount ?? 0)}/${esc(user.maxDevices ?? 1)}</td>
                <td>${esc(date(user.lastSeenUtc))}</td>
                <td>${action}</td>
            </tr>`;
        }).join('');
        body.querySelectorAll('[data-user]').forEach((button) => {
            button.addEventListener('click', () => toggleUser(button.dataset.user, button.dataset.block === 'true'));
        });
    } catch (error) {
        body.innerHTML = `<tr><td colspan="7" class="error">${esc(error.message)}</td></tr>`;
    }
}

async function toggleUser(id, block) {
    try {
        await api(`/users/${encodeURIComponent(id)}/${block ? 'block' : 'unblock'}`, { method: 'POST', body: {} });
        toast(block ? 'Usuario bloqueado.' : 'Usuario desbloqueado.', 'ok');
        loadUsers();
    } catch (error) {
        toast(error.message, 'bad');
    }
}

// ---------- Actualizaciones ----------

$('policy-form').addEventListener('submit', async (event) => {
    event.preventDefault();
    $('policy-status').textContent = 'Guardando…';
    try {
        await api('/updates/policy', {
            method: 'PUT',
            body: {
                minVersion: $('policy-min').value.trim() || null,
                blockedVersions: $('policy-blocked').value.split(',').map((v) => v.trim()).filter(Boolean),
                updatesEnabled: $('policy-enabled').checked,
                mandatory: $('policy-mandatory').checked,
                notice: $('policy-notice').value.trim() || null
            }
        });
        $('policy-status').textContent = 'Política guardada.';
        toast('Política de actualización guardada.', 'ok');
        loadPolicy();
    } catch (error) {
        $('policy-status').textContent = '';
        toast(error.message, 'bad');
    }
});

async function loadPolicy() {
    try {
        const data = await api('/updates/policy');
        $('policy-min').value = data.minVersion || '';
        $('policy-blocked').value = (data.blockedVersions || []).join(', ');
        $('policy-enabled').checked = data.updatesEnabled !== false;
        $('policy-mandatory').checked = data.mandatory === true;
        $('policy-notice').value = data.notice || '';
        $('policy-view').innerHTML = `
            <dt>Versión mínima</dt><dd>${esc(data.minVersion || 'Sin mínimo')}</dd>
            <dt>Actualización obligatoria</dt><dd>${data.mandatory ? 'Sí' : 'No'}</dd>
            <dt>Actualizaciones</dt><dd>${data.updatesEnabled === false ? 'Desactivadas' : 'Activadas'}</dd>
            <dt>Bloqueadas</dt><dd>${esc((data.blockedVersions || []).join(', ') || 'Ninguna')}</dd>
            <dt>Aviso</dt><dd>${esc(data.notice || 'Sin aviso')}</dd>
            <dt>Actualizado</dt><dd>${esc(date(data.updatedUtc))}</dd>`;
    } catch (error) {
        toast(error.message, 'bad');
    }
}

async function loadUpdateHistory() {
    const body = $('updates-body');
    body.innerHTML = '<tr><td colspan="6" class="muted">Cargando…</td></tr>';
    try {
        const data = await api('/updates/history?limit=100');
        const items = data.items || [];
        body.innerHTML = items.length ? items.map((item) => `<tr>
            <td>${esc(date(item.createdUtc || item.CreatedUtc))}</td>
            <td>${esc(item.userName || item.UserName || item.userId || '—')}</td>
            <td>${esc(item.deviceId || item.DeviceId || '—')}</td>
            <td>${esc(item.fromVersion || item.FromVersion || '—')}</td>
            <td>${esc(item.toVersion || item.ToVersion || '—')}</td>
            <td>${statusChip(item.status || item.Status)}</td>
        </tr>`).join('') : '<tr><td colspan="6" class="muted">Sin historial.</td></tr>';
    } catch (error) {
        body.innerHTML = `<tr><td colspan="6" class="error">${esc(error.message)}</td></tr>`;
    }
}

// ---------- GitHub ----------

$('github-verify').addEventListener('click', () => loadGithub());
$('whitelist-add').addEventListener('click', async () => {
    const url = $('whitelist-url').value.trim();
    if (!url) return;
    try {
        await api('/owner/github/whitelist', { method: 'POST', body: { url } });
        $('whitelist-url').value = '';
        toast('Repositorio añadido a la whitelist.', 'ok');
        loadWhitelist();
    } catch (error) {
        toast(error.message, 'bad');
    }
});

async function loadGithub() {
    const url = $('github-url').value.trim();
    const stateNode = $('github-state');
    stateNode.className = 'status';
    stateNode.innerHTML = '<i></i> Verificando…';
    try {
        const repo = await api('/owner/github/repository?url=' + encodeURIComponent(url));
        stateNode.className = 'status ok';
        stateNode.innerHTML = '<i></i> Conectado';
        const info = repo.repository || repo;
        $('github-view').innerHTML = `
            <dt>Repositorio</dt><dd>${esc(info.fullName || info.FullName || url)}</dd>
            <dt>Privado</dt><dd>${info.private || info.Private ? 'Sí' : 'No'}</dd>
            <dt>Verificado</dt><dd>${info.verified || info.Verified ? 'Sí' : 'No'}</dd>
            <dt>Whitelist</dt><dd>${info.repositoryWhitelisted || info.RepositoryWhitelisted ? 'Sí' : 'No'}</dd>
            <dt>Rama</dt><dd>${esc(info.defaultBranch || info.DefaultBranch || '—')}</dd>`;
        loadWhitelist();
        loadRelease(url);
    } catch (error) {
        stateNode.className = 'status bad';
        stateNode.innerHTML = '<i></i> Sin conexión';
        $('github-view').innerHTML = `<dt>Error</dt><dd class="error">${esc(error.message)}</dd>`;
        $('release-view').textContent = error.message;
    }
}

async function loadRelease(url) {
    try {
        const data = await api('/owner/github/releases?url=' + encodeURIComponent(url));
        const latest = data.latest || data.Latest || null;
        if (!latest) {
            $('release-view').textContent = 'El repositorio no tiene releases publicadas.';
            return;
        }
        $('release-view').innerHTML = `
            <div class="list-item"><strong>${esc(latest.version || latest.Version)} · ${esc(latest.name || latest.Name || '')}</strong>
            <small>${esc(date(latest.publishedUtc || latest.PublishedUtc))}</small></div>
            <div class="muted" style="white-space:pre-wrap">${esc(latest.body || latest.Body || 'Sin notas.')}</div>`;
    } catch (error) {
        $('release-view').textContent = error.message;
    }
}

async function loadWhitelist() {
    try {
        const data = await api('/owner/github/whitelist');
        const items = data.items || [];
        $('whitelist').innerHTML = items.length ? items.map((item) => `
            <div class="list-item">
                <strong>${esc(item.repository)}</strong>
                <small>${esc(item.addedBy || 'sistema')} · ${esc(date(item.addedUtc))}</small>
                ${item.removable ? `<button class="btn danger small" data-remove="${esc(item.repository)}" type="button">Quitar</button>` : '<span class="chip">oficial</span>'}
            </div>`).join('') : '<div class="muted">Sin repositorios.</div>';
        $('whitelist').querySelectorAll('[data-remove]').forEach((button) => {
            button.addEventListener('click', async () => {
                try {
                    await api('/owner/github/whitelist?url=' + encodeURIComponent('https://github.com/' + button.dataset.remove), { method: 'DELETE' });
                    toast('Repositorio quitado.', 'ok');
                    loadWhitelist();
                } catch (error) {
                    toast(error.message, 'bad');
                }
            });
        });
    } catch (error) {
        $('whitelist').innerHTML = `<div class="error">${esc(error.message)}</div>`;
    }
}

// ---------- Auditoría ----------

$('refresh-audit').addEventListener('click', loadAudit);

async function loadAudit() {
    const body = $('audit-body');
    body.innerHTML = '<tr><td colspan="6" class="muted">Cargando…</td></tr>';
    try {
        const data = await api('/audit?limit=150');
        const items = data.items || [];
        body.innerHTML = items.length ? items.map((item) => `<tr>
            <td>${esc(date(item.createdUtc))}</td>
            <td>${esc(item.actor || '—')}</td>
            <td>${esc(item.action || '—')}</td>
            <td class="mono">${esc(item.target || '—')}</td>
            <td>${esc(item.detail || '')}</td>
            <td>${esc(item.ip || '—')}</td>
        </tr>`).join('') : '<tr><td colspan="6" class="muted">Sin registros.</td></tr>';
    } catch (error) {
        body.innerHTML = `<tr><td colspan="6" class="error">${esc(error.message)}</td></tr>`;
    }
}

// ---------- Arranque ----------

$('modal-close').addEventListener('click', () => $('modal').classList.add('hidden'));
$('modal').addEventListener('click', (event) => { if (event.target === $('modal')) $('modal').classList.add('hidden'); });

(async function boot() {
    if (!state.token) {
        showLogin();
        return;
    }
    try {
        await api('/licenses?page=1&pageSize=1');
        showApp();
    } catch {
        showLogin();
    }
})();
