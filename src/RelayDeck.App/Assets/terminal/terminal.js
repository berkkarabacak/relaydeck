(() => {
  "use strict";

  const sessionId = new URLSearchParams(window.location.search).get("session");
  const container = document.getElementById("terminal");
  if (!sessionId || !container || !window.Terminal || !window.FitAddon) {
    throw new Error("Terminal initialization failed.");
  }

  const encoder = new TextEncoder();
  const terminal = new window.Terminal({
    allowProposedApi: true,
    cursorBlink: true,
    scrollback: 5000,
    fontFamily: "Cascadia Mono, Consolas, monospace",
    fontSize: 14,
    theme: {
      background: "#0c111d",
      foreground: "#f2f4f7",
      cursor: "#a4bcfd",
      selectionBackground: "#344054"
    }
  });
  const fitAddon = new window.FitAddon.FitAddon();
  terminal.loadAddon(fitAddon);
  terminal.open(container);

  function toBase64(bytes) {
    let binary = "";
    for (let offset = 0; offset < bytes.length; offset += 32768) {
      binary += String.fromCharCode(...bytes.subarray(offset, offset + 32768));
    }
    return window.btoa(binary);
  }

  function fromBase64(value) {
    const binary = window.atob(value);
    const bytes = new Uint8Array(binary.length);
    for (let index = 0; index < binary.length; index += 1) {
      bytes[index] = binary.charCodeAt(index);
    }
    return bytes;
  }

  function post(type, values = {}) {
    window.chrome.webview.postMessage({ type, sessionId, ...values });
  }

  function reportError(code) {
    post("error", { code });
  }

  function fit() {
    try {
      fitAddon.fit();
    } catch {
      reportError("resize");
    }
  }

  function copySelection() {
    if (!terminal.hasSelection()) {
      return;
    }
    post("copy", { data: toBase64(encoder.encode(terminal.getSelection())) });
    terminal.clearSelection();
  }

  terminal.onData(data => post("input", { data: toBase64(encoder.encode(data)) }));
  terminal.onResize(size => post("resize", {
    columns: size.cols,
    rows: size.rows,
    width: Math.max(0, Math.round(container.clientWidth - 24)),
    height: Math.max(0, Math.round(container.clientHeight - 24))
  }));

  function consumeClipboardShortcut(event) {
    // Prevent Chromium's native editing command as well as xterm's handler.
    // Otherwise one Ctrl+Shift+V can produce both a bridge paste and a DOM paste.
    event.preventDefault();
    event.stopPropagation();
    return false;
  }

  terminal.attachCustomKeyEventHandler(event => {
    if (event.type !== "keydown") {
      return true;
    }
    const key = event.key.toLowerCase();
    const command = event.ctrlKey || event.metaKey;
    if (command && event.shiftKey && key === "c") {
      copySelection();
      return consumeClipboardShortcut(event);
    }
    if (command && event.shiftKey && key === "v") {
      post("paste");
      return consumeClipboardShortcut(event);
    }
    if (event.ctrlKey && event.key === "Insert") {
      copySelection();
      return consumeClipboardShortcut(event);
    }
    if (event.shiftKey && event.key === "Insert") {
      post("paste");
      return consumeClipboardShortcut(event);
    }
    return true;
  });

  window.chrome.webview.addEventListener("message", event => {
    const message = event.data;
    if (!message || message.sessionId !== sessionId) {
      return;
    }
    try {
      if (message.type === "output" && typeof message.data === "string") {
        terminal.write(fromBase64(message.data));
      } else if (message.type === "fit") {
        fit();
      }
    } catch {
      reportError("message");
    }
  });

  window.addEventListener("resize", fit);
  window.addEventListener("error", () => reportError("javascript"));
  window.addEventListener("unhandledrejection", () => reportError("javascript"));
  new ResizeObserver(fit).observe(container);
  fit();
  terminal.focus();
  post("ready");
})();
