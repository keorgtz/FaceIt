
const page = document.documentElement;
const themeButton = document.querySelector("[data-theme-toggle]");
const themeLabel = themeButton?.querySelector("[data-theme-label]") ?? themeButton;
const systemDark = matchMedia("(prefers-color-scheme: dark)");
function refreshTheme() {
  const dark = page.dataset.theme ? page.dataset.theme === "dark" : systemDark.matches;
  themeButton?.setAttribute("aria-pressed", String(dark));
  if (themeLabel) themeLabel.textContent = dark ? "Tema claro" : "Tema oscuro";
}
try {
  const saved = localStorage.getItem("faceit-theme");
  if (saved === "light" || saved === "dark") page.dataset.theme = saved;
} catch { }
refreshTheme();
systemDark.addEventListener("change", refreshTheme);
themeButton?.addEventListener("click", () => {
  page.dataset.theme = themeButton.getAttribute("aria-pressed") === "true" ? "light" : "dark";
  try { localStorage.setItem("faceit-theme", page.dataset.theme); } catch { }
  refreshTheme();
});

for (const clock of document.querySelectorAll("[data-clock]")) {
  const timeZone = clock.dataset.clock;
  try {
    const dateFormat = new Intl.DateTimeFormat("es-MX", { timeZone, dateStyle: "full" });
    const timeFormat = new Intl.DateTimeFormat("es-MX", {
      timeZone, hour: "2-digit", minute: "2-digit", second: "2-digit", hourCycle: "h23"
    });
    function update() {
      const now = new Date();
      const parts = Object.fromEntries(timeFormat.formatToParts(now).map(part => [part.type, part.value]));
      clock.querySelector("[data-hours]").textContent = parts.hour + ":" + parts.minute;
      clock.querySelector("[data-seconds]").textContent = ":" + parts.second;
      clock.querySelector("[data-clock-date]").textContent = dateFormat.format(now);
    }
    update();
    setInterval(update, 1000);
  } catch { /* Server-rendered time stays visible. */ }
}

const dialog = document.querySelector("#punch-dialog");
const punchForm = document.querySelector("[data-punch-form]");
const feedback = document.querySelector("[data-station-feedback]");
let feedbackTimer;

function showPunch(result) {
  dialog.close();
  feedback.textContent = result.message;
  clearTimeout(feedbackTimer);
  feedbackTimer = setTimeout(() => { feedback.textContent = ""; }, 6500);
}

async function send(form, photo, signal) {
  const fields = new FormData(form);
  if (photo) fields.set("photo", photo, "camera.jpg");
  const response = await fetch(form.action, { method: "POST", body: fields, signal, headers: { Accept: "application/json" } });
  if (response.redirected || response.status === 401 || (form === punchForm && response.status === 403)) {
    location.assign(form === punchForm ? "/" : "/desbloquear");
    return null;
  }
  const result = await response.json().catch(() => ({}));
  return { ...result, accepted: response.ok, pending: response.status === 202 };
}

function mode(method) {
  const passwordPanel = punchForm.querySelector("[data-punch-password]");
  const facePanel = punchForm.querySelector("[data-punch-face]");
  const password = method === "password";
  punchForm.elements.method.value = method;
  passwordPanel.hidden = !password;
  punchForm.elements.username.disabled = !password;
  punchForm.elements.password.disabled = !password;
  if (facePanel) facePanel.hidden = password;
  for (const button of punchForm.querySelectorAll("[data-punch-method]"))
    button.setAttribute("aria-pressed", String(button.dataset.punchMethod === method));
}

if (dialog && punchForm) {
  const status = punchForm.querySelector("[data-password-status]");
  const submit = punchForm.querySelector("button[type=submit]");
  const methods = punchForm.querySelectorAll("[data-punch-method]");
  let request;
  for (const button of document.querySelectorAll("[data-punch]")) {
    button.addEventListener("click", () => {
      punchForm.reset();
      const kind = button.dataset.punch;
      punchForm.elements.kind.value = kind;
      punchForm.elements.requestId.value = crypto.randomUUID();
      document.querySelector("#punch-title").textContent = kind === "entry" ? "Marcar entrada" : "Marcar salida";
      status.textContent = "";
      mode("password");
      dialog.showModal();
    });
  }
  dialog.addEventListener("close", () => {
    request?.abort();
    request = null;
    submit.disabled = false;
    methods.forEach(button => { button.disabled = false; });
    punchForm.reset();
  });
  punchForm.addEventListener("submit", async event => {
    event.preventDefault();
    if (punchForm.elements.method.value !== "password" || request) return;
    const controller = request = new AbortController();
    submit.disabled = true;
    methods.forEach(button => { button.disabled = true; });
    status.textContent = "Registrando asistencia…";
    try {
      const result = await send(punchForm, null, controller.signal);
      if (!result || request !== controller) return;
      if (result.accepted) showPunch(result);
      else {
        status.textContent = result.message || "No se pudo registrar la asistencia.";
        punchForm.elements.password.value = "";
        punchForm.elements.password.focus();
      }
    } catch (error) {
      if (error.name !== "AbortError")
        status.textContent = "Revisa tu conexión y vuelve a intentar.";
    } finally {
      if (request === controller) {
        request = null;
        submit.disabled = false;
        methods.forEach(button => { button.disabled = false; });
      }
    }
  });
}

function readPhoto(video) {
  const canvas = document.createElement("canvas");
  const scale = Math.min(1, 640 / Math.max(video.videoWidth, video.videoHeight));
  canvas.width = Math.round(video.videoWidth * scale);
  canvas.height = Math.round(video.videoHeight * scale);
  canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
  return new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", .84));
}

for (const panel of document.querySelectorAll("[data-camera-panel]")) {
  const form = panel.closest("form");
  const video = panel.querySelector("video");
  const view = panel.querySelector("[data-camera-view]");
  const input = panel.querySelector("[data-camera-device]");
  const label = panel.querySelector("[data-device-label]");
  const open = panel.querySelector("[data-camera-open]");
  const submit = panel.querySelector("[data-camera-submit]");
  const status = panel.querySelector("[data-camera-status]");
  const automatic = panel.hasAttribute("data-camera-automatic");
  let stream;
  let camera;
  let timer;
  let deadline;
  let sending = false;

  function stop() {
    clearTimeout(timer);
    clearTimeout(deadline);
    camera?.abort();
    camera = null;
    sending = false;
    stream?.getTracks().forEach(track => track.stop());
    stream = null;
    video.srcObject = null;
    view.hidden = true;
    if (submit) submit.disabled = true;
    open.disabled = false;
    open.textContent = "Activar cámara";
  }

  async function start(device) {
    stop();
    if (!window.isSecureContext || !navigator.mediaDevices?.getUserMedia) {
      status.textContent = "La cámara requiere un navegador compatible y una conexión HTTPS.";
      return;
    }
    const controller = camera = new AbortController();
    const constraints = { width: { ideal: 640 }, height: { ideal: 480 } };
    if (device) constraints.deviceId = { exact: device };
    else constraints.facingMode = { ideal: "user" };
    open.disabled = true;
    status.textContent = "Solicitando acceso a la cámara…";
    try {
      const chosen = await navigator.mediaDevices.getUserMedia({ audio: false, video: constraints });
      if (camera !== controller) {
        chosen.getTracks().forEach(track => track.stop());
        return;
      }
      stream = chosen;
      video.srcObject = chosen;
      view.hidden = false;
      await video.play();
      if (camera !== controller) return;
      if (submit) submit.disabled = false;
      open.disabled = false;
      open.textContent = "Apagar cámara";
      status.textContent = "Coloca el rostro dentro de la guía.";
      if (automatic) {
        deadline = setTimeout(() => {
          stop();
          status.textContent = "No se pudo identificar el rostro. Intenta otra vez o marca con contraseña.";
        }, 22000);
        timer = setTimeout(() => capture(controller), 450);
      }
      try {
        const cameras = (await navigator.mediaDevices.enumerateDevices()).filter(item => item.kind === "videoinput" && item.deviceId);
        if (camera !== controller) return;
        input.replaceChildren(...cameras.map((device, index) => new Option(device.label || "Cámara " + (index + 1), device.deviceId)));
        input.value = chosen.getVideoTracks()[0]?.getSettings().deviceId || "";
        label.hidden = cameras.length < 2;
      } catch { label.hidden = true; }
    } catch (error) {
      if (camera !== controller) return;
      stop();
      status.textContent = error.name === "NotAllowedError" ? "Permite el acceso a la cámara en el navegador."
        : "No se pudo iniciar la cámara. Revisa la conexión o inténtalo con otro dispositivo.";
    }
  }

  async function capture(controller) {
    if (camera !== controller || sending) return;
    if (!video.videoWidth || video.readyState < 2) {
      if (automatic) timer = setTimeout(() => capture(controller), 350);
      return;
    }
    sending = true;
    if (submit) submit.disabled = true;
    if (!automatic) status.textContent = "Procesando el rostro…";
    try {
      const photo = await readPhoto(video);
      if (camera !== controller) return;
      if (!photo) throw new Error("No se pudo capturar la imagen.");
      const result = await send(form, photo, controller.signal);
      if (!result || camera !== controller) return;
      if (result.pending) {
        status.textContent = result.message;
        timer = setTimeout(() => capture(controller), 850);
      } else if (result.accepted) {
        stop();
        if (automatic) showPunch(result);
        else {
          const destination = new URL(result.path, location.origin);
          destination.searchParams.set("aviso", result.message);
          location.assign(destination);
        }
      } else {
        if (automatic) stop();
        status.textContent = result.message || "No se pudo completar la solicitud.";
      }
    } catch (error) {
      if (camera !== controller || error.name === "AbortError") return;
      if (automatic) stop();
      status.textContent = "No se pudo procesar el rostro. Revisa la conexión y vuelve a intentar.";
    } finally {
      if (camera === controller) {
        sending = false;
        if (submit) submit.disabled = !stream;
      }
    }
  }

  open.addEventListener("click", () => {
    if (stream) {
      stop();
      status.textContent = "Cámara apagada.";
    } else start(input.value);
  });
  input.addEventListener("change", () => start(input.value));
  form.querySelectorAll("[data-punch-method]").forEach(button => button.addEventListener("click", () => {
    const method = button.dataset.punchMethod;
    mode(method);
    if (method === "password") stop();
    else if (!camera) start(input.value);
  }));
  form.closest("dialog")?.addEventListener("close", stop);
  addEventListener("pagehide", stop);
  document.addEventListener("visibilitychange", () => { if (document.hidden) stop(); });
  submit?.addEventListener("click", () => { if (camera && form.reportValidity()) capture(camera); });
}

addEventListener("pageshow", event => { if (event.persisted) location.reload(); });

for (const form of document.querySelectorAll("form[data-confirm]"))
  form.addEventListener("submit", event => { if (!confirm(form.dataset.confirm)) event.preventDefault(); });

if ("serviceWorker" in navigator && window.isSecureContext) {
  const workers = navigator.serviceWorker;
  let controller = workers.controller;
  let registration;
  let updatePending = false;
  let formEdited = false;

  function applyUpdate() {
    if (!updatePending || document.hidden || !navigator.onLine || formEdited || feedback?.textContent ||
      document.querySelector("dialog[open]") || [...document.querySelectorAll("video")].some(video => video.srcObject))
      return false;
    location.reload();
    return true;
  }

  function checkForUpdate() {
    if (!applyUpdate() && !document.hidden && navigator.onLine)
      registration?.update().catch(() => {});
  }

  document.addEventListener("input", event => {
    if (event.target.form && !event.target.closest("dialog")) formEdited = true;
  });
  document.addEventListener("submit", event => {
    if (!event.target.closest("dialog")) formEdited = true;
  });
  workers.addEventListener("controllerchange", () => {
    if (controller && workers.controller) updatePending = true;
    controller = workers.controller;
    applyUpdate();
  });
  workers.register("/sw.js", { updateViaCache: "none" }).then(value => { registration = value; }).catch(() => {});
  document.addEventListener("visibilitychange", checkForUpdate);
  addEventListener("online", checkForUpdate);
  setInterval(checkForUpdate, 60000);
}
