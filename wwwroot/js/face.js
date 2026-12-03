/* FaceKit - browser-side face detection + descriptor extraction (face-api.js).
   The browser never decides identity: it only turns a face into a 128-number descriptor.
   Matching happens on the server against the descriptors stored in SQL Server. */
(function () {
  const CDN_MODELS = 'https://cdn.jsdelivr.net/npm/@vladmandic/face-api@1.7.12/model/';
  const LOCAL_MODELS = '/models';
  let loaded = null;

  async function pickModelsUrl() {
    // Optional offline mode: if the model files were copied to wwwroot/models, use them instead of the CDN.
    // (Different face-api builds name the manifest differently, so both names are probed.)
    for (const name of ['tiny_face_detector_model.json', 'tiny_face_detector_model-weights_manifest.json']) {
      try {
        const r = await fetch(LOCAL_MODELS + '/' + name, { cache: 'no-store' });
        if (r.ok && (r.headers.get('content-type') || '').includes('json')) return LOCAL_MODELS;
      } catch { /* try next / fall back to CDN */ }
    }
    return CDN_MODELS;
  }

  async function loadModels() {
    if (loaded) return loaded;
    loaded = (async () => {
      if (typeof faceapi === 'undefined')
        throw new Error('The face-recognition library could not be downloaded. Check your internet connection (or host face-api.js locally).');
      const url = await pickModelsUrl();
      try {
        await Promise.all([
          faceapi.nets.tinyFaceDetector.loadFromUri(url),
          faceapi.nets.faceLandmark68Net.loadFromUri(url),
          faceapi.nets.faceRecognitionNet.loadFromUri(url)
        ]);
      } catch (e) {
        loaded = null;
        throw new Error('Face models failed to load from ' + url + '. Check your internet connection or copy the model files to wwwroot/models.');
      }
    })();
    loaded.catch(() => { loaded = null; });
    return loaded;
  }

  function cameraErrorMessage(e) {
    if (!window.isSecureContext) return 'The camera needs a secure connection. Open the site via https:// or http://localhost.';
    switch (e && e.name) {
      case 'NotAllowedError': case 'PermissionDeniedError': return 'Camera permission was denied. Click the camera icon in the address bar, allow access, then press Retry.';
      case 'NotFoundError': case 'DevicesNotFoundError': return 'No camera was found on this device.';
      case 'NotReadableError': case 'TrackStartError': return 'The camera is being used by another application. Close it and press Retry.';
      case 'OverconstrainedError': return 'The camera does not support the requested resolution.';
      default: return 'Could not start the camera' + (e && e.message ? ': ' + e.message : '.');
    }
  }

  async function startCamera(video) {
    if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) throw new Error(cameraErrorMessage({ name: 'SecurityError' }));
    let stream;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: false, video: { facingMode: 'user', width: { ideal: 960 }, height: { ideal: 720 } } });
    } catch (e) {
      if (e && e.name === 'OverconstrainedError') {
        try { stream = await navigator.mediaDevices.getUserMedia({ audio: false, video: true }); }
        catch (e2) { throw new Error(cameraErrorMessage(e2)); }
      } else throw new Error(cameraErrorMessage(e));
    }
    video.srcObject = stream;
    video.muted = true; video.playsInline = true;
    await video.play();
    await new Promise(res => { if (video.videoWidth) res(); else video.onloadedmetadata = () => res(); });
    stream.getVideoTracks()[0]?.addEventListener('ended', () => video.dispatchEvent(new CustomEvent('camera-lost')));
    return stream;
  }

  function stopCamera(video) {
    const s = video.srcObject;
    if (s) s.getTracks().forEach(t => t.stop());
    video.srcObject = null;
  }

  const detectorOptions = () => new faceapi.TinyFaceDetectorOptions({ inputSize: 416, scoreThreshold: 0.5 });

  /** All faces in the current video frame, each with .detection (box, score) and .descriptor (Float32Array[128]). */
  function detectAll(video) {
    return faceapi.detectAllFaces(video, detectorOptions()).withFaceLandmarks().withFaceDescriptors();
  }

  /** JPEG data URL. box = optional {x,y,width,height} to crop (with padding fraction). */
  function snapshot(video, { box = null, pad = 0.35, maxSide = 640, quality = 0.8 } = {}) {
    let sx = 0, sy = 0, sw = video.videoWidth, sh = video.videoHeight;
    if (box) {
      const px = box.width * pad, py = box.height * pad;
      sx = Math.max(0, box.x - px); sy = Math.max(0, box.y - py);
      sw = Math.min(video.videoWidth - sx, box.width + 2 * px); sh = Math.min(video.videoHeight - sy, box.height + 2 * py);
    }
    const scale = Math.min(1, maxSide / Math.max(sw, sh));
    const c = document.createElement('canvas');
    c.width = Math.round(sw * scale); c.height = Math.round(sh * scale);
    c.getContext('2d').drawImage(video, sx, sy, sw, sh, 0, 0, c.width, c.height);
    return c.toDataURL('image/jpeg', quality);
  }

  const dist = (a, b) => faceapi.euclideanDistance(a, b);

  function drawBoxes(canvas, video, items) {
    if (canvas.width !== video.videoWidth) { canvas.width = video.videoWidth; canvas.height = video.videoHeight; }
    const ctx = canvas.getContext('2d');
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.lineWidth = Math.max(3, canvas.width / 220);
    ctx.font = `600 ${Math.max(16, canvas.width / 38)}px Inter, sans-serif`;
    for (const it of items) {
      const b = it.box;
      ctx.strokeStyle = it.color || '#22d3ee';
      const r = 14, x = b.x, y = b.y, w = b.width, h = b.height;
      ctx.beginPath();
      ctx.moveTo(x + r, y); ctx.arcTo(x + w, y, x + w, y + h, r); ctx.arcTo(x + w, y + h, x, y + h, r);
      ctx.arcTo(x, y + h, x, y, r); ctx.arcTo(x, y, x + w, y, r); ctx.closePath(); ctx.stroke();
      if (it.label) {
        // canvas is mirrored by CSS, so un-mirror the text
        ctx.save(); ctx.translate(x + w, y - 8); ctx.scale(-1, 1);
        const tw = ctx.measureText(it.label).width + 18, th = parseInt(ctx.font, 10) + 12;
        ctx.fillStyle = it.color || '#22d3ee'; ctx.fillRect(0, -th + 4, tw, th);
        ctx.fillStyle = '#0b0a16'; ctx.fillText(it.label, 9, -6);
        ctx.restore();
      }
    }
  }

  window.FaceKit = { loadModels, startCamera, stopCamera, detectAll, snapshot, dist, drawBoxes, cameraErrorMessage };
})();
