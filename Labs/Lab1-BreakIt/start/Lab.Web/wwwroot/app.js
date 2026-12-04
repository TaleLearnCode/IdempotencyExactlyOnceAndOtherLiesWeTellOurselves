(() => {
  const $ = (id) => document.getElementById(id);
  const log = $('log');
  let busy = false;

  const fmtTime = (iso) => {
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? '' : d.toLocaleTimeString([], { hour12: false }) + '.' + String(d.getMilliseconds()).padStart(3, '0');
  };
  const short = (s) => (s || '').slice(0, 8);

  function toast(text) { $('toast').textContent = text || ''; }

  // ----- live log ---------------------------------------------------------------------------------
  function addLog(e) {
    const row = document.createElement('div');
    row.className = e.level || 'info';
    row.innerHTML = `<span class="t"></span><span class="src"></span><span class="x"></span>`;
    row.querySelector('.t').textContent = fmtTime(e.at);
    row.querySelector('.src').textContent = e.source || '';
    row.querySelector('.x').textContent = e.text || '';
    log.appendChild(row);
    while (log.childElementCount > 400) log.removeChild(log.firstChild);
    log.scrollTop = log.scrollHeight;
  }

  // ----- order panel ------------------------------------------------------------------------------
  function renderOrder(snapshot) {
    const has = snapshot && snapshot.exists && snapshot.order;
    $('orderEmpty').hidden = !!has;
    $('orderBody').hidden = !has;
    if (!has) return;
    const o = snapshot.order;
    $('requested').textContent = o.requested;
    const reserved = $('reserved');
    reserved.textContent = o.reserved;
    reserved.className = 'big ' + (o.reserved > o.requested ? 'bad' : 'good');
    $('faults').textContent = (o.faultsFired || []).length ? o.faultsFired.join(', ') : '-';
    $('updated').textContent = fmtTime(o.updatedAt);

    const banner = $('orderBanner');
    if (o.reserved > o.requested) {
      banner.hidden = false;
      banner.textContent = `Reserved ${o.reserved} for a request of ${o.requested}: one logical order, ${o.attempts.length} business effects.`;
    } else {
      banner.hidden = true;
    }

    const body = $('attempts');
    body.innerHTML = '';
    (o.attempts || []).forEach((a, i) => {
      const tr = document.createElement('tr');
      [i + 1, a.deliveryCount, short(a.invocationId), a.outcome].forEach((v) => {
        const td = document.createElement('td');
        td.textContent = v;
        tr.appendChild(td);
      });
      body.appendChild(tr);
    });
  }

  // ----- labels panel -----------------------------------------------------------------------------
  function renderLabels(snapshot) {
    const labels = (snapshot && snapshot.labels) || [];
    $('labelsEmpty').hidden = labels.length > 0;
    $('labelsEmpty').textContent = snapshot && snapshot.reachable === false ? 'Carrier not reachable.' : 'No labels.';
    const banner = $('labelsBanner');
    if (labels.length > 1) {
      banner.hidden = false;
      banner.textContent = `One order, ${labels.length} labels: the carrier shipped it ${labels.length} times.`;
    } else {
      banner.hidden = true;
    }
    const list = $('labels');
    list.innerHTML = '';
    labels.forEach((l) => {
      const li = document.createElement('li');
      li.innerHTML = '<span class="id"></span><span class="meta"></span>';
      li.querySelector('.id').textContent = l.labelId;
      li.querySelector('.meta').textContent = `request ${l.requestId} at ${fmtTime(l.createdAt)}`;
      list.appendChild(li);
    });
  }

  // ----- server-sent events -----------------------------------------------------------------------
  function connect() {
    const es = new EventSource('/api/stream');
    es.addEventListener('log', (ev) => addLog(JSON.parse(ev.data)));
    es.addEventListener('order', (ev) => renderOrder(JSON.parse(ev.data)));
    es.addEventListener('labels', (ev) => renderLabels(JSON.parse(ev.data)));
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
        const up = !!s[p.dataset.key];
        p.className = 'pill ' + (up ? 'up' : 'down');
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

  const actions = {
    reset: () => post('/api/reset', 'Resetting'),
    clean: () => post('/api/send?fault=none', 'Sending'),
    abandon: () => post('/api/send?fault=PostCommitAbandon', 'Sending'),
    stall: () => post('/api/send?fault=CarrierCommitThenDelay', 'Sending')
  };
  $('btnReset').onclick = actions.reset;
  $('btnClean').onclick = actions.clean;
  $('btnAbandon').onclick = actions.abandon;
  $('btnStall').onclick = actions.stall;

  document.addEventListener('keydown', (e) => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const k = e.key.toLowerCase();
    if (k === 'r') actions.reset();
    else if (k === '1') actions.clean();
    else if (k === '2') actions.abandon();
    else if (k === '3') actions.stall();
  });

  fetch('/api/config').then((r) => r.json()).then((c) => {
    $('orderId').textContent = c.orderId;
    $('queueName').textContent = c.queue;
  }).catch(() => {});

  connect();
  pollStatus();
  setInterval(pollStatus, 2000);
})();
