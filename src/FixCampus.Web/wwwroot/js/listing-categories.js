(() => {
    const select = document.getElementById('kategoriSelect');
    const form = select.form;
    const submit = form.querySelector('button[type=submit]');
    const status = document.getElementById('categoryStatus');
    const retry = document.getElementById('retryCategories');
    const login = document.getElementById('categoryLogin');
    let generation = 0;

    async function load(type) {
        // Ignore slow responses for a previously selected type, even after A → B → A.
        const request = ++generation;
        const previous = type === select.dataset.type ? select.dataset.selected : null;
        select.replaceChildren();
        select.disabled = submit.disabled = true;
        retry.hidden = login.hidden = true;
        status.textContent = 'Kategoriler yükleniyor…';
        const result = await loadCampusJson(select.dataset.source + '?tur=' + encodeURIComponent(type),
            data => Array.isArray(data) && data.every(c => c?.tur === type &&
                typeof c.id === 'string' && c.id && typeof c.ad === 'string' && c.ad.trim()));
        if (request !== generation) return;

        if (!result.data?.length) {
            status.textContent = result.error || 'Bu tür için kategori bulunamadı. Başka bir tür seçin veya yöneticiyle iletişime geçin.';
            retry.hidden = false;
            login.hidden = result.status !== 401;
            return;
        }
        for (const category of result.data) {
            select.add(new Option(category.ad, category.id, false, category.id === previous));
        }
        select.disabled = submit.disabled = false;
        status.textContent = '';
    }

    form.addEventListener('submit', event => {
        if (select.disabled) event.preventDefault();
    });
    form.addEventListener('change', event => {
        if (event.target.name === 'Tur' && event.target.checked) load(event.target.value);
    });
    retry.addEventListener('click', () => load(form.elements.namedItem('Tur').value));
})();
