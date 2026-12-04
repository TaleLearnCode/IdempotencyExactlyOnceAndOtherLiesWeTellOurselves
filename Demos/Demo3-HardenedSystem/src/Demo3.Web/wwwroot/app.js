// Demo 3 web client. No dependencies.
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
      if (mode === 'system') localStorage.removeItem('demo3-theme');
      else localStorage.setItem('demo3-theme', mode);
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
  const SRC = { operator: 'op', function: 'fn', relay: 'rly', carrier: 'car', system: 'sys' };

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
    token: $('token'), badge: $('dc-badge'), badgeText: $('dc-text'), badgeMsg: $('dc-msg'),
    xMark: $('x-mark'), banner: $('banner'), bannerText: $('banner-text'), opLabel: $('op-label'),
    operator: $('n-operator'), queue: $('n-queue'), fn: $('n-function'), partition: $('n-partition'), carrier: $('n-carrier'),
    queueSub: $('queue-sub'), carrierSub: $('carrier-sub'),
    pA: $('pA'), pB: $('pB'), pC: $('pC'), pE: $('pE'), pR: $('pR'),
    slots: [$('slot0'), $('slot1'), $('slot2')],
    chip: { order: $('c-order'), inbox: $('c-inbox'), audit: $('c-audit'), outbox: $('c-outbox') },
    val: { order: $('v-order'), inbox: $('v-inbox'), audit: $('v-audit'), outbox: $('v-outbox') }
  };

  let queued = 0;
  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const sleep = (ms) => new Promise((r) => setTimeout(r, reduceMotion ? 0 : ms));
  let chain = Promise.resolve();
  const enqueue = (fn) => { chain = chain.then(fn).catch(console.error); return chain; };

  function setToken(x, y, visible) {
    el.token.setAttribute('transform', `translate(${x} ${y})`);
    el.token.setAttribute('opacity', visible ? '1' : '0');
  }

  function travel(pathEl, ms = 480) {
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

  function showBanner(text, cls) {
    el.banner.setAttribute('class', 'banner ' + cls);
    el.bannerText.textContent = text;
    el.banner.setAttribute('opacity', '1');
  }

  const CHIP_CLASSES = ['flash-ok', 'flash-dup', 'flash-stale', 'flash-same'];
  function flashChip(name, cls) {
    const c = el.chip[name];
    CHIP_CLASSES.forEach((k) => c.classList.remove(k));
    c.classList.add(cls);
  }

  function clearMarks() {
    el.xMark.classList.remove('show');
    el.xMark.setAttribute('opacity', '0');
    el.banner.setAttribute('opacity', '0');
    el.badge.setAttribute('opacity', '0');
    el.badge.classList.remove('retry');
    [el.pA, el.pB, el.pC, el.pE, el.pR].forEach((p) => p.classList.remove('hot', 'hot-red', 'hot-green'));
    [el.operator, el.queue, el.fn, el.carrier].forEach((n) => n.classList.remove('active', 'err', 'good'));
    el.partition.setAttribute('class', 'partition');
    Object.values(el.chip).forEach((c) => CHIP_CLASSES.forEach((k) => c.classList.remove(k)));
  }

  function resetVisuals() {
    replayed = false;
    queued = 0;
    clearMarks();
    setToken(65, 200, false);
    renderQueue();
    el.opLabel.textContent = ' ';
  }

  const short = (s) => (s ? String(s).slice(0, 8) : '');

  const flow = {
    async sent(e) {
      clearMarks();
      el.opLabel.textContent = `operationId ${e.operationId}  ·  expectedVersion ${e.expectedVersion}  ·  messageId ${short(e.messageId)}`;
      el.operator.classList.add('active');
      el.pA.classList.add('hot');
      setToken(65, 200, true);
      await travel(el.pA, 400);
      setToken(0, 0, false);
      queued += 1;
      renderQueue();
      el.queue.classList.add('active');
      await sleep(120);
      el.operator.classList.remove('active');
      el.pA.classList.remove('hot');
    },

    async received(e) {
      queued = Math.max(0, queued - 1);
      renderQueue();
      const dc = e.deliveryCount || 1;
      el.xMark.setAttribute('opacity', '0');
      el.banner.setAttribute('opacity', '0');
      el.pE.classList.remove('hot-red');
      el.partition.setAttribute('class', 'partition');
      Object.values(el.chip).forEach((c) => CHIP_CLASSES.forEach((k) => c.classList.remove(k)));
      el.opLabel.textContent = `operationId ${e.operationId}  ·  expectedVersion ${e.expectedVersion}  ·  messageId ${short(e.messageId)}`;
      el.badgeText.textContent = `deliveryCount ${dc}`;
      el.badgeMsg.textContent = `messageId ${short(e.messageId)}`;
      el.badge.classList.toggle('retry', dc > 1);
      el.badge.setAttribute('opacity', '1');
      el.queue.classList.add('active');
      el.pB.classList.add('hot');
      setToken(210, 200, true);
      await travel(el.pB, 380);
      el.fn.classList.add('active');
      el.pB.classList.remove('hot');
      el.queue.classList.toggle('active', queued > 0);
      setToken(0, 0, false);
    },

    async intoPartition() {
      el.pC.classList.add('hot');
      setToken(430, 200, true);
      await travel(el.pC, 320);
      setToken(0, 0, false);
      el.pC.classList.remove('hot');
    },

    async accepted(e) {
      await flow.intoPartition();
      el.partition.setAttribute('class', 'partition ok');
      flashChip('order', 'flash-ok');
      await sleep(140);
      flashChip('inbox', 'flash-ok');
      await sleep(140);
      flashChip('outbox', 'flash-ok');
      await sleep(140);
      flashChip('audit', 'flash-ok');
      showBanner(`ACCEPTED · order v${e.versionBefore} → v${e.versionAfter} · one atomic commit`, 'ok');
      await sleep(500);
    },

    async duplicate() {
      await flow.intoPartition();
      el.partition.setAttribute('class', 'partition dup');
      flashChip('inbox', 'flash-dup');
      await sleep(180);
      flashChip('order', 'flash-same');
      showBanner('DUPLICATE · already in the inbox · no business mutation', 'dup');
      await sleep(600);
    },

    async stale(e) {
      await flow.intoPartition();
      el.partition.setAttribute('class', 'partition stale');
      flashChip('order', 'flash-stale');
      flashChip('inbox', 'flash-stale');
      showBanner(`REJECTED_STALE · expected v${e.expectedVersion}, order is v${e.versionBefore}`, 'stale');
      await sleep(600);
    },

    async injected() {
      el.fn.classList.remove('active');
      el.fn.classList.add('err');
      el.xMark.setAttribute('opacity', '1');
      await sleep(500);
      el.pE.classList.add('hot-red');
      setToken(365, 260, true);
      await travel(el.pE, 650);
      setToken(0, 0, false);
      queued += 1;
      renderQueue();
      el.queue.classList.add('active');
      el.queueSub.textContent = 'redelivering…';
      await sleep(450);
      el.fn.classList.remove('err');
    },

    async settled() {
      el.fn.classList.remove('active');
      el.fn.classList.add('good');
      el.queue.classList.toggle('active', queued > 0);
      await sleep(600);
      el.fn.classList.remove('good');
    },

    async relayPublish() {
      flashChip('outbox', 'flash-same');
      el.pR.classList.add('hot');
      setToken(773, 261, true);
      await travel(el.pR, 520);
      setToken(0, 0, false);
      el.carrier.classList.add('active');
      el.pR.classList.remove('hot');
    },

    async carrierCreated() {
      el.carrier.classList.remove('active');
      el.carrier.classList.add('good');
      await sleep(600);
      el.carrier.classList.remove('good');
    },

    async carrierReplayed(e) {
      el.carrier.classList.add('active');
      showBanner(`CARRIER · same key → original ${e.labelId || 'label'} · no second label`, 'dup');
      await sleep(900);
      el.carrier.classList.remove('active');
    },

    async relayDone() {
      flashChip('outbox', 'flash-ok');
      await sleep(250);
    }
  };

  // ---------------------------------------------------------------- scoreboard, chips and record lists
  const sc = {
    reserved: $('sc-reserved'), labels: $('sc-labels'), version: $('sc-version'),
    dups: $('sc-dups'), stale: $('sc-stale'), corrupt: $('sc-corrupt')
  };
  const tileCorrupt = $('tile-corrupt');
  const debrief = $('debrief');
  const inboxList = $('inbox-list'), outboxList = $('outbox-list');
  let lastScore = {};
  let snap = null;
  let replayed = false;   // the carrier has recognised a repeated Idempotency-Key in this run

  function setTile(node, key, value) {
    const text = String(value);
    if (node.textContent !== text) {
      node.textContent = text;
      if (lastScore[key] !== undefined) {
        const tile = node.closest('.tile');
        tile.classList.remove('bump'); void tile.offsetWidth; tile.classList.add('bump');
      }
    }
    lastScore[key] = value;
  }

  function fillList(listEl, rows, emptyText) {
    listEl.textContent = '';
    if (!rows.length) {
      const li = document.createElement('li'); li.className = 'empty'; li.textContent = emptyText; listEl.appendChild(li);
      return;
    }
    rows.forEach(({ text, badge, cls }) => {
      const li = document.createElement('li');
      const code = document.createElement('code'); code.textContent = text; code.title = text;
      const b = document.createElement('span'); b.className = 'badge ' + cls; b.textContent = badge;
      li.append(code, b);
      listEl.appendChild(li);
    });
  }

  function renderSnapshot(s) {
    snap = s;
    if (!s.exists) {
      Object.keys(sc).forEach((k) => { sc[k].textContent = '–'; });
      lastScore = {};
      tileCorrupt.classList.remove('good', 'bad');
      el.val.order.textContent = el.val.inbox.textContent = el.val.audit.textContent = el.val.outbox.textContent = '–';
      el.carrierSub.textContent = s.carrierReachable ? 'no labels' : 'unreachable';
      fillList(inboxList, [], 'No order yet. Press Reset.');
      fillList(outboxList, [], 'No order yet.');
      debrief.hidden = true;
      return;
    }

    const o = s.order, score = s.score;
    setTile(sc.reserved, 'reserved', score.reserved);
    setTile(sc.labels, 'labels', score.labels);
    setTile(sc.version, 'version', score.version);
    setTile(sc.dups, 'dups', score.duplicates);
    setTile(sc.stale, 'stale', score.stale);
    setTile(sc.corrupt, 'corrupt', score.corruption);
    const active = s.inbox.length > 0;
    tileCorrupt.classList.toggle('good', active && score.corruption === 0);
    tileCorrupt.classList.toggle('bad', score.corruption > 0);

    el.val.order.textContent = `v${o.version} · res ${o.reserved}`;
    el.val.inbox.textContent = `${s.inbox.length} record${s.inbox.length === 1 ? '' : 's'}`;
    el.val.audit.textContent = `${s.audit.length} entr${s.audit.length === 1 ? 'y' : 'ies'}`;
    const ob = s.outbox[s.outbox.length - 1];
    el.val.outbox.textContent = !ob ? 'empty' : ob.status === 'Published' ? `→ ${ob.labelId}` : 'pending';
    el.carrierSub.textContent = !s.carrierReachable ? 'unreachable' : s.labels.length ? s.labels.map((l) => l.labelId).join('  ') : 'no labels';

    fillList(inboxList, s.inbox.map((i) => ({
      text: i.operationId,
      badge: i.outcome === 'ACCEPTED' ? 'ACCEPTED' : 'STALE',
      cls: i.outcome === 'ACCEPTED' ? 'accepted' : 'stale'
    })), 'Empty.');
    fillList(outboxList, s.outbox.map((x) => ({
      text: x.operationId,
      badge: x.status === 'Published' ? `PUBLISHED ${x.labelId || ''}`.trim() : 'PENDING',
      cls: x.status === 'Published' ? 'published' : 'pending'
    })), 'Empty.');

    const done = score.duplicates >= 2 && score.stale >= 1 && replayed && score.corruption === 0 && score.labels === 1;
    if (done && debrief.hidden) {
      setCue('<b>Duplicates still happened.</b> Corruption didn\'t. Same failures, different architecture.');
    }
    debrief.hidden = !done;
  }

  // ---------------------------------------------------------------- buttons
  const btn = { reset: $('btn-reset'), a: $('btn-a'), b: $('btn-b'), c: $('btn-c'), d: $('btn-d') };
  let busy = false;
  const updateButtons = () => Object.values(btn).forEach((b) => (b.disabled = busy));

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
  const run = {
    reset: () => act('/api/reset', 'Reset'),
    a: () => act('/api/experiment/a', 'Experiment A'),
    b: () => act('/api/experiment/b', 'Experiment B'),
    c: () => act('/api/experiment/c', 'Experiment C'),
    d: () => act('/api/carrier/replay', 'Carrier replay')
  };
  Object.keys(btn).forEach((k) => btn[k].addEventListener('click', run[k]));

  document.addEventListener('keydown', (ev) => {
    if (ev.ctrlKey || ev.metaKey || ev.altKey || ev.repeat) return;
    if (ev.target && /input|textarea|select/i.test(ev.target.tagName)) return;
    const k = ev.key.toLowerCase();
    if (k === 'l') { clearTerm(); return; }
    if (busy) return;
    if (k === 'r') run.reset();
    else if (k === 'a') run.a();
    else if (k === 'b') run.b();
    else if (k === 'c') run.c();
    else if (k === 'd') run.d();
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
      case 'sent':
        enqueue(() => flow.sent(e));
        if (e.operationId && e.operationId.endsWith(':v2')) {
          setCue('<b>Experiment C.</b> An old command that believes the order is at version 2.');
        } else if (/fault=PostCommitAbandon/.test(e.text)) {
          setCue('<b>Experiment A.</b> Commit, then fail before settlement. Watch the inbox, the order version and the outbox.');
        } else {
          setCue('<b>Experiment B.</b> Same operation, different MessageId. Broker identity says new; business identity says the same.');
        }
        break;
      case 'received': enqueue(() => flow.received(e)); break;
      case 'accepted':
        enqueue(() => flow.accepted(e));
        setCue(`<b>Accepted.</b> Order v${e.versionBefore} → v${e.versionAfter}, inbox and outbox written in one atomic commit.`);
        break;
      case 'duplicate':
        enqueue(() => flow.duplicate(e));
        setCue('<b>Duplicate.</b> No second business mutation.');
        break;
      case 'stale':
        enqueue(() => flow.stale(e));
        setCue('<b>Rejected as stale.</b> That is not duplicate detection. That is state-machine correctness.');
        break;
      case 'injected':
        enqueue(() => flow.injected(e));
        setCue('Committed, then <b>Abandon()</b>. Service Bus does its job and redelivers.');
        break;
      case 'settled': enqueue(() => flow.settled(e)); break;
      case 'relay-publish': enqueue(() => flow.relayPublish(e)); break;
      case 'relay-done': enqueue(() => flow.relayDone(e)); break;
      case 'carrier-created': enqueue(() => flow.carrierCreated(e)); break;
      case 'carrier-replayed':
        replayed = true;
        enqueue(() => flow.carrierReplayed(e));
        enqueue(() => { if (snap) renderSnapshot(snap); });
        setCue('Same Idempotency-Key, <b>same original label</b>. Same intention, same effect.');
        break;
      case 'reset-done':
        setCue('Order ready at version 3. Press <b>A</b>: Redeliver it.');
        break;
    }
  }

  function connect() {
    const es = new EventSource('/api/stream');
    es.onopen = () => setPill('feed', true);
    es.onerror = () => setPill('feed', false);   // EventSource retries on its own
    es.addEventListener('log', (m) => { try { handleLog(JSON.parse(m.data)); } catch (err) { console.error(err); } });
    es.addEventListener('snapshot', (m) => { try { const s = JSON.parse(m.data); enqueue(() => renderSnapshot(s)); } catch (err) { console.error(err); } });
    es.addEventListener('reset', () => {
      enqueue(() => {
        resetVisuals();
        if (term.childElementCount) addLine({ source: 'system', level: 'info', text: '────────────  new run  ────────────' }, 'sep');
      });
    });
  }

  // ---------------------------------------------------------------- environment status
  async function refreshStatus() {
    try {
      const r = await fetch('/api/status', { cache: 'no-store' });
      const s = await r.json();
      setPill('serviceBus', s.serviceBus);
      setPill('cosmos', s.cosmos);
      setPill('functionHost', s.functionHost);
      setPill('carrier', s.carrier);
    } catch (e) {
      ['serviceBus', 'cosmos', 'functionHost', 'carrier'].forEach((k) => setPill(k, false));
    }
  }

  fetch('/api/config').then((r) => r.json()).then((c) => { $('order-id').textContent = c.orderId; }).catch(() => { });
  resetVisuals();
  renderSnapshot({ exists: false, carrierReachable: true });
  connect();
  refreshStatus();
  setInterval(refreshStatus, 3000);
})();
