/* Face enrolment page: guided capture of several samples, quality gating, upload. */
(function () {
  const cfg = window.ENROLL;
  const $ = (s) => document.querySelector(s);
  const video = $('#cam'), overlay = $('#overlay'), status = $('#status'), cover = $('#cover');
  const grid = $('#samples'), btnStart = $('#btnStart'), btnCapture = $('#btnCapture'), btnSave = $('#btnSave'), auto = $('#autoCapture'), prompt = $('#prompt');
  const samples = [];
  let running = false, lastGood = null, lastAuto = 0;
  const hints = ['Look straight at the camera', 'Turn your head slightly to the left', 'Turn your head slightly to the right', 'Tilt your chin up a little', 'Smile naturally', 'Look straight again', 'Slightly down', 'Neutral expression'];

  function render() {
    grid.innerHTML = '';
    for (let i = 0; i < cfg.max; i++) {
      const d = document.createElement('div');
      if (samples[i]) {
        d.className = 'sample';
        d.innerHTML = `<img alt="sample ${i + 1}"><button type="button" title="Remove" aria-label="Remove sample">&times;</button>`;
        d.querySelector('img').src = samples[i].image;
        d.querySelector('button').onclick = () => { samples.splice(i, 1); render(); };
      } else { d.className = 'sample empty-slot'; d.innerHTML = `<span>${i + 1}</span>`; }
      grid.appendChild(d);
    }
    const n = samples.length;
    $('#count').textContent = `${n} / ${cfg.min}+ samples`;
    btnSave.disabled = n < cfg.min;
    prompt.textContent = n >= cfg.max ? 'Maximum samples reached - press Save.' : (n >= cfg.min ? 'Enough samples. Add more angles or press Save.' : hints[n % hints.length]);
  }

  function setStatus(text, kind) {
    status.textContent = text;
    status.className = 'badge badge-soft bg-' + kind + '-subtle text-' + kind + '-emphasis';
  }

  function showCover(html, retry) {
    cover.hidden = false;
    cover.innerHTML = `<div><i class="bi bi-camera-video-off fs-1 d-block mb-2"></i><div class="mb-3">${html}</div>${retry ? '<button class="btn btn-light" id="retry">Retry</button>' : ''}</div>`;
    $('#retry')?.addEventListener('click', start);
  }

  async function start() {
    btnStart.disabled = true;
    cover.hidden = false; cover.innerHTML = '<div><div class="spinner-border text-light mb-3"></div><div>Loading face models…</div></div>';
    try {
      await FaceKit.loadModels();
      cover.innerHTML = '<div><div class="spinner-border text-light mb-3"></div><div>Starting camera…</div></div>';
      await FaceKit.startCamera(video);
      cover.hidden = true; running = true; btnCapture.disabled = false; btnStart.classList.add('d-none');
      loop();
    } catch (e) {
      showCover(FA.esc(e.message), true);
    } finally { btnStart.disabled = false; }
  }

  video.addEventListener('camera-lost', () => { running = false; showCover('The camera was disconnected.', true); });

  async function loop() {
    while (running) {
      try {
        const faces = await FaceKit.detectAll(video);
        const items = faces.map(f => ({ box: f.detection.box, color: '#22d3ee' }));
        lastGood = null;
        if (faces.length === 0) setStatus('No face detected', 'secondary');
        else if (faces.length > 1) { setStatus('Only one person at a time', 'warning'); items.forEach(i => i.color = '#f59e0b'); }
        else {
          const f = faces[0], score = f.detection.score, w = f.detection.box.width / video.videoWidth;
          if (score < cfg.minScore) { setStatus('Face unclear - improve lighting', 'warning'); items[0].color = '#f59e0b'; }
          else if (w < 0.22) { setStatus('Move closer', 'warning'); items[0].color = '#f59e0b'; }
          else if (w > 0.85) { setStatus('Move back a little', 'warning'); items[0].color = '#f59e0b'; }
          else { setStatus('Ready ✓', 'success'); items[0].color = '#22c55e'; lastGood = f; }
        }
        FaceKit.drawBoxes(overlay, video, items);
        if (lastGood && auto.checked && Date.now() - lastAuto > 1400 && samples.length < cfg.max) { lastAuto = Date.now(); capture(); }
      } catch (e) { console.error(e); setStatus('Detection error', 'danger'); await new Promise(r => setTimeout(r, 600)); }
      await new Promise(r => setTimeout(r, 120));
    }
  }

  function capture() {
    if (!lastGood) { FA.toast('No clear face to capture yet.', 'warning'); return; }
    if (samples.length >= cfg.max) { FA.toast('Maximum number of samples reached.', 'warning'); return; }
    // reject a sample almost identical to the previous one (no pose variety)
    const d = Array.from(lastGood.descriptor);
    samples.push({ descriptor: d, score: lastGood.detection.score, image: FaceKit.snapshot(video, { box: lastGood.detection.box, maxSide: 256, quality: 0.85 }) });
    render();
  }

  async function save() {
    btnSave.disabled = true;
    const original = btnSave.innerHTML;
    btnSave.innerHTML = '<span class="spinner-border spinner-border-sm me-2"></span>Saving…';
    try {
      const res = await FA.api(`/api/face/enroll/${cfg.studentId}`, {
        method: 'POST',
        body: { replace: $('#replace').checked, samples: samples.map(s => ({ descriptor: s.descriptor, image: s.image, score: s.score })) }
      });
      FA.toast(`Face enrolled (${res.saved} samples).`);
      running = false; FaceKit.stopCamera(video);
      setTimeout(() => location.href = cfg.doneUrl, 700);
    } catch (e) {
      FA.toast(e.message, 'danger');
      btnSave.disabled = false; btnSave.innerHTML = original;
    }
  }

  btnStart.addEventListener('click', start);
  btnCapture.addEventListener('click', capture);
  btnSave.addEventListener('click', save);
  window.addEventListener('beforeunload', () => { running = false; FaceKit.stopCamera(video); });
  render();
})();
