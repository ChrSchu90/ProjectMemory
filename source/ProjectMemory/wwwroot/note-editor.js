// The editor owns its draft locally. Blazor receives bounded save and visible preview snapshots.
const states = new WeakMap();
const maxBytes = 1048576;

function state(editor) {
    const current = states.get(editor);
    if (!current) throw new Error("Editor is not initialized.");
    return current;
}

function value(current) {
    // Preserve an additional leading U+FEFF after the server removed the actual file BOM.
    return current.editor.getModel().getValue(current.monaco.editor.EndOfLinePreference.LF, true);
}

function dirty(current) {
    return current.loaded && value(current) !== current.original;
}

function showStatus(current) {
    current.status.textContent = !current.loaded ? "No note selected" : dirty(current) ? "Unsaved changes" : "No unsaved changes";
    if (current.loaded && (!current.loadId || !current.projectEditable)) current.status.textContent += " · Read-only";
}

function updateReadOnly(current) {
    current.editor.updateOptions({ readOnly: !current.loaded || !current.loadId || !current.projectEditable || current.navigating || current.snapshot !== null });
}

function replaceModel(current, text) {
    // A fresh model keeps undo history strictly within a single loaded note.
    const next = current.monaco.editor.createModel(text, "markdown");
    if (next.getValue(current.monaco.editor.EndOfLinePreference.LF, true) !== text) {
        next.dispose();
        throw new Error("The editor could not represent the complete note without changes.");
    }
    const previous = current.editor.getModel();
    current.editor.setModel(next);
    previous?.dispose();
}

async function loadMonaco() {
    // BlazorMonaco supplies the local AMD loader and editor assets. Only debounced preview snapshots cross SignalR.
    if (window.monaco?.editor) return window.monaco;
    const api = await new Promise((resolve, reject) => {
        if (typeof window.require !== "function") {
            reject(new Error("Monaco loader is unavailable."));
            return;
        }
        window.require(["vs/editor/editor.main"], module => resolve(window.monaco ?? module), reject);
    });
    if (!api?.editor) throw new Error("Monaco editor is unavailable.");
    return api;
}

function previewActive(current) {
    return current.host.isConnected && current.loaded && current.mode !== "editor";
}

function schedulePreview(current, delay = 500) {
    ++current.generation;
    clearTimeout(current.previewTimer);
    current.previewTimer = null;
    if (!previewActive(current)) return;
    current.previewStatus.textContent = "Updating preview...";
    current.previewTimer = setTimeout(() => {
        current.previewTimer = null;
        void refreshPreview(current);
    }, delay);
}

function clearPreview(current) {
    // Invalidate any pending response before removing content from the previous note or permission state.
    ++current.generation;
    clearTimeout(current.previewTimer);
    current.previewTimer = null;
    current.renderedGeneration = -1;
    current.scrollPoints = null;
    current.previewContent.replaceChildren();
    current.previewStatus.textContent = "";
    current.preview.scrollTop = 0;
    current.ignorePreviewScroll = null;
    current.ignoreEditorScroll = null;
}

async function refreshPreview(current) {
    if (!previewActive(current) || current.previewInFlight) return;
    const generation = current.generation;
    current.previewInFlight = true;
    let reference;
    try {
        // Each request is a complete, bounded UTF-8 snapshot. There is never more than one in flight.
        reference = DotNet.createJSStreamReference(frame(value(current)));
        const html = await current.receiver.invokeMethodAsync("RenderPreviewAsync", reference, current.allowImages);
        if (!previewActive(current) || generation !== current.generation) return;
        const scroll = current.preview.scrollTop;
        current.previewContent.innerHTML = html;
        current.preview.scrollTop = scroll;
        current.renderedGeneration = generation;
        current.previewStatus.textContent = "";
        current.ignorePreviewScroll = current.preview.scrollTop;
        invalidateScrollMap(current);
    } catch (error) {
        if (previewActive(current) && generation === current.generation) {
            current.previewStatus.textContent = "Preview unavailable. Check the connection or the note size and encoding. Your draft is unchanged.";
        }
    } finally {
        // The server normally disposes its stream reference; also release it after a failed invocation.
        current.previewInFlight = false;
        if (reference) DotNet.disposeJSObjectReference(reference);
        if (previewActive(current) && generation !== current.generation && current.previewTimer === null) {
            void refreshPreview(current);
        }
    }
}

function canSync(current) {
    return previewActive(current) && current.mode === "split" && current.renderedGeneration === current.generation
        && current.host.clientHeight > 0 && current.preview.clientHeight > 0;
}

function invalidateScrollMap(current) {
    current.scrollPoints = null;
    if (current.layoutFrame !== null || !canSync(current)) return;
    current.layoutFrame = requestAnimationFrame(() => {
        current.layoutFrame = null;
        syncScroll(current, "editor");
    });
}

function scrollMap(current) {
    if (current.scrollPoints) return current.scrollPoints;
    const editor = current.editor;
    const preview = current.preview;
    const editorMax = Math.max(0, editor.getScrollHeight() - editor.getLayoutInfo().height);
    const previewMax = Math.max(0, preview.scrollHeight - preview.clientHeight);
    const points = [{ editor: 0, preview: 0 }];
    const previewTop = preview.getBoundingClientRect().top + preview.clientTop - preview.scrollTop;
    const lineCount = editor.getModel().getLineCount();
    // Measure each rendered top-level block once per layout. Monaco accounts for wrapped source lines.
    for (const block of current.previewContent.children) {
        const line = Number(block.dataset.sourceLine);
        if (!Number.isInteger(line) || line < 1 || line > lineCount || block.getBoundingClientRect().height === 0) continue;
        const sourceOffset = editor.getTopForLineNumber(line);
        const renderedOffset = block.getBoundingClientRect().top - previewTop;
        const last = points[points.length - 1];
        if (sourceOffset <= last.editor || renderedOffset <= last.preview || sourceOffset >= editorMax || renderedOffset >= previewMax) continue;
        points.push({ editor: sourceOffset, preview: renderedOffset });
    }
    points.push({ editor: editorMax, preview: previewMax });
    current.scrollPoints = points;
    return points;
}

function interpolate(points, from, to, offset) {
    const last = points[points.length - 1];
    if (last[from] <= 0 || offset <= 0) return 0;
    if (offset >= last[from]) return last[to];
    let low = 0;
    let high = points.length - 1;
    while (high - low > 1) {
        const mid = (low + high) >> 1;
        if (points[mid][from] <= offset) low = mid;
        else high = mid;
    }
    const start = points[low];
    const end = points[high];
    return start[to] + (end[to] - start[to]) * (offset - start[from]) / (end[from] - start[from]);
}

function syncScroll(current, from) {
    if (!canSync(current)) return;
    const to = from === "editor" ? "preview" : "editor";
    const offset = from === "editor" ? current.editor.getScrollTop() : current.preview.scrollTop;
    const target = interpolate(scrollMap(current), from, to, offset);
    // Browser scroll events can be asynchronous. Ignore the matching programmatic event, not later user input.
    if (to === "preview") {
        if (Math.abs(current.preview.scrollTop - target) <= 1) return;
        current.ignorePreviewScroll = target;
        current.preview.scrollTop = target;
    } else {
        if (Math.abs(current.editor.getScrollTop() - target) <= 1) return;
        current.ignoreEditorScroll = target;
        current.editor.setScrollTop(target, current.monaco.editor.ScrollType.Immediate);
    }
}

export function setPreviewMode(host, mode, allowImages) {
    const current = state(host);
    const permissionChanged = allowImages !== current.allowImages;
    current.mode = mode;
    current.allowImages = allowImages;
    if (mode === "editor" || permissionChanged) clearPreview(current);
    schedulePreview(current, 0);
}

export async function initialize(host, status, darkMode, preview, previewContent, previewStatus, receiver) {
    const monaco = await loadMonaco();
    if (!host.isConnected) throw new Error("Editor host was removed.");
    const editor = monaco.editor.create(host, {
        model: null,
        theme: darkMode ? "vs-dark" : "vs",
        ariaLabel: "Markdown note",
        automaticLayout: true,
        readOnly: true,
        lineNumbers: "on",
        renderLineHighlight: "line",
        wordWrap: "on",
        autoIndent: "full",
        minimap: { enabled: false },
        scrollBeyondLastLine: false,
        unusualLineTerminators: "off",
        trimAutoWhitespace: false,
        links: false,
        hover: { enabled: false },
        quickSuggestions: false,
        suggestOnTriggerCharacters: false
    });
    const current = {
        original: "", loaded: false, loadId: null, pendingLoad: null, projectEditable: false, navigating: false,
        snapshot: null, saveId: null, host, status, editor, monaco, preview, previewContent, previewStatus, receiver,
        mode: "editor", allowImages: false, generation: 0, renderedGeneration: -1, previewTimer: null, previewInFlight: false,
        scrollPoints: null, layoutFrame: null, ignorePreviewScroll: null, ignoreEditorScroll: null
    };
    states.set(host, current);
    replaceModel(current, "");
    const change = editor.onDidChangeModelContent(() => {
        showStatus(current);
        schedulePreview(current);
    });
    const editorScroll = editor.onDidScrollChange(event => {
        if (!event.scrollTopChanged) return;
        const expected = current.ignoreEditorScroll;
        current.ignoreEditorScroll = null;
        if (expected !== null && Math.abs(event.scrollTop - expected) <= 1) return;
        syncScroll(current, "editor");
    });
    const previewScroll = () => {
        const expected = current.ignorePreviewScroll;
        current.ignorePreviewScroll = null;
        if (expected !== null && Math.abs(preview.scrollTop - expected) <= 1) return;
        syncScroll(current, "preview");
    };
    preview.addEventListener("scroll", previewScroll, { passive: true });
    const layoutChanged = editor.onDidLayoutChange(() => invalidateScrollMap(current));
    const contentSizeChanged = editor.onDidContentSizeChange(() => invalidateScrollMap(current));
    const resizeObserver = new ResizeObserver(() => invalidateScrollMap(current));
    resizeObserver.observe(preview);
    resizeObserver.observe(previewContent);
    // Keep drafts in memory only; never put private notes in browser storage.
    const beforeUnload = event => {
        if (host.isConnected && dirty(current)) {
            event.preventDefault();
            event.returnValue = "";
        }
    };
    window.addEventListener("beforeunload", beforeUnload);
    // DOM removal can occur after the circuit has disconnected; release browser resources locally.
    const observer = new MutationObserver(() => {
        if (host.isConnected) return;
        observer.disconnect();
        window.removeEventListener("beforeunload", beforeUnload);
        clearTimeout(current.previewTimer);
        if (current.layoutFrame !== null) cancelAnimationFrame(current.layoutFrame);
        resizeObserver.disconnect();
        preview.removeEventListener("scroll", previewScroll);
        editorScroll.dispose();
        layoutChanged.dispose();
        contentSizeChanged.dispose();
        change.dispose();
        const model = editor.getModel();
        editor.dispose();
        model?.dispose();
        states.delete(host);
    });
    observer.observe(document.body, { childList: true, subtree: true });
    showStatus(current);
}

export async function setTheme(darkMode) {
    const monaco = await loadMonaco();
    monaco.editor.setTheme(darkMode ? "vs-dark" : "vs");
}

export function revealLine(host, line) {
    const current = state(host);
    if (!current.loaded) return;
    const editor = current.editor;
    const lineNumber = Math.max(1, Math.min(line, editor.getModel().getLineCount()));
    editor.layout();
    editor.setPosition({ lineNumber, column: 1 });
    editor.revealLineInCenter(lineNumber, current.monaco.editor.ScrollType.Immediate);
    editor.focus();
}

export async function showFind(host) {
    const current = state(host);
    if (!current.loaded) return;
    current.editor.layout();
    current.editor.focus();
    await current.editor.getAction("actions.find").run();
}

export function clear(host) {
    const current = state(host);
    current.pendingLoad = null;
    current.loadId = null;
    current.projectEditable = false;
    current.snapshot = null;
    current.saveId = null;
    updateReadOnly(current);
    current.mode = "editor";
    current.allowImages = false;
    clearPreview(current);
    replaceModel(current, "");
    current.original = "";
    current.loaded = false;
    showStatus(current);
}

export async function load(host, reference, length, loadId) {
    const current = state(host);
    if (!loadId) throw new Error("Missing note identity.");
    const pending = Symbol();
    current.pendingLoad = pending;
    current.loadId = null;
    current.snapshot = null;
    current.saveId = null;
    updateReadOnly(current);
    try {
        const bytes = await reference.arrayBuffer();
        // A transfer may finish after the server has abandoned it or started another navigation.
        if (current.pendingLoad !== pending || !host.isConnected) throw new Error("Note load was superseded.");
        const framed = new Uint8Array(bytes);
        if (framed.byteLength !== length || framed.byteLength < 1 || framed.byteLength > maxBytes + 1 || framed[0] !== 1) throw new Error("Incomplete note transfer.");
        // The server already removed the file BOM; do not strip another leading U+FEFF.
        const text = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(framed.subarray(1));
        replaceModel(current, text);
        // The image opt-in belongs to the loaded note, not to future notes or projects.
        current.allowImages = false;
        clearPreview(current);
        current.original = text;
        current.loaded = true;
        current.projectEditable = true;
        current.loadId = loadId;
        updateReadOnly(current);
        showStatus(current);
        schedulePreview(current, 0);
    } finally {
        if (current.pendingLoad === pending) current.pendingLoad = null;
    }
}

export function setProjectEditable(host, editable) {
    const current = state(host);
    current.pendingLoad = null;
    current.projectEditable = editable;
    updateReadOnly(current);
    showStatus(current);
}

function frame(text) {
    // TextEncoder would silently replace an unpaired surrogate. Refuse it instead.
    if (!text.isWellFormed() || text.includes("\0")) throw new Error("Invalid note text.");
    const bytes = new TextEncoder().encode(text);
    if (bytes.length > maxBytes) throw new Error("Note exceeds 1 MiB.");
    // A one-byte frame allows an empty note to use the same nonempty streaming protocol.
    const payload = new Uint8Array(bytes.length + 1);
    payload[0] = 1;
    payload.set(bytes, 1);
    return payload;
}

export function capture(host, loadId, saveId) {
    const current = state(host);
    if (!loadId || current.loadId !== loadId || !current.loaded || !current.projectEditable || current.navigating || current.snapshot !== null || !saveId) throw new Error("No saveable note matching the requested identity.");
    const text = value(current);
    const payload = frame(text);
    current.snapshot = text;
    current.saveId = saveId;
    updateReadOnly(current);
    return payload;
}

export function finishSave(host, loadId, saveId, succeeded) {
    const current = state(host);
    // A delayed acknowledgement must not change a newer model or save snapshot.
    if (current.loadId !== loadId || current.saveId !== saveId || current.snapshot === null) return;
    if (succeeded) current.original = current.snapshot;
    current.snapshot = null;
    current.saveId = null;
    updateReadOnly(current);
    showStatus(current);
}

export function beginNavigation(host) {
    const current = state(host);
    if (dirty(current) && !window.confirm("Discard unsaved changes to this note?")) return false;
    current.pendingLoad = null;
    current.navigating = true;
    updateReadOnly(current);
    return true;
}

export function endNavigation(host, editable) {
    const current = state(host);
    current.pendingLoad = null;
    current.navigating = false;
    current.projectEditable = editable;
    updateReadOnly(current);
    showStatus(current);
}

export function confirmRemoval(context) {
    return window.confirm(`Remove the exact context binding ${context}? Agents using it will lose their route.`);
}

export async function copyText(text) {
    if (navigator.clipboard) {
        try {
            await navigator.clipboard.writeText(text);
            return true;
        } catch (error) {
            // Clipboard access can be denied even in a secure context. Offer manual copying instead.
            if (error.name !== "NotAllowedError" && error.name !== "SecurityError") throw error;
        }
    }
    window.prompt("Copy this context ID:", text);
    return false;
}
