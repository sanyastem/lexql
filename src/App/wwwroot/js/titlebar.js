let dotnet = null;
let armed = false;
let dragging = false;
let startX = 0;
let startY = 0;
const threshold = 5;

export function init(dotnetRef) {
    dotnet = dotnetRef;
    document.addEventListener("pointerdown", onPointerDown, true);
    document.addEventListener("pointermove", onPointerMove, true);
    document.addEventListener("pointerup", onPointerUp, true);
    document.addEventListener("pointercancel", onPointerUp, true);
}

function dragZone(target) {
    if (!target || !target.closest) {
        return null;
    }

    if (target.closest(".titlebar-tabs, .titlebar-tools, .win-buttons")) {
        return null;
    }

    return target.closest(".titlebar");
}

function onPointerDown(e) {
    if (e.button !== 0 || !dragZone(e.target)) {
        return;
    }

    armed = true;
    startX = e.screenX;
    startY = e.screenY;
}

function onPointerMove(e) {
    if (!armed || dragging) {
        return;
    }

    if (Math.abs(e.screenX - startX) + Math.abs(e.screenY - startY) >= threshold) {
        dragging = true;
        dotnet.invokeMethodAsync("BeginWindowDrag");
    }
}

function onPointerUp() {
    if (dragging) {
        dotnet.invokeMethodAsync("EndWindowDrag");
    }

    armed = false;
    dragging = false;
}
