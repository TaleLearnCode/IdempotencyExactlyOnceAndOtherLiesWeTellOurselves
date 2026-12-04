// Lab web client. The same file serves v1, v2 and v3: buttons come from /api/config, and each panel appears only when
// the state has data for it (the outbox from v2, recovery from v3).
(() => {
  const $ = (id) => document.getElementById(id);
  const log = $('log');
  let busy = false;

  const fmtTime = (iso) => {
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? '' : d.toLocaleTimeString([], { hour12: false }) + '.' + String(d.getMilliseconds()).padStart(3, '0');
  };
  const short = (s) => (s || '').slice(0, 8);
  const tag = (text, cls) => {
    const span = document.createElement('span');
    span.className = 'tag ' + (cls || text || '');
    span.textContent = text ?? '-';
    return span;
  };

  function toast(text) { $('toast').textContent = text || ''; }

  function fillTable(tbodyId, rows) {
    const body = $(tbodyId);
    body.innerHTML = '';
    rows.forEach((cells) => {
      const tr = document.createElement('tr');
      cells.forEach((v) => {
        const td = document.createElement('td');
        if (v instanceof Node) td.appendChild(v); else td.textContent = v ?? '-';
        tr.appendChild(td);
      });
      body.appendChild(tr);
    });
  }

  // ----- live log ---------------------------------------------------------------------------------
  function addLog(e) {
    const row = document.createElement('div');
    row.className = e.level || 'info';
    row.innerHTML = '<span class="t"></span><span class="src"></span><span class="x"></span>';
    row.querySelector('.t').textContent = fmtTime(e.at);
    row.querySelector('.src').textContent = e.source || '';
    row.querySelector('.x').textContent = e.text || '';
    log.appendChild(row);
    while (log.childElementCount > 400) log.removeChild(log.firstChild);
    log.scrollTop = log.scrollHeight;
  }

  // ----- state ------------------------------------------------------------------------------------
  function render(s) {
    renderOrder(s);
    renderLabels(s);
    renderRecovery(s);
  }

  function renderOrder(s) {
    const o = s.order;
    $('orderEmpty').hidden = !!o;
    $('orderBody').hidden = !o;
    if (!o) return;

    $('requested').textContent = o.requested;
    const reserved = $('reserved');
    reserved.textContent = o.reserved;
    reserved.className = 'big ' + (o.reserved > o.requested ? 'bad' : 'good');
    $('orderVersion').textContent = 'v' + o.version;
    const outboxLabel = (s.outbox || []).map((r) => r.labelId).find(Boolean);
    $('orderLabel').textContent = o.labelId || outboxLabel || '-';
    $('updated').textContent = fmtTime(o.updatedAt);

    const banner = $('orderBanner');
    banner.hidden = o.reserved <= o.requested;
    banner.textContent = `Reserved ${o.reserved} for a request of ${o.requested}: one logical order, more than one business effect.`;

    fillTable('decisions', (s.audit || []).filter((a) => a.decision).map((a, i) => [
      i + 1, tag(a.decision), a.operationId, a.deliveryCount, short(a.messageId), `v${a.versionBefore} -> v${a.versionAfter}`
    ]));
    fillTable('inbox', (s.inbox || []).map((r) => [
      r.operationId, tag(r.outcome), 'v' + r.expectedVersion, `v${r.versionBefore} -> v${r.versionAfter}`, short(r.messageId)
    ]));

    $('outboxSection').hidden = !('outbox' in s);
    fillTable('outbox', (s.outbox || []).map((r) => [r.operationId, tag(r.status), r.attempts, (r.labelId || '-') + (r.replayed ? ' (replayed)' : '')]));
  }

  function renderLabels(s) {
    const labels = s.labels || [];
    const active = labels.filter((l) => (l.status || 'Active') === 'Active');
    $('labelsEmpty').hidden = labels.length > 0;
    $('labelsEmpty').textContent = s.carrierReachable === false ? 'Carrier not reachable.' : 'No labels.';
    const banner = $('labelsBanner');
    banner.hidden = active.length <= 1;
    banner.textContent = `One order, ${active.length} active labels: the carrier will ship it ${active.length} times.`;

    const list = $('labels');
    list.innerHTML = '';
    labels.forEach((l) => {
      const li = document.createElement('li');
      if (l.status === 'Cancelled') li.className = 'cancelled';
      li.innerHTML = '<span class="id"></span><span class="meta"></span>';
      li.querySelector('.id').textContent = l.labelId;
      const parts = [];
      if (l.status) parts.push(l.status);
      parts.push(l.idempotencyKey ? `key ${l.idempotencyKey}` : 'no key');
      if (l.requestId) parts.push(`request ${l.requestId}`);
      parts.push(`at ${fmtTime(l.createdAt)}`);
      li.querySelector('.meta').textContent = parts.join(' · ');
      list.appendChild(li);
    });
  }

  function renderRecovery(s) {
    const card = $('recoveryCard');
    card.hidden = !('reconcile' in s);
    if (card.hidden) return;

    const r = s.reconcile;
    const verdict = $('verdict');
    verdict.innerHTML = '';
    if (!r) {
      verdict.className = 'empty';
      verdict.textContent = 'Not reconciled yet.';
    } else {
      verdict.className = 'banner' + (r.status === 'CONSISTENT' ? ' good' : '');
      verdict.append(tag(r.status), ` order v${r.orderVersion}: reserved ${r.reserved} (expected ${r.expectedReserved}), ` +
        `${r.activeLabels} active label(s) (expected ${r.expectedLabels}). Checked at ${fmtTime(r.at)}.`);
    }
    const findings = $('findings');
    findings.innerHTML = '';
    ((r && r.findings) || []).forEach((f) => {
      const li = document.createElement('li');
      li.textContent = `${f.code}: ${f.detail}`;
      findings.appendChild(li);
    });

    const p = s.plan;
    $('planSection').hidden = !p;
    if (p) {
      $('planId').textContent = `${p.repairId} (expects v${p.expectedVersion}, moves the order to v${p.versionAfter})`;
      const steps = $('planSteps');
      steps.innerHTML = '';
      (p.steps || []).forEach((st) => {
        const li = document.createElement('li');
        li.textContent = `${st.title}: ${st.detail}`;
        steps.appendChild(li);
      });
    }

    fillTable('repairs', (s.repairs || []).map((x) => [
      x.repairId, tag(x.status), 'v' + x.expectedVersion, 'v' + x.versionAfter, x.releasedUnits, (x.cancelLabelIds || []).join(', ') || '-'
    ]));
  }

  // ----- server-sent events -----------------------------------------------------------------------
  function connect() {
    const es = new EventSource('/api/stream');
    es.addEventListener('log', (ev) => addLog(JSON.parse(ev.data)));
    es.addEventListener('state', (ev) => render(JSON.parse(ev.data)));
    es.addEventListener('reset', () => { log.innerHTML = ''; });
    es.onerror = () => { /* EventSource reconnects on its own */ };
  }

  // ----- status pills -----------------------------------------------------------------------------
  // Every lab serves its own page from the same address. If the app behind this tab is replaced by another lab's
  // (Start-Lab does that), reload so the buttons and panels match the app that is now running.
  let loadedVersion = null;
  async function checkVersion() {
    try {
      const c = await (await fetch('/api/config', { cache: 'no-store' })).json();
      if (loadedVersion === null) loadedVersion = c.version;
      else if (c.version !== loadedVersion) location.reload();
    } catch { /* web app restarting */ }
  }

  async function pollStatus() {
    checkVersion();
    try {
      const s = await (await fetch('/api/status')).json();
      document.querySelectorAll('.pill').forEach((p) => {
        p.className = 'pill ' + (s[p.dataset.key] ? 'up' : 'down');
      });
    } catch { /* web app restarting */ }
  }

  // ----- actions ----------------------------------------------------------------------------------
  async function post(url, label) {
    if (busy) return;
    busy = true;
    toast(label + '...');
    try {
      const r = await fetch(url, { method: 'POST' });
      toast(r.ok ? '' : `${label} failed (${r.status}). See the log.`);
    } catch (err) {
      toast(`${label} failed: ${err.message}`);
    } finally {
      busy = false;
    }
  }

  const byKey = {};
  function buildToolbar(actions) {
    const toolbar = $('toolbar');
    const toastEl = $('toast');
    (actions || []).forEach((a) => {
      const b = document.createElement('button');
      b.className = a.style === 'primary' ? '' : a.style;
      b.title = a.hint || '';
      b.innerHTML = '<kbd></kbd><span></span>';
      b.querySelector('kbd').textContent = a.key.toUpperCase();
      b.querySelector('span').textContent = a.label;
      b.onclick = () => post(a.url, a.label);
      toolbar.insertBefore(b, toastEl);
      byKey[a.key.toLowerCase()] = a;
    });
  }

  document.addEventListener('keydown', (e) => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const a = byKey[e.key.toLowerCase()];
    if (a) post(a.url, a.label);
  });

  fetch('/api/config').then((r) => r.json()).then((c) => {
    $('orderId').textContent = c.orderId;
    $('queueName').textContent = c.queue;
    $('version').textContent = '(' + c.version + ')';
    buildToolbar(c.actions);
  }).catch(() => {});

  connect();
  pollStatus();
  setInterval(pollStatus, 2000);
})();
