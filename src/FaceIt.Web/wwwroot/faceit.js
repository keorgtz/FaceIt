
const page = document.documentElement;
const themeButton = document.querySelector("[data-theme-toggle]");
const systemDark = matchMedia("(prefers-color-scheme: dark)");
function refreshTheme() {
  const dark = page.dataset.theme ? page.dataset.theme === "dark" : systemDark.matches;
  themeButton?.setAttribute("aria-pressed", String(dark));
  if (themeButton) themeButton.textContent = dark ? "Tema claro" : "Tema oscuro";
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
function mode(method) {
  if (!punchForm) return;
  const passwordPanel = punchForm.querySelector("[data-punch-password]");
  const facePanel = punchForm.querySelector("[data-punch-face]");
  punchForm.elements.method.value = method;
  passwordPanel.hidden = method !== "password";
  punchForm.elements.password.disabled = method !== "password";
  if (facePanel) facePanel.hidden = method !== "face";
  for (const button of punchForm.querySelectorAll("[data-punch-method]"))
    button.setAttribute("aria-pressed", String(button.dataset.punchMethod === method));
}
for (const button of document.querySelectorAll("[data-punch]")) {
  button.addEventListener("click", () => {
    const kind = button.dataset.punch;
    punchForm.elements.kind.value = kind;
    document.querySelector("#punch-title").textContent = kind === "entry" ? "Marcar entrada" : "Marcar salida";
    mode("password");
    dialog.showModal();
  });
}
dialog?.addEventListener("close", () => punchForm.elements.password.value = "");

for (const panel of document.querySelectorAll("[data-camera-panel]")) {
  const form = panel.closest("form");
  const video = panel.querySelector("video");
  const view = panel.querySelector("[data-camera-view]");
  const input = panel.querySelector("[data-camera-device]");
  const label = panel.querySelector("[data-device-label]");
  const open = panel.querySelector("[data-camera-open]");
  const submit = panel.querySelector("[data-camera-submit]");
  const status = panel.querySelector("[data-camera-status]");
  let stream;
  let generation = 0;
  let sending = false;

  function stop() {
    generation++;
    stream?.getTracks().forEach(track => track.stop());
    stream = null;
    video.srcObject = null;
    view.hidden = true;
    submit.disabled = true;
    open.disabled = false;
    open.textContent = "Activar cámara";
  }

  async function start(device) {
    stop();
    if (!window.isSecureContext || !navigator.mediaDevices?.getUserMedia) {
      status.textContent = "La cámara requiere un navegador compatible y una conexión HTTPS.";
      return;
    }
    const attempt = generation;
    const constraints = { width: { ideal: 640 }, height: { ideal: 480 } };
    if (device) constraints.deviceId = { exact: device };
    else constraints.facingMode = { ideal: "user" };
    open.disabled = true;
    status.textContent = "Solicitando acceso a la cámara…";
    try {
      const chosen = await navigator.mediaDevices.getUserMedia({ audio: false, video: constraints });
      if (attempt !== generation) {
        chosen.getTracks().forEach(track => track.stop());
        return;
      }
      stream = chosen;
      video.srcObject = chosen;
      view.hidden = false;
      await video.play();
      if (attempt !== generation) return;
      submit.disabled = false;
      open.disabled = false;
      open.textContent = "Apagar cámara";
      status.textContent = "Coloca el rostro dentro de la guía.";
      try {
        const cameras = (await navigator.mediaDevices.enumerateDevices()).filter(item => item.kind === "videoinput" && item.deviceId);
        if (attempt !== generation) return;
        input.replaceChildren(...cameras.map((camera, index) => new Option(camera.label || "Cámara " + (index + 1), camera.deviceId)));
        input.value = chosen.getVideoTracks()[0]?.getSettings().deviceId || "";
        label.hidden = cameras.length < 2;
      } catch { label.hidden = true; }
    } catch (error) {
      if (attempt !== generation) return;
      stop();
      status.textContent = error.name === "NotAllowedError" ? "Permite el acceso a la cámara en el navegador."
        : "No se pudo iniciar la cámara. Revisa la conexión o inténtalo con otro dispositivo.";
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
    if (button.dataset.punchMethod !== "face") stop();
    mode(button.dataset.punchMethod);
  }));
  form.closest("dialog")?.addEventListener("close", stop);
  addEventListener("pagehide", stop);
  document.addEventListener("visibilitychange", () => { if (document.hidden) stop(); });

  submit.addEventListener("click", async () => {
    if (sending || !stream || !video.videoWidth || !form.reportValidity()) return;
    sending = true;
    submit.disabled = true;
    status.textContent = "Procesando el rostro…";
    try {
      const canvas = document.createElement("canvas");
      const scale = Math.min(1, 640 / Math.max(video.videoWidth, video.videoHeight));
      canvas.width = Math.round(video.videoWidth * scale);
      canvas.height = Math.round(video.videoHeight * scale);
      canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
      const photo = await new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", .84));
      if (!photo) throw new Error("La cámara no devolvió una imagen válida.");
      const fields = new FormData(form);
      fields.set("photo", photo, "camera.jpg");
      const response = await fetch(form.action, { method: "POST", body: fields, headers: { Accept: "application/json" } });
      if (response.redirected) { location.assign("/login"); return; }
      const result = await response.json().catch(() => ({}));
      if (response.ok) {
        stop();
        const path = form.hasAttribute("data-face-enroll") ? "/rostro" : "/";
        location.assign(path + "?aviso=" + encodeURIComponent(result.message || "Registro guardado."));
      } else status.textContent = result.message || "No se pudo completar la solicitud.";
    } catch {
      status.textContent = "No se pudo procesar el rostro. Revisa la conexión y vuelve a intentar.";
    } finally {
      sending = false;
      submit.disabled = !stream;
    }
  });
}

for (const form of document.querySelectorAll("form[data-confirm]"))
  form.addEventListener("submit", event => { if (!confirm(form.dataset.confirm)) event.preventDefault(); });

if ("serviceWorker" in navigator && window.isSecureContext)
  navigator.serviceWorker.register("/sw.js").catch(() => {});
