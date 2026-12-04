// Demo 1 web client. No dependencies.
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
      if (mode === 'system') localStorage.removeItem('demo1-theme');
      else localStorage.setItem('demo1-theme', mode);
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
  const SRC = { operator: 'op', function: 'fn', system: 'sys' };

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

  // ---------------------------------------------------------------- flow animation
  const el = {
    token: $('token'), badge: $('dc-badge'), badgeText: $('dc-text'),
    xMark: $('x-mark'), okMark: $('ok-mark'),
    operator: $('n-operator'), queue: $('n-queue'), fn: $('n-function'), cosmos: $('n-cosmos'),
    queueSub: $('queue-sub'), cosmosSub: $('cosmos-sub'),
    pA: $('pA'), pB: $('pB'), pC: $('pC'), pD: $('pD'), pE: $('pE'),
    slots: [$('slot0'), $('slot1'), $('slot2')]
  };

  let queued = 0;                 // messages currently sitting in the queue
  let lastSettled = false;
  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  const sleep = (ms) => new Promise((r) => setTimeout(r, reduceMotion ? 0 : ms));
  let chain = Promise.resolve();
  const enqueue = (fn) => { chain = chain.then(fn).catch(console.error); return chain; };

  function setToken(x, y, visible) {
    el.token.setAttribute('transform', `translate(${x} ${y})`);
    el.token.setAttribute('opacity', visible ? '1' : '0');
  }

  function travel(pathEl, ms = 520) {
    return new Promise((resolve) => {
      const len = pathEl.getTotalLength();
      if (reduceMotion) { const p = pathEl.getPointAtLength(len); setToken(p.x, p.y, true); resolve(); return; }
      const t0 = performance.now();
      const step = (now) => {
        let k = Math.min(1, (now - t0) / ms);
        k = k < .5 ? 2 * k * k : 1 - Math.pow(-2 * k + 2, 2) / 2;
        const p = pathEl.getPointAtLength(k * len);
        setToken(p.x, p.y, true);
        if (k < 1) requestAnimationFrame(step); else resolve();
      };
      requestAnimationFrame(step);
    });
  }

  function renderQueue() {
    el.slots.forEach((s, i) => s.classList.toggle('full', i < queued));
    el.queueSub.textContent = queued === 0 ? 'queue empty' : queued === 1 ? '1 message' : `${queued} messages`;
  }

  const flash = (node, cls, ms = 700) => { node.classList.add(cls); return sleep(ms).then(() => node.classList.remove(cls)); };

  function clearMarks() {
    el.xMark.classList.remove('show');
    el.okMark.classList.remove('show');
    el.badge.setAttribute('opacity', '0');
    el.badge.classList.remove('retry');
    [el.pA, el.pB, el.pC, el.pD, el.pE].forEach((p) => p.classList.remove('hot', 'hot-red', 'hot-green'));
    [el.operator, el.queue, el.fn, el.cosmos].forEach((n) => n.classList.remove('active', 'err', 'good', 'pulse'));
  }

  function resetVisuals() {
    queued = 0; lastSettled = false;
    clearMarks();
    setToken(100, 170, false);
    renderQueue();
    el.cosmosSub.textContent = '';
  }

  async function onSent() {
    clearMarks();
    lastSettled = false;
    updateDebrief();
    el.operator.classList.add('active');
    el.pA.classList.add('hot');
    setToken(100, 170, true);
    await travel(el.pA, 480);
    setToken(0, 0, false);
    queued += 1;
    renderQueue();
    el.queue.classList.add('active');
    await sleep(150);
    el.operator.classList.remove('active');
    el.pA.classList.remove('hot');
  }

  async function onReceived(e) {
    queued = Math.max(0, queued - 1);
    renderQueue();
    const dc = e.deliveryCount || 1;
    const retry = dc > 1;
    el.xMark.classList.remove('show');
    el.pD.classList.remove('hot-red', 'hot-green');
    el.pE.classList.remove('hot-red');
    el.badgeText.textContent = `deliveryCount ${dc}`;
    el.badge.classList.toggle('retry', retry);
    el.badge.setAttribute('opacity', '1');
    el.queue.classList.add('active');
    el.pB.classList.add('hot');
    setToken(365, 170, true);
    await travel(el.pB, 480);
    el.fn.classList.add('active');
    el.pB.classList.remove('hot');
    el.queue.classList.toggle('active', queued > 0);
    setToken(0, 0, false);
  }

  async function onCommitted() {
    el.pC.classList.add('hot');
    const p = el.pC.getPointAtLength(0);
    setToken(p.x, p.y, true);
    await travel(el.pC, 420);
    setToken(0, 0, false);
    el.pC.classList.remove('hot');
    el.cosmos.classList.add('pulse');
    await sleep(350);
    el.cosmos.classList.remove('pulse');
  }

  async function onInjected() {
    el.fn.classList.remove('active');
    el.fn.classList.add('err');
    el.pD.classList.add('hot-red');
    el.xMark.classList.add('show');          // Complete() never happens
    await sleep(650);
    el.pE.classList.add('hot-red');
    const p = el.pE.getPointAtLength(0);
    setToken(p.x, p.y, true);
    await travel(el.pE, 700);
    setToken(0, 0, false);
    queued += 1;
    renderQueue();
    el.queue.classList.add('active');
    el.queueSub.textContent = 'redelivering…';
    await sleep(600);
    el.fn.classList.remove('err');
    el.pE.classList.remove('hot-red');
  }

  async function onSettled() {
    el.fn.classList.remove('active');
    el.fn.classList.add('good');
    el.pD.classList.add('hot-green');
    el.okMark.classList.add('show');
    lastSettled = true;
    el.queue.classList.toggle('active', queued > 0);
    updateDebrief();
    await sleep(900);
    el.fn.classList.remove('good');
  }

  // ---------------------------------------------------------------- order panel
  const reservedEl = $('reserved'), requestedEl = $('requested'), reservedCard = $('reserved-card');
  const overLine = $('over-line'), attemptsEl = $('attempts'), debrief = $('debrief');
  let currentOrder = null;

  function renderOrder(state) {
    if (!state || !state.exists) {
      currentOrder = null;
      reservedEl.textContent = '–';
      requestedEl.textContent = '–';
      reservedCard.classList.remove('over', 'ok');
      overLine.hidden = true;
      attemptsEl.innerHTML = '<li class="empty">No order yet. Press <b>Reset order</b>.</li>';
      el.cosmosSub.textContent = 'no order';
      updateDebrief();
      return;
    }
    const o = state.order;
    currentOrder = o;
    reservedEl.textContent = o.reserved;
    requestedEl.textContent = o.requested;
    const over = o.reserved > o.requested;
    reservedCard.classList.toggle('over', over);
    reservedCard.classList.toggle('ok', !over && o.reserved === o.requested && o.reserved > 0);
    overLine.hidden = !over;
    el.cosmosSub.textContent = `reserved = ${o.reserved}`;

    attemptsEl.textContent = '';
    if (!o.attempts.length) {
      attemptsEl.innerHTML = '<li class="empty">No deliveries yet.</li>';
    } else {
      o.attempts.forEach((a, i) => {
        const li = document.createElement('li');
        if (/withheld/i.test(a.outcome)) li.className = 'withheld';
        const n = document.createElement('span'); n.className = 'n'; n.textContent = i + 1;
        const what = document.createElement('span'); what.className = 'what';
        what.textContent = `deliveryCount ${a.deliveryCount} · ${a.outcome}`;
        const meta = document.createElement('code');
        meta.textContent = `invocation ${String(a.invocationId).slice(0, 8)}`;
        li.append(n, what, meta);
        attemptsEl.appendChild(li);
      });
    }
    updateDebrief();
  }

  function updateDebrief() {
    const over = currentOrder && currentOrder.reserved > currentOrder.requested;
    debrief.hidden = !(over && lastSettled);
  }

  // ---------------------------------------------------------------- cue text
  const cue = $('cue');
  const setCue = (html) => { cue.innerHTML = html; };
  setCue('Press <b>Reset order</b> to start.');

  // ---------------------------------------------------------------- live feed (SSE)
  const feedPill = document.querySelector('.pill[data-key="feed"]');
  const setPill = (key, ok) => {
    const p = document.querySelector(`.pill[data-key="${key}"]`);
    if (p) { p.classList.toggle('ok', !!ok); p.classList.toggle('down', !ok); }
  };

  function handleLog(e) {
    addLine(e, e.kind === 'sep' ? 'sep' : '');
    switch (e.kind) {
      case 'sent':
      case 'sent-fault':
        enqueue(onSent);
        setCue(e.kind === 'sent-fault'
          ? 'Message sent with a post-commit failure injected. <b>Watch the Reserved counter.</b>'
          : 'Clean run: the message is settled normally. <b>Reserved should stay at 1.</b>');
        break;
      case 'received': enqueue(() => onReceived(e)); break;
      case 'committed': enqueue(onCommitted); break;
      case 'injected':
        enqueue(onInjected);
        setCue('Committed, then <b>Abandon()</b>. Service Bus did exactly what it promised: it redelivers.');
        break;
      case 'settled':
        enqueue(onSettled);
        setCue(currentOrder && currentOrder.reserved > currentOrder.requested
          ? '<b>Reserved is 2 for an order that asked for 1.</b> Every component behaved correctly. The composition did not.'
          : 'Done. Reset and send with the failure to see the difference.');
        break;
      case 'reset-done':
        setCue('Order ready. Press <b>Send message + inject failure</b>.');
        break;
    }
  }

  function connect() {
    const es = new EventSource('/api/stream');
    es.onopen = () => setPill('feed', true);
    es.onerror = () => setPill('feed', false);   // EventSource retries on its own
    es.addEventListener('log', (m) => { try { handleLog(JSON.parse(m.data)); } catch (err) { console.error(err); } });
    es.addEventListener('order', (m) => { try { const s = JSON.parse(m.data); enqueue(() => renderOrder(s)); } catch (err) { console.error(err); } });
    es.addEventListener('reset', () => {
      enqueue(() => {
        resetVisuals();
        if (term.childElementCount) addLine({ source: 'system', level: 'info', text: '────────────  new run  ────────────' }, 'sep');
      });
    });
  }

  // ---------------------------------------------------------------- actions
  const buttons = ['btn-reset', 'btn-send', 'btn-clean'].map($);
  async function act(path, label) {
    buttons.forEach((b) => (b.disabled = true));
    try {
      const r = await fetch(path, { method: 'POST' });
      if (!r.ok) {
        let detail = ''; try { detail = (await r.json()).detail || ''; } catch (e) { }
        addLine({ source: 'system', level: 'error', text: `${label} failed (${r.status}). ${detail}` });
      }
    } catch (err) {
      addLine({ source: 'system', level: 'error', text: `${label} failed: ${err.message}` });
    } finally {
      buttons.forEach((b) => (b.disabled = false));
    }
  }
  const doReset = () => act('/api/reset', 'Reset');
  const doSend = () => act('/api/send', 'Send');
  const doClean = () => act('/api/send?fault=none', 'Send (clean)');

  $('btn-reset').addEventListener('click', doReset);
  $('btn-send').addEventListener('click', doSend);
  $('btn-clean').addEventListener('click', doClean);

  document.addEventListener('keydown', (ev) => {
    if (ev.ctrlKey || ev.metaKey || ev.altKey || ev.repeat) return;
    if (ev.target && /input|textarea|select/i.test(ev.target.tagName)) return;
    const k = ev.key.toLowerCase();
    if (k === 'r') doReset();
    else if (k === 's') doSend();
    else if (k === 'c') doClean();
    else if (k === 'l') clearTerm();
  });

  // ---------------------------------------------------------------- environment status
  async function refreshStatus() {
    try {
      const r = await fetch('/api/status', { cache: 'no-store' });
      const s = await r.json();
      setPill('serviceBus', s.serviceBus);
      setPill('cosmos', s.cosmos);
      setPill('functionHost', s.functionHost);
    } catch (e) {
      ['serviceBus', 'cosmos', 'functionHost'].forEach((k) => setPill(k, false));
    }
  }

  fetch('/api/config').then((r) => r.json()).then((c) => { $('order-id').textContent = c.orderId; }).catch(() => { });
  resetVisuals();
  renderOrder(null);
  connect();
  refreshStatus();
  setInterval(refreshStatus, 3000);
})();
