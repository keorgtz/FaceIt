const practice = document.querySelector("[data-practice]");
const movements = practice.querySelectorAll("[data-practice-movement]");
const methodGroup = practice.querySelector("[data-practice-methods]");
const methods = methodGroup.querySelectorAll("[data-practice-method]");
const statusMessage = practice.querySelector("[data-practice-status]");
const confirmButton = practice.querySelector("[data-practice-confirm]");
const resetButton = practice.querySelector("[data-practice-reset]");
const initialMessage = statusMessage.textContent;
let movement;

function selectButton(buttons, selected) {
    for (const button of buttons)
        button.setAttribute("aria-pressed", String(button === selected));
}

for (const button of movements) {
    button.addEventListener("click", () => {
        movement = button.dataset.practiceMovement;
        selectButton(movements, button);
        selectButton(methods);
        methodGroup.hidden = false;
        confirmButton.hidden = true;
        resetButton.hidden = true;
        statusMessage.textContent = movement + " seleccionada. Elige cómo identificarte.";
    });
}

for (const button of methods) {
    button.addEventListener("click", () => {
        selectButton(methods, button);
        const withFace = button.dataset.practiceMethod === "face";
        statusMessage.textContent = withFace
            ? "En el reloj, mira a la cámara y espera a que te reconozca."
            : "En el reloj, elige tu usuario y escribe tu contraseña.";
        confirmButton.textContent = withFace ? "Simular reconocimiento" : "Confirmar marcación";
        confirmButton.hidden = false;
        resetButton.hidden = true;
    });
}

confirmButton.addEventListener("click", () => {
    methodGroup.hidden = true;
    confirmButton.hidden = true;
    resetButton.hidden = false;
    resetButton.focus();
    statusMessage.textContent = movement + " registrada en la práctica. En el reloj verás también tu nombre y la hora.";
});

resetButton.addEventListener("click", () => {
    selectButton(movements);
    resetButton.hidden = true;
    movements[0].focus();
    statusMessage.textContent = initialMessage;
});

practice.hidden = false;
