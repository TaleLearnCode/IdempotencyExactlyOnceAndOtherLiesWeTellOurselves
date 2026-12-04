// Demo 4 web client. No dependencies.
(() => {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const root = document.documentElement;

  // ---------------------------------------------------------------- theme (system -> light -> dark)
  const MODES = ['system', 'light', 'dark'];
  const themeBtn = $('theme');
  function applyTheme(mode) {
    root.setAttribute('data-theme', mode);
    themeBtn.title = 'Theme: ' + mode;
    try {
      if (mode === 'system') localStorage.removeItem('demo4-theme');
      else localStorage.setItem('demo4-theme', mode);
    } catch (e) { }
  }
  themeBtn.addEventListener('click', () => {
    const cur = root.getAttribute('data-theme') || 'system';
    applyTheme(MODES[(MODES.indexOf(cur) + 1) % MODES.length]);
  });
  themeBtn.title = 'Theme: ' + (root.getAttribute('data-theme') || 'system');

  // ---------------------------------------------------------------- terminal
  const term = $('term');
  const MAX_LINES = 500;
  const SRC = { operator: 'op', reconciler: 'rec', carrier: 'car', system: 'sys' };

  function stamp(d) {
    const t = d ? new Date(d) : new Date();
    const p = (n, w = 2) => String(n).padStart(w, '0');
    return `${p(t.getHours())}:${p(t.getMinutes())}:${p(t.getSeconds())}.${p(t.getMilliseconds(), 3)}`;
  }

  function addLine(e) {
    const row = document.createElement('div');
    row.className = `line ${e.source || 'system'} ${e.level || 'info'}`;
    const ts = document.createElement('span'); ts.className = 'ts'; ts.textContent = stamp(e.at);
    const src = document.createElement('span'); src.className = 'src'; src.textContent = SRC[e.source] || 'sys';
    const msg = document.createElement('span'); msg.className = 'msg'; msg.textContent = e.text || '';
    row.append(ts, src, msg);
    const stick = term.scrollHeight - term.scrollTop - term.clientHeight < 40;
    term.appendChild(row);
    while (term.childElementCount > MAX_LINES) term.firstElementChild.remove();
    if (stick) term.scrollTop = term.scrollHeight;
  }

  $('btn-clear').addEventListener('click', () => { term.textContent = ''; });

  // ---------------------------------------------------------------- state + helpers
  let snap = null;    // latest snapshot from the server
  let recon = null;   // latest reconcile result
  let plan = null;    // latest plan

  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const cue = $('cue');
  const setCue = (html) => { cue.innerHTML = html; };

  function bump(el) {
    if (reduceMotion) return;
    el.classList.remove('bump');
    void el.offsetWidth;
    el.classList.add('bump');
  }

  function setText(el, text) {
    if (el.textContent !== String(text)) {
      el.textContent = text;
      bump(el);
    }
  }

  const labelEls = new Map();

  function renderLabels(list) {
    const ul = $('labels');
    const seen = new Set();
    list.forEach((l) => {
      let li = labelEls.get(l.labelId);
      if (!li) {
        li = document.createElement('li');
        li.innerHTML = '<span class="lid"></span><span class="lstat"></span>';
        li.querySelector('.lid').textContent = l.labelId;
        li.classList.add('fresh');
        ul.appendChild(li);
        labelEls.set(l.labelId, li);
      }
      li.classList.toggle('cancelled', l.status === 'Cancelled');
      li.querySelector('.lstat').textContent = l.status;
      seen.add(l.labelId);
    });
    for (const [id, li] of [...labelEls]) {
      if (!seen.has(id)) { li.remove(); labelEls.delete(id); }
    }
    $('labels-empty').hidden = list.length > 0;
  }

  function renderList(ul, items, emptyText, build) {
    ul.textContent = '';
    if (!items.length) {
      const li = document.createElement('li');
      li.className = 'empty';
      li.textContent = emptyText;
      ul.appendChild(li);
      return;
    }
    items.forEach((x) => ul.appendChild(build(x)));
  }

  // ---------------------------------------------------------------- snapshot -> picture
  function activeLabelsOf(s) { return (s.labels || []).filter((l) => l.status === 'Active'); }

  function sigSnapshot(s) {
    if (!s || !s.order) return '';
    return `${s.order.version}|${s.order.reserved}|${activeLabelsOf(s).map((l) => l.labelId).join(',')}`;
  }
  function sigRecon(r) { return `${r.orderVersion}|${r.reserved}|${(r.activeLabelIds || []).join(',')}`; }

  function renderSnapshot(s) {
    snap = s;
    const o = s.order;
    const active = activeLabelsOf(s);

    if (!o) {
      ['ns-reserved', 'ns-requested', 'ns-version', 'car-active'].forEach((id) => { $(id).textContent = '–'; });
      $('p-northstar').className = 'panel';
      $('p-carrier').className = 'panel';
    } else {
      setText($('ns-reserved'), o.reserved);
      $('ns-requested').textContent = o.requested;
      $('ns-expected').textContent = o.requested;
      setText($('ns-version'), 'v' + o.version);
      $('p-northstar').className = 'panel ' + (o.reserved === o.requested ? 'good' : 'bad');
      setText($('car-active'), active.length);
      $('p-carrier').className = 'panel ' + (active.length === 1 ? 'good' : 'bad');
    }

    renderLabels(s.labels || []);

    renderList($('repair-list'), s.repairs || [], 'None.', (r) => {
      const li = document.createElement('li');
      li.className = 'stack';
      const top = document.createElement('div');
      top.style.cssText = 'display:flex;justify-content:space-between;gap:8px;width:100%;align-items:center';
      const code = document.createElement('code'); code.textContent = r.repairId;
      const b = document.createElement('span'); b.className = 'badge ' + String(r.status).toLowerCase(); b.textContent = r.status.toUpperCase();
      top.append(code, b);
      const meta = document.createElement('span'); meta.className = 'meta';
      meta.textContent = `v${r.expectedVersion} → v${r.versionAfter} · released ${r.releasedUnits} · keep ${r.preserveLabelId || '–'} · cancel ${(r.cancelLabelIds || []).join(', ') || '–'}`;
      li.append(top, meta);
      return li;
    });

    renderList($('audit-list'), s.audits || [], 'Empty.', (a) => {
      const li = document.createElement('li');
      li.className = 'stack';
      const code = document.createElement('code'); code.textContent = a.action;
      const meta = document.createElement('span'); meta.className = 'meta'; meta.textContent = a.detail;
      li.append(code, meta);
      return li;
    });

    renderPlanTicks();
    checkOld();
    updateDebrief();
  }

  // ---------------------------------------------------------------- verdict (reconcile result)
  function renderRecon(r) {
    recon = r;
    const mid = $('mid');
    mid.className = 'mid ' + (r.status === 'CONSISTENT' ? 'good' : 'bad');
    $('verdict-badge').textContent = r.status;
    renderList($('findings'), r.findings || [], '', (f) => {
      const li = document.createElement('li');
      const b = document.createElement('b'); b.textContent = f.title;
      const s = document.createElement('span'); s.textContent = f.detail;
      li.append(b, s);
      return li;
    });
    if (r.status === 'CONSISTENT') {
      $('findings').textContent = '';
      const li = document.createElement('li');
      li.textContent = 'Northstar, carrier and expected state agree.';
      $('findings').appendChild(li);
    }
    bump($('verdict-badge'));
    checkOld();
    updateDebrief();
  }

  // The verdict is a photograph. If the world moved since it was taken, say so.
  function checkOld() {
    if (!recon || !snap || !snap.order) return;
    $('mid').classList.toggle('old', sigRecon(recon) !== sigSnapshot(snap));
  }

  function updateDebrief() {
    const done = snap && (snap.repairs || []).some((r) => r.status === 'Completed');
    const ok = recon && recon.status === 'CONSISTENT' && !$('mid').classList.contains('old');
    $('debrief').hidden = !(done && ok);
  }

  // ---------------------------------------------------------------- plan checklist
  function renderPlan(p) {
    plan = p;
    if (!p) return;
    $('plan-guard').textContent = `${p.repairId}  ·  guard: expectedVersion ${p.expectedVersion} → v${p.versionAfter}`;
    const ul = $('plan-list');
    ul.textContent = '';
    (p.steps || []).forEach((s, i) => {
      const li = document.createElement('li');
      li.dataset.step = s.id;
      li.dataset.index = i;
      const box = document.createElement('span'); box.className = 'box'; box.textContent = '✓';
      const t = document.createElement('span'); t.className = 't'; t.textContent = s.title;
      const d = document.createElement('span'); d.className = 'd'; d.textContent = s.detail;
      li.append(box, t, d);
      ul.appendChild(li);
    });
    renderPlanTicks();
  }

  function renderPlanTicks() {
    if (!plan || !snap) return;
    const record = (snap.repairs || []).find((r) => r.repairId === plan.repairId);
    const labels = new Map((snap.labels || []).map((l) => [l.labelId, l.status]));
    document.querySelectorAll('#plan-list li[data-step]').forEach((li) => {
      const step = plan.steps[Number(li.dataset.index)];
      const id = ((step && step.title.match(/L-\d+/)) || [])[0];
      let done = false;
      switch (li.dataset.step) {
        case 'cancel': done = labels.get(id) === 'Cancelled'; break;
        case 'preserve': done = !!record && labels.get(id) === 'Active'; break;
        case 'release':
        case 'audit': done = !!record; break;
      }
      li.classList.toggle('done', done);
    });
  }

  function clearVisuals() {
    recon = null;
    plan = null;
    $('mid').className = 'mid';
    $('verdict-badge').textContent = 'NOT RECONCILED';
    $('findings').textContent = '';
    $('plan-guard').textContent = 'No plan yet.';
    renderList($('plan-list'), [], 'Reconcile, then Plan.', () => document.createElement('li'));
    $('debrief').hidden = true;
  }

  // ---------------------------------------------------------------- cues, driven by what the server logs
  const CUES = {
    'reset-done': 'The damage is done. Press <b>Reconcile</b> (C) to look at all three views.',
    'planned': 'Read the plan. It changes <b>nothing</b> until you apply it (A).',
    'repair-committed': 'Northstar side committed in one transaction. The carrier call is next.',
    'repair-complete': 'Repair applied. Press <b>Reconcile again</b> (V) to prove it.',
    'repair-crash': 'Crashed halfway. <b>Reconcile</b> (C) shows a half-repaired world; <b>Replay repair</b> (Y) finishes it.',
    'repair-resume': 'Resumed from the repair record. Only the missing half ran. Reconcile again (V).',
    'repair-duplicate': 'Duplicate repair recognised. <b>Nothing changed.</b>',
    'repair-stale': 'Stale plan rejected. The guard held. Reconcile again before repairing.'
  };

  // ---------------------------------------------------------------- live feed (server-sent events)
  const feedPill = document.querySelector('.pill[data-key="feed"]');
  const setPill = (key, ok) => {
    const p = document.querySelector(`.pill[data-key="${key}"]`);
    if (!p) return;
    p.classList.toggle('ok', !!ok);
    p.classList.toggle('down', !ok);
  };

  function connect() {
    const es = new EventSource('/api/stream');
    es.onopen = () => setPill('feed', true);
    es.onerror = () => setPill('feed', false);   // EventSource reconnects by itself
    es.addEventListener('log', (m) => {
      const e = JSON.parse(m.data);
      addLine(e);
      if (CUES[e.kind]) setCue(CUES[e.kind]);
    });
    es.addEventListener('snapshot', (m) => renderSnapshot(JSON.parse(m.data)));
    es.addEventListener('reconcile', (m) => {
      const r = JSON.parse(m.data);
      renderRecon(r);
      setCue(r.status === 'CONSISTENT'
        ? 'Consistent. Now try retry safety: <b>Replay repair</b> (Y) or <b>Old plan arrives</b> (S).'
        : 'Mismatch found. Press <b>Plan repair</b> (P).');
    });
    es.addEventListener('plan', (m) => renderPlan(JSON.parse(m.data)));
    es.addEventListener('reset', () => {
      term.textContent = '';
      clearVisuals();
    });
  }

  // ---------------------------------------------------------------- buttons
  const buttons = [...document.querySelectorAll('.btn')];
  let busy = false;

  async function call(url) {
    if (busy) return;
    busy = true;
    buttons.forEach((b) => { b.disabled = true; });
    try {
      await fetch(url, { method: 'POST' });
    } catch (e) {
      addLine({ source: 'system', level: 'error', text: `${url} failed: ${e.message}` });
    } finally {
      busy = false;
      buttons.forEach((b) => { b.disabled = false; });
    }
  }

  const actions = {
    reset: () => call('/api/reset'),
    reconcile: () => call('/api/reconcile'),
    plan: () => call('/api/plan'),
    repair: () => call('/api/repair'),
    verify: () => call('/api/reconcile'),
    replay: () => call('/api/repair'),
    crash: () => call('/api/repair?fault=crash-after-commit'),
    stale: () => call('/api/repair/stale')
  };
  Object.keys(actions).forEach((k) => $('btn-' + k).addEventListener('click', actions[k]));

  const KEYS = { r: 'reset', c: 'reconcile', p: 'plan', a: 'repair', v: 'verify', y: 'replay', k: 'crash', s: 'stale' };
  document.addEventListener('keydown', (ev) => {
    if (ev.ctrlKey || ev.metaKey || ev.altKey) return;
    const k = ev.key.toLowerCase();
    if (k === 'l') { term.textContent = ''; return; }
    if (KEYS[k]) { ev.preventDefault(); actions[KEYS[k]](); }
  });

  // ---------------------------------------------------------------- environment status
  async function pollStatus() {
    try {
      const r = await fetch('/api/status');
      const s = await r.json();
      setPill('cosmos', s.cosmos);
      setPill('carrier', s.carrier);
    } catch (e) {
      setPill('cosmos', false);
      setPill('carrier', false);
    }
  }

  setCue('Press <b>Seed the incident</b> (R) to start.');
  pollStatus();
  setInterval(pollStatus, 3000);
  connect();
})();
