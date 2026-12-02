const sidebarToggle = document.querySelector("[data-sidebar-toggle]");
const sidebarDrawer = document.getElementById("admin-drawer");
if (sidebarToggle && typeof sidebarDrawer?.showModal === "function") {
  document.documentElement.dataset.sidebarReady = "true";
  sidebarToggle.addEventListener("click", () => {
    sidebarDrawer.showModal();
    sidebarToggle.setAttribute("aria-expanded", "true");
  });
  sidebarDrawer.addEventListener("close", () => sidebarToggle.setAttribute("aria-expanded", "false"));
  matchMedia("(width >= 50rem)").addEventListener("change", event => {
    if (event.matches && sidebarDrawer.open) sidebarDrawer.close();
  });
  if (!("closedBy" in sidebarDrawer)) {
    sidebarDrawer.addEventListener("click", event => {
      if (event.target !== sidebarDrawer) return;
      const bounds = sidebarDrawer.getBoundingClientRect();
      if (event.clientX < bounds.left || event.clientX > bounds.right ||
          event.clientY < bounds.top || event.clientY > bounds.bottom) sidebarDrawer.close();
    });
  }
}

const profileMenu = document.querySelector(".admin-profile");
if (profileMenu) {
  document.addEventListener("click", event => {
    if (!profileMenu.contains(event.target)) profileMenu.open = false;
  });
  profileMenu.addEventListener("keydown", event => {
    if (event.key !== "Escape" || !profileMenu.open) return;
    profileMenu.open = false;
    profileMenu.querySelector("summary").focus();
  });
}

const dailyTimeline = document.querySelector("[data-gantt-start-hour]");
if (dailyTimeline && dailyTimeline.scrollLeft === 0 && !location.hash) {
  const hour = dailyTimeline.querySelector(`[data-hour="${dailyTimeline.dataset.ganttStartHour}"]`);
  if (hour) dailyTimeline.scrollLeft = hour.offsetLeft;
}

for (const trigger of document.querySelectorAll("[data-dialog-open]")) {
  trigger.addEventListener("click", () => {
    const dialog = document.getElementById(trigger.dataset.dialogOpen);
    if (!dialog || dialog.open) return;
    for (const field of dialog.querySelectorAll("[data-dialog-value]"))
      field.value = trigger.dataset[field.dataset.dialogValue] ?? "";
    for (const label of dialog.querySelectorAll("[data-dialog-text]"))
      label.textContent = trigger.dataset[label.dataset.dialogText] ?? "";
    dialog.toggleAttribute("data-danger", trigger.dataset.active === "false");
    dialog.showModal();
  });
}

for (const trigger of document.querySelectorAll("[data-dialog-close]"))
  trigger.addEventListener("click", () => trigger.closest("dialog").close());

for (const dialog of document.querySelectorAll("dialog[data-admin-dialog]")) {
  dialog.addEventListener("close", () => {
    for (const form of dialog.querySelectorAll("form[data-admin-form], form[data-face-enroll]")) {
      form.reset();
      const notice = form.querySelector("[data-dialog-error]");
      if (notice) notice.hidden = true;
    }
    if (dialog.id !== "staff-edit") return;
    const url = new URL(location.href);
    const id = url.searchParams.get("edit");
    if (!id) return;
    url.searchParams.delete("edit");
    history.replaceState(history.state, "", url);
    const link = [...document.querySelectorAll("[data-edit-staff]")].find(item => item.dataset.editStaff === id);
    link?.closest(".list-card").classList.remove("selected");
    link?.focus();
  });
  if (dialog.hasAttribute("data-admin-auto")) dialog.showModal();
}

for (const form of document.querySelectorAll("form[data-admin-form]")) {
  const notice = form.querySelector("[data-dialog-error]");
  const submit = form.querySelector("button[type=submit]");
  form.addEventListener("submit", async event => {
    event.preventDefault();
    if (submit.disabled) return;
    submit.disabled = true;
    notice.hidden = true;
    try {
      const response = await fetch(form.action, {
        method: "POST", body: new FormData(form), headers: { Accept: "application/json" }
      });
      if (response.redirected) {
        location.assign(response.url);
        return;
      }
      const result = await response.json().catch(() => ({}));
      if (!response.ok || !result.path) {
        notice.textContent = result.message || "No se pudieron guardar los cambios.";
        notice.hidden = false;
        return;
      }
      const destination = new URL(result.path, location.origin);
      if (destination.pathname === location.pathname) {
        const current = new URLSearchParams(location.search);
        for (const filter of ["q", "state"]) {
          if (current.has(filter)) destination.searchParams.set(filter, current.get(filter));
        }
      }
      destination.searchParams.set("aviso", result.message);
      location.assign(destination);
    } catch {
      notice.textContent = "Revisa la conexión y vuelve a intentar.";
      notice.hidden = false;
    } finally {
      submit.disabled = false;
    }
  });
}
