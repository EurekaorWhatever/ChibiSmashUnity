/* Chibi Clash web first launch (docs/web-onboarding.md).
   A first-time visitor answers the game's first two questions (age, then language) on HTML screens while the game
   downloads; the name step stays in the game. Same steps, checks, wording and layout as GameManager.Online.cs AgeDialog
   and GameManager.Language.cs LanguageDialog. Answers go to the game as {"v":1,"age":N,"lang":"th"}: localStorage
   "chibi.pendingOnboarding" (taken by the game at startup) and SendMessage('GameManager','WebOnboardingDone',json).
   The game calls window.ChibiOnboardingApplied() (Plugins/WebGL/ChibiOnboarding.jslib) once age and language are saved.
   Text: TemplateData/onboarding-strings.js (written by Editor/WebOnboardingBuild.cs from Resources/Loc), else English.
   index.html calls ChibiOnboarding.start({root, lang}), .progress(p), .unityReady(instance), .failed(message). */
(function () {
  'use strict';
  var W = window, D = document, NAV = W.navigator || {};
  var CODES = ['en', 'th', 'zh', 'ja', 'ko', 'es', 'pt', 'fr', 'de', 'ru', 'it', 'tr', 'id', 'vi', 'ms', 'tl'];
  var MAX_AGE = 120, ROWS = 7, GM = 'GameManager';
  var K_DONE = 'chibi.onboarded', K_PEND = 'chibi.pendingOnboarding';
  // Fallbacks only: onboarding-strings.js replaces both with Resources/Loc (languages.json order and every table).
  var FALLBACK = 'zh,Chinese,中文|en,English,English|fr,French,français|de,German,Deutsch|id,Indonesian,Bahasa Indonesia|it,Italian,italiano|ja,Japanese,日本語|ko,Korean,한국어|ms,Malay,Bahasa Melayu|pt,Portuguese,português|ru,Russian,русский|es,Spanish,español|tl,Tagalog,Tagalog|th,Thai,ไทย|tr,Turkish,Türkçe|vi,Vietnamese,Tiếng Việt'
    .split('|').map(function (r) { r = r.split(','); return { code: r[0], name: r[1], native: r[2] }; });
  var EN = {
    'onboarding.welcome': 'WELCOME!', 'age.title': 'HOW OLD ARE YOU?',
    'age.body': 'Every age can play every mode. Your age is recorded with your player name for game statistics.',
    'age.error': 'Type your age, or set it with the D-pad.', 'common.next': 'NEXT',
    'age.pad_hint': 'Gamepad: D-pad up/down changes it by 1, left/right by 10 · A = next',
    'lang.backdrop': 'LANGUAGE', 'lang.title': 'CHOOSE YOUR LANGUAGE',
    'lang.subtitle': 'Everything in the game will use this language. You can change it any time in SETTINGS.',
    'lang.search_hint': 'Search languages...', 'lang.no_match': 'No language matches your search.',
    'common.retry': 'RETRY', 'web.getting_ready': 'Getting the game ready… {0}%'
  };
  // The game always writes the English word here, then the picked language's own name (user request 2026-11-25).
  var CONFIRM = 'CONFIRM';

  var S = { on: false, step: '', lang: 'en', dev: 'en', age: 0, ageText: '', err: '', q: '', pick: null, sel: 0, list: [],
    answers: null, p: 0, ready: false, unity: null, applied: false, sent: 0, failMsg: '', timers: [] };

  // ---------------------------------------------------------------- text
  var strings = W.ChibiOnboardingStrings || null, stringsDone = !!strings, stringsWait = [];
  (function loadStrings() {
    if (strings) return;
    try {
      var cs = D.currentScript, base = cs && cs.src ? cs.src.split(/[?#]/)[0].replace(/[^\/]*$/, '') : 'TemplateData/';
      var el = D.createElement('script');
      el.async = true;
      el.src = base + 'onboarding-strings.js';
      el.onload = el.onerror = function () {
        strings = W.ChibiOnboardingStrings || null;
        stringsDone = true;
        var f = stringsWait; stringsWait = [];
        f.forEach(function (g) { g(); });
        if (S.on && strings) render();
      };
      (D.head || D.documentElement).appendChild(el);
    } catch (e) { stringsDone = true; }
  })();

  function T(key, arg) {
    var tb = (strings && strings.text) || {}, s = (tb[S.lang] || {})[key] || (tb.en || {})[key] || EN[key] || key;
    return arg === undefined ? s : s.replace('{0}', arg);
  }
  function langs() { return strings && strings.languages && strings.languages.length ? strings.languages : FALLBACK; }
  function find(code) { var l = langs(); for (var i = 0; i < l.length; i++) if (l[i].code === code) return l[i]; return null; }
  function esc(s) { return String(s).replace(/[&<>\x22]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }

  // Loc.FromCultureName + Loc.DeviceLanguage: the device (browser) language if it is one of the 16, else English.
  function norm(tag) {
    if (!tag) return null;
    var two = String(tag).split(/[-_]/)[0].toLowerCase();
    if (two === 'iw') two = 'he';
    if (two === 'in') two = 'id';
    if (two === 'fil') two = 'tl';
    return two.length === 2 ? two : null;
  }
  function deviceLang(hint) {
    var c = norm(hint || NAV.language || NAV.userLanguage);
    return c && CODES.indexOf(c) >= 0 ? c : 'en';
  }

  // ---------------------------------------------------------------- storage
  function store(k, v) {
    try {
      var s = W.localStorage;
      if (v === undefined) return s.getItem(k);
      if (v === null) s.removeItem(k); else s.setItem(k, v);
    } catch (e) { }
    return null;
  }
  // GameManager.TryParse in JS: version 1, age 1..120, one of the 16 codes.
  function parseAnswer(json) {
    try {
      var a = JSON.parse(json || 'null');
      if (a && a.v === 1 && a.age === Math.floor(a.age) && a.age >= 1 && a.age <= MAX_AGE && CODES.indexOf(a.lang) >= 0) return a;
    } catch (e) { }
    return null;
  }
  // Unity keeps PlayerPrefs in IndexedDB "/idbfs", store FILE_DATA, key ".../PlayerPrefs". Never creates the database.
  function hasUnityPrefs(cb) {
    var done = false;
    function finish(v) { if (!done) { done = true; cb(v); } }
    W.setTimeout(function () { finish(true); }, 3000);   // a stuck database: treat as returning (the game asks itself)
    try {
      var idb = W.indexedDB;
      if (!idb) return finish(false);
      var probe = function () {
        var req = idb.open('/idbfs');
        req.onupgradeneeded = function () { try { req.transaction.abort(); } catch (e) { } };
        req.onerror = function (e) { if (e && e.preventDefault) e.preventDefault(); finish(false); };
        req.onsuccess = function () {
          var db = req.result;
          try {
            if (!db.objectStoreNames.contains('FILE_DATA')) { db.close(); return finish(false); }
            var st = db.transaction('FILE_DATA', 'readonly').objectStore('FILE_DATA');
            var cur = st.openKeyCursor ? st.openKeyCursor() : st.openCursor();
            cur.onsuccess = function () {
              var c = cur.result;
              if (!c) { db.close(); return finish(false); }
              if (/\/PlayerPrefs$/.test(String(c.key))) { db.close(); return finish(true); }
              c['continue']();
            };
            cur.onerror = function () { db.close(); finish(false); };
          } catch (e) { try { db.close(); } catch (e2) { } finish(false); }
        };
      };
      if (typeof idb.databases === 'function') {
        idb.databases().then(function (list) {
          for (var i = 0; i < list.length; i++) if (list[i] && list[i].name === '/idbfs') return probe();
          finish(false);
        }, function () { try { probe(); } catch (e) { finish(false); } });
      } else probe();
    } catch (e) { finish(false); }
  }

  // ---------------------------------------------------------------- public hooks
  function start(o) {
    if (S.started) return;
    S.started = true;
    o = o || {};
    S.root = o.root || D.getElementById('chibi-onboarding');
    S.dev = S.lang = deviceLang(o.lang);
    if (!S.root || store(K_DONE) === '1') return;
    var p = parseAnswer(store(K_PEND));
    if (p) { S.answers = p; S.lang = p.lang; return open('ready'); }   // answered on an earlier visit, game not run yet
    hasUnityPrefs(function (returning) {
      if (returning || S.applied) return;
      if (stringsDone || S.lang === 'en') return open('age');
      var go = function () { if (!S.on) open('age'); };
      stringsWait.push(go);
      W.setTimeout(go, 1500);
    });
  }
  function progress(p) {
    p = +p || 0;
    S.p = Math.max(S.p, Math.min(1, Math.max(0, p)));
    if (S.on && S.step === 'ready') showProgress();
  }
  function unityReady(inst) {
    S.unity = inst;
    S.ready = true;
    S.p = 1;
    if (!S.on) return;
    if (S.step === 'ready') showProgress();
    deliver();
    maybeFinish();
    var a = D.activeElement;   // the game must not take the keyboard from a field the player is typing in
    if (S.focus && (!a || !S.root.contains(a)) && !coarse()) S.focus.focus();
  }
  function failed(msg) {
    S.failMsg = String(msg == null ? '' : msg);
    if (S.on) { S.step = 'error'; render(); }
  }
  W.ChibiOnboardingApplied = function () {
    S.applied = true;
    store(K_PEND, null);
    store(K_DONE, '1');
    maybeFinish();
  };
  W.ChibiOnboarding = { start: start, progress: progress, unityReady: unityReady, failed: failed };

  // ---------------------------------------------------------------- hand-over to the game
  function deliver() {
    if (!S.answers || !S.unity || S.applied || S.sent) return;
    var json = JSON.stringify(S.answers);
    var send = function () {
      if (S.applied || !S.on) return;
      S.sent++;
      try { S.unity.SendMessage(GM, 'WebOnboardingDone', json); } catch (e) { if (W.console) console.warn('[Web] onboarding SendMessage failed', e); }
    };
    send();
    for (var i = 1; i <= 4; i++) later(send, i * 3000);   // the game applies an answer once; repeats are no-ops
    later(function () { if (S.on && S.step === 'ready') finish(); }, 15000);   // never block the game: its own windows take over
  }
  function maybeFinish() { if (S.on && S.ready && S.applied) finish(); }
  function later(f, ms) { S.timers.push(W.setTimeout(f, ms)); }
  function still() { return !!(W.matchMedia && W.matchMedia('(prefers-reduced-motion: reduce)').matches); }
  function coarse() { return !!(W.matchMedia && W.matchMedia('(pointer: coarse)').matches); }

  function finish() {
    if (!S.on) return;
    S.on = false;
    unbind();
    var r = S.root, a = D.activeElement;
    if (a && r.contains(a) && a.blur) a.blur();
    r.classList.add('cob-out');
    W.setTimeout(function () {
      r.hidden = true;
      D.documentElement.style.overflow = '';
      r.innerHTML = '';
      r.classList.remove('cob', 'cob-out', 'cob-phone');
    }, still() ? 0 : 380);
  }

  // ---------------------------------------------------------------- screens
  function open(step) {
    var r = S.root;
    S.step = step;
    if (!S.on) {
      S.on = true;
      r.classList.add('cob');
      r.setAttribute('role', 'dialog');
      r.setAttribute('aria-modal', 'true');
      r.innerHTML = '<canvas class="cob-bg" aria-hidden="true"></canvas><div class="cob-stage"></div>';
      S.cv = r.firstChild;
      S.stage = r.lastChild;
      r.hidden = false;
      D.documentElement.style.overflow = 'hidden';   // the page behind must not scroll (its bar showed beside the list)
      bind();
    }
    render();
  }

  function button(act, label, extra) {
    return '<button type="button" class="cob-btn' + (extra || '') + '" data-a="' + act + '"><i></i><span>' + label + '</span></button>';
  }

  function render() {
    if (!S.on) return;
    var st = S.step, cap = st === 'lang' ? 'lang.backdrop' : 'onboarding.welcome', h;
    S.root.lang = S.lang;
    if (st === 'age') {
      h = '<div class="cob-panel">' +
        '<div class="cob-title"><span class="cob-d" id="cob-t">' + esc(T('age.title')) + '</span></div>' +
        '<div class="cob-body" id="cob-b">' + esc(T('age.body')) + '</div>' +
        '<input class="cob-field cob-age" id="cob-age" type="text" inputmode="numeric" pattern="[0-9]*" maxlength="3" autocomplete="off" aria-labelledby="cob-t" aria-describedby="cob-b cob-e">' +
        '<div class="cob-err" id="cob-e" role="alert">' + esc(S.err) + '</div>' +
        button('next', esc(T('common.next'))) +
        '<div class="cob-hint">' + esc(T('age.pad_hint')) + '</div></div>';
    } else if (st === 'lang') {
      h = '<div class="cob-panel cob-langp">' +
        '<div class="cob-title"><span class="cob-d" id="cob-t">' + esc(T('lang.title')) + '</span></div>' +
        '<div class="cob-body">' + esc(T('lang.subtitle')) + '</div>' +
        '<div class="cob-search"><svg viewBox="0 0 21 21" aria-hidden="true"><circle cx="8" cy="8" r="8" fill="#CCD3DF"/><circle cx="8" cy="8" r="5" fill="#fff"/>' +
        '<path d="M14.5 14.5l5 5" stroke="#CCD3DF" stroke-width="3" stroke-linecap="square"/></svg>' +
        '<input class="cob-field" id="cob-q" type="text" autocomplete="off" spellcheck="false" role="combobox" aria-expanded="true" aria-autocomplete="list" aria-controls="cob-list" aria-labelledby="cob-t" placeholder="' + esc(T('lang.search_hint')) + '"></div>' +
        '<div class="cob-list" id="cob-list" role="listbox" aria-labelledby="cob-t"></div>' +
        button('ok', '', ' cob-ok') + '</div>';
    } else if (st === 'ready') {
      h = '<div class="cob-panel cob-readyp" role="status">' +
        '<div class="cob-title"><span class="cob-d" id="cob-t"></span></div>' +
        '<div class="cob-bar" role="progressbar" aria-labelledby="cob-t" aria-valuemin="0" aria-valuemax="100">' +
        '<i class="cob-track"></i><i class="cob-fill"></i><i class="cob-cap2"></i><i class="cob-ticks"></i></div></div>';
    } else {
      h = '<div class="cob-panel cob-errp" role="alert"><div class="cob-msg" id="cob-t">' + esc(S.failMsg) + '</div>' +
        button('retry', esc(T('common.retry'))) + '</div>';
    }
    S.stage.innerHTML = '<div class="cob-logo" aria-hidden="true"><b class="cob-d cob-l1">CHIBI</b><b class="cob-d cob-l2">CLASH</b></div>' +
      '<div class="cob-cap">' + esc(T(cap)) + '</div>' + h;
    S.panel = S.stage.lastChild;
    S.focus = null;
    if (st === 'age') {
      var inp = S.focus = D.getElementById('cob-age');
      inp.value = S.ageText;
      inp.addEventListener('input', function () {
        var v = inp.value, d = v.replace(/\D/g, '').slice(0, 3);
        if (d !== v) {
          var c = v.slice(0, inp.selectionStart || 0).replace(/\D/g, '').length;
          inp.value = d;
          try { inp.setSelectionRange(c, c); } catch (e) { }
        }
        S.ageText = inp.value;
      });
    } else if (st === 'lang') {
      var q = D.getElementById('cob-q');
      q.value = S.q;
      q.addEventListener('input', function () { S.q = q.value; fill(false); });
      S.focus = coarse() ? null : q;   // phones: no keyboard over the list until the player taps the search box
      fill(true);
    } else if (st === 'ready') showProgress();
    else S.focus = S.panel.querySelector('button');
    layout();
    if (S.focus) try { S.focus.focus({ preventScroll: true }); } catch (e) { S.focus.focus(); }
  }

  // ---------------------------------------------------------------- age step
  function stepAge(d) {   // PlayerIdentity.StepAge: blank starts from 0, clamped to 1..120
    var age = 0, s = S.ageText;
    for (var i = 0; i < s.length; i++) { var c = s.charCodeAt(i) - 48; if (c >= 0 && c <= 9 && age < 1000) age = age * 10 + c; }
    age = Math.max(1, Math.min(MAX_AGE, age + d));
    var inp = S.focus;
    S.ageText = inp.value = String(age);
    try { inp.setSelectionRange(inp.value.length, inp.value.length); } catch (e) { }
  }
  function next() {   // PlayerIdentity.BandForAnswer: 1-3 digits, 1..120
    var s = S.ageText.trim(), n = /^[0-9]{1,3}$/.test(s) ? parseInt(s, 10) : 0;
    if (n < 1 || n > MAX_AGE) {
      S.err = T('age.error');
      var e = D.getElementById('cob-e');
      e.textContent = '';
      W.setTimeout(function () { e.textContent = S.err; }, 30);   // re-announced on every try
      if (S.focus) S.focus.focus();
      return;
    }
    S.age = n;
    S.err = S.ageText = '';
    S.q = '';
    S.pick = S.dev;
    open('lang');
  }

  // ---------------------------------------------------------------- language step
  function fold(s) {
    s = String(s || '');
    try { s = s.normalize('NFD').replace(/[̀-ͯ]/g, ''); } catch (e) { }
    return s.toLowerCase();
  }
  function matches(l, q) {   // Loc.Matches: English or native name, or the code
    q = q.trim();
    if (!q) return true;
    var f = fold(q);
    return fold(l.name).indexOf(f) >= 0 || fold(l.native).indexOf(f) >= 0 || l.code === q.toLowerCase();
  }
  function fill(first) {
    var all = langs(), L = S.list = [], i, html = '';
    for (i = 0; i < all.length; i++) if (matches(all[i], S.q)) L.push(all[i]);
    S.sel = 0;
    for (i = 0; i < L.length; i++) if (L[i].code === S.pick) { S.sel = i; break; }
    for (i = 0; i < L.length; i++)
      html += '<div class="cob-row' + (i === S.sel ? ' sel' : '') + '" role="option" id="cob-o-' + L[i].code + '" lang="' + L[i].code +
        '" aria-selected="' + (i === S.sel) + '" data-a="row" data-i="' + i + '">' + esc(L[i].native) + '</div>';
    var box = D.getElementById('cob-list');
    box.innerHTML = L.length ? html : '<div class="cob-none">' + esc(T('lang.no_match')) + '</div>';
    var p = pitch();
    box.scrollTop = first ? Math.max(0, (S.sel - (ROWS >> 1)) * p) : 0;
    if (!first) visible();
    okLabel();
  }
  function pitch() { var r = S.root.querySelector('.cob-row'); return r ? r.offsetHeight + 2 : 38; }
  function visible() {
    var box = D.getElementById('cob-list'), p = pitch(), top = S.sel * p;
    if (!box) return;
    if (top < box.scrollTop) box.scrollTop = top;
    else if (top + p > box.scrollTop + box.clientHeight) box.scrollTop = top + p - box.clientHeight;
  }
  function select(i) {
    var L = S.list;
    if (!L.length) return;
    i = Math.max(0, Math.min(L.length - 1, i));
    var rows = S.root.querySelectorAll('.cob-row'), old = rows[S.sel];
    if (old) { old.classList.remove('sel'); old.setAttribute('aria-selected', 'false'); }
    S.sel = i;
    S.pick = L[i].code;
    rows[i].classList.add('sel');
    rows[i].setAttribute('aria-selected', 'true');
    visible();
    okLabel();
  }
  function okLabel() {
    var cur = S.list[S.sel], b = S.root.querySelector('.cob-ok'), q = D.getElementById('cob-q');
    b.disabled = !cur;
    b.lastChild.innerHTML = cur ? CONFIRM + '&nbsp; · &nbsp;<span lang="' + cur.code + '">' + esc(cur.native) + '</span>' : CONFIRM;
    if (cur) q.setAttribute('aria-activedescendant', 'cob-o-' + cur.code); else q.removeAttribute('aria-activedescendant');
  }
  function confirmLang(l) {
    if (!l) return;
    S.answers = { v: 1, age: S.age, lang: l.code };
    S.lang = l.code;
    store(K_PEND, JSON.stringify(S.answers));
    open('ready');
    deliver();
    maybeFinish();
  }

  // ---------------------------------------------------------------- getting ready
  function showProgress() {
    var n = S.ready ? 100 : Math.floor(S.p * 100), t = D.getElementById('cob-t'), bar = S.root.querySelector('.cob-bar');
    if (!t || !bar) return;
    t.textContent = T('web.getting_ready', n);
    bar.setAttribute('aria-valuenow', n);
    bar.children[1].style.width = n + '%';
    bar.children[2].style.left = n + '%';
    bar.children[2].style.visibility = n > 0 ? 'visible' : 'hidden';
    fit();
  }

  // ---------------------------------------------------------------- layout (Gui.Begin + DialogRect)
  function layout() {
    if (!S.on) return;
    var r = S.root, vw = r.clientWidth || W.innerWidth, vh = r.clientHeight || W.innerHeight;
    var sc = Math.min(vw / 1280, vh / 720), phone = sc < 0.6, st = S.stage.style;
    r.classList.toggle('cob-phone', phone);
    if (phone) { st.width = st.height = st.transform = ''; }
    else {
      var w = vw / sc, h = vh / sc, pn = S.panel;
      st.width = w + 'px';
      st.height = h + 'px';
      st.transform = 'scale(' + sc + ')';
      pn.style.left = (w - pn.offsetWidth) / 2 + 'px';
      pn.style.top = (S.step === 'lang' ? Math.max(118, (h - pn.offsetHeight) / 2) : Math.max(130, (h - pn.offsetHeight) / 2 - 30)) + 'px';
    }
    S.bgScale = phone ? Math.max(0.5, vw / 900) : sc;
    fit();
    drawBg();
  }
  // Headlines never wrap: a line wider than its box shrinks (down to half size), like Gui.Display.
  function fit() {
    var t = D.getElementById('cob-t');
    if (!t || !t.classList.contains('cob-d')) return;
    var box = t.parentNode;
    box.style.fontSize = '';
    var size = parseFloat(W.getComputedStyle(box).fontSize), room = box.clientWidth - 16, wide = t.offsetWidth;
    if (wide > room && room > 0) box.style.fontSize = Math.max(Math.ceil(size * 0.5), Math.floor(size * room / wide)) + 'px';
  }

  // ---------------------------------------------------------------- backdrop (GameManager.Menus.cs Backdrop, GuiArt)
  function hash(n) {
    n = (n << 13) ^ n;
    return ((Math.imul(n, (Math.imul(Math.imul(n, n), 15731) + 789221) | 0) + 1376312589) & 0x7fffffff) / 2147483647;
  }
  function drawBg() {
    var cv = S.cv, vw = S.root.clientWidth, vh = S.root.clientHeight;
    if (!cv || !vw || !vh) return;
    var dpr = Math.min(W.devicePixelRatio || 1, 2), s = S.bgScale || 1, k = s * dpr, w = vw / s, h = vh / s;
    var c = S.cache || (S.cache = D.createElement('canvas'));
    cv.width = c.width = Math.round(vw * dpr);
    cv.height = c.height = Math.round(vh * dpr);
    var g = c.getContext('2d');
    g.setTransform(k, 0, 0, k, 0, 0);
    g.fillStyle = '#475C78';
    g.fillRect(0, 0, w, h);
    band(g, -w * 0.12, w * 0.4, h);
    band(g, w * 0.78, w * 0.4, h);
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.fillStyle = g.createPattern(tile(Math.max(4, Math.round(22 * k)), true), 'repeat');
    g.fillRect(0, 0, c.width, c.height);
    g.fillStyle = g.createPattern(tile(Math.max(16, Math.round(128 * k)), false), 'repeat');
    g.fillRect(0, 0, c.width, c.height);
    g.setTransform(k, 0, 0, k, 0, 0);
    ramp(g, 0, h * 0.58, w * 0.42, h * 0.42, 'rgba(248,125,149,.3)', false);
    ramp(g, w * 0.58, 0, w * 0.42, h * 0.36, 'rgba(83,197,246,.3)', true);
    var fade = g.createLinearGradient(0, h * 0.62, 0, h);
    fade.addColorStop(0, 'rgba(0,0,0,0)');
    fade.addColorStop(0.5, 'rgba(0,0,0,.15)');
    fade.addColorStop(1, 'rgba(0,0,0,.3)');
    g.fillStyle = fade;
    g.fillRect(0, h * 0.62, w, h * 0.38);
    S.bgW = w;
    S.bgH = h;
    frame(0);
  }
  function band(g, x, bw, h) {   // Gui.Skew(rect, colour, 0.35) about the rect's centre
    var cy = h / 2;
    g.save();
    g.transform(1, 0, -0.35, 1, 0.35 * cy, 0);
    g.fillStyle = '#4D6181';
    g.fillRect(x, -20, bw, h + 40);
    g.restore();
  }
  function tile(n, stripes) {   // GuiArt.StripeTex (45 degree hatching) or GuiArt.GrainTex (fixed-seed speckles)
    var t = D.createElement('canvas'), g = t.getContext('2d'), m = stripes ? n : 128;
    t.width = t.height = m;
    var img = g.createImageData(m, m), d = img.data, seed = 1207;
    for (var y = 0; y < m; y++) for (var x = 0; x < m; x++) {
      var a, i = (y * m + x) * 4;
      if (stripes) {
        var q = (x + (m - 1 - y)) % m, th = m * 9 / 32;
        a = Math.max(0, Math.min(1, Math.min(q + 0.5, th - q + 0.5))) * 0.05;
      } else {
        seed = (Math.imul(seed, 1103515245) + 12345) >>> 0;
        var v = seed / 4294967296;
        a = v > 0.985 ? 0.06 : v > 0.95 ? 0.026 : 0;
      }
      d[i] = d[i + 1] = d[i + 2] = 255;
      d[i + 3] = Math.round(a * 255);
    }
    g.putImageData(img, 0, 0);
    if (stripes) return t;
    var big = D.createElement('canvas');
    big.width = big.height = n;
    big.getContext('2d').drawImage(t, 0, 0, n, n);
    return big;
  }
  function ramp(g, x, y, rw, rh, col, flip) {   // GuiArt.HalftoneRamp: 32 x 12 dots shrinking to nothing
    var cw = rw / 32, ch = rh / 12;
    g.fillStyle = col;
    g.beginPath();
    for (var col2 = 0; col2 < 31; col2++) {
      var kk = 1 - col2 / 31, rx = kk * cw * 0.5, ry = kk * ch * 0.5, cx = x + (flip ? 31 - col2 : col2) * cw + cw / 2;
      for (var row = 0; row < 12; row++) {
        var cyy = y + row * ch + ch / 2;
        g.moveTo(cx + rx, cyy);
        g.ellipse(cx, cyy, rx, ry, 0, 0, Math.PI * 2);
      }
    }
    g.fill();
  }
  function frame(now) {   // the cached backdrop plus Gui.SpeedLines(full, white 0.03, 20, 380 px/s, seed 3)
    var cv = S.cv, g = cv.getContext('2d'), k = (S.bgScale || 1) * Math.min(W.devicePixelRatio || 1, 2), w = S.bgW, h = S.bgH;
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.drawImage(S.cache, 0, 0);
    g.setTransform(k, 0, 0, k, 0, 0);
    var t = now / 1000 * 380;
    for (var i = 0; i < 20; i++) {
      var h1 = hash(i * 7 + 3), h2 = hash(i * 13 + 4), h3 = hash(i * 29 + 5), len = w * (0.12 + 0.3 * h2), span = w + len;
      var x = -len + ((h3 * span + t * (0.6 + h2)) % span);
      g.fillStyle = 'rgba(255,255,255,' + (0.06 * (0.35 + 0.65 * h2)).toFixed(3) + ')';
      g.fillRect(x, h1 * h, len, 1 + 2 * h3);
    }
  }
  function loop(now) {
    if (!S.on) return;
    S.raf = W.requestAnimationFrame(loop);
    pad(now);
    if (still() || now - (S.drawn || 0) < 33 || !S.cache) return;
    S.drawn = now;
    frame(now);
  }

  // ---------------------------------------------------------------- input: keyboard, pointer, gamepad
  // While the screens are up, keys and pointer events stop here, so the game loading behind never sees them.
  var KEYS = ['keydown', 'keyup', 'keypress'];
  var PTRS = ['mousedown', 'mouseup', 'mousemove', 'click', 'dblclick', 'contextmenu', 'wheel', 'pointerdown', 'pointerup', 'pointermove',
    'touchstart', 'touchend', 'touchmove'];
  function bind() {
    KEYS.forEach(function (n) { W.addEventListener(n, onKey, true); });
    PTRS.forEach(function (n) { W.addEventListener(n, onPtr, { capture: true, passive: true }); });
    W.addEventListener('resize', onResize);
    S.raf = W.requestAnimationFrame(loop);
  }
  function unbind() {
    KEYS.forEach(function (n) { W.removeEventListener(n, onKey, true); });
    PTRS.forEach(function (n) { W.removeEventListener(n, onPtr, { capture: true, passive: true }); });
    W.removeEventListener('resize', onResize);
    if (S.raf) W.cancelAnimationFrame(S.raf);
    S.timers.forEach(function (id) { W.clearTimeout(id); });
  }
  function onResize() {
    if (S.resizing) return;
    S.resizing = true;
    W.requestAnimationFrame(function () { S.resizing = false; layout(); });
  }
  function onPtr(e) {
    if (!S.on || !S.root.contains(e.target)) return;
    e.stopPropagation();
    if (e.type !== 'click') return;
    var a = e.target.closest && e.target.closest('[data-a]');
    if (!a || !S.root.contains(a) || a.disabled) return;
    act(a.getAttribute('data-a'), +a.getAttribute('data-i'));
  }
  function act(what, i) {
    if (what === 'next') next();
    else if (what === 'ok') confirmLang(S.list[S.sel]);
    else if (what === 'retry') W.location.reload();
    else if (what === 'row') { if (i === S.sel) confirmLang(S.list[i]); else select(i); }
  }
  function onKey(e) {
    if (!S.on) return;
    e.stopPropagation();
    if (e.type !== 'keydown' || e.isComposing) return;
    var k = e.key, st = S.step, typing = k && k.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey;
    if (k === 'Escape' || k === 'Esc') {   // never skips a required step; in the language list it clears the search
      e.preventDefault();
      if (st === 'lang' && S.q) { var q = D.getElementById('cob-q'); q.value = S.q = ''; fill(false); }
      return;
    }
    if (k === 'Tab') { trap(e); return; }
    if (st === 'age') {
      var d = { ArrowUp: 1, ArrowDown: -1, PageUp: 10, PageDown: -10 }[k];
      if (k === 'Enter') { e.preventDefault(); next(); }
      else if (d) { e.preventDefault(); stepAge(d); }
      else if (typing && e.target !== S.focus) S.focus.focus();
    } else if (st === 'lang') {
      var m = { ArrowUp: -1, ArrowDown: 1, PageUp: -ROWS, PageDown: ROWS }[k];
      if (k === 'Enter') { e.preventDefault(); confirmLang(S.list[S.sel]); }
      else if (m) { e.preventDefault(); select(S.sel + m); }
      else if (typing && e.target.id !== 'cob-q') D.getElementById('cob-q').focus();
    } else if (st === 'error' && k === 'Enter') { e.preventDefault(); W.location.reload(); }
  }
  function trap(e) {
    var f = S.root.querySelectorAll('input,button:not([disabled])');
    if (!f.length) { e.preventDefault(); return; }
    var i = Array.prototype.indexOf.call(f, D.activeElement), n = f.length;
    e.preventDefault();
    f[i < 0 ? 0 : (i + (e.shiftKey ? n - 1 : 1)) % n].focus();
  }
  // Standard-mapping gamepad, like PadDialogInput / PadLanguageInput: D-pad or stick, A (or Start) confirms.
  var held = {}, due = {};
  function pad(now) {
    if (!NAV.getGamepads) return;
    var gs, g = null;
    try { gs = NAV.getGamepads() || []; } catch (e) { return; }
    for (var i = 0; i < gs.length; i++) if (gs[i] && gs[i].connected) { g = gs[i]; break; }
    if (!g) return;
    var b = g.buttons || [], ax = g.axes || [];
    var on = function (j) { return !!(b[j] && (b[j].pressed || b[j].value > 0.5)); };
    var dir = { up: on(12) || ax[1] < -0.6, down: on(13) || ax[1] > 0.6, left: on(14) || ax[0] < -0.6, right: on(15) || ax[0] > 0.6, ok: on(0) || on(9) };
    for (var n in dir) {
      if (!dir[n]) { held[n] = false; continue; }
      if (!held[n]) { held[n] = true; due[n] = now + 400; padCmd(n); }
      else if (n !== 'ok' && now >= due[n]) { due[n] = now + 90; padCmd(n); }
    }
  }
  function padCmd(n) {
    if (!S.on) return;
    if (S.step === 'age') {
      if (n === 'ok') next(); else stepAge({ up: 1, down: -1, right: 10, left: -10 }[n]);
    } else if (S.step === 'lang') {
      if (n === 'ok') confirmLang(S.list[S.sel]); else select(S.sel + { up: -1, down: 1, left: -ROWS, right: ROWS }[n]);
    } else if (S.step === 'error' && n === 'ok') W.location.reload();
  }
})();
