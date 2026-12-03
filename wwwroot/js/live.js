/* Live attendance scanner.
   loop: detect faces -> require the same face in 2 consecutive passes -> POST descriptors -> show who was marked.
   Faces already handled are remembered locally so the server isn't hit every second for the same person. */
(function () {
  const cfg = window.LIVE;
  const $ = (s) => document.querySelector(s);
  const video = $('#cam'), overlay = $('#overlay'), cover = $('#cover'), feed = $('#feed'), banner = $('#banner');
  const SEND_EVERY_MS = 1200, UNKNOWN_RETRY_MS = 5000, MATCH_DIST = 0.42;

  let running = false, inflight = false, lastSend = 0, failures = 0;
  const handled = [];     // {desc, until, label, color}   faces we already got an answer for
  let pending = [];       // descriptors seen in the previous pass (stability check)
  const seenStudents = new Set(cfg.markedIds);

  const beep = (() => {
    let ctx;
    return (freq = 880) => {
      try { ctx = ctx || new (window.AudioContext || window.webkitAudioContext)(); const o = ctx.createOscillator(), g = ctx.createGain();
        o.frequency.value = freq; o.connect(g); g.connect(ctx.destination); g.gain.setValueAtTime(.08, ctx.currentTime); g.gain.exponentialRampToValueAtTime(.0001, ctx.currentTime + .25);
        o.start(); o.stop(ctx.currentTime + .26); } catch { }
    };
  })();

  function showBanner(msg, kind = 'warning') {
    if (!msg) { banner.hidden = true; return; }
    banner.hidden = false; banner.className = `alert alert-${kind} mb-3`; banner.textContent = msg;
  }
  function showCover(html, retry) {
    cover.hidden = false;
    cover.innerHTML = `<div><i class="bi bi-camera-video-off fs-1 d-block mb-2"></i><div class="mb-3">${html}</div>${retry ? '<button class="btn btn-light" id="retry">Retry</button>' : ''}</div>`;
    $('#retry')?.addEventListener('click', start);
  }

  function addFeed(icon, color, title, sub) {
    const el = document.createElement('div');
    el.className = 'feed-item';
    el.innerHTML = `<i class="bi bi-${icon} fs-4 text-${color}"></i><div class="flex-grow-1"><div class="fw-semibold">${FA.esc(title)}</div><small class="text-body-secondary">${FA.esc(sub)}</small></div><small class="text-body-tertiary">${new Date().toLocaleTimeString()}</small>`;
    feed.prepend(el);
    while (feed.children.length > 40) feed.lastChild.remove();
    $('#feedEmpty')?.remove();
  }

  function updateCounts(present, total) {
    $('#presentCount').textContent = present; $('#totalCount').textContent = total;
    const pct = total ? Math.round(100 * present / total) : 0;
    $('#progressBar').style.width = pct + '%'; $('#progressPct').textContent = pct + '%';
  }

  function markChip(studentId, status, time) {
    const chip = document.querySelector(`[data-student="${studentId}"]`);
    if (!chip) return;
    chip.classList.remove('present', 'late');
    if (status === 'Present' || status === 'Late') chip.classList.add(status.toLowerCase());
    const s = chip.querySelector('.st'); if (s) s.textContent = status ? `${status}${time ? ' · ' + time : ''}` : 'Not marked';
  }

  async function start() {
    cover.hidden = false; cover.innerHTML = '<div><div class="spinner-border text-light mb-3"></div><div>Loading face models…</div></div>';
    try {
      await FaceKit.loadModels();
      cover.innerHTML = '<div><div class="spinner-border text-light mb-3"></div><div>Starting camera…</div></div>';
      await FaceKit.startCamera(video);
      cover.hidden = true; running = true; failures = 0; showBanner(null);
      $('#scanline').hidden = false; loop();
    } catch (e) { showCover(FA.esc(e.message), true); }
  }

  video.addEventListener('camera-lost', () => { running = false; showCover('The camera was disconnected.', true); });

  function findHandled(desc) {
    const now = Date.now();
    for (let i = handled.length - 1; i >= 0; i--) if (handled[i].until < now) handled.splice(i, 1);
    return handled.find(h => FaceKit.dist(h.desc, desc) < MATCH_DIST);
  }

  async function loop() {
    while (running) {
      try {
        const detections = (await FaceKit.detectAll(video)).filter(d => d.detection.score >= cfg.minScore && d.detection.box.width / video.videoWidth > 0.12);
        const items = [], fresh = [];
        for (const d of detections) {
          const h = findHandled(d.descriptor);
          if (h) { items.push({ box: d.detection.box, color: h.color, label: h.label }); continue; }
          items.push({ box: d.detection.box, color: '#22d3ee', label: 'scanning…' });
          fresh.push(d);
        }
        FaceKit.drawBoxes(overlay, video, items);
        $('#faceCount').textContent = detections.length;

        // stability: same face in two consecutive passes
        const stable = fresh.filter(d => pending.some(p => FaceKit.dist(p, d.descriptor) < 0.5));
        pending = fresh.map(d => d.descriptor);

        if (stable.length && !inflight && Date.now() - lastSend >= SEND_EVERY_MS) {
          lastSend = Date.now();
          send(stable.slice(0, cfg.maxFaces));
        }
      } catch (e) { console.error(e); await sleep(800); }
      await sleep(180);
    }
  }
  const sleep = (ms) => new Promise(r => setTimeout(r, ms));

  async function send(faces) {
    inflight = true;
    try {
      const res = await FA.api('/api/face/recognize', {
        method: 'POST',
        body: { sessionId: cfg.sessionId, descriptors: faces.map(f => Array.from(f.descriptor)), frame: FaceKit.snapshot(video, { maxSide: 640, quality: 0.7 }) }
      });
      failures = 0; showBanner(res.warning, 'warning');
      res.faces.forEach((r, i) => handle(r, faces[i]));
      updateCounts(res.presentCount, res.enrolledCount);
    } catch (e) {
      failures++;
      if (e.status === 400 || e.status === 403 || e.status === 404) {   // not recoverable by retrying
        running = false; FaceKit.stopCamera(video); showCover(FA.esc(e.message) + '<div class="mt-3"><a class="btn btn-light" href="/Sessions/Details/' + cfg.sessionId + '">Back to session</a></div>', false);
      } else {
        showBanner(e.message + (failures > 1 ? ' Retrying…' : ''), e.status === 503 ? 'danger' : 'warning');
        await sleep(Math.min(8000, 1500 * failures));
      }
    } finally { inflight = false; }
  }

  function handle(r, face) {
    const desc = face.descriptor;
    switch (r.outcome) {
      case 'Marked': {
        const late = r.status === 'Late';
        handled.push({ desc, until: Infinity, label: r.name, color: late ? '#f59e0b' : '#22c55e' });
        seenStudents.add(r.studentId);
        markChip(r.studentId, r.status, new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }));
        addFeed(late ? 'clock-fill' : 'check-circle-fill', late ? 'warning' : 'success', `${r.name} · ${r.rollNumber}`, `${late ? 'Marked LATE' : 'Marked present'} · confidence ${Math.round(r.confidence * 100)}%`);
        FA.toast(`${r.name}: ${late ? 'late' : 'present'}`, late ? 'warning' : 'success'); beep(late ? 520 : 880); break;
      }
      case 'AlreadyMarked':
        handled.push({ desc, until: Infinity, label: r.name, color: '#6366f1' });
        if (!seenStudents.has(r.studentId)) { seenStudents.add(r.studentId); addFeed('person-check', 'primary', `${r.name} · ${r.rollNumber}`, r.message || 'Already marked'); }
        break;
      case 'Unknown':
        handled.push({ desc, until: Date.now() + UNKNOWN_RETRY_MS, label: 'Unknown', color: '#ef4444' });
        addFeed('question-circle-fill', 'danger', 'Unrecognised face', 'Not enrolled in this course, or enrol a clearer sample.'); beep(240); break;
      case 'Ambiguous':
        handled.push({ desc, until: Date.now() + 2500, label: 'Hold still', color: '#f59e0b' });
        addFeed('exclamation-triangle-fill', 'warning', 'Could not decide', 'Look straight at the camera and move closer.'); break;
      case 'SessionClosed':
        running = false; FaceKit.stopCamera(video); showCover('This session was closed.<div class="mt-3"><a class="btn btn-light" href="/Sessions/Details/' + cfg.sessionId + '">Back to session</a></div>', false); break;
      default:
        handled.push({ desc, until: Date.now() + 4000, label: '?', color: '#9ca3af' });
        if (r.message) addFeed('info-circle', 'secondary', r.message, r.outcome);
    }
  }

  // keep roster in sync with manual edits / other devices
  async function syncRoster() {
    try {
      const r = await FA.api(`/api/face/session/${cfg.sessionId}/roster`);
      r.students.forEach(s => { if (s.status === 'Present' || s.status === 'Late') { markChip(s.studentId, s.status, s.markedAt?.slice(0, 5)); seenStudents.add(s.studentId); } else markChip(s.studentId, null); });
      updateCounts(r.present, r.total);
      if (r.status !== 'Open' && running) { running = false; FaceKit.stopCamera(video); showCover('This session is no longer open.<div class="mt-3"><a class="btn btn-light" href="/Sessions/Details/' + cfg.sessionId + '">Back to session</a></div>', false); }
    } catch { /* transient - the next tick retries */ }
  }
  setInterval(syncRoster, 15000);

  $('#btnStop')?.addEventListener('click', () => { running = false; FaceKit.stopCamera(video); showCover('Scanning paused.', true); $('#scanline').hidden = true; });
  window.addEventListener('beforeunload', () => { running = false; FaceKit.stopCamera(video); });
  start();
})();
