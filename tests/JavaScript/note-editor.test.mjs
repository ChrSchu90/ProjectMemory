// Native Node.js tests of the real editor module, using only a minimal in-memory Monaco/DOM adapter.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import * as editor from '../../source/ProjectMemory/wwwroot/note-editor.js';

function model(text) {
    return {
        text,
        getValue() { return this.text; },
        dispose() {}
    };
}

async function fixture() {
    const host = { isConnected: true };
    const status = { textContent: '' };
    const preview = { scrollTop: 0, addEventListener() {}, removeEventListener() {} };
    const previewContent = { replaceChildren() {} };
    const previewStatus = { textContent: '' };
    const event = () => ({ dispose() {} });
    let currentModel = null;
    let readOnly = true;
    let changed = () => {};
    const monacoEditor = {
        getModel: () => currentModel,
        setModel(next) { currentModel = next; },
        updateOptions(options) { readOnly = options.readOnly; },
        onDidChangeModelContent(callback) { changed = callback; return event(); },
        onDidScrollChange: event,
        onDidLayoutChange: event,
        onDidContentSizeChange: event
    };
    globalThis.window = {
        monaco: { editor: { create: () => monacoEditor, createModel: model, EndOfLinePreference: { LF: 1 } } },
        addEventListener() {},
        removeEventListener() {},
        confirm: () => true
    };
    globalThis.document = { body: {} };
    globalThis.ResizeObserver = class { observe() {} disconnect() {} };
    globalThis.MutationObserver = class { observe() {} disconnect() {} };
    await editor.initialize(host, status, true, preview, previewContent, previewStatus, {});
    return {
        host, status,
        get text() { return currentModel.text; },
        get readOnly() { return readOnly; },
        edit(text) { assert.equal(readOnly, false); currentModel.text = text; changed(); }
    };
}

function transfer(text) {
    const bytes = new TextEncoder().encode(text);
    const data = new Uint8Array(bytes.length + 1);
    data[0] = 1;
    data.set(bytes, 1);
    return data;
}

async function load(host, text, loadId) {
    const data = transfer(text);
    await editor.load(host, { arrayBuffer: async () => data.buffer }, data.length, loadId);
}

function decode(bytes) {
    assert.equal(bytes[0], 1);
    return new TextDecoder().decode(bytes.subarray(1));
}

test('a lost load acknowledgement cannot capture the new model under the old identity', async () => {
    const f = await fixture();
    await load(f.host, 'first', 'a');
    assert.equal(editor.beginNavigation(f.host), true);
    await load(f.host, 'second', 'b');
    editor.endNavigation(f.host, true);
    f.edit('second draft');
    assert.throws(() => editor.capture(f.host, 'a', 'save-a'), /matching the requested identity/);
    assert.equal(f.text, 'second draft');
    assert.equal(f.status.textContent, 'Unsaved changes');
    assert.equal(decode(editor.capture(f.host, 'b', 'save-b')), 'second draft');
    editor.finishSave(f.host, 'b', 'save-b', false);
    assert.equal(f.status.textContent, 'Unsaved changes');
    assert.equal(f.readOnly, false);
});

test('a failed transfer invalidates capture but retains the previous model for copying', async () => {
    const f = await fixture();
    await load(f.host, 'first', 'a');
    f.edit('retained draft');
    assert.equal(editor.beginNavigation(f.host), true);
    await assert.rejects(editor.load(f.host, { arrayBuffer: async () => new Uint8Array([0]).buffer }, 1, 'b'), /Incomplete note transfer/);
    editor.endNavigation(f.host, false);
    assert.equal(f.text, 'retained draft');
    assert.equal(f.readOnly, true);
    assert.throws(() => editor.capture(f.host, 'a', 'save-a'));
    assert.throws(() => editor.capture(f.host, 'b', 'save-b'));
    await load(f.host, 'reloaded', 'c');
    assert.equal(decode(editor.capture(f.host, 'c', 'save-c')), 'reloaded');
});

test('an abandoned load cannot replace a subsequently loaded model', async () => {
    const f = await fixture();
    await load(f.host, 'first', 'a');
    const delayed = transfer('abandoned');
    let complete;
    const bytes = new Promise(resolve => { complete = resolve; });
    assert.equal(editor.beginNavigation(f.host), true);
    const old = editor.load(f.host, { arrayBuffer: () => bytes }, delayed.length, 'b');
    const rejected = assert.rejects(old, /superseded/);
    editor.endNavigation(f.host, true);
    assert.equal(editor.beginNavigation(f.host), true);
    await load(f.host, 'current', 'c');
    editor.endNavigation(f.host, true);
    f.edit('current draft');
    complete(delayed.buffer);
    await rejected;
    assert.equal(f.text, 'current draft');
    assert.equal(decode(editor.capture(f.host, 'c', 'save-c')), 'current draft');
});

test('clearing the editor cancels an in-flight load and invalidates all old identities', async () => {
    const f = await fixture();
    await load(f.host, 'first', 'a');
    const delayed = transfer('late');
    let complete;
    const bytes = new Promise(resolve => { complete = resolve; });
    const old = editor.load(f.host, { arrayBuffer: () => bytes }, delayed.length, 'b');
    const rejected = assert.rejects(old, /superseded/);
    editor.clear(f.host);
    complete(delayed.buffer);
    await rejected;
    assert.equal(f.text, '');
    assert.equal(f.readOnly, true);
    assert.throws(() => editor.capture(f.host, 'a', 'save-a'));
    assert.throws(() => editor.capture(f.host, 'b', 'save-b'));
});

test('only the matching save acknowledgement can mark a captured draft clean', async () => {
    const f = await fixture();
    await load(f.host, 'first', 'a');
    f.edit('draft one');
    editor.capture(f.host, 'a', 'one');
    editor.finishSave(f.host, 'a', 'one', false);
    f.edit('draft two');
    editor.capture(f.host, 'a', 'two');
    editor.finishSave(f.host, 'a', 'one', true);
    assert.equal(f.readOnly, true);
    assert.equal(f.status.textContent, 'Unsaved changes');
    editor.finishSave(f.host, 'a', 'two', true);
    assert.equal(f.readOnly, false);
    assert.equal(f.status.textContent, 'No unsaved changes');
    await load(f.host, 'second', 'b');
    f.edit('second draft');
    editor.capture(f.host, 'b', 'three');
    editor.finishSave(f.host, 'a', 'two', true);
    assert.equal(f.readOnly, true);
    assert.equal(f.status.textContent, 'Unsaved changes');
    editor.finishSave(f.host, 'b', 'three', true);
    assert.equal(f.status.textContent, 'No unsaved changes');
});

test('project unavailability retains the draft and keeps it read-only even after navigation or save completion', async () => {
    const f = await fixture();
    await load(f.host, 'original', 'a');
    f.edit('retained draft');
    editor.capture(f.host, 'a', 'save-a');
    editor.setProjectEditable(f.host, false);
    editor.finishSave(f.host, 'a', 'save-a', false);
    editor.endNavigation(f.host, false);
    assert.equal(f.text, 'retained draft');
    assert.equal(f.readOnly, true);
    assert.equal(f.status.textContent, 'Unsaved changes · Read-only');
    assert.throws(() => editor.capture(f.host, 'a', 'save-b'));
    editor.setProjectEditable(f.host, true);
    assert.equal(f.readOnly, false);
    assert.equal(decode(editor.capture(f.host, 'a', 'save-b')), 'retained draft');
});

test('cancelling navigation preserves a dirty model and its valid capture identity', async () => {
    const f = await fixture();
    await load(f.host, 'original', 'a');
    f.edit('draft');
    window.confirm = () => false;
    assert.equal(editor.beginNavigation(f.host), false);
    assert.equal(f.readOnly, false);
    assert.equal(decode(editor.capture(f.host, 'a', 'save-a')), 'draft');
});

test('an unacknowledged model remains available for copying but cannot be saved', async () => {
    const f = await fixture();
    await load(f.host, 'first', 'a');
    assert.equal(editor.beginNavigation(f.host), true);
    await load(f.host, 'second', 'b');
    // The browser installed B, but the server never acknowledged its identity.
    editor.endNavigation(f.host, false);
    assert.equal(f.text, 'second');
    assert.equal(f.readOnly, true);
    assert.throws(() => editor.capture(f.host, 'a', 'save-a'));
    assert.throws(() => editor.capture(f.host, 'b', 'save-b'));
    assert.equal(editor.beginNavigation(f.host), true);
    await load(f.host, 'second', 'c');
    editor.endNavigation(f.host, true);
    assert.equal(f.readOnly, false);
    assert.equal(decode(editor.capture(f.host, 'c', 'save-c')), 'second');
});
