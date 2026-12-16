import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { createContext, runInContext } from 'node:vm';

function script(name, context) {
    const file = new URL('../src/FixCampus.Web/wwwroot/js/' + name, import.meta.url);
    runInContext(readFileSync(file, 'utf8'), context, { filename: name });
}

function client() {
    const context = createContext({ AbortController, setTimeout, clearTimeout, SyntaxError });
    script('site.js', context);
    return context;
}

test('HTTP errors, redirects and malformed JSON never expose a provider response', async () => {
    const app = client();
    for (const [status, expected] of [[400, /geçersiz/], [401, /Giriş/], [403, /yetkiniz/],
        [404, /bulunamadı/], [429, /bekleyip/], [503, /ulaşılamıyor/]]) {
        app.fetch = async () => new Response('internal-only', { status });
        const result = await app.loadCampusJson('/', Array.isArray);
        assert.equal(result.status, status);
        assert.match(result.error, expected);
        assert.doesNotMatch(result.error, /internal-only/);
    }
    app.fetch = async () => ({ redirected: true, status: 200 });
    assert.equal((await app.loadCampusJson('/', Array.isArray)).status, 401);
    for (const response of [new Response('<html>'), Response.json({}), new Response('System.Invalid',
        { headers: { 'content-type': 'application/json' } })]) {
        app.fetch = async () => response;
        assert.match((await app.loadCampusJson('/', Array.isArray)).error, /geçerli bilgi/);
    }
});

test('offline and timed-out requests have distinct recovery messages', async () => {
    const app = client();
    app.fetch = async () => { throw new TypeError('fetch failed'); };
    assert.match((await app.loadCampusJson('/', Array.isArray)).error, /İnternet/);
    app.setTimeout = callback => setTimeout(callback, 1);
    app.fetch = (_, { signal }) => new Promise((_, reject) =>
        signal.addEventListener('abort', () => reject(signal.reason)));
    assert.match((await app.loadCampusJson('/', Array.isArray)).error, /zaman aşımına/);
});

test('category failure blocks a stale selection, retry works and the last chosen type wins', async () => {
    const app = client();
    const events = {};
    const submit = {};
    const form = {
        elements: { namedItem: () => ({ value: 'Kayip' }) },
        querySelector: () => submit,
        addEventListener: (name, handler) => { events[name] = handler; }
    };
    const select = {
        form, dataset: { source: '/Ilanlar/Kategoriler', type: 'Kayip', selected: 'deleted-id',
            emptyMessage: 'Kategorileri tekrar yükleyin.' }, options: ['stale'],
        replaceChildren() { this.options = []; }, add(option) { this.options.push(option); }
    };
    const retry = { addEventListener: (_, handler) => { events.retry = handler; } };
    const nodes = { kategoriSelect: select, categoryStatus: {}, retryCategories: retry, categoryLogin: {} };
    app.document = { getElementById: id => nodes[id] };
    app.Option = class { constructor(text, value) { this.value = value; } };
    script('listing-categories.js', app);
    const change = value => events.change({ target: { name: 'Tur', checked: true, value } });
    const tick = () => new Promise(resolve => setImmediate(resolve));
    const response = tur => Response.json([{ id: tur + '-id', ad: 'Genel', tur }]);
    app.fetch = async () => new Response(null, { status: 401 });
    change('Kayip');
    await tick();
    assert.ok(select.disabled && submit.disabled && !retry.hidden && !nodes.categoryLogin.hidden);
    assert.equal(select.options.length, 0);
    app.fetch = async () => Response.json([]);
    await events.retry();
    assert.ok(submit.disabled && !retry.hidden);
    assert.equal(nodes.categoryStatus.textContent, select.dataset.emptyMessage);
    app.fetch = async () => response('Kayip');
    await events.retry();
    assert.equal(select.options[0].value, '');
    assert.ok(submit.disabled && !select.disabled);
    let prevented = false;
    select.focus = () => {};
    events.submit({ preventDefault() { prevented = true; } });
    assert.ok(prevented);
    select.value = select.options[1].value;
    events.change({ target: select });
    assert.ok(!select.disabled && !submit.disabled && retry.hidden && nodes.categoryLogin.hidden);
    select.dataset.selected = 'Kayip-id';
    await events.retry();
    assert.equal(select.options[0].value, 'Kayip-id');
    assert.ok(!submit.disabled);
    let finish;
    app.fetch = () => new Promise(resolve => { finish = resolve; });
    change('Sosyal');
    app.fetch = async () => response('Buluntu');
    change('Buluntu');
    await tick();
    finish(response('Sosyal'));
    await tick();
    assert.equal(select.options.length, 1);
    assert.equal(select.options[0].value, 'Buluntu-id');
});
