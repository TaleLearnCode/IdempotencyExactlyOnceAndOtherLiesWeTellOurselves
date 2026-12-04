// Demo 2 web client. No dependencies.
(() => {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const root = document.documentElement;
  const SVG_NS = 'http://www.w3.org/2000/svg';

  // ---------------------------------------------------------------- theme (system -> light -> dark)
  const MODES = ['system', 'light', 'dark'];
  const themeBtn = $('theme');
  function applyTheme(mode) {
    root.setAttribute('data-theme', mode);
    themeBtn.title = 'Theme: ' + mode;
    try {
      if (mode === 'system') localStorage.removeItem('demo2-theme');
      else localStorage.setItem('demo2-theme', mode);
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
  const SRC = { operator: 'op', northstar: 'ns', carrier: 'car', system: 'sys' };

  function stamp(d) {
    const t = d ? new Date(d) : new Date();
    const p = (n, w = 2) => String(n).padStart(w, '0');
    return `${p(t.getHours())}:${p(t.getMinutes())}:${p(t.getSeconds())}.${p(t.getMilliseconds(), 3)}`;
  }

  function addLine(e, extraClass) {
    const row = document.createElement('div');
    row.className = `line ${e.source || 'system'} ${e.level || 'info'} ${extraClass || ''}`;
    const ts = document.createElement('span'); ts.className = 'ts'; ts.textContent = stamp(e.at);
    const src = document.createElement('span'); src.className = 'src'; src.textContent = SRC[e.source] || 'sys';
    const msg = document.createElement('span'); msg.className = 'msg'; msg.textContent = e.text || '';
    row.append(ts, src, msg);
    const stick = term.scrollHeight - term.scrollTop - term.clientHeight < 40;
    term.appendChild(row);
    while (term.childElementCount > MAX_LINES) term.firstElementChild.remove();
    if (stick) term.scrollTop = term.scrollHeight;
  }

  function clearTerm() { term.textContent = ''; }
  $('btn-clear').addEventListener('click', clearTerm);

  // ---------------------------------------------------------------- animation queue
  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const sleep = (ms) => new Promise((r) => setTimeout(r, reduceMotion ? 0 : ms));
  let chain = Promise.resolve();
  const enqueue = (fn) => { chain = chain.then(fn).catch(console.error); return chain; };

  // ---------------------------------------------------------------- wait meter (wall clock, not queued)
  const meter = $('meter'), mFill = $('meter-fill'), mTime = $('meter-time'), mLabel = $('meter-label');
  let timeoutMs = 5000, meterStart = 0, meterRaf = 0;

  function meterTick() {
    const elapsed = performance.now() - meterStart;
    const k = Math.min(1, elapsed / timeoutMs);
    mFill.style.width = (k * 100) + '%';
    mTime.textContent = `${(elapsed / 1000).toFixed(1)} s / ${(timeoutMs / 1000).toFixed(1)} s`;
    if (meter.classList.contains('waiting')) meterRaf = requestAnimationFrame(meterTick);
  }
  function meterBegin(ms) {
    if (ms) timeoutMs = ms;
    cancelAnimationFrame(meterRaf);
    meterStart = performance.now();
    meter.className = 'meter waiting';
    mLabel.textContent = 'Northstar is waiting for the carrier…';
    meterTick();
  }
  function meterEnd(kind, ms) {
    cancelAnimationFrame(meterRaf);
    if (kind === 'timeout') {
      meter.className = 'meter timeout';
      mLabel.textContent = 'No answer. Outcome unknown.';
      mTime.textContent = `gave up at ${(timeoutMs / 1000).toFixed(1)} s`;
    } else {
      meter.className = 'meter done';
      mFill.style.width = '100%';
      mLabel.textContent = 'Answer received';
      mTime.textContent = `answered in ${ms ?? '?'} ms`;
    }
  }
  function meterIdle() {
    cancelAnimationFrame(meterRaf);
    meter.className = 'meter';
    mFill.style.width = '0';
    mLabel.textContent = 'Northstar is idle';
    mTime.textContent = '–';
  }

  // ---------------------------------------------------------------- sequence diagram
  const items = $('seq-items');
  const LANE = { N: 150, C: 850 };
  const TOP = 130, STEP = 58;
  let row = 0, pending = null, commitCount = 0;

  const svg = (name, attrs, text) => {
    const e = document.createElementNS(SVG_NS, name);
    for (const k in attrs) e.setAttribute(k, attrs[k]);
    if (text != null) e.textContent = text;
    return e;
  };
  const show = (g) => requestAnimationFrame(() => requestAnimationFrame(() => g.classList.add('in')));

  function clearSeq() {
    items.textContent = '';
    row = 0; pending = null; commitCount = 0;
  }

  function addArrow(dir, label, cls) {
    const y = TOP + row * STEP; row++;
    const toCarrier = dir === 'NtoC';
    const x1 = toCarrier ? 178 : 822;
    const x2 = toCarrier ? 822 : 178;
    const s = toCarrier ? 1 : -1;
    const g = svg('g', { class: 'arrow ' + (cls || '') });
    g.appendChild(svg('line', { x1, y1: y, x2: x2 - s * 12, y2: y }));
    g.appendChild(svg('polygon', { points: `${x2},${y} ${x2 - s * 18},${y - 9} ${x2 - s * 18},${y + 9}` }));
    const t = svg('text', { class: 'arrow-label', x: 500, y: y - 12 }, label);
    g.appendChild(t);
    items.appendChild(g);
    show(g);
    return { g, y, label: t };
  }

  function addNote(lane, text, cls) {
    const y = TOP + row * STEP; row++;
    const cx = LANE[lane];
    const g = svg('g', { class: 'note ' + (cls || '') });
    g.appendChild(svg('rect', { x: cx - 125, y: y - 20, width: 250, height: 40, rx: 10 }));
    g.appendChild(svg('text', { x: cx, y }, text));
    items.appendChild(g);
    show(g);
    return g;
  }

  function markLost(p) {
    p.g.classList.remove('pending');
    p.g.classList.add('lost');
    p.label.textContent = 'response never arrives';
    const x = svg('g', { class: 'xmark' });
    x.appendChild(svg('circle', { cx: 500, cy: p.y, r: 18 }));
    x.appendChild(svg('path', { d: `M493 ${p.y - 7} L507 ${p.y + 7} M507 ${p.y - 7} L493 ${p.y + 7}` }));
    items.appendChild(x);
  }

  const seq = {
    async request(e) {
      if (!e.attempt || e.attempt === 1) clearSeq();
      const n = e.attempt || 1;
      addArrow('NtoC', `POST /labels · attempt ${n}`, n > 1 ? 'retry' : '');
      await sleep(450);
    },
    async committed(e) {
      commitCount += 1;
      addNote('C', `creates ${e.labelId}`, commitCount === 1 ? 'ok' : 'bad');
      await sleep(450);
    },
    async stalling(e) {
      pending = addArrow('CtoN', `201 Created ${e.labelId} · held back`, 'pending');
      await sleep(300);
    },
    async timeout() {
      if (pending) { markLost(pending); pending = null; }
      addNote('N', 'TIMEOUT · outcome unknown', 'bad');
      await sleep(400);
    },
    async retryWait() {
      addNote('N', 'failed? just try again', 'warn');
      await sleep(350);
    },
    async response(e) {
      addArrow('CtoN', `201 Created ${e.labelId}`, 'ok');
      await sleep(300);
    }
  };

  // ---------------------------------------------------------------- side panels
  const labelsCard = $('labels-card'), labelCount = $('label-count'), chips = $('chips'), overLine = $('over-line');
  const attemptsEl = $('attempts'), debrief = $('debrief');
  let labels = [], state = { attempts: [], canRetry: false }, lastChipKey = '';

  function renderLabels(s) {
    labels = (s && s.labels) || [];
    labelCount.textContent = s && s.reachable === false ? '–' : String(labels.length);
    const key = labels.map((l) => l.labelId).join(',');
    if (key !== lastChipKey) {
      lastChipKey = key;
      chips.textContent = '';
      labels.forEach((l, i) => {
        const c = document.createElement('span');
        c.className = 'chip' + (i > 0 ? ' dup' : '');
        c.textContent = l.labelId;
        chips.appendChild(c);
      });
    }
    const over = labels.length > 1;
    labelsCard.classList.toggle('over', over);
    labelsCard.classList.toggle('ok', labels.length === 1);
    overLine.hidden = !over;
    updateDebrief();
  }

  function renderState(s) {
    state = s || { attempts: [], canRetry: false };
    if (state.timeoutMs) timeoutMs = state.timeoutMs;
    attemptsEl.textContent = '';
    if (!state.attempts.length) {
      attemptsEl.innerHTML = '<li class="empty">No requests yet.</li>';
    } else {
      state.attempts.forEach((a) => {
        const li = document.createElement('li');
        li.className = a.outcome;
        const n = document.createElement('span'); n.className = 'n'; n.textContent = a.number;
        const what = document.createElement('span'); what.className = 'what';
        what.textContent =
          a.outcome === 'created' ? `201 Created ${a.labelId} · ${a.ms} ms` :
          a.outcome === 'timeout' ? `Timed out after ${(a.ms / 1000).toFixed(1)} s` :
          a.outcome === 'pending' ? 'Waiting for the carrier…' : 'Error';
        const meta = document.createElement('code');
        meta.textContent = `request ${a.requestId}`;
        li.append(n, what, meta);
        attemptsEl.appendChild(li);
      });
    }
    updateButtons();
    updateDebrief();
  }

  function updateDebrief() {
    const last = state.attempts[state.attempts.length - 1];
    debrief.hidden = !(labels.length > 1 && state.attempts.length >= 2 && last && last.outcome === 'created');
  }

  // ---------------------------------------------------------------- buttons
  const btn = { reset: $('btn-reset'), send: $('btn-send'), retry: $('btn-retry'), clean: $('btn-clean') };
  let busy = false;
  function updateButtons() {
    btn.reset.disabled = btn.send.disabled = btn.clean.disabled = busy;
    btn.retry.disabled = busy || !state.canRetry;
  }

  async function act(path, label) {
    busy = true; updateButtons();
    try {
      const r = await fetch(path, { method: 'POST' });
      if (!r.ok) {
        let detail = ''; try { detail = (await r.json()).detail || ''; } catch (e) { }
        addLine({ source: 'system', level: 'error', text: `${label} failed (${r.status}). ${detail}` });
      }
    } catch (err) {
      addLine({ source: 'system', level: 'error', text: `${label} failed: ${err.message}` });
    } finally {
      busy = false; updateButtons();
    }
  }
  const doReset = () => act('/api/reset', 'Reset');
  const doSend = () => act('/api/ship', 'Send');
  const doRetry = () => { if (!btn.retry.disabled) act('/api/retry', 'Retry'); };
  const doClean = () => act('/api/ship?fault=none', 'Send (clean)');

  btn.reset.addEventListener('click', doReset);
  btn.send.addEventListener('click', doSend);
  btn.retry.addEventListener('click', doRetry);
  btn.clean.addEventListener('click', doClean);

  document.addEventListener('keydown', (ev) => {
    if (ev.ctrlKey || ev.metaKey || ev.altKey || ev.repeat) return;
    if (ev.target && /input|textarea|select/i.test(ev.target.tagName)) return;
    const k = ev.key.toLowerCase();
    if (k === 'r' && !btn.reset.disabled) doReset();
    else if (k === 's' && !btn.send.disabled) doSend();
    else if (k === 't') doRetry();
    else if (k === 'c' && !btn.clean.disabled) doClean();
    else if (k === 'l') clearTerm();
  });

  // ---------------------------------------------------------------- cue text
  const cue = $('cue');
  const setCue = (html) => { cue.innerHTML = html; };
  setCue('Press <b>Reset order</b> to start.');

  // ---------------------------------------------------------------- live feed (SSE)
  const setPill = (key, ok) => {
    const p = document.querySelector(`.pill[data-key="${key}"]`);
    if (p) { p.classList.toggle('ok', !!ok); p.classList.toggle('down', !ok); }
  };

  function handleLog(e) {
    addLine(e);
    switch (e.kind) {
      case 'request':
        meterBegin(e.ms);
        enqueue(() => seq.request(e));
        setCue(e.attempt > 1
          ? 'Naive retry in flight: a brand-new request. <b>No identity, no way to say "this is the same shipment".</b>'
          : 'Request sent. <b>Northstar is waiting for the carrier…</b>');
        break;
      case 'committed':
        enqueue(() => seq.committed(e));
        break;
      case 'stalling':
        enqueue(() => seq.stalling(e));
        setCue('The carrier has <b>committed the label</b>, but the response is stuck. Northstar still waits…');
        break;
      case 'timeout':
        meterEnd('timeout');
        enqueue(() => seq.timeout(e));
        setCue('<b>A timeout does not mean failure. It means: I don\'t know.</b> Press <b>Naive retry</b> (T) when you are ready.');
        break;
      case 'retry-wait':
        enqueue(() => seq.retryWait(e));
        break;
      case 'response':
        meterEnd('done', e.ms);
        enqueue(() => seq.response(e));
        setCue(e.attempt > 1
          ? '<b>Two labels for one order.</b> The first request did not fail. Our observation of it did.'
          : 'Clean run: one request, one label. Reset and send with the stall to see the difference.');
        break;
      case 'reset-done':
        setCue('Order ready. Press <b>Send ship request</b>. The carrier will commit the label, then hold its response back.');
        break;
    }
  }

  function connect() {
    const es = new EventSource('/api/stream');
    es.onopen = () => setPill('feed', true);
    es.onerror = () => setPill('feed', false);   // EventSource retries on its own
    es.addEventListener('log', (m) => { try { handleLog(JSON.parse(m.data)); } catch (err) { console.error(err); } });
    es.addEventListener('labels', (m) => { try { const s = JSON.parse(m.data); enqueue(() => renderLabels(s)); } catch (err) { console.error(err); } });
    es.addEventListener('state', (m) => { try { const s = JSON.parse(m.data); enqueue(() => renderState(s)); } catch (err) { console.error(err); } });
    es.addEventListener('reset', () => {
      meterIdle();
      enqueue(() => {
        clearSeq();
        if (term.childElementCount) addLine({ source: 'system', level: 'info', text: '────────────  new run  ────────────' }, 'sep');
      });
    });
  }

  // ---------------------------------------------------------------- environment status
  async function refreshStatus() {
    try {
      const r = await fetch('/api/status', { cache: 'no-store' });
      const s = await r.json();
      setPill('carrier', s.carrier);
    } catch (e) {
      setPill('carrier', false);
    }
  }

  fetch('/api/config').then((r) => r.json()).then((c) => {
    $('order-id').textContent = c.orderId;
    if (c.timeoutMs) timeoutMs = c.timeoutMs;
  }).catch(() => { });
  meterIdle();
  renderLabels({ reachable: true, labels: [] });
  renderState({ attempts: [], canRetry: false });
  connect();
  refreshStatus();
  setInterval(refreshStatus, 3000);
})();
